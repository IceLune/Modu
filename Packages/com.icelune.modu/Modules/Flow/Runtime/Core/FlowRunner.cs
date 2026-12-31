using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using VContainer;

namespace Modu.Flow
{
    /// <summary>按顺序调度流程阶段，串行处理退出清理、外部切换和停止操作。</summary>
    public class FlowRunner : IFlowRunner
    {
        internal bool StartsBlocked { get; set; }
        internal bool Closed { get; set; }
        private Dictionary<Type, FlowTransition.Argument> _arguments;
        private Observers<FlowChange> _changed;
        private Observers<TimeoutException> _timedOut;
        private Observers<Exception> _notificationFailed;
        private bool _invokingState;
        private bool _cancelPosted;
        private bool _monitoring;
        private readonly Dictionary<Type, IFlowState> _states = new();
        internal IObjectResolver Resolver { get; set; }
        private bool _running;
        // 正常完成直接返回 UniTask 的状态机结果。只有外部等待停止时才需要共享完成源。
        private UniTaskCompletionSource<FlowRunResult> _stopWaiters;
        private CancellationToken _lifetime;
        private readonly Action _checkLifetime;
        private static readonly Action<object> PostStop = state => UniTask.Post(((FlowRunner)state)._checkLifetime);
        private CancellationTokenSource _phase; // 当前阶段专属的取消源，进入结束并准备清理时解除关联。
        // 只保留一个待切换目标，同级请求不会覆盖已有目标。
        private FlowTransition _pending;
        private long _pendingId;
        private FlowPriority _priority;
        // 仅需要等待切换结果的请求持有完成源，被取代时必须通知原等待者。
        private AutoResetUniTaskCompletionSource<bool> _waiting;
        private Exception _cancellationError; // 暂存自定义取消回调抛出的异常，随当前阶段执行结果返回。
        private bool _stopping;  // 停止标记生效后拒绝后续切换，并丢弃待处理目标。

        /// <summary>当前阶段类型，退出清理期间仍指向原阶段，运行结束后为空。</summary>
        public Type Current { get; private set; }
        /// <summary>上一阶段清理后发布新阶段，运行结束时发布终止原因。</summary>
        public event Action<FlowChange> Changed
        {
            add => _changed.Add(value);
            remove => _changed.Remove(value);
        }

        /// <summary>当前运行器的计时、告警配置和阶段历史。</summary>
        public FlowDiagnostics Diagnostics { get; } = new();
        // 通过公共契约共享同一份诊断信息，不复制运行记录。
        IFlowDiagnostics IFlowRunner.Diagnostics => Diagnostics;
        /// <summary>已接受但尚未进入的目标类型，无待处理请求时为空。</summary>
        public Type Pending => _pending.Target;
        /// <summary>是否已开始停止并拒绝新的切换请求。</summary>
        public bool IsStopping => _stopping || StartsBlocked;
        /// <summary>某个执行环节首次超过告警阈值时触发，运行器仍会等待清理。</summary>
        public event Action<TimeoutException> TimedOut
        {
            add => _timedOut.Add(value);
            remove => _timedOut.Remove(value);
        }

        /// <summary>报告流程通知监听器抛出的异常，保留独立的运行结果。</summary>
        public event Action<Exception> NotificationFailed
        {
            add => _notificationFailed.Add(value);
            remove => _notificationFailed.Remove(value);
        }

        #region 公共接口

        /// <summary>首次进入阶段时使用当前容器注入依赖。</summary>
        internal FlowRunner()
        {
            _checkLifetime = CheckLifetime;
            Diagnostics.MonitorRequested = StartMonitor;
        }

        /// <summary>从无需参数的入口启动流程，并等待完成、停止或失败。</summary>
        public UniTask<FlowRunResult> RunAsync<T>(CancellationToken cancellationToken = default)
            where T : class, IParameterlessFlowState
        {
            return RunAsync(FlowTransition.To<T>(), cancellationToken);
        }

        /// <inheritdoc/>
        public UniTask<FlowRunResult> RunAsync<T, TArgument>(TArgument argument,
            CancellationToken cancellationToken = default) where T : class, IFlowState<TArgument>
        {
            EnsureCanStart();
            return Start(Prepare<T, TArgument>(argument), cancellationToken);
        }

