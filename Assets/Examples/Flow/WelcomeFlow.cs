#if UNITY_EDITOR
using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.Flow;
using UnityEditor;
using UnityEngine;
using VContainer;

namespace Modu.Samples
{
    /// <summary>在独立作用域内运行一个阶段，退出播放模式时请求取消。</summary>
    public sealed class WelcomeFlow : FlowStateBase
    {
        [MenuItem("Modu/Flow/运行入门示例")]
        private static void Run()
        {
            if (!Application.isPlaying)
            {
                Debug.Log("请先进入播放模式。");
                return;
            }

            RunAsync(Application.exitCancellationToken).Forget();
        }

        private static async UniTask RunAsync(CancellationToken token)
        {
            var builder = new ContainerBuilder();
            builder.Register<IFlowService, FlowService>(Lifetime.Singleton);
            using var container = builder.Build();
            var result = await container.Resolve<IFlowService>().RunAsync<WelcomeFlow>(token);
            Debug.Log($"流程结果 {result.Status}");
        }

        protected override UniTask<FlowTransition> OnEnterAsync(CancellationToken cancellationToken)
        {
            Debug.Log("进入 WelcomeFlow");
            return Complete;
        }
    }
}
#endif
