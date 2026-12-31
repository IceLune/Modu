using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace Modu.Scenes
{
    /// <summary>提供者拥有的单次加载，完成后仍用于卸载对应实例。</summary>
    public interface ISceneOperation
    {
        /// <summary>是否已完成，包括失败。</summary>
        bool IsDone { get; }
        /// <summary>是否可以解除挂起。操作提前结束时也须返回 true，以便服务读取失败结果。</summary>
        bool IsReady { get; }
        /// <summary>底层实际进度。</summary>
        float Progress { get; }
        /// <summary>返回具体实例。加载失败时提供者释放无效引用并抛出错误。</summary>
        Scene Result { get; }
        /// <summary>允许 Unity 完成场景初始化。放行失败时应允许调用方重试。</summary>
        void AllowActivation();
        /// <summary>卸载对应实例并归还底层资源。</summary>
        UniTask UnloadAsync();
    }
}