        /// <summary>在 Unity 主线程启动流程。运行结果在所有退出清理结束后返回。</summary>
        public UniTask<FlowRunResult> RunAsync(FlowTransition entry, CancellationToken cancellationToken = default)
        {
            EnsureCanStart();
            if (entry.IsTransient)
                throw new ArgumentException("阶段返回值只能用于自然切换。请使用 FlowTransition.To 创建独立入口。", nameof(entry));
            return Start(entry, cancellationToken);
        }

        private void EnsureCanStart()
        {
            EnsureMainThread();
            if (Closed)
                throw new ObjectDisposedException(nameof(FlowRunner));
            if (StartsBlocked)
                throw new InvalidOperationException("流程正在关闭，无法启动。");
            if (_running)
                throw new InvalidOperationException("流程运行器已启动。");
        }

        private UniTask<FlowRunResult> Start(FlowTransition entry, CancellationToken cancellationToken)
        {
            _running = true;
            _lifetime = cancellationToken;
            return ExecuteAsync(entry, cancellationToken);
        }

        /// <inheritdoc/>
        public bool Is<T>() where T : IFlowState => Current == typeof(T);

        /// <inheritdoc/>
        public bool Change<T>(FlowPriority priority = FlowPriority.Normal)
            where T : class, IParameterlessFlowState => Change(FlowTransition.To<T>(), priority);

        /// <inheritdoc/>
        public bool Change<T, TArgument>(TArgument argument, FlowPriority priority = FlowPriority.Normal)
            where T : class, IFlowState<TArgument>
        {
            var status = Validate(typeof(T), priority);
            if (status == FlowRequestStatus.Accepted)
                Submit(Prepare<T, TArgument>(argument), priority, null);
            return status == FlowRequestStatus.Accepted;
        }

        /// <inheritdoc/>
        public UniTask<bool> ChangeAsync<T>(FlowPriority priority = FlowPriority.Normal)
            where T : class, IParameterlessFlowState => ChangeAsync(FlowTransition.To<T>(), priority);

        /// <inheritdoc/>
        public UniTask<bool> ChangeAsync<T, TArgument>(TArgument argument,
            FlowPriority priority = FlowPriority.Normal) where T : class, IFlowState<TArgument>
        {
            EnsureCanWait();
            var status = Validate(typeof(T), priority);
            return status == FlowRequestStatus.Accepted
                ? WaitForActivation(Prepare<T, TArgument>(argument), priority)
                : UniTask.FromResult(false);
        }

        // 每个运行器按参数类型缓存一个槽。通知重入或已有待处理请求时保留原值。
        private FlowTransition Prepare<T, TArgument>(TArgument value) where T : class, IFlowState<TArgument>
        {
            _arguments ??= new Dictionary<Type, FlowTransition.Argument>();
            if (!_arguments.TryGetValue(typeof(TArgument), out var argument))
            {
                argument = new FlowTransition.Argument<TArgument>();
                _arguments.Add(typeof(TArgument), argument);
            }

            var slot = (FlowTransition.Argument<TArgument>)argument;
            if (slot.Busy)
                return FlowTransition.To<T, TArgument>(value);

            slot.Store(value);
            return FlowTransition.With<T>(slot);
        }

        /// <summary>在 Unity 主线程提交切换。仅更高优先级可替换等待中的请求。</summary>
        public bool Change(FlowTransition transition,
            FlowPriority priority = FlowPriority.Normal)
        {
            var status = Validate(transition.IsTransient ? null : transition.Target, priority);
            if (status == FlowRequestStatus.Accepted)
                Submit(transition, priority, null);
            return status == FlowRequestStatus.Accepted;
        }

        /// <summary>提交切换请求，等待目标进入或请求被替换、拒绝或终止。</summary>
        public UniTask<bool> ChangeAsync(FlowTransition transition,
            FlowPriority priority = FlowPriority.Normal)
        {
            EnsureCanWait();
            var status = Validate(transition.IsTransient ? null : transition.Target, priority);
            return status == FlowRequestStatus.Accepted
                ? WaitForActivation(transition, priority)
                : UniTask.FromResult(false);
        }

        private UniTask<bool> WaitForActivation(FlowTransition transition, FlowPriority priority)
        {
            var waiting = AutoResetUniTaskCompletionSource<bool>.Create();
            var task = waiting.Task;
            Submit(transition, priority, waiting);
            return task;
        }

        // 先判断请求能否被接收，拒绝时不创建参数快照或异步等待对象。
        private FlowRequestStatus Validate(Type target, FlowPriority priority)
        {
            EnsureMainThread();
            var status = GetStatus(target, priority);
            if (status != FlowRequestStatus.Accepted)
                Diagnostics.Record(Current, target, priority, status);
            return status;
        }

