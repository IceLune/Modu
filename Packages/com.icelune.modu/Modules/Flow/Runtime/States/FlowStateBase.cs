using System.Threading;
using Cysharp.Threading.Tasks;

namespace Modu.Flow
{
    /// <summary>共享阶段退出和切换语义。业务继承下方无参或带参的 FlowStateBase。</summary>
    public abstract class FlowState : IFlowState
    {
        private FlowTransition.Argument _outgoing;
        private bool _entering;

        private protected FlowState() { }

        internal void BeginEnter() => _entering = true;

        internal void EndEnter(FlowTransition result)
        {
            _entering = false;
            if (_outgoing != null && !result.Uses(_outgoing))
                _outgoing.Discard();
        }

        UniTask IFlowState.LeaveAsync() => OnLeaveAsync();

        /// <summary>进入回调结束、抛出异常或响应取消后执行。释放本次进入的资源，勿等待自身流程结束。</summary>
        protected virtual UniTask OnLeaveAsync() => UniTask.CompletedTask;

        /// <summary>退出清理后正常结束本次运行。</summary>
        protected static FlowTransition Complete => FlowTransition.Complete;

        /// <summary>返回无参目标，不立即切换。清理后若有停止或外部请求，优先处理它们。</summary>
        protected FlowTransition To<T>() where T : class, IParameterlessFlowState => FlowTransition.To<T>();

        /// <summary>在进入回调中返回一次性切换。需保存和重放时使用 FlowTransition.To。</summary>
        public FlowTransition To<T, TArgument>(TArgument argument) where T : class, IFlowState<TArgument>
        {
            if (!_entering)
                return FlowTransition.To<T, TArgument>(argument);

            // 每个状态仅保留最近一次的参数类型。多候选分支不能覆盖已构造的返回值。
            if (_outgoing is { Busy: true })
                return FlowTransition.To<T, TArgument>(argument);

            if (_outgoing is not FlowTransition.Argument<TArgument> slot)
            {
                slot = new FlowTransition.Argument<TArgument>();
                _outgoing = slot;
            }

            slot.Store(argument);
            return FlowTransition.With<T>(slot);
        }
    }

    /// <summary>无需传入参数即可进入的流程阶段。</summary>
    public abstract class FlowStateBase : FlowState, IParameterlessFlowState
    {
        UniTask<FlowTransition> IParameterlessFlowState.EnterAsync(CancellationToken cancellationToken) =>
            OnEnterAsync(cancellationToken);

        /// <summary>执行阶段。返回 To 或 Complete，避免等待自身切换。</summary>
        /// <param name="cancellationToken">当前阶段专用令牌。外部切换或停止时会请求取消，应传给可取消的等待。</param>
        /// <returns>返回 To 指定下一阶段，或返回 Complete 结束流程。</returns>
        protected abstract UniTask<FlowTransition> OnEnterAsync(CancellationToken cancellationToken);
    }

    /// <summary>接收指定类型参数的流程阶段。</summary>
    /// <typeparam name="TArgument">每次进入时接收的业务参数类型。</typeparam>
    public abstract class FlowStateBase<TArgument> : FlowState, IFlowState<TArgument>
    {
        UniTask<FlowTransition> IFlowState<TArgument>.EnterAsync(TArgument argument,
            CancellationToken cancellationToken) => OnEnterAsync(argument, cancellationToken);

        /// <summary>使用本次参数执行阶段，返回下一阶段或完成。</summary>
        /// <param name="argument">本次进入的参数，阶段实例复用时应重新应用。</param>
        /// <param name="cancellationToken">当前阶段专用令牌。外部切换或停止时会请求取消，应传给可取消的等待。</param>
        /// <returns>返回 To 指定下一阶段，或返回 Complete 结束流程。</returns>
        protected abstract UniTask<FlowTransition> OnEnterAsync(TArgument argument, CancellationToken cancellationToken);
    }
}
