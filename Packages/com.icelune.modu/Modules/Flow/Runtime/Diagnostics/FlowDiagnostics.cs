using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Modu.Flow
{
    /// <summary>外部切换请求的优先级，只有更高优先级能取代待处理请求。</summary>
    public enum FlowPriority
    {
        /// <summary>普通切换请求。</summary>
        Normal,
        /// <summary>可取代普通请求的高优先级切换。</summary>
        High,
        /// <summary>最高优先级，同级竞争时保留先到的请求。</summary>
        Critical
    }

    /// <summary>运行器计时和超时检测所区分的执行环节。</summary>
    public enum FlowPhase
    {
        /// <summary>当前没有执行中的阶段。</summary>
        Idle,
        /// <summary>正在执行阶段入口逻辑。</summary>
        Entering,
        /// <summary>已请求取消，等待阶段响应。</summary>
        Cancelling,
        /// <summary>正在等待阶段退出清理。</summary>
        Leaving
    }

    /// <summary>一次阶段退出的耗时，包括取消等待及退出清理。</summary>
    public readonly struct FlowRecord
    {
        /// <summary>本次退出的阶段类型。</summary>
        public Type State { get; }
        /// <summary>从进入阶段到清理结束的总耗时。</summary>
        public TimeSpan Duration { get; }
        /// <summary>触发本次退出的原因。</summary>
        public FlowChangeReason Reason { get; }

        // 保存一次退出的类型、时长和原因。
        internal FlowRecord(Type state, TimeSpan duration, FlowChangeReason reason)
        {
            State = state;
            Duration = duration;
            Reason = reason;
        }
    }

    /// <summary>外部切换请求的快照，不持有业务参数。</summary>
    public readonly struct FlowRequestRecord
    {
        /// <summary>运行器内递增的请求编号。</summary>
        public long Id { get; }
        /// <summary>提交时的 UTC 时间。</summary>
        public DateTime SubmittedUtc { get; }
        /// <summary>提交时的当前阶段，空闲时为空。</summary>
        public Type Source { get; }
        /// <summary>请求的目标阶段。</summary>
        public Type Target { get; }
        /// <summary>提交时指定的优先级。</summary>
        public FlowPriority Priority { get; }
        /// <summary>读取时的请求结果。</summary>
        public FlowRequestStatus Status { get; }

        internal FlowRequestRecord(long id, DateTime submittedUtc, Type source, Type target,
            FlowPriority priority, FlowRequestStatus status)
        {
            Id = id;
            SubmittedUtc = submittedUtc;
            Source = source;
            Target = target;
            Priority = priority;
            Status = status;
        }
    }

    /// <summary>主线程读取。阈值为零表示关闭该阶段告警，历史仅保留最近 64 条。</summary>
    public sealed class FlowDiagnostics : IFlowDiagnostics
    {
        private const int HISTORY_LIMIT = 64;
        private TimeSpan _executionLimit;
        private TimeSpan _cancellationLimit = TimeSpan.FromSeconds(10);
        private TimeSpan _cleanupLimit = TimeSpan.FromSeconds(30);
        private readonly Queue<FlowRecord> _history = new();
        private readonly Stopwatch _stateClock = new();
        private readonly Stopwatch _phaseClock = new();

        /// <summary>用于区分流程的诊断名称。</summary>
        public string Name { get; set; } = "Flow";
        /// <summary>阶段执行的告警阈值，设为零可关闭告警。</summary>
        public TimeSpan ExecutionLimit
        {
            get => _executionLimit;
            set
            {
                _executionLimit = value;
                RequestMonitor();
            }
        }

        /// <summary>发出取消请求后等待阶段响应的告警阈值，零表示关闭。</summary>
        public TimeSpan CancellationLimit
        {
            get => _cancellationLimit;
            set
            {
                _cancellationLimit = value;
                RequestMonitor();
            }
        }

        /// <summary>等待退出清理的告警阈值，零表示关闭。</summary>
        public TimeSpan CleanupLimit
        {
            get => _cleanupLimit;
            set
            {
                _cleanupLimit = value;
                RequestMonitor();
            }
        }

        /// <summary>运行器当前所处的执行环节。</summary>
        public FlowPhase Phase { get; private set; }
        /// <summary>当前阶段的累计耗时，包含取消等待和退出清理。</summary>
        public TimeSpan Elapsed => _stateClock.Elapsed;
        /// <summary>当前执行环节已经持续的时间。</summary>
        public TimeSpan PhaseElapsed => _phaseClock.Elapsed;
        /// <summary>当前环节是否已触发超时告警。</summary>
        public bool IsOverdue { get; private set; }
        /// <summary>按退出顺序保存最近 64 条阶段记录。</summary>
        public IReadOnlyCollection<FlowRecord> History => _history;

        private FlowRequestRecord[] _requests;
        private long _lastId;

        /// <inheritdoc/>
        public int RequestCount => (int)Math.Min(_lastId, HISTORY_LIMIT);

        /// <inheritdoc/>
        public FlowRequestRecord GetRequest(int index)
        {
            if ((uint)index >= RequestCount)
                throw new ArgumentOutOfRangeException(nameof(index));
            return _requests[(_lastId - index) % HISTORY_LIMIT];
        }

        internal long Record(Type source, Type target, FlowPriority priority, FlowRequestStatus status)
        {
            _requests ??= new FlowRequestRecord[HISTORY_LIMIT];
            var id = ++_lastId;
            Store(new FlowRequestRecord(id, DateTime.UtcNow, source, target, priority, status));
            return id;
        }

        internal void Resolve(long id, FlowRequestStatus status)
        {
            // 入口和自然跳转没有请求编号。旧请求可能已被后续拒绝记录覆盖。
            if (id == 0 || _lastId - id >= HISTORY_LIMIT)
                return;

            var request = _requests[id % HISTORY_LIMIT];
            Store(new FlowRequestRecord(id, request.SubmittedUtc, request.Source, request.Target,
                request.Priority, status));
        }

        private void Store(FlowRequestRecord request)
        {
            _requests[request.Id % HISTORY_LIMIT] = request;
        }

        #region 运行记录

        // 阶段切换时归档上一阶段的计时结果。
        internal void Change(FlowChange change)
        {
            if (change.Previous != null)
            {
                if (_history.Count == HISTORY_LIMIT)
                    _history.Dequeue();
                _history.Enqueue(new FlowRecord(change.Previous, Elapsed, change.Reason));
            }

            if (change.Current == null)
            {
                _stateClock.Reset();
                Begin(FlowPhase.Idle);
                return;
            }

            _stateClock.Restart();
            Begin(FlowPhase.Entering);
        }

        // 切换计时环节并重置本环节的告警标记。
        internal void Begin(FlowPhase phase)
        {
            Phase = phase;
            IsOverdue = false;
            _phaseClock.Restart();
            if (phase == FlowPhase.Idle)
                _phaseClock.Reset();

            RequestMonitor();
        }

        internal Action MonitorRequested { private get; set; }
        internal bool NeedsMonitor => !IsOverdue && Limit > TimeSpan.Zero;

        private TimeSpan Limit => Phase switch
        {
            FlowPhase.Entering => ExecutionLimit,
            FlowPhase.Cancelling => CancellationLimit,
            FlowPhase.Leaving => CleanupLimit,
            _ => TimeSpan.Zero
        };

        private void RequestMonitor()
        {
            if (NeedsMonitor)
                MonitorRequested?.Invoke();
        }

        // 每段等待只告警一次，继续等待原操作安全结束。
        internal bool CheckTimeout()
        {
            if (IsOverdue)
                return false;

            IsOverdue = NeedsMonitor && PhaseElapsed >= Limit;
            return IsOverdue;
        }

        #endregion
    }
}
