using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace Modu.Scenes
{
    /// <summary>场景管理入口。所有操作均在 Unity 主线程发起。</summary>
    public interface ISceneService
    {
        /// <summary>当前服务跟踪的实例，仅包含通过该服务加载的场景。</summary>
        IReadOnlyList<ISceneHandle> Loaded { get; }
        /// <summary>当前操作的地址，空闲时为空。</summary>
        string Location { get; }
        /// <summary>当前操作阶段。</summary>
        ScenePhase Phase { get; }
        /// <summary>当前操作进度，取值 0 至 1，空闲时归零。</summary>
        float Progress { get; }

        /// <summary>异步加载。单场景替换只允许在提交前取消，叠加场景取消时自动卸载。</summary>
        /// <param name="location">构建内场景短名、完整路径或提供者支持的地址。</param>
        /// <param name="mode">默认 Single 会卸载其他普通场景，Additive 保留已有场景。</param>
        /// <param name="progress">接收加载进度，成功时报告 1。</param>
        /// <param name="token">调用方的取消令牌。</param>
        UniTask<ISceneHandle> LoadAsync(string location, LoadSceneMode mode = LoadSceneMode.Single,
            IProgress<float> progress = null, CancellationToken token = default);

        /// <summary>以叠加方式加载至允许激活前，返回后可激活、替换旧场景或取消。</summary>
        /// <remarks>挂起时进度为 0.9。返回后原令牌不再控制请求，建议使用 await using 清理未处理的请求。</remarks>
        UniTask<IScenePreload> PreloadAsync(string location, IProgress<float> progress = null,
            CancellationToken token = default);

        /// <summary>等待在途操作完成，取消挂起的预加载并取消各句柄的生命周期令牌。已加载场景保留。</summary>
        UniTask CloseAsync();
    }
}