        private FlowRequestStatus GetStatus(Type target, FlowPriority priority)
        {
            if (!_running)
                return FlowRequestStatus.NotRunning;
            if (IsStopping || Closed)
                return FlowRequestStatus.Stopping;
            if (target == null)
                return FlowRequestStatus.InvalidTarget;
            if (_pending.Target != null && priority <= _priority)
                return FlowRequestStatus.RejectedByPriority;

            return FlowRequestStatus.Accepted;
        }

        private void Submit(FlowTransition transition, FlowPriority priority,
            AutoResetUniTaskCompletionSource<bool> waiting)
        {
            var previous = _waiting;
            _pending.Discard();
            Diagnostics.Resolve(_pendingId, FlowRequestStatus.Superseded);
            _pendingId = Diagnostics.Record(Current, transition.Target, priority, FlowRequestStatus.Accepted);
            _pending = transition;
            _priority = priority;
            // 取消阶段或通知旧等待者都可能同步恢复业务代码，先发布新请求的等待者。
            _waiting = waiting;
            SchedulePhaseCancellation();
            previous?.TrySetResult(false);
        }

        /// <summary>在 Unity 主线程请求停止，并等待当前阶段清理和本次运行的最终结果。</summary>
        public UniTask<FlowRunResult> StopAsync()
        {
            EnsureMainThread();
            EnsureCanWait();
            return StopForShutdown();
        }

        // 退出后释放本运行器创建的状态。注入的服务仍归容器所有。
        internal void Release(ref Exception failure)
        {
            Closed = true;
            Resolver = null;
            _arguments?.Clear();
            _changed = default;
            _timedOut = default;
            _notificationFailed = default;
            Diagnostics.MonitorRequested = null;
            foreach (var state in _states.Values)
            {
                try
                {
                    (state as IDisposable)?.Dispose();
                }
                catch (Exception error)
                {
                    failure = failure == null ? error : new AggregateException(failure, error);
                }
            }

            _states.Clear();
        }

        internal void EnsureCanWait()
        {
            if (_invokingState)
                throw new InvalidOperationException("阶段回调不能等待自身退出。请返回 To、Complete 或调用 Stop。");
        }

        internal UniTask<FlowRunResult> StopForShutdown()
        {
            if (!_running)
                return UniTask.FromResult(default(FlowRunResult));

            var waiters = _stopWaiters ??= new UniTaskCompletionSource<FlowRunResult>();
            Stop();
            return waiters.Task;
        }

        #endregion

        #region 运行与清理

        // 将调用方的生命周期取消投递到主线程，阶段的退出逻辑可安全使用 Unity API。
        private async UniTask<FlowRunResult> ExecuteAsync(FlowTransition entry, CancellationToken cancellationToken)
        {
            FlowRunResult result;
            try
            {
                using var registration = cancellationToken.CanBeCanceled
                    ? cancellationToken.RegisterWithoutCaptureExecutionContext(PostStop, this)
                    : default;
                result = await RunLoopAsync(entry, cancellationToken);
            }
            catch (Exception error)
            {
                result = new FlowRunResult(FlowRunStatus.Failed, Current, error);
            }

            var previous = Current;
            Current = null;
            _stopping = true;
            Publish(previous, null, GetExitReason(result.Status));

            _phase?.Dispose();
            _phase = null;
            AbortPending();
            entry.Discard();
            _cancellationError = null;
            _stopping = false;
            var waiters = _stopWaiters;
            _stopWaiters = null;
            _lifetime = default;
            _running = false;
            waiters?.TrySetResult(result);
            return result;
        }

