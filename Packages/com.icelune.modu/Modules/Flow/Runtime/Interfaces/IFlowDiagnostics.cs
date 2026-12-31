using System;
using System.Collections.Generic;

namespace Modu.Flow
{
    /// <summary>允许调整告警阈值，阶段计时和运行记录由运行器维护。</summary>
    public interface IFlowDiagnostics
    {
        /// <summary>用于区分流程的诊断名称。</summary>
        string Name { get; set; }
        /// <summary>阶段执行的告警阈值，设为零可关闭告警。</summary>
        TimeSpan ExecutionLimit { get; set; }
        /// <summary>发出取消请求后等待阶段响应的告警阈值，零表示关闭。</summary>
        TimeSpan CancellationLimit { get; set; }
        /// <summary>等待退出清理的告警阈值，零表示关闭。</summary>
        TimeSpan CleanupLimit { get; set; }
        /// <summary>运行器当前所处的执行环节。</summary>
        FlowPhase Phase { get; }
        /// <summary>当前阶段的累计耗时，包含取消等待和退出清理。</summary>
        TimeSpan Elapsed { get; }
        /// <summary>当前执行环节已经持续的时间。</summary>
        TimeSpan PhaseElapsed { get; }
        /// <summary>当前环节是否已触发超时告警。</summary>
        bool IsOverdue { get; }
        /// <summary>按退出顺序保存最近 64 条阶段记录。</summary>
        IReadOnlyCollection<FlowRecord> History { get; }
        /// <summary>最近保留的外部切换请求数，最多 64 条。</summary>
        int RequestCount { get; }
        /// <summary>按提交时间倒序读取请求，索引 0 为最近提交的请求。</summary>
        /// <param name="index">从零开始，必须小于 RequestCount。请求状态变化不会改变提交顺序。</param>
        /// <returns>读取时的快照。观察后续状态需重新读取并核对请求编号。</returns>
        FlowRequestRecord GetRequest(int index);
    }
}
