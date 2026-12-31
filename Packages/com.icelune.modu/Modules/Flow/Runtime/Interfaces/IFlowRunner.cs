using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Modu.Flow
{
    /// <summary>供应用启动、控制和观察流程运行的公共契约。</summary>
    /// <remarks>RunAsync 和 ChangeAsync 每次返回的 UniTask 只消费一次。多个调用方可以分别调用 StopAsync 等待同一次停止。</remarks>
    public interface IFlowRunner
    {
        /// <summary>当前阶段类型，运行结束后为空。</summary>
        Type Current { get; }

        /// <summary>仍在等待当前阶段退出的目标类型。</summary>
        Type Pending { get; }

        /// <summary>是否已拒绝新请求并开始停止。</summary>
        bool IsStopping { get; }

        /// <summary>分阶段计时和告警设置，分别保留最近 64 条退出记录与外部请求。</summary>
        IFlowDiagnostics Diagnostics { get; }

        /// <summary>等待超过配置阈值，每段等待只通知一次，不中断清理。</summary>
        event Action<TimeoutException> TimedOut;

        /// <summary>发布当前阶段或终止原因。进入通知发生在目标的进入回调执行前。</summary>
        event Action<FlowChange> Changed;

        /// <summary>报告切换或超时监听器抛出的异常，阶段自身的异常见运行结果。</summary>
        event Action<Exception> NotificationFailed;

        /// <summary>在 Unity 主线程从无需参数的入口启动流程，并等待最终结果。</summary>
        /// <typeparam name="T">要进入的阶段类型。</typeparam>
        /// <param name="cancellationToken">本次运行的生命周期令牌。取消后等待阶段退出清理。</param>
        /// <returns>整个流程结束后的状态、最后阶段和异常信息。</returns>
        UniTask<FlowRunResult> RunAsync<T>(CancellationToken cancellationToken = default)
            where T : class, IParameterlessFlowState;

        /// <summary>直接以指定参数启动阶段，值类型按原类型传递。</summary>
        /// <typeparam name="T">要进入的阶段类型。</typeparam>
        /// <typeparam name="TArgument">目标阶段声明的参数类型。</typeparam>
        /// <param name="argument">本次进入传给目标阶段的参数。</param>
        /// <param name="cancellationToken">本次运行的生命周期令牌。取消后等待阶段退出清理。</param>
        /// <returns>整个流程结束后的状态、最后阶段和异常信息。</returns>
        UniTask<FlowRunResult> RunAsync<T, TArgument>(TArgument argument, CancellationToken cancellationToken = default)
            where T : class, IFlowState<TArgument>;

        /// <summary>在 Unity 主线程从指定入口及参数启动流程，并等待最终结果。</summary>
        /// <param name="entry">预先构造的入口，不能传入阶段内部的一次性返回值。</param>
        /// <param name="cancellationToken">本次运行的生命周期令牌。取消后等待阶段退出清理。</param>
        /// <returns>整个流程结束后的状态、最后阶段和异常信息。</returns>
        UniTask<FlowRunResult> RunAsync(FlowTransition entry, CancellationToken cancellationToken = default);

        /// <summary>判断指定阶段是否为当前阶段，包括其退出清理期间。</summary>
        bool Is<T>() where T : IFlowState;

        /// <summary>提交无参切换，立即返回是否接收。</summary>
        /// <typeparam name="T">要进入的阶段类型。</typeparam>
        /// <param name="priority">只有更高优先级能替换待处理请求，同级保留先到者。</param>
        /// <returns>接收请求返回 true，拒绝返回 false。接收后仍可能被替换或中止。</returns>
        bool Change<T>(FlowPriority priority = FlowPriority.Normal) where T : class, IParameterlessFlowState;

        /// <summary>提交带参切换，参数类型必须与目标声明一致。</summary>
        /// <typeparam name="T">要进入的阶段类型。</typeparam>
        /// <typeparam name="TArgument">目标阶段声明的参数类型。</typeparam>
        /// <param name="argument">本次进入传给目标阶段的参数。</param>
        /// <param name="priority">只有更高优先级能替换待处理请求，同级保留先到者。</param>
        /// <returns>接收请求返回 true，拒绝返回 false。接收后仍可能被替换或中止。</returns>
        bool Change<T, TArgument>(TArgument argument, FlowPriority priority = FlowPriority.Normal)
            where T : class, IFlowState<TArgument>;

        /// <summary>仅供外部等待无参目标成为当前阶段，不等待业务初始化完成。</summary>
        /// <typeparam name="T">要进入的阶段类型。</typeparam>
        /// <param name="priority">只有更高优先级能替换待处理请求，同级保留先到者。</param>
        /// <returns>发布目标阶段后返回 true，拒绝、被替换或中止返回 false。业务初始化可能尚未开始。</returns>
        UniTask<bool> ChangeAsync<T>(FlowPriority priority = FlowPriority.Normal)
            where T : class, IParameterlessFlowState;

        /// <summary>仅供外部等待带参目标成为当前阶段，不等待业务初始化完成。</summary>
        /// <typeparam name="T">要进入的阶段类型。</typeparam>
        /// <typeparam name="TArgument">目标阶段声明的参数类型。</typeparam>
        /// <param name="argument">本次进入传给目标阶段的参数。</param>
        /// <param name="priority">只有更高优先级能替换待处理请求，同级保留先到者。</param>
        /// <returns>发布目标阶段后返回 true，拒绝、被替换或中止返回 false。业务初始化可能尚未开始。</returns>
        UniTask<bool> ChangeAsync<T, TArgument>(TArgument argument,
            FlowPriority priority = FlowPriority.Normal) where T : class, IFlowState<TArgument>;

        /// <summary>在 Unity 主线程请求安全切换，并返回请求是否被接收。</summary>
        /// <param name="transition">预先构造的入口，不能传入阶段内部的一次性返回值。</param>
        /// <param name="priority">只有更高优先级能替换待处理请求，同级保留先到者。</param>
        /// <returns>接收请求返回 true，拒绝返回 false。接收后仍可能被替换或中止。</returns>
        bool Change(FlowTransition transition, FlowPriority priority = FlowPriority.Normal);

        /// <summary>外部提交预先构造的切换并等待激活，阶段内不可等待自身切换。</summary>
        /// <param name="transition">预先构造的入口，不能传入阶段内部的一次性返回值。</param>
        /// <param name="priority">只有更高优先级能替换待处理请求，同级保留先到者。</param>
        /// <returns>发布目标阶段后返回 true，拒绝、被替换或中止返回 false。业务初始化可能尚未开始。</returns>
        UniTask<bool> ChangeAsync(FlowTransition transition,
            FlowPriority priority = FlowPriority.Normal);

        /// <summary>只提交停止请求，阶段内可安全调用。</summary>
        void Stop();

        /// <summary>在 Unity 主线程请求停止，等待当前阶段完成退出清理。</summary>
        /// <returns>清理完成后的运行结果。空闲时返回 NotRunning。</returns>
        UniTask<FlowRunResult> StopAsync();
    }
}
