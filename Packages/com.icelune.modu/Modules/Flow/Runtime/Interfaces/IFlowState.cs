using System.Threading;
using Cysharp.Threading.Tasks;

namespace Modu.Flow
{
    /// <summary>所有阶段共享的退出契约。进入方法由无参或带参接口声明。</summary>
    public interface IFlowState
    {
        /// <summary>释放本次进入持有的资源，运行器等待清理完成后才切换阶段。</summary>
        UniTask LeaveAsync();
    }

    /// <summary>允许无参数进入的阶段。</summary>
    public interface IParameterlessFlowState : IFlowState
    {
        /// <summary>执行无参阶段，收到取消信号时应尽快结束。</summary>
        UniTask<FlowTransition> EnterAsync(CancellationToken cancellationToken);
    }

    /// <summary>直接接收声明类型的参数，值类型无需装箱。</summary>
    public interface IFlowState<TArgument> : IFlowState
    {
        /// <summary>执行带参阶段，收到取消信号时应尽快结束。</summary>
        UniTask<FlowTransition> EnterAsync(TArgument argument, CancellationToken cancellationToken);
    }
}