        // 阶段的退出完整结束后，才会读取最新的外部切换或发布下一阶段。
        private async UniTask<FlowRunResult> RunLoopAsync(FlowTransition next, CancellationToken token)
        {
            var reason = FlowChangeReason.Started;
            while (!_stopping && !token.IsCancellationRequested)
            {
                // 先取走本次请求，避免注入期间的新请求覆盖其等待者。
                var requestId = _pendingId;
                _pendingId = 0;
                var waiting = _waiting;
                _waiting = null;
                _pending = default;
                IFlowState state;
                try
                {
                    state = GetState(next);
                }
                catch (Exception error)
                {
                    next.Discard();
                    _stopping = true;
                    Diagnostics.Resolve(requestId, FlowRequestStatus.Aborted);
                    waiting?.TrySetResult(false);
                    return new FlowRunResult(FlowRunStatus.Failed, next.Target, error);
                }

                if (_stopping || token.IsCancellationRequested)
                {
                    Diagnostics.Resolve(requestId, FlowRequestStatus.Aborted);
                    waiting?.TrySetResult(false);
                    break;
                }

                using var phase = new CancellationTokenSource();
                _cancelPosted = false;
                _phase = phase;
                var previous = Current;
                Current = next.Target;
                Publish(previous, Current, reason);
                if (_pending.Target != null)
                    SchedulePhaseCancellation();
                Diagnostics.Resolve(requestId, FlowRequestStatus.Activated);
                waiting?.TrySetResult(true);

                var (Next, Error) = await RunPhaseAsync(state, next, phase.Token);
                Diagnostics.Begin(FlowPhase.Leaving);
                var cleanupError = await LeaveAsync(state);
                if (Error != null || cleanupError != null)
                {
                    Next.Discard();
                    return new FlowRunResult(FlowRunStatus.Failed, Current, Error, cleanupError);
                }

                next = Next;
                if (_stopping || token.IsCancellationRequested)
                    break;

                // 外部切换优先，先归还被覆盖的自然跳转参数。
                if (_pending.Target != null)
                {
                    next.Discard();
                    next = _pending;
                    reason = FlowChangeReason.Requested;
                    continue;
                }

                if (next.Target == null)
                    return new FlowRunResult(FlowRunStatus.Completed, Current);

                reason = FlowChangeReason.Transitioned;
            }

            next.Discard();
            return new FlowRunResult(FlowRunStatus.Stopped, Current);
        }

        // 只把本阶段取消令牌导致的取消当作正常切换，其他异常保留在结果中。
        private async UniTask<(FlowTransition Next, Exception Error)> RunPhaseAsync(
            IFlowState state, FlowTransition transition, CancellationToken phaseToken)
        {
            var owner = state as FlowState;
            owner?.BeginEnter();
            var next = default(FlowTransition);
            Exception error = null;
            try
            {
                UniTask<FlowTransition> entering;
                _invokingState = true;
                try
                {
                    entering = transition.EnterAsync(state, phaseToken);
                }
                finally
                {
                    _invokingState = false;
                }

                next = await entering;
            }
            catch (OperationCanceledException cancellation) when (
                phaseToken.IsCancellationRequested && cancellation.CancellationToken == phaseToken)
            {
            }
            catch (Exception exception)
            {
                error = exception;
            }

            // 让取消回调退栈，并确保后续清理在主线程。立即完成的阶段也不会在一帧内反复切换。
            await UniTask.Yield(PlayerLoopTiming.Update);
            _phase = null;
            var cancellationError = _cancellationError;
            _cancellationError = null;
            if (cancellationError != null)
                error = error == null ? cancellationError : new AggregateException(error, cancellationError);

            owner?.EndEnter(next);
            return (next, error);
        }

        // 即使被停止或执行失败，也要等待完整的阶段清理。
        private async UniTask<Exception> LeaveAsync(IFlowState state)
        {
            Exception error = null;
            try
            {
                UniTask leaving;
                _invokingState = true;
                try
                {
                    leaving = state.LeaveAsync();
                }
                finally
                {
                    _invokingState = false;
                }

                await leaving;
            }
            catch (Exception exception)
            {
                error = exception;
            }

            await UniTask.SwitchToMainThread();
            return error;
        }

        #endregion

        #region 请求处理

        // 仅在真正进入前创建。注入失败的半成品不能进入缓存。
        private IFlowState GetState(FlowTransition transition)
        {
            var target = transition.Target;
            if (target == null || !transition.IsValid)
                throw new InvalidOperationException("阶段目标为空或返回值已失效。");
            if (_states.TryGetValue(target, out var state))
                return state;

            state = transition.CreateState(Resolver);
            try
            {
                if (transition.InjectMembers)
                    Resolver.Inject(state);
                _states.Add(target, state);
                return state;
            }
            catch (Exception error)
            {
                try
                {
                    (state as IDisposable)?.Dispose();
                }
                catch (Exception cleanup)
                {
                    throw new AggregateException(error, cleanup);
                }

                throw;
            }
        }

        /// <summary>发出停止请求，阶段内部可调用且无需等待自身退出。</summary>
        public void Stop()
        {
            EnsureMainThread();
            if (!_running || _stopping)
                return;

            _stopping = true;
            AbortPending();
            SchedulePhaseCancellation();
        }

