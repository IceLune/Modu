namespace Modu.Scenes
{
    /// <summary>场景操作阶段。</summary>
    public enum ScenePhase
    {
        /// <summary>可接受请求。</summary>
        Idle,
        /// <summary>加载资源与场景。</summary>
        Loading,
        /// <summary>等待激活或取消。</summary>
        Pending,
        /// <summary>解除挂起并完成初始化。</summary>
        Activating,
        /// <summary>回收取消的场景。</summary>
        Cancelling,
        /// <summary>卸载已加载场景。</summary>
        Unloading,
        /// <summary>已关闭。</summary>
        Closed
    }
}
