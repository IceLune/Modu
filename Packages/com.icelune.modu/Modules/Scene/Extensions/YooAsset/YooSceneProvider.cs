using System;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;
using YooAsset;

namespace Modu.Scenes.YooAssetIntegration
{
    /// <summary>使用已初始化且已加载清单的包。包的更新和销毁由宿主负责。</summary>
    public sealed class YooSceneProvider : ISceneProvider
    {
        private readonly ResourcePackage _package;

        /// <summary>绑定明确的资源包，不修改全局默认包。</summary>
        public YooSceneProvider(ResourcePackage package) =>
            _package = package ?? throw new ArgumentNullException(nameof(package));

        /// <inheritdoc/>
        public ISceneOperation BeginLoad(string location, LoadSceneMode mode, bool allowActivation) =>
            new Operation(_package.LoadSceneAsync(location, mode, allowSceneActivation: allowActivation));

        // 包管理器在 sceneUnloaded 中自动释放成功加载的场景引用。
        private sealed class Operation : ISceneOperation
        {
            private readonly SceneHandle _handle;

            // 保留包返回的原始句柄，确保激活和卸载针对同一个实例。
            internal Operation(SceneHandle handle) => _handle = handle;

            /// <inheritdoc/>
            public bool IsDone => !_handle.IsValid || _handle.IsDone;
            /// <inheritdoc/>
            public bool IsReady => IsDone || Progress >= 0.9f;
            /// <inheritdoc/>
            public float Progress => _handle.IsValid ? _handle.Progress : 0;

            /// <inheritdoc/>
            public Scene Result
            {
                get
                {
                    if (!_handle.IsValid)
                        throw new InvalidOperationException("YooAsset 场景句柄已失效。");
                    if (_handle.Status == EOperationStatus.Succeeded)
                        return _handle.SceneObject;
                    var error = _handle.Error;
                    _handle.Release();
                    throw new InvalidOperationException($"YooAsset 场景加载失败：{error}");
                }
            }

            /// <inheritdoc/>
            public void AllowActivation()
            {
                if (!IsDone && !_handle.AllowSceneActivation())
                    throw new InvalidOperationException("YooAsset 场景无法解除挂起。");
            }

            /// <inheritdoc/>
            public async UniTask UnloadAsync()
            {
                var unload = _handle.UnloadSceneAsync();
                await unload;
                if (unload.Status != EOperationStatus.Succeeded)
                    throw new InvalidOperationException(unload.Error);
            }
        }
    }
}
