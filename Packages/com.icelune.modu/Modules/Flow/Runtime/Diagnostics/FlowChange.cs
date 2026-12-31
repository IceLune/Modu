using System;

namespace Modu.Flow
{
    /// <summary>区分启动、自然切换、外部请求和运行终止的来源。</summary>
    public enum FlowChangeReason
    {
        /// <summary>首次进入入口阶段。</summary>
        Started,
        /// <summary>当前阶段自行选择下一个阶段。</summary>
        Transitioned,
        /// <summary>应用外部接收的待切换请求。</summary>
        Requested,
        /// <summary>流程自然完成并已清理最后一个阶段。</summary>
        Completed,
        /// <summary>流程停止并已清理活动阶段。</summary>
        Stopped,
        /// <summary>流程因异常终止。</summary>
        Failed
    }

    /// <summary>流程观察者收到的阶段切换快照。</summary>
    public readonly struct FlowChange
    {
        /// <summary>切换前的阶段类型，首次启动时为空。</summary>
        public Type Previous { get; }
        /// <summary>切换后的阶段类型，运行终止时为空。</summary>
        public Type Current { get; }
        /// <summary>触发本次切换或终止通知的原因。</summary>
        public FlowChangeReason Reason { get; }

        #region 构造

        // 通知携带切换前后的阶段；终止通知的当前阶段为空。
        internal FlowChange(Type previous, Type current, FlowChangeReason reason)
        {
            Previous = previous;
            Current = current;
            Reason = reason;
        }

        #endregion
    }
}
