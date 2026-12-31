using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Modu.Flow
{
    /// <summary>直接控制主流程，并管理独立的命名子流程。所有操作均在 Unity 主线程调用。</summary>
    public interface IFlowService : IFlowRunner
    {
        /// <summary>按名称查询已创建的子流程。名称不存在时抛出 KeyNotFoundException，不会自动创建。</summary>
        IFlowRunner this[string name] { get; }

        /// <summary>创建独立子流程，按需创建并缓存自己的阶段。名称不能重复或使用 Main。</summary>
        IFlowRunner Create(string name);

        /// <summary>停止并移除子流程，等待清理后返回结果。旧引用不能再次启动。</summary>
        UniTask<FlowRunResult> RemoveAsync(string name);

        /// <summary>停止主流程和全部子流程，按名称汇总结果。主流程键为 Main，子流程保留供复用。</summary>
        UniTask<IReadOnlyDictionary<string, FlowRunResult>> StopAllAsync();

        /// <summary>运行指定子流程，等待子流程清理完成后再向父阶段传播取消。</summary>
        /// <typeparam name="T">无参入口阶段。</typeparam>
        /// <param name="name">首次启动自动创建，同名空闲子流程会复用。不能使用 Main。</param>
        /// <param name="parentToken">传入父阶段令牌以关联取消，省略时独立运行。</param>
        /// <returns>子流程运行结果。父阶段取消时优先保留子流程的失败信息。</returns>
        /// <exception cref="System.InvalidOperationException">同名子流程正在运行或服务正在停止全部流程。</exception>
        UniTask<FlowRunResult> RunChildAsync<T>(string name, CancellationToken parentToken = default)
            where T : class, IParameterlessFlowState;

        /// <summary>启动带参子流程，等待清理完成后再向父阶段传播取消。</summary>
        /// <typeparam name="T">子流程入口阶段。</typeparam>
        /// <typeparam name="TArgument">入口阶段声明的参数类型，通常由生成的重载提供。</typeparam>
        /// <param name="name">首次启动自动创建，同名空闲子流程会复用。不能使用 Main。</param>
        /// <param name="argument">传给入口阶段的业务参数。</param>
        /// <param name="parentToken">传入父阶段令牌以关联取消，省略时独立运行。</param>
        /// <returns>子流程运行结果。父阶段取消时优先保留子流程的失败信息。</returns>
        /// <exception cref="System.InvalidOperationException">同名子流程正在运行或服务正在停止全部流程。</exception>
        UniTask<FlowRunResult> RunChildAsync<T, TArgument>(string name, TArgument argument,
            CancellationToken parentToken = default) where T : class, IFlowState<TArgument>;

        /// <summary>使用预先构造的入口启动子流程，等待清理完成后再传播取消。</summary>
        /// <param name="name">首次启动自动创建，同名空闲子流程会复用。不能使用 Main。</param>
        /// <param name="entry">子流程的入口阶段及其参数。</param>
        /// <param name="parentToken">父阶段的取消令牌，同时传给子流程。</param>
        /// <returns>子流程的运行结果。子流程失败时优先返回错误信息。</returns>
        UniTask<FlowRunResult> RunChildAsync(string name, FlowTransition entry, CancellationToken parentToken = default);
    }
}
