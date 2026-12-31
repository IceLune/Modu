using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Modu.Scenes
{
    public sealed partial class SceneService
    {
        // 按 Unity 场景实例跟踪生命周期。
        private sealed class LoadedScene : ISceneHandle
        {
            private readonly SceneService _service;
            private readonly ISceneOperation _operation;
            private readonly CancellationTokenSource _lifetime = new();
            private bool _released;

            // 订阅 Unity 卸载通知，覆盖外部卸载和 Single 替换。
            internal LoadedScene(SceneService service, string location, Scene scene, ISceneOperation operation)
            {
                _service = service;
                _operation = operation;
                Scene = scene;
                Location = location;
                Lifetime = _lifetime.Token;
                SceneManager.sceneUnloaded += OnUnloaded;
            }

            /// <inheritdoc/>
            public string Location { get; }
            /// <inheritdoc/>
            public Scene Scene { get; }
            /// <inheritdoc/>
            public CancellationToken Lifetime { get; }
            /// <inheritdoc/>
            public bool IsLoaded => !_released && Scene.IsValid() && Scene.isLoaded;

            /// <inheritdoc/>
            public void SetActive()
            {
                _service.Enter(Location, ScenePhase.Activating);
                try
                {
                    MakeActive();
                }
                finally
                {
                    _service.Leave();
                }
            }

            // 激活已有实例，不重新加载资源。
            internal void MakeActive()
            {
                if (!IsLoaded || !SceneManager.SetActiveScene(Scene))
                    throw new InvalidOperationException($"无法激活场景：{Location}");
            }

            /// <inheritdoc/>
            public async UniTask UnloadAsync()
            {
                if (_released)
                    return;
                _service.Enter(Location, ScenePhase.Unloading);
                try
                {
                    await RemoveAsync();
                }
                finally
                {
                    _service.Leave();
                }
            }

            // Unity 要求至少保留一个已经加载的场景。
            internal async UniTask RemoveAsync()
            {
                if (!IsLoaded || SceneManager.loadedSceneCount <= 1)
                    throw new InvalidOperationException($"不能卸载未就绪或最后一个场景：{Location}");
                CancelLifetime();
                if (_released)
                    return;
                await _operation.UnloadAsync();
                Release();
            }

            // 匹配实例句柄而不是名称。
            private void OnUnloaded(Scene scene)
            {
                if (scene == Scene)
                    Release();
            }

            // 外部卸载和服务关闭共用释放路径。
            internal void Release()
            {
                if (_released)
                    return;
                _released = true;
                SceneManager.sceneUnloaded -= OnUnloaded;
                _service._loaded.Remove(this);
                CancelLifetime();
                _lifetime.Dispose();
            }

            // 卸载重试和外部通知可能重复到达，取消回调只执行一次。
            private void CancelLifetime()
            {
                if (Lifetime.IsCancellationRequested)
                    return;
                try
                {
                    _lifetime.Cancel();
                }
                catch (Exception error)
                {
                    Debug.LogException(error);
                }
            }
        }
    }
}
