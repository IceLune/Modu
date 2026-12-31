using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Modu.UI
{
    /// <summary>预加载只持有资源，首次创建实例时转移租约，不提前触发业务回调。</summary>
    public partial class UIContext
    {
        private sealed class Preload
        {
            internal readonly UniTaskCompletionSource<AssetLease<GameObject>> Ready = new();
            internal int Waiters;
            internal bool Retained;
        }

        private readonly Dictionary<Type, Preload> _preloads = new();
        private UniTaskCompletionSource _reclaiming;
        private int _abandoned;
        private UniTaskCompletionSource _drained;

        /// <inheritdoc/>
        public int PreloadCount => _preloads.Count;

        /// <inheritdoc/>
        public UniTask PreloadAsync<TView>(CancellationToken token = default) where TView : UIView =>
            PreloadAsync(ViewKey.For(typeof(TView)), token);

        private async UniTask PreloadAsync(ViewKey key, CancellationToken token)
        {
            EnsureAvailable();
            token.ThrowIfCancellationRequested();
            if (_provider is LocalViewProvider local)
            {
                local.GetPrefab(key);
                return;
            }
            if (_provider is not IViewPreloader loader)
                throw new NotSupportedException("当前加载器未实现 IViewPreloader。");

            var type = key.ViewType;
            foreach (var entry in _idle)
                if (entry.key == type && entry.view)
                    return;
            if (!_preloads.TryGetValue(type, out var request))
            {
                request = new Preload();
                _preloads.Add(type, request);
                LoadPrefabAsync(loader, key, request).Forget();
            }

            await WaitForPreloadAsync(type, request, false, token);
        }

        // 导航和预热共享同一份下载。仅导航可以取走租约，取消仅撤销本次等待。
        private async UniTask<AssetLease<GameObject>> WaitForPreloadAsync(Type type, Preload request,
            bool consume, CancellationToken token)
        {
            request.Waiters++;
            try
            {
                var lease = await request.Ready.Task.AttachExternalCancellation(token);
                await UniTask.SwitchToMainThread();
                token.ThrowIfCancellationRequested();
                if (consume)
                {
                    if (!_preloads.TryGetValue(type, out var current) || current != request)
                        throw new OperationCanceledException("预加载已被清理。");
                    _preloads.Remove(type);
                    return lease;
                }
                request.Retained = true;
                return null;
            }
            finally
            {
                // 令牌可能在后台线程取消，字典和租约始终在主线程处理。
                await UniTask.SwitchToMainThread();
                request.Waiters--;
                if (request.Waiters == 0 && !request.Retained &&
                    _preloads.TryGetValue(type, out var current) && current == request)
                {
                    _preloads.Remove(type);
                    if (request.Ready.Task.Status == UniTaskStatus.Pending)
                        DrainAbandonedAsync(request).Forget();
                    else if (request.Ready.Task.Status == UniTaskStatus.Succeeded)
                        await ReleasePreloadAsync(request);
                }
            }
        }

        // 无人等待的下载不占导航队列，关闭上下文时仍等待其归还。
        private async UniTask DrainAbandonedAsync(Preload request)
        {
            _abandoned++;
            try
            {
                await ReleasePreloadAsync(request);
            }
            finally
            {
                if (--_abandoned == 0)
                {
                    var completion = _drained;
                    _drained = null;
                    completion?.TrySetResult();
                }
            }
        }

        // 切换资源版本或销毁加载器之前，必须等旧下载归还。
        private UniTask WaitForAbandonedAsync() => _abandoned == 0
            ? UniTask.CompletedTask
            : (_drained ??= new UniTaskCompletionSource()).Task;

        private async UniTask LoadPrefabAsync(IViewPreloader loader, ViewKey key, Preload request)
        {
            try
            {
                var lease = await loader.LoadPrefabAsync(key, CancellationToken.None);
                await UniTask.SwitchToMainThread();
                request.Ready.TrySetResult(lease);
            }
            catch (Exception error)
            {
                await UniTask.SwitchToMainThread();
                // 通知失败前撤销映射，允许等待者在异常处理里立即重试。
                if (_preloads.TryGetValue(key.ViewType, out var current) && current == request)
                    _preloads.Remove(key.ViewType);
                request.Ready.TrySetException(error);
            }
        }

        private UniTask<UIView> CreateViewAsync(ViewKey key, CancellationToken token) =>
            _provider is IViewPreloader loader
                ? CreateViewAsync(loader, key, token)
                : _provider.CreateAsync(key, _staging, token);

        private async UniTask<UIView> CreateViewAsync(IViewPreloader loader, ViewKey key, CancellationToken token)
        {
            var warmed = _preloads.TryGetValue(key.ViewType, out var request);
            var lease = warmed
                ? await WaitForPreloadAsync(key.ViewType, request, true, token)
                : await loader.LoadPrefabAsync(key, token);
            await UniTask.SwitchToMainThread();
            MarkPrefabReady(warmed);
            return await loader.InstantiateAsync(key, lease, _staging, token);
        }

        // 先摘除旧请求，防止清理期间新发起的预加载被误回收。
        private async UniTask ClearPreloadsAsync()
        {
            if (_preloads.Count == 0)
                return;
            var requests = new Preload[_preloads.Count];
            _preloads.Values.CopyTo(requests, 0);
            _preloads.Clear();
            // 已就绪的租约立即释放，避免被某个缓慢下载阻塞。
            var pending = 0;
            foreach (var request in requests)
            {
                if (request.Ready.Task.Status == UniTaskStatus.Pending)
                    requests[pending++] = request;
                else
                    await ReleasePreloadAsync(request);
            }
            for (var i = 0; i < pending; i++)
                await ReleasePreloadAsync(requests[i]);
        }

        private static async UniTask ReleasePreloadAsync(Preload request)
        {
            try
            {
                var lease = await request.Ready.Task;
                lease.Dispose();
            }
            catch (Exception error)
            {
                Debug.LogException(error);
            }
        }

        /// <summary>响应低内存通知，合并重复请求并等待导航安全点。</summary>
        protected void OnLowMemory()
        {
            if (_reclaiming == null && _shutdown == null)
                ReclaimAsync().Forget();
        }

        private async UniTask ReclaimAsync()
        {
            _reclaiming = new UniTaskCompletionSource();
            try
            {
                while (_shutdown == null && (IsBusy || _hook))
                    await UniTask.NextFrame();
                if (_shutdown != null)
                    return;
                _pageLayers.Clear();
                _popupLayers.Clear();
                _toastPool?.Clear();
                // 预加载可能尚在下载，等待它归还租约时不锁住导航和输入。
                var draining = ClearPreloadsAsync();
                try
                {
                    if (_idle.Count > 0)
                        await ScheduleAsync(async () =>
                        {
                            await TrimAsync(0);
                            return true;
                        }, default);
                }
                finally
                {
                    await draining;
                }
            }
            catch (OperationCanceledException) when (_shutdown != null) { }
            finally
            {
                var completion = _reclaiming;
                _reclaiming = null;
                completion.TrySetResult();
            }
        }
    }
}
