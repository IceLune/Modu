using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.Flow;

namespace FlowChecksExternal
{
    /// <summary>验证状态声明和调用方位于不同程序集时，工厂仍能解析当前作用域的服务。</summary>
    public sealed class ExternalState : FlowStateBase<long>
    {
        private readonly IFlowService _flow;

        public ExternalState(IFlowService flow) => _flow = flow;

        protected override UniTask<FlowTransition> OnEnterAsync(long argument, CancellationToken cancellationToken)
        {
            if (!_flow.Is<ExternalState>() || argument != 42L)
                throw new InvalidOperationException("跨程序集构造注入或参数错误。");

            return Complete;
        }
    }
}
