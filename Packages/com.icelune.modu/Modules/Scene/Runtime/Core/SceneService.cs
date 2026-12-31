using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Modu.Scenes
{
    /// <summary>主线程场景服务。所有实例共享 Unity 的加载队列，同一时刻只允许一个场景操作。</summary>
    public sealed partial class SceneService : ISceneService, IDisposable
    {
#if UNITY_EDITOR
        /// <summary>供编辑器查询当前占用队列的服务，空闲时为 null。</summary>
        public static ISceneService CurrentOperation => SceneCoordinator.Owner;
#endif
        private readonly ISceneProvider _provider;
        private readonly List<ISceneHandle> _loaded = new();
        private PendingScene _pending;
        private bool _closing;

        /// <summary>默认加载构建内场景。一个服务对应一个场景来源。</summary>
        public SceneService(ISceneProvider provider = null)
        {
            _provider = provider ?? new UnitySceneProvider();
            Loaded = _loaded.AsReadOnly();
        }

        /// <inheritdoc/>
        public IReadOnlyList<ISceneHandle> Loaded { get; }
        /// <inheritdoc/>
        public string Location { get; private set; }
        /// <inheritdoc/>
        public ScenePhase Phase { get; private set; }
        /// <inheritdoc/>
        public float Progress { get; private set; }

        #region 加载

        /// <inheritdoc/>
        public async UniTask<ISceneHandle> LoadAsync(string location, LoadSceneMode mode = LoadSceneMode.Single,
            IProgress<float> progress = null, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            Enter(location, ScenePhase.Loading);
            try
            {
                var operation = _provider.BeginLoad(location, mode, true);
                await WaitAsync(operation, false, progress);
                var handle = Track(location, operation);
                if (mode == LoadSceneMode.Additive)
                    await CommitAdditiveAsync(handle, token);
                Report(1, progress);
                return handle;
            }
            finally
            {
                Leave();
            }
        }

        // 叠加场景交付前可以回收。设为活动场景后，旧场景卸载失败也不回滚。
        private async UniTask CommitAdditiveAsync(LoadedScene handle, CancellationToken token,
            bool setActive = false, Scene previous = default)
        {
            try
            {
                token.ThrowIfCancellationRequested();
                if (_closing)
                    throw new OperationCanceledException("场景服务正在关闭。");
                if (!handle.IsLoaded)
                    throw new InvalidOperationException($"场景已失效：{handle.Location}");
                if (previous != default && SceneManager.GetActiveScene() != previous)
                    throw new InvalidOperationException("活动场景已改变，取消替换。");
                if (setActive)
                    handle.MakeActive();
            }
            catch (Exception error)
            {
                Phase = ScenePhase.Cancelling;
                if (!handle.IsLoaded)
                {
                    handle.Release();
                    throw;
                }
                try
                {
                    await handle.RemoveAsync();
                }
                catch (Exception unloadError)
                {
                    throw new AggregateException(error, unloadError);
                }
                throw;
            }
        }

        // 进度回调只用于观察，不允许回调异常导致丢失底层操作。
        private async UniTask WaitAsync(ISceneOperation operation, bool preload, IProgress<float> progress)
        {
            while (preload ? !operation.IsReady : !operation.IsDone)
            {
                Report(Mathf.Min(0.9f, operation.Progress), progress);
                await UniTask.NextFrame();
            }
        }

        // 只向外报告单调递增的进度。
        private void Report(float value, IProgress<float> observer)
        {
            Progress = Mathf.Max(value, Progress);
            try
            {
                observer?.Report(Progress);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
            }
        }

        #endregion

        #region 生命周期

        // 挂起加载会阻塞 Unity 队列，跨服务也要拒绝重入。
        private void Enter(string location, ScenePhase phase)
        {
            if (_closing || Phase == ScenePhase.Closed)
                throw new ObjectDisposedException(nameof(SceneService));
            if (string.IsNullOrWhiteSpace(location))
                throw new ArgumentException("场景地址不能为空。", nameof(location));
            SceneCoordinator.Enter(this);
            Phase = phase;
            Location = location;
            Progress = 0;
        }

        // 恢复为可接受下一次请求的状态。
        private void Leave()
        {
            SceneCoordinator.Leave(this);
            Location = null;
            Phase = ScenePhase.Idle;
            Progress = 0;
        }

        // 使用场景实例标识跟踪生命周期，兼容外部卸载和 Single 自动替换。
        private LoadedScene Track(string location, ISceneOperation operation)
        {
            var scene = operation.Result;
            if (!scene.IsValid())
                throw new InvalidOperationException($"加载未返回有效场景：{location}");
            var handle = new LoadedScene(this, location, scene, operation);
            _loaded.Add(handle);
            return handle;
        }

        // 同步释放只发起关闭。宿主需要等待句柄清理完成时应先调用 CloseAsync。
        void IDisposable.Dispose()
        {
            if (!_closing && Phase != ScenePhase.Closed)
                CloseAsync().Forget();
        }

        /// <inheritdoc/>
        public async UniTask CloseAsync()
        {
            if (Phase == ScenePhase.Closed)
                return;
            if (_closing)
                throw new InvalidOperationException("场景服务已在关闭中。");
            _closing = true;
            try
            {
                while (SceneCoordinator.Owner == this)
                {
                    if (_pending != null)
                        await _pending.CancelAsync();
                    else
                        await UniTask.NextFrame();
                }
                while (_loaded.Count > 0)
                    ((LoadedScene)_loaded[_loaded.Count - 1]).Release();
                Phase = ScenePhase.Closed;
            }
            finally
            {
                _closing = false;
            }
        }

        #endregion
    }
}
