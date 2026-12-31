using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using VContainer;

namespace Modu.Flow
{
    /// <summary>描述一次流程切换及其参数，也可表示流程自然完成。</summary>
    public readonly struct FlowTransition
    {
        /// <summary>切换目标阶段的类型，空值表示自然完成。</summary>
        public Type Target => _factory?.Target;
        /// <summary>阶段正常完成时返回的终止值。</summary>
        public static FlowTransition Complete => default;

        /// <summary>同步阶段可直接返回切换结果，转换后的任务已完成。</summary>
        public static implicit operator UniTask<FlowTransition>(FlowTransition transition) =>
            UniTask.FromResult(transition);

        // 每个阶段类型共享创建入口，实例只属于具体运行器。
        private sealed class Factory
        {
            internal readonly Type Target;
            internal Func<IObjectResolver, IFlowState> Create;
            internal bool InjectMembers;

            internal Factory(Type target) => Target = target;
        }

        private static class Factory<T> where T : class, IFlowState
        {
            internal static readonly Factory Instance = new(typeof(T));
        }

        /// <summary>供生成器登记构造委托。不会创建阶段，也不会保存作用域或服务实例。</summary>
        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
        public static void RegisterFactory<T>(Func<IObjectResolver, T> create, bool injectMembers)
            where T : class, IFlowState
        {
            var factory = Factory<T>.Instance;
            factory.Create = create ?? throw new ArgumentNullException(nameof(create));
            factory.InjectMembers = injectMembers;
        }

        private readonly Factory _factory;
        private readonly Argument _argument;
        private readonly uint _version;

        internal bool IsTransient => _version != 0;
        internal bool IsValid => !IsTransient || _version == _argument.Version;
        internal bool Uses(Argument argument) => ReferenceEquals(_argument, argument) && IsValid;

        internal bool InjectMembers => _factory.InjectMembers;

        internal IFlowState CreateState(IObjectResolver resolver)
        {
            if (_factory.Create == null)
                throw new InvalidOperationException($"阶段 {Target} 缺少构造工厂，请检查 Flow 生成器和程序集引用。");

            return _factory.Create(resolver);
        }

        internal static FlowTransition With<T>(Argument argument) where T : class, IFlowState =>
            new(Factory<T>.Instance, argument);

        private FlowTransition(Factory factory, Argument argument)
        {
            _factory = factory;
            _argument = argument;
            _version = argument?.Version ?? 0;
        }

        /// <summary>构造无需参数的流程切换。</summary>
        public static FlowTransition To<T>() where T : class, IParameterlessFlowState => With<T>(null);

        /// <summary>创建可跨运行器重复使用的参数快照，值类型始终保存在泛型字段中。</summary>
        public static FlowTransition To<T, TArgument>(TArgument argument) where T : class, IFlowState<TArgument> =>
            With<T>(new Argument<TArgument>(argument));

        internal UniTask<FlowTransition> EnterAsync(IFlowState state, CancellationToken token) =>
            _argument == null
                ? ((IParameterlessFlowState)state).EnterAsync(token)
                : _argument.EnterAsync(state, token);

        internal void Discard()
        {
            if (IsValid)
                _argument?.Discard();
        }

        // 只擦除容器的类型。实际参数从存入到调用状态接口都保持 T。
        internal abstract class Argument
        {
            // 版本零保留给可长期保存的独立快照。旧转换不能清除后来写入的值。
            internal bool Busy { get; private protected set; }
            internal uint Version { get; private protected set; }
            internal abstract UniTask<FlowTransition> EnterAsync(IFlowState state, CancellationToken token);
            internal abstract void Discard();
        }

        internal sealed class Argument<T> : Argument
        {
            private T _value;
            private readonly bool _reusable;

            // 独立快照可任意复制和重放，运行器不能清空它。
            internal Argument(T value) => _value = value;

            internal Argument()
            {
                _reusable = true;
                Version = 1;
            }

            internal void Store(T value)
            {
                _value = value;
                Busy = true;
            }

            internal override void Discard()
            {
                if (!_reusable || !Busy)
                    return;

                _value = default;
                Busy = false;
                Version = Version == uint.MaxValue ? 1 : Version + 1;
            }

            internal override UniTask<FlowTransition> EnterAsync(IFlowState state, CancellationToken token)
            {
                var value = _value;
                Discard();
                return ((IFlowState<T>)state).EnterAsync(value, token);
            }
        }
    }

    /// <summary>外部切换请求的接收结果。</summary>
    public enum FlowRequestStatus
    {
        /// <summary>请求已排队，将在当前阶段清理完成后处理。</summary>
        Accepted,
        /// <summary>运行器没有活动流程，无法接收切换请求。</summary>
        NotRunning,
        /// <summary>当前运行已开始停止，拒绝外部切换。</summary>
        Stopping,
        /// <summary>已有同级或更高优先级请求，本次未进入队列。</summary>
        RejectedByPriority,
        /// <summary>目标为空，或把阶段内部的一次性返回值用作外部请求。</summary>
        InvalidTarget,
        /// <summary>目标已成为当前阶段并已发布切换通知。</summary>
        Activated,
        /// <summary>更高优先级请求取代了本次切换。</summary>
        Superseded,
        /// <summary>目标进入前，运行器因停止或失败而终止。</summary>
        Aborted
    }
}
