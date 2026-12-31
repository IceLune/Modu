using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace Modu.Scenes
{
    public sealed partial class SceneService
    {
        /// <inheritdoc/>
        public async UniTask<IScenePreload> PreloadAsync(string location, IProgress<float> progress = null,
            CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            Enter(location, ScenePhase.Loading);
            try
            {
                // 在异步加载前记录活动场景，替换时用它判断等待期间是否发生了外部切换。
                var previous = SceneManager.GetActiveScene();
                var operation = _provider.BeginLoad(location, LoadSceneMode.Additive, false);
                await WaitAsync(operation, true, progress);
                if (operation.IsDone)
                {
                    // 已失败的提供者在读取结果时报告错误并归还失败句柄。
                    var early = Track(location, operation);
                    await early.RemoveAsync();
                    throw new InvalidOperationException("场景提供者未按要求挂起加载。");
                }
                Report(0.9f, progress);
                _pending = new PendingScene(this, location, operation, previous);
                Phase = ScenePhase.Pending;
            }
            catch
            {
                Leave();
                throw;
            }

            if (!_closing && !token.IsCancellationRequested)
                return _pending;

            await _pending.CancelAsync();
            token.ThrowIfCancellationRequested();
            throw new OperationCanceledException("场景服务正在关闭。");
        }

        // 完成或取消挂起时都必须释放 Unity 的激活门，不能只中止等待。
        private async UniTask<ISceneHandle> CompleteAsync(PendingScene request, Completion completion,
            CancellationToken token)
        {
            if (_pending != request)
                throw new InvalidOperationException("该预加载请求已经处理。");
            var cancel = completion == Completion.Cancel;
            _pending = null;
            try
            {
                var operation = request.Operation;
                Phase = cancel ? ScenePhase.Cancelling : ScenePhase.Activating;
                try
                {
                    operation.AllowActivation();
                }
                catch
                {
                    // 提供者未放行时仍占用 Unity 队列，允许原请求或 CloseAsync 重试。
                    _pending = request;
                    Phase = ScenePhase.Pending;
                    throw;
                }
                await WaitAsync(operation, false, null);
                var handle = Track(request.Location, operation);
                if (cancel)
                {
                    await handle.RemoveAsync();
                    return null;
                }
                var replace = completion == Completion.Replace;
                await CommitAdditiveAsync(handle, token, completion != Completion.KeepActive,
                    replace ? request.Previous : default);
                if (replace)
                    await UnloadPreviousAsync(request.Previous, handle);
                return handle;
            }
            finally
            {
                if (_pending == null)
                    Leave();
            }
        }

        // 先提交新场景，之后只处理旧实例。未托管的启动场景没有提供者句柄。
        private async UniTask UnloadPreviousAsync(Scene previous, LoadedScene current)
        {
            if (!previous.IsValid() || !previous.isLoaded || previous == current.Scene)
                return;
            Phase = ScenePhase.Unloading;
            try
            {
                var handle = _loaded.Find(item => item.Scene == previous);
                if (handle != null)
                {
                    await ((LoadedScene)handle).RemoveAsync();
                    return;
                }
                var unload = SceneManager.UnloadSceneAsync(previous) ??
                             throw new InvalidOperationException($"无法卸载场景：{previous.name}");
                await unload;
            }
            catch (Exception error)
            {
                throw new SceneReplacementException(current, previous, error);
            }
        }

        // 解除挂起后，决定是否切换活动场景及卸载原实例。
        private enum Completion
        {
            // 放行后立即卸载新实例。
            Cancel,
            // 完成新场景加载，保留原活动场景。
            KeepActive,
            // 将新实例设为活动场景，保留原实例。
            Activate,
            // 将新实例设为活动场景，再卸载原实例。
            Replace
        }

        // 挂起请求的所有权由服务校验，旧引用不能操作新请求。
        private sealed class PendingScene : IScenePreload
        {
            private readonly SceneService _service;

            // 保存本次请求的底层操作，避免后续通过地址查找同名场景。
            internal PendingScene(SceneService service, string location, ISceneOperation operation, Scene previous)
            {
                _service = service;
                Location = location;
                Operation = operation;
                Previous = previous;
            }

            /// <summary>预加载开始时的活动实例，替换前需要再次核对。</summary>
            internal Scene Previous { get; }
            /// <summary>由激活、替换和取消共用的挂起操作。</summary>
            internal ISceneOperation Operation { get; }

            /// <inheritdoc/>
            public string Location { get; }
            /// <inheritdoc/>
            public bool IsPending => _service._pending == this;
            /// <inheritdoc/>
            public UniTask<ISceneHandle> ActivateAsync(bool setActive = true, CancellationToken token = default) =>
                _service.CompleteAsync(this, setActive ? Completion.Activate : Completion.KeepActive, token);
            /// <inheritdoc/>
            public UniTask<ISceneHandle> ReplaceAsync(CancellationToken token = default) =>
                _service.CompleteAsync(this, Completion.Replace, token);
            /// <inheritdoc/>
            public UniTask DisposeAsync() => IsPending ? CancelAsync() : UniTask.CompletedTask;

            /// <inheritdoc/>
            public async UniTask CancelAsync() => await _service.CompleteAsync(this, Completion.Cancel, default);
        }
    }
}
