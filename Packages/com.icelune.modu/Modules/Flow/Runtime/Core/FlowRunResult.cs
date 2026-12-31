using System;

namespace Modu.Flow
{
    /// <summary>一次流程运行或停止调用的最终状态。</summary>
    public enum FlowRunStatus
    {
        /// <summary>调用停止时没有正在运行的流程。</summary>
        NotRunning,
        /// <summary>阶段主动返回完成，并已完成退出清理。</summary>
        Completed,
        /// <summary>接到主动停止或生命周期取消，并已完成退出清理。</summary>
        Stopped,
        /// <summary>执行、切换校验或退出清理发生异常。</summary>
        Failed
    }

    /// <summary>汇总最终状态、相关阶段和执行及清理异常。</summary>
    public readonly struct FlowRunResult
    {
        /// <summary>本次运行或停止调用的最终状态。</summary>
        public FlowRunStatus Status { get; }
        /// <summary>发生故障的阶段或运行结束前的最后阶段，可能为空。</summary>
        public Type State { get; }
        /// <summary>阶段执行、切换校验或取消回调产生的异常。</summary>
        public Exception ExecutionError { get; }
        /// <summary>执行阶段退出清理时产生的异常。</summary>
        public Exception CleanupError { get; }

        #region 构造

        // 独立保留执行错误和退出错误，便于同时定位两个故障点。
        internal FlowRunResult(FlowRunStatus status, Type state, Exception executionError = null,
            Exception cleanupError = null)
        {
            Status = status;
            State = state;
            ExecutionError = executionError;
            CleanupError = cleanupError;
        }

        #endregion
    }
}
