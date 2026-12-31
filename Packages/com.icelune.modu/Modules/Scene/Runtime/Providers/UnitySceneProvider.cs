using System;
using System.IO;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Modu.Scenes
{
    /// <summary>按完整路径或唯一短名加载 Build Settings 中启用的场景。</summary>
    public sealed class UnitySceneProvider : ISceneProvider
    {
        /// <inheritdoc/>
        public ISceneOperation BeginLoad(string location, LoadSceneMode mode, bool allowActivation) =>
            new Operation(Resolve(location), mode, allowActivation);

        // 不允许同名场景静默匹配首项。
        private static int Resolve(string location)
        {
            var path = location.Replace('\\', '/');
            var index = -1;
            for (var i = 0; i < SceneManager.sceneCountInBuildSettings; i++)
            {
                var candidate = SceneUtility.GetScenePathByBuildIndex(i);
                if (!string.Equals(path, candidate, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(path, Path.GetFileNameWithoutExtension(candidate), StringComparison.OrdinalIgnoreCase))
                    continue;
                if (index != -1)
                    throw new ArgumentException($"场景重名，请传入完整路径：{location}");
                index = i;
            }
            if (index < 0)
                throw new ArgumentException($"Build Settings 未启用场景：{location}", nameof(location));
            return index;
        }

        // 异步完成时捕获 sceneLoaded 给出的实际实例，避免同名叠加场景互相误卸载。
        private sealed class Operation : ISceneOperation
        {
            private readonly AsyncOperation _operation;
            private readonly int _index;
            private Scene _scene;

            // 先记录实际加载的实例，再在操作结束时解除全局事件订阅。
            internal Operation(int index, LoadSceneMode mode, bool allowActivation)
            {
                _index = index;
                _operation = SceneManager.LoadSceneAsync(index, mode) ??
                             throw new InvalidOperationException($"无法加载场景索引 {index}。");
                _operation.allowSceneActivation = allowActivation;
                SceneManager.sceneLoaded += OnLoaded;
                _operation.completed += OnCompleted;
            }

            /// <inheritdoc/>
            public bool IsDone => _operation.isDone;
            /// <inheritdoc/>
            public bool IsReady => IsDone || Progress >= 0.9f;
            /// <inheritdoc/>
            public float Progress => _operation.progress;
            /// <inheritdoc/>
            public Scene Result => _scene.IsValid() ? _scene :
                throw new InvalidOperationException($"未获取有效场景实例，索引 {_index}。");

            /// <inheritdoc/>
            public void AllowActivation() => _operation.allowSceneActivation = true;

            /// <inheritdoc/>
            public async UniTask UnloadAsync()
            {
                var unload = SceneManager.UnloadSceneAsync(Result) ??
                             throw new InvalidOperationException($"无法卸载场景：{_scene.name}");
                await unload;
            }

            // 订阅只维持到本次请求结束。
            private void OnLoaded(Scene scene, LoadSceneMode mode)
            {
                if (scene.buildIndex == _index)
                    _scene = scene;
            }

            // 即便初始化失败也必须移除静态事件。
            private void OnCompleted(AsyncOperation operation) => SceneManager.sceneLoaded -= OnLoaded;
        }
    }
}
