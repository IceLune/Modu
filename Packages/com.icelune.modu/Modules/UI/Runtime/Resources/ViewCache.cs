using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Modu.UI
{
    /// <summary>按上下文共享容量，依据模式和具体视图类型决定是否允许复用。</summary>
    public sealed class ViewCache : IViewCachePolicy
    {
        private readonly HashSet<Type> _keys;
        private readonly ViewCacheMode _mode;
        /// <summary>该策略允许保留的最大空闲实例数。</summary>
        public int Capacity { get; }

        /// <summary>容量按实例数计算。一个策略可以供多个根使用，实例不会跨根复用。</summary>
        public ViewCache(int capacity, params Type[] keys)
            : this(capacity, ViewCacheMode.Whitelist, new HashSet<Type>(keys)) { }

        internal ViewCache(int capacity, ViewCacheMode mode, HashSet<Type> keys)
        {
            if (capacity < 1)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            Capacity = capacity;
            _mode = mode;
            _keys = keys;
        }

        /// <inheritdoc/>
        public bool Allows(Type key) => _mode switch
        {
            ViewCacheMode.All => true,
            ViewCacheMode.Whitelist => _keys.Contains(key),
            ViewCacheMode.Blacklist => !_keys.Contains(key),
            _ => false
        };
    }

    /// <summary>负责上下文内视图复用、空闲缓存清理和后台页面快照。</summary>
    public partial class UIContext
    {
        private readonly List<(Type key, UIView view)> _idle = new();
        [SerializeField] private ViewCacheSettings _cacheSettings = new();
        private IViewCachePolicy _cache;
        // 清理资源版本时递增，旧版本的活动实例离栈后不能再次入池。
        private int _version;

        /// <summary>上下文内等待复用的空闲视图数量。</summary>
        public int CachedCount => _idle.Count;
        /// <summary>当前上下文从缓存成功复用视图的累计次数。</summary>
        public int CacheHits { get; private set; }

        #region 缓存管理

        /// <summary>清空空闲实例。切换资源版本时使仍在显示的旧实例离栈后也不能入池。</summary>
        public UniTask ClearCacheAsync(bool invalidateActive = false)
        {
            EnsureAvailable();
            return ScheduleAsync(async () =>
            {
                if (invalidateActive)
                    _version++;
                await ClearPreloadsAsync();
                if (invalidateActive)
                    await WaitForAbandonedAsync();
                await TrimAsync(0);
                return true;
            }, default).AsUniTask();
        }

        // 从最新的同键空闲实例开始查找。
        private async UniTask<UIView> TakeCachedAsync(Type key)
        {
            for (var i = _idle.Count - 1; i >= 0; i--)
            {
                var item = _idle[i];
                if (item.key != key)
                    continue;
                _idle.RemoveAt(i);
                if (!item.view)
                {
                    await _provider.ReleaseAsync(item.view);
                    continue;
                }
                CacheHits++;
                return item.view;
            }
            return null;
        }

        // 清理异常、回滚、销毁和跨资源代次的实例不能再次进入缓存。
        private bool CanCache(Entry entry, CloseReason reason)
        {
            return _shutdown == null && _cache != null && _cache.Allows(entry.Key.ViewType) &&
                   entry.Version == _version && reason is CloseReason.Back or CloseReason.Dismissed
                       or CloseReason.Submitted or CloseReason.Replaced or CloseReason.Cancelled;
        }

        // YooAsset 销毁实例后需等待帧末，批量清理时先发起全部释放，再逐项接收异常。
        private async UniTask TrimAsync(int count)
        {
            var size = _idle.Count - count;
            if (size <= 0)
                return;

            List<Exception> errors = null;
            UniTask[] pending = null;
#if MODU_YOOASSET
            if (size > 1 && _provider is YooAssetViewProvider)
            {
                pending = new UniTask[size];
                for (var i = 0; i < size; i++)
                    pending[i] = ReleaseIdleAsync(_idle[i].view);
                _idle.RemoveRange(0, size);
            }
#endif

            for (var i = 0; i < size; i++)
            {
                try
                {
                    if (pending != null)
                        await pending[i];
                    else
                    {
                        // 第三方加载器不一定支持并发释放。
                        var view = _idle[0].view;
                        _idle.RemoveAt(0);
                        await ReleaseIdleAsync(view);
                    }
                }
                catch (Exception error)
                {
                    (errors ??= new List<Exception>()).Add(error);
                }
            }
            if (errors != null)
                throw new AggregateException(errors);
        }

        private async UniTask ReleaseIdleAsync(UIView view)
        {
            try
            {
                if (view)
                    view.DisposeView();
            }
            finally
            {
                await _provider.ReleaseAsync(view);
            }
        }

        #endregion

        #region 页面快照

        /// <summary>释放一张挂起页面的实体。保留逻辑句柄、原始参数与轻量快照。</summary>
        public UniTask<bool> EvictHiddenAsync(PageHandle handle)
        {
            EnsureAvailable();
            return ScheduleAsync(EvictAsync, default);

            // 当前页即使被弹窗遮住也不能释放。
            async UniTask<bool> EvictAsync()
            {
                var index = _stack.FindIndex(item => item.Handle == handle);
                if (index < 0 || index >= PageCount - 1)
                    return false;
                var entry = _stack[index];
                if (!entry.View || entry.View is not IPageSnapshot page)
                    return false;
                entry.Snapshot = page.Capture();
                var error = await ReleaseAsync(entry, CloseReason.Suspended, false);
                entry.View = null;
                entry.Layer = null;
                if (error != null)
                    throw error;
                return true;
            }
        }

        // 在移除当前页前准备目标，隐藏层内完成绑定。失败时保留原栈，允许重试。
        private async UniTask RestoreAsync(Entry entry, CancellationToken token)
        {
            var temp = entry.CopyForRestore(_version);
            using var pending = CancellationTokenSource.CreateLinkedTokenSource(token);
            _preparing = pending;
            try
            {
                _loading = true;
                temp.View = await CreateViewAsync(entry.Key, pending.Token);
                await UniTask.SwitchToMainThread();
                pending.Token.ThrowIfCancellationRequested();
                _loading = false;
                if (!entry.Key.Accepts(temp.View) || temp.View is not IPageSnapshot page)
                    throw new InvalidOperationException("恢复目标不支持原页面快照。");

                _hook = true;
                temp.View.Create(this);
                await temp.OpenAsync(pending.Token);
                await UniTask.SwitchToMainThread();
                pending.Token.ThrowIfCancellationRequested();
                page.Restore(entry.Snapshot);
                temp.Layer = RentLayer(entry.Handle.Key, false);
                temp.Layer.transform.SetAsFirstSibling();
                temp.View.gameObject.SetActive(false);
                temp.View.transform.SetParent(temp.Layer.transform, false);
                temp.View.Group.alpha = 1;
                entry.Layer = temp.Layer;
                entry.View = temp.View;
                entry.Version = _version;
                entry.Snapshot = null;
            }
            catch (Exception error)
            {
                await UniTask.SwitchToMainThread();
                var cleanup = await ReleaseAsync(temp, CloseReason.Rollback, false);
                if (cleanup == null && error is OperationCanceledException && pending.IsCancellationRequested)
                    throw new OperationCanceledException(token.IsCancellationRequested ? token : pending.Token);
                throw new UIException(entry.Handle, "恢复快照", error, cleanup);
            }
            finally
            {
                _preparing = null;
                _hook = _loading = false;
            }
        }

        #endregion
    }
}
