using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using VContainer;

namespace Modu.Flow
{
    /// <summary>主流程兼任子流程的生命周期入口，各运行器负责释放各自创建的阶段。</summary>
    public sealed class FlowService : FlowRunner, IFlowService, IDisposable
    {
        private const string MAIN = "Main";
        private readonly Dictionary<string, FlowRunner> _children = new();
        private UniTaskCompletionSource<IReadOnlyDictionary<string, FlowRunResult>> _shutdown;
        private bool _disposed;

        /// <summary>创建主流程。阶段只在首次进入时实例化。</summary>
        public FlowService() => Diagnostics.Name = MAIN;

        [Inject]
        private void Construct(IObjectResolver resolver) => Resolver = resolver;

        /// <inheritdoc/>
        public IFlowRunner this[string name] => _children[name];

        /// <inheritdoc/>
        public IFlowRunner Create(string name)
        {
            EnsureAvailable();
            if (string.IsNullOrWhiteSpace(name) || name == MAIN || _children.ContainsKey(name))
                throw new ArgumentException("子流程名称不能为空、重复或使用 Main。", nameof(name));

            var child = new FlowRunner { Resolver = Resolver };
            child.Diagnostics.Name = name;
            _children.Add(name, child);
            return child;
        }

        /// <inheritdoc/>
        public async UniTask<FlowRunResult> RemoveAsync(string name)
        {
            EnsureAvailable();
            var child = _children[name];
            child.EnsureCanWait();
            if (child.Closed)
                throw new InvalidOperationException("子流程正在移除。");

            child.Closed = true;
            var result = await child.StopAsync();
            _children.Remove(name);
            Exception failure = null;
            child.Release(ref failure);
            if (failure != null)
                return new FlowRunResult(FlowRunStatus.Failed, result.State, result.ExecutionError,
                    result.CleanupError == null ? failure : new AggregateException(result.CleanupError, failure));
            return result;
        }

        /// <inheritdoc/>
        public UniTask<FlowRunResult> RunChildAsync<T>(string name, CancellationToken parentToken = default)
            where T : class, IParameterlessFlowState => RunChildAsync(name, FlowTransition.To<T>(), parentToken);

        /// <inheritdoc/>
        public async UniTask<FlowRunResult> RunChildAsync<T, TArgument>(string name, TArgument argument,
            CancellationToken parentToken = default) where T : class, IFlowState<TArgument>
        {
            var child = GetOrCreateChild(name, parentToken);
            var result = await child.RunAsync<T, TArgument>(argument, parentToken);
            return FinishChild(result, parentToken);
        }

        /// <inheritdoc/>
        public async UniTask<FlowRunResult> RunChildAsync(string name, FlowTransition entry,
            CancellationToken parentToken = default)
        {
            var child = GetOrCreateChild(name, parentToken);
            var result = await child.RunAsync(entry, parentToken);
            return FinishChild(result, parentToken);
        }

        private IFlowRunner GetOrCreateChild(string name, CancellationToken parentToken)
        {
            EnsureAvailable();
            parentToken.ThrowIfCancellationRequested();
            return _children.TryGetValue(name, out var child) ? child : Create(name);
        }

        // 子流程清理失败时保留错误，避免被父阶段的取消覆盖。
        private static FlowRunResult FinishChild(FlowRunResult result, CancellationToken parentToken)
        {
            if (result.Status != FlowRunStatus.Failed)
                parentToken.ThrowIfCancellationRequested();
            return result;
        }

        /// <inheritdoc/>
        public UniTask<IReadOnlyDictionary<string, FlowRunResult>> StopAllAsync()
        {
            EnsureMainThread();
            EnsureCanWait();
            foreach (var child in _children.Values)
                child.EnsureCanWait();

            return BeginShutdown();
        }

        // 在停止回调可能同步恢复等待方之前发布共享任务，并锁住所有启动入口。
        private UniTask<IReadOnlyDictionary<string, FlowRunResult>> BeginShutdown()
        {
            if (_shutdown != null)
                return _shutdown.Task;

            var completion = new UniTaskCompletionSource<IReadOnlyDictionary<string, FlowRunResult>>();
            _shutdown = completion;
            StopRunnersAsync(completion).Forget();
            return completion.Task;
        }

        private async UniTask StopRunnersAsync(
            UniTaskCompletionSource<IReadOnlyDictionary<string, FlowRunResult>> completion)
        {
            var children = new List<KeyValuePair<string, FlowRunner>>(_children);
            var results = new Dictionary<string, FlowRunResult>(children.Count + 1);
            StartsBlocked = true;
            foreach (var pair in children)
                pair.Value.StartsBlocked = true;

            Exception failure = null;
            try
            {
                var main = StopForShutdown();
                var tasks = new UniTask<FlowRunResult>[children.Count];
                for (var i = 0; i < children.Count; i++)
                    tasks[i] = children[i].Value.StopForShutdown();

                results.Add(MAIN, await main);
                for (var i = 0; i < children.Count; i++)
                    results.Add(children[i].Key, await tasks[i]);
            }
            catch (Exception error)
            {
                failure = error;
            }

            StartsBlocked = false;
            foreach (var pair in children)
                pair.Value.StartsBlocked = false;
            if (_disposed)
            {
                _children.Clear();
                Release(ref failure);
                foreach (var pair in children)
                    pair.Value.Release(ref failure);
            }

            _shutdown = null;
            if (failure == null)
                completion.TrySetResult(results);
            else
                completion.TrySetException(failure);
        }

        private void EnsureAvailable()
        {
            EnsureMainThread();
            if (_disposed)
                throw new ObjectDisposedException(nameof(FlowService));
            if (_shutdown != null)
                throw new InvalidOperationException("正在停止全部流程。");
        }

        // 容器只能同步发起停止。主动关闭时应先等待 StopAllAsync，再释放依赖。
        void IDisposable.Dispose()
        {
            EnsureMainThread();
            if (_disposed)
                return;

            _disposed = true;
            BeginShutdown().Forget();
        }
    }
}