        // 终止尚未进入目标的请求，唤醒对应等待者。
        private void AbortPending()
        {
            var waiting = _waiting;
            _waiting = null;
            _pending.Discard();
            _pending = default;
            Diagnostics.Resolve(_pendingId, FlowRequestStatus.Aborted);
            _pendingId = 0;
            waiting?.TrySetResult(false);
        }

        // 取消可能从后台投递。仅检查当前运行的令牌，旧回调不能停止新的有效运行。
        private void CheckLifetime()
        {
            if (_lifetime.IsCancellationRequested)
                Stop();
        }

        // 延后取消可以避免在外部调用或观察者回调栈内重入运行器。
        private void SchedulePhaseCancellation()
        {
            var phase = _phase;
            if (phase == null || _cancelPosted)
                return;

            _cancelPosted = true;
            Diagnostics.Begin(FlowPhase.Cancelling);
            CancelPhaseAsync(phase).Forget();
        }

        // 自然结束或已清理的阶段无须再取消；取消回调报错时保留诊断。
        private async UniTask CancelPhaseAsync(CancellationTokenSource phase)
        {
            await UniTask.Yield(PlayerLoopTiming.Update);
            if (!ReferenceEquals(_phase, phase) || phase.IsCancellationRequested)
                return;

            try
            {
                phase.Cancel();
            }
            catch (Exception error)
            {
                _cancellationError = error;
            }
        }

        // 运行器的公开入口均由 Unity 主线程序列化。
        internal static void EnsureMainThread()
        {
            if (!PlayerLoopHelper.IsMainThread)
                throw new InvalidOperationException("流程运行器必须在 Unity 主线程调用。");
        }

        #endregion

        #region 切换通知

        // 保留多播委托的顺序、重复订阅及退订语义。回调中改订阅只影响下一次通知。
        private struct Observers<T>
        {
            private Action<T> _handlers;
            private Delegate[] _snapshot;

            internal readonly bool Empty => _handlers == null;
            internal Delegate[] Snapshot => _snapshot ??= _handlers.GetInvocationList();

            internal void Add(Action<T> handler)
            {
                _handlers += handler;
                _snapshot = null;
            }

            internal void Remove(Action<T> handler)
            {
                _handlers -= handler;
                _snapshot = null;
            }
        }

        // 无阈值时不轮询，运行中修改阈值或进入新环节时按需恢复。
        private void StartMonitor()
        {
            if (_monitoring || !_running)
                return;

            _monitoring = true;
            MonitorAsync().Forget();
        }

        private async UniTask MonitorAsync()
        {
            while (Diagnostics.NeedsMonitor)
            {
                await UniTask.Yield(PlayerLoopTiming.Update);
                if (!Diagnostics.CheckTimeout() || _timedOut.Empty)
                    continue;

                var error = new TimeoutException($"{Current} {Diagnostics.Phase} 等待 {Diagnostics.PhaseElapsed}");
                foreach (Action<TimeoutException> observer in _timedOut.Snapshot.Cast<Action<TimeoutException>>())
                {
                    try
                    {
                        observer(error);
                    }
                    catch (Exception exception)
                    {
                        ReportNotificationError(exception);
                    }
                }
            }

            _monitoring = false;
        }

        // 后一个观察者仍会收到通知，观察者异常由单独的诊断事件报告。
        private void Publish(Type previous, Type current, FlowChangeReason reason)
        {
            var change = new FlowChange(previous, current, reason);
            Diagnostics.Change(change);
            if (_changed.Empty)
                return;
            foreach (Action<FlowChange> observer in _changed.Snapshot.Cast<Action<FlowChange>>())
            {
                try
                {
                    observer(change);
                }
                catch (Exception error)
                {
                    ReportNotificationError(error);
                }
            }
        }

        // 错误诊断监听器自身的错误不能覆盖本次流程结果。
        private void ReportNotificationError(Exception error)
        {
            if (_notificationFailed.Empty)
                return;

            foreach (Action<Exception> observer in _notificationFailed.Snapshot.Cast<Action<Exception>>())
            {
                try
                {
                    observer(error);
                }
                catch (Exception)
                {
                }
            }
        }

        // 将运行结果映射为最后一次切换通知。
        private static FlowChangeReason GetExitReason(FlowRunStatus status)
        {
            return status switch
            {
                FlowRunStatus.Completed => FlowChangeReason.Completed,
                FlowRunStatus.Stopped => FlowChangeReason.Stopped,
                _ => FlowChangeReason.Failed
            };
        }

        #endregion
    }
}
