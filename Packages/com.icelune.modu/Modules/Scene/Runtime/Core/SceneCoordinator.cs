using System;
using UnityEngine;

namespace Modu.Scenes
{
    // Unity 的挂起加载会阻塞引擎队列，跨服务拒绝重入，避免等待自身。
    internal static class SceneCoordinator
    {
        /// <summary>当前占用 Unity 场景队列的服务，空闲时为 null。</summary>
        internal static SceneService Owner { get; private set; }

        // 关闭域重载时，清除上一次播放留下的占用记录。
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => Owner = null;

        // 队列忙时立即拒绝请求，避免等待尚未解除挂起的场景。
        internal static void Enter(SceneService service)
        {
            if (Owner != null)
                throw new InvalidOperationException($"场景队列正忙：{Owner.Location} / {Owner.Phase}。请先完成或取消当前操作。");
            Owner = service;
        }

        // 只有占用队列的服务可以释放当前操作。
        internal static void Leave(SceneService service)
        {
            if (Owner == service)
                Owner = null;
        }
    }
}
