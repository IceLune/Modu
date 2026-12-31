using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.Flow;
using UnityEngine;
using VContainer;

namespace Test
{
    /// <summary>演示流程启动、参数传递和阶段切换。</summary>
    public static class FlowExamples
    {
        /// <summary>使用独立容器演示三个用例，不干扰游戏的主流程。</summary>
        public static async UniTask RunAsync(CancellationToken token)
        {
            var builder = new ContainerBuilder();
            builder.Register<IFlowService, FlowService>(Lifetime.Singleton);
            using var container = builder.Build();
            var flow = container.Resolve<IFlowService>();

            // 示例一：启动流程，阶段自己决定下一步。
            Debug.Log("[Flow 1] 启动游戏");
            var result = await flow.RunAsync<GameStartFlow>(token);
            Debug.Log($"[Flow 1] 运行结果 {result.Status}");

            // 示例二：直接传入关卡 ID，参数类型由 LevelFlow 声明。
            Debug.Log("[Flow 2] 直接进入关卡");
            await flow.RunAsync<LevelFlow>("1002", token);

            // 示例三：大厅会一直等待，先保存运行任务，模拟玩家点击后再等待整个流程结束。
            var running = flow.RunAsync<LobbyFlow>(token);
            flow.Change<LevelFlow>("1003");
            result = await running;
            Debug.Log($"[Flow 3] 运行结果 {result.Status}");
        }
    }

    /// <summary>无参跳转。</summary>
    public class GameStartFlow : FlowStateBase
    {
        protected override UniTask<FlowTransition> OnEnterAsync(CancellationToken cancellationToken)
        {
            Debug.Log("[Flow] 测试流程-Start");
            return this.To<Flow_A>();
        }
    }

    /// <summary>阶段内部带参跳转。</summary>
    public class Flow_A : FlowStateBase
    {
        protected override UniTask<FlowTransition> OnEnterAsync(CancellationToken cancellationToken)
        {
            Debug.Log("[Flow] 测试流程-A，选择初始关卡");
            return this.To<LevelFlow>("1001");
        }
    }

    /// <summary>接收字符串关卡 ID，输出后结束流程。</summary>
    public sealed class LevelFlow : FlowStateBase<string>
    {
        protected override UniTask<FlowTransition> OnEnterAsync(string levelId, CancellationToken cancellationToken)
        {
            Debug.Log($"[Flow] 进入关卡 {levelId}");
            return Complete;
        }
    }

    /// <summary>外部发起切换时，运行器会取消当前阶段的令牌，再等待退出清理。</summary>
    public sealed class LobbyFlow : FlowStateBase
    {
        private readonly IFlowService _flow;

        // 只在首次进入大厅时调用，其他无依赖的阶段不需要手写构造函数。
        public LobbyFlow(IFlowService flow) => _flow = flow;

        protected override async UniTask<FlowTransition> OnEnterAsync(CancellationToken cancellationToken)
        {
            Debug.Log($"[Flow 3] 进入大厅，等待选择关卡（当前阶段 {_flow.Current.Name}）");
            await UniTask.WaitUntilCanceled(cancellationToken);
            return Complete;
        }

        protected override UniTask OnLeaveAsync()
        {
            Debug.Log("[Flow 3] 退出大厅");
            return UniTask.CompletedTask;
        }
    }
}
