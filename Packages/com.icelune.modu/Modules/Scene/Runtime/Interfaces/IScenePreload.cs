using System.Threading;
using Cysharp.Threading.Tasks;

namespace Modu.Scenes
{
    /// <summary>挂起中的叠加场景。使用 await using 可在退出作用域时取消未处理的请求。</summary>
    public interface IScenePreload : IUniTaskAsyncDisposable
    {
        /// <summary>预加载地址。</summary>
        string Location { get; }
        /// <summary>是否仍等待处理。</summary>
        bool IsPending { get; }
        /// <summary>解除挂起，可选择是否将新场景设为活动场景。</summary>
        /// <remarks>传入 false 时保留原活动场景。两种方式都不会卸载原场景。</remarks>
        UniTask<ISceneHandle> ActivateAsync(bool setActive = true, CancellationToken token = default);
        /// <summary>激活新场景后，仅卸载预加载开始时的活动场景，包括未托管的启动场景。</summary>
        /// <exception cref="SceneReplacementException">新场景已接管，旧场景卸载失败。通过异常的 Current 取得新句柄。</exception>
        UniTask<ISceneHandle> ReplaceAsync(CancellationToken token = default);
        /// <summary>解除 Unity 加载队列阻塞后卸载。场景脚本可能短暂执行。</summary>
        UniTask CancelAsync();
    }
}
