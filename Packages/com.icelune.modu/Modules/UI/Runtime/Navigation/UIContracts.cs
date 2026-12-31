namespace Modu.UI
{
    /// <summary>表示页面或弹窗无需传入业务数据的占位类型。</summary>
    public readonly struct Unit
    {
        /// <summary>作为无参导航请求的默认值。</summary>
        public static Unit Value => default;
    }

    /// <summary>一次返回或关闭请求的处理结果。</summary>
    public enum BackResult
    {
        /// <summary>请求已由界面根处理。</summary>
        Handled,
        /// <summary>已经位于根页面，无法继续向下返回。</summary>
        AtRoot,
        /// <summary>已有操作正在执行，本次请求未进入调度。</summary>
        Busy,
        /// <summary>当前界面或输入状态不允许此次返回。</summary>
        Blocked,
        /// <summary>请求使用的句柄已失效或不属于当前栈。</summary>
        Stale
    }

    /// <summary>界面退出或弹窗请求结束的原因。</summary>
    public enum CloseReason
    {
        /// <summary>弹窗已提交业务结果。</summary>
        Submitted,
        /// <summary>弹窗主动关闭，未提交结果。</summary>
        Dismissed,
        /// <summary>通过返回操作退出。</summary>
        Back,
        /// <summary>所属界面已关闭，关联请求随之结束。</summary>
        OwnerClosed,
        /// <summary>原界面被新的导航目标替换。</summary>
        Replaced,
        /// <summary>打开或转场失败，撤销本次展示。</summary>
        Rollback,
        /// <summary>调用方取消了请求。</summary>
        Cancelled,
        /// <summary>隐藏页面被回收，保留快照以供重建。</summary>
        Suspended,
        /// <summary>界面根关闭，统一回收展示和资源。</summary>
        Shutdown,
        /// <summary>相同事件的弹窗请求被去重。</summary>
        Duplicate,
        /// <summary>超过排队有效期，弹窗未展示。</summary>
        Expired,
        /// <summary>轮到展示时已不满足业务条件。</summary>
        Ineligible
    }
}
