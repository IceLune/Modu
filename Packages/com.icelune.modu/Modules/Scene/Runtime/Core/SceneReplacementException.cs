using System;
using UnityEngine.SceneManagement;

namespace Modu.Scenes
{
    /// <summary>切换已完成，但旧场景卸载失败。继续使用新句柄，避免重复切换。</summary>
    public sealed class SceneReplacementException : Exception
    {
        /// <summary>保留已经生效的新句柄、旧实例和底层卸载错误。</summary>
        internal SceneReplacementException(ISceneHandle current, Scene previous, Exception error)
            : base($"已切换到 {current.Location}，旧场景卸载失败。", error)
        {
            Current = current;
            Previous = previous;
        }

        /// <summary>已完成初始化的活动场景。</summary>
        public ISceneHandle Current { get; }
        /// <summary>需要检查并重试卸载的旧实例。</summary>
        public Scene Previous { get; }
    }
}
