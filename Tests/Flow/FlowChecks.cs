using System;
using System.Diagnostics;
using System.Threading;
using Cysharp.Threading.Tasks;
using FlowChecksExternal;
using Modu.Flow;
using UnityEngine;
using VContainer;
using Debug = UnityEngine.Debug;

public static class FlowChecks
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Start()
    {
        RunAsync().Forget();
    }

    private static async UniTask RunAsync()
    {
        var code = 1;
        try
        {
            await Test.FlowExamples.RunAsync(CancellationToken.None);
            await CheckTransitionsAsync();
            await CheckLifetimeAsync();
            await CheckReuseAsync();
            await CheckFailureAsync();
            await CheckGroupAsync();
            await CheckServiceAsync();
            await CheckArgumentsAsync();
            await CheckContainerAsync();
            await CheckLazyStatesAsync();
            await CheckTimeoutAsync();
            await MeasureAsync();
            await MeasureSubmissionsAsync();
            await CheckSelfTransitionsAsync();
            Debug.Log("FLOW_CHECK_PASS");
            code = 0;
        }
        catch (Exception error)
        {
            Debug.LogException(error);
        }

#if UNITY_EDITOR
        UnityEditor.EditorApplication.Exit(code);
#else
        Application.Quit(code);
#endif
    }

    private static async UniTask CheckSelfTransitionsAsync()
    {
        using var scope = BuildContainer();
        var runner = scope.Resolve<IFlowService>();
        var run = runner.RunAsync<WaitState>();
        var loop = FlowTransition.To<WaitState>();
        Check(await runner.ChangeAsync(loop), "self loop");
        Check(await runner.ChangeAsync(loop), "repeated self loop");
        Check(await runner.ChangeAsync(FlowTransition.To<DirectState, int>(42)), "leave loop");
        Check((await run).Status == FlowRunStatus.Completed, "complete after self loop");
    }

    internal sealed class Probe
    {
        internal WaitState Wait;
        internal SlowState Slow;
        internal LaunchState Launch;
        internal BattleState Battle;
        internal int Injections;
        internal int Disposals;
    }

    private static IObjectResolver BuildContainer()
    {
        var builder = new ContainerBuilder();
        builder.Register<IFlowService, FlowService>(Lifetime.Singleton);
        builder.RegisterInstance(new Probe());
        return builder.Build();
    }

    private static void Check(bool ok, string message)
    {
        if (!ok)
            throw new InvalidOperationException(message);
    }

    private static async UniTask CheckTransitionsAsync()
    {
        using var scope = BuildContainer();
        var runner = scope.Resolve<IFlowService>();
        var target = FlowTransition.To<DirectState, int>(42);
        Check(!await runner.ChangeAsync(target), "idle");
        var run = runner.RunAsync<WaitState>();
        try
        {
            runner.RunAsync<WaitState>().Forget();
            throw new Exception("duplicate start");
        }
        catch (InvalidOperationException)
        {
        }

        Check(!runner.Change(default), "invalid");
        var first = runner.ChangeAsync(FlowTransition.To<WaitState>());
        Check(!runner.Change(target), "equal priority");
        var second = runner.ChangeAsync(target, FlowPriority.Critical);
        var competing = runner.ChangeAsync(FlowTransition.To<WaitState>(), FlowPriority.Critical);
        Check(!await competing && runner.Pending == typeof(DirectState),
            "first critical request wins");
        Check(!await first, "superseded");
        Check(await second && runner.Current == typeof(DirectState), "entered");
        Check((await run).Status == FlowRunStatus.Completed, "completed");
        Check(runner.Diagnostics.History.Count == 2, "history");

        run = runner.RunAsync<WaitState>();
        var aborted = runner.ChangeAsync(target);
        runner.Stop();
        Check(!await aborted, "aborted");
        Check(!runner.Change(target), "stopping");
        Check((await runner.StopAsync()).Status == FlowRunStatus.Stopped, "stop");
        Check((await run).Status == FlowRunStatus.Stopped, "shared result");
        Check((await runner.StopAsync()).Status == FlowRunStatus.NotRunning, "idle stop");
        var info = runner.Diagnostics;
        Check(info.RequestCount == 8 &&
              info.GetRequest(0).Status == FlowRequestStatus.Stopping &&
              info.GetRequest(1).Status == FlowRequestStatus.Aborted &&
              info.GetRequest(2).Status == FlowRequestStatus.RejectedByPriority &&
              info.GetRequest(3).Status == FlowRequestStatus.Activated &&
              info.GetRequest(3).Priority == FlowPriority.Critical &&
              info.GetRequest(4).Status == FlowRequestStatus.RejectedByPriority &&
              info.GetRequest(5).Status == FlowRequestStatus.Superseded &&
              info.GetRequest(6).Status == FlowRequestStatus.InvalidTarget &&
              info.GetRequest(7).Status == FlowRequestStatus.NotRunning, "request outcomes");

        run = runner.RunAsync<WaitState>();
        Check(runner.Change(target) && info.GetRequest(0).Status == FlowRequestStatus.Accepted, "queued");
        for (var i = 0; i < 64; i++)
            Check(!runner.Change(target), "reject during wrap");
        Check((await run).Status == FlowRunStatus.Completed && info.RequestCount == 64 &&
              info.GetRequest(0).Status == FlowRequestStatus.RejectedByPriority, "request ring wrap");
    }

    private static async UniTask CheckLifetimeAsync()
    {
        using var lifetime = new CancellationTokenSource();
        using var scope = BuildContainer();
        var runner = scope.Resolve<IFlowService>();
        var run = runner.RunAsync<WaitState>(lifetime.Token);
        lifetime.Cancel();
        var result = await run;
        Check(result.Status == FlowRunStatus.Stopped && runner.Current == null && scope.Resolve<Probe>().Wait.Leaves == 1,
            "lifetime cleanup");
    }

    private static async UniTask CheckReuseAsync()
    {
        using var scope = BuildContainer();
        var flow = scope.Resolve<IFlowService>();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var stale = flow.RunAsync<WaitState>(canceled.Token);
        var first = flow.RunAsync<WaitState>();
        await UniTask.DelayFrame(2);
        Check(!flow.IsStopping && flow.Is<WaitState>(), "late lifetime callback");
        var pending = flow.ChangeAsync<LaunchState>();
        var stop = flow.StopAsync();
        var duplicate = flow.StopAsync();
        Check((await stop).Status == FlowRunStatus.Stopped, "first stop");
        var probe = scope.Resolve<Probe>();
        var next = flow.RunAsync<LaunchState>();
        Check((await duplicate).Status == FlowRunStatus.Stopped && (await first).Status == FlowRunStatus.Stopped &&
              (await stale).Status == FlowRunStatus.Stopped, "independent run and stop results");
        Check((await next).Status == FlowRunStatus.Completed && probe.Battle.Sum == 7, "natural return");
        var saved = probe.Launch.Last;
        var restarted = flow.RunAsync<LaunchState>();
        Check(!flow.Change(saved), "stale transition rejected");
        Check((await restarted).Status == FlowRunStatus.Completed && probe.Battle.Sum == 14, "natural slot reuse");

        var interrupted = flow.RunAsync<LaunchState>();
        Check(flow.Change<BattleState>(new BattleArgs(11, "stage")),
            "override natural transition");
        Check((await interrupted).Status == FlowRunStatus.Completed && probe.Battle.Sum == 25, "external takes priority");
        var canceledRun = flow.RunAsync<LaunchState>();
        flow.Stop();
        Check((await canceledRun).Status == FlowRunStatus.Stopped, "stop before natural transition");
        Check((await flow.RunAsync<LaunchState>()).Status == FlowRunStatus.Completed && probe.Battle.Sum == 32,
            "reuse after canceled natural transition");

        var late = flow.RunAsync<WaitState>();
        Check(await flow.ChangeAsync<BattleState>(new BattleArgs(3, "stage")),
            "activation before old waiter consumed");
        Check(!await pending && (await late).Status == FlowRunStatus.Completed,
            "delayed pooled result");

        var previous = 0;
        var added = 0;
        void Old(FlowChange _) => previous++;
        void New(FlowChange _) => added++;
        void Replace(FlowChange _)
        {
            flow.Changed -= Replace;
            flow.Changed -= Old;
            flow.Changed += New;
        }

        flow.Changed += Replace;
        flow.Changed += Old;
        flow.Changed += Old;
        await flow.RunAsync<BattleState>(new BattleArgs(4, "stage"));
        Check(previous == 3 && added == 1, "stable notification snapshot");
        Debug.Log("FLOW_REUSE_PASS");
    }

    private static async UniTask CheckFailureAsync()
    {
        using var scope = BuildContainer();
        var runner = scope.Resolve<IFlowService>();
        var errors = 0;
        runner.Changed += _ => throw new Exception();
        runner.NotificationFailed += _ => errors++;
        var run = runner.RunAsync<BrokenState>();
        var pending = runner.ChangeAsync(FlowTransition.To<BrokenState>());
        var result = await run;
        Check(result.Status == FlowRunStatus.Failed && result.ExecutionError != null &&
              result.CleanupError != null && errors == 2, "failure isolation");
        Check(!await pending, "failed request");
    }

    private static async UniTask CheckGroupAsync()
    {
        using var scope = BuildContainer();
        var group = scope.Resolve<IFlowService>();
        Check((await group.RunChildAsync<DirectState>("child", 42)).Status == FlowRunStatus.Completed,
            "typed child creation");
        var runner = group["child"];
        Check((await group.RunChildAsync<BattleState>("child", new BattleArgs(4, "stage"))).Status ==
              FlowRunStatus.Completed && ReferenceEquals(runner, group["child"]), "struct child reuse");
        await group.RemoveAsync("child");
        Check((await group.RunChildAsync("child", FlowTransition.To<DirectState, int>(42))).Status ==
              FlowRunStatus.Completed && !ReferenceEquals(runner, group["child"]), "transition child recreation");
        await group.RemoveAsync("child");
        using var source = new CancellationTokenSource();
        var task = group.RunChildAsync<WaitState>("child", source.Token);
        try
        {
            await group.RunChildAsync<DirectState>("child", 42, source.Token);
            throw new Exception("duplicate child start");
        }
        catch (InvalidOperationException)
        {
            Check(group["child"].Is<WaitState>(), "active child preserved");
        }
        var child = scope.Resolve<Probe>().Wait;
        source.Cancel();
        try
        {
            await task;
            throw new Exception("parent cancellation");
        }
        catch (OperationCanceledException error) when (error.CancellationToken == source.Token)
        {
            Check(child.Leaves == 1, "child cleanup");
        }

        var main = group.RunAsync<WaitState>();
        var other = group["child"].RunAsync<WaitState>();
        var results = await group.StopAllAsync();
        Check(results.Count == 2 && (await main).Status == FlowRunStatus.Stopped &&
              (await other).Status == FlowRunStatus.Stopped && child.Leaves == 2, "group");
    }

    private static async UniTask CheckServiceAsync()
    {
        using var scope = BuildContainer();
        var flow = scope.Resolve<IFlowService>();
        var main = flow.RunAsync<WaitState>();
        Check(flow.Is<WaitState>(), "current");
        Check(await flow.ChangeAsync<DirectState>(42), "typed change");
        Check((await main).Status == FlowRunStatus.Completed, "typed complete");

        var child = flow.Create("guide");
        var run = child.RunAsync<WaitState>();
        Check((await flow.RemoveAsync("guide")).Status == FlowRunStatus.Stopped, "remove");
        Check((await run).Status == FlowRunStatus.Stopped, "child cleanup");
        try
        {
            child.RunAsync<WaitState>().Forget();
            throw new Exception("removed child restarted");
        }
        catch (ObjectDisposedException) { }

        child = flow.Create("guide");
        run = child.RunAsync<WaitState>();
        var stop = flow.StopAllAsync();
        var duplicate = flow.StopAllAsync();
        try
        {
            flow.Create("late");
            throw new Exception("created during shutdown");
        }
        catch (InvalidOperationException) { }

        Check(ReferenceEquals(await stop, await duplicate), "shared shutdown");
        Check((await run).Status == FlowRunStatus.Stopped, "stopped child");
        Check((await flow.RunAsync(FlowTransition.To<DirectState, int>(42))).Status == FlowRunStatus.Completed,
            "restart after shutdown");

        using var guardScope = BuildContainer();
        var guard = guardScope.Resolve<IFlowService>();
        var failed = await guard.RunAsync<SelfWaitState>();
        Check(failed.ExecutionError is InvalidOperationException && failed.CleanupError is InvalidOperationException,
            "self wait guard");
    }

    internal sealed class SelfWaitState : FlowStateBase
    {
        private readonly IFlowService _flow;

        public SelfWaitState(IFlowService flow) => _flow = flow;

        protected override async UniTask<FlowTransition> OnEnterAsync(CancellationToken token)
        {
            await _flow.ChangeAsync<SelfWaitState>();
            return Complete;
        }

        protected override async UniTask OnLeaveAsync() => await _flow.StopAsync();
    }

    internal readonly struct BattleArgs
    {
        internal readonly int Level;
        internal readonly string Name;

        internal BattleArgs(int level, string name)
        {
            Level = level;
            Name = name;
        }
    }

    internal sealed class BattleState : FlowStateBase<BattleArgs>
    {
        public BattleState() => throw new InvalidOperationException("不应调用未标记的构造函数");

        [Inject]
        internal BattleState(Probe probe) => probe.Battle = this;

        internal int Visits;
        internal int Sum;

        protected override UniTask<FlowTransition> OnEnterAsync(BattleArgs argument, CancellationToken token)
        {
            Check(argument.Name == "stage", "reference in struct");
            Visits++;
            Sum += argument.Level;
            return Complete;
        }
    }

    internal sealed class LaunchState : FlowStateBase
    {
        public LaunchState(Probe probe) => probe.Launch = this;

        internal FlowTransition Last { get; private set; }

        protected override UniTask<FlowTransition> OnEnterAsync(CancellationToken token)
        {
            Last = this.To<BattleState>(new BattleArgs(7, "stage"));
            return Last;
        }
    }

    private static async UniTask CheckArgumentsAsync()
    {
        using var scope = BuildContainer();
        var flow = scope.Resolve<IFlowService>();
        Check((await flow.RunAsync<DirectState>(42)).Status == FlowRunStatus.Completed, "int entry");
        Check((await flow.RunAsync<LaunchState>()).Status == FlowRunStatus.Completed, "struct return");

        var battle = scope.Resolve<Probe>().Battle;
        void OnChanged(FlowChange change)
        {
            if (change.Current == typeof(BattleState) && battle.Visits == 1)
                flow.Change<BattleState>(new BattleArgs(9, "stage"));
        }

        flow.Changed += OnChanged;
        var result = await flow.RunAsync<BattleState>(new BattleArgs(3, "stage"));
        flow.Changed -= OnChanged;
        Check(result.Status == FlowRunStatus.Completed && battle.Visits == 3 && battle.Sum == 19, "reentrant args");

        var run = flow.RunAsync<WaitState>();
        var first = flow.ChangeAsync<BattleState>(new BattleArgs(18, "stage"));
        var second = flow.ChangeAsync<BattleState>(new BattleArgs(20, "stage"), FlowPriority.Critical);
        Check(!flow.Change<BattleState>(new BattleArgs(21, "stage"), FlowPriority.Critical), "rejected args");
        Check(!await first && await second,
            "replaced args");
        Check((await run).Status == FlowRunStatus.Completed && battle.Sum == 39, "winning args");

        var snapshot = FlowTransition.To<BattleState, BattleArgs>(new BattleArgs(5, "stage"));
        using var parallelScope = BuildContainer();
        var parallel = parallelScope.Resolve<IFlowService>();
        var left = flow.RunAsync(snapshot);
        var right = parallel.RunAsync(snapshot);
        Check((await left).Status == FlowRunStatus.Completed && (await right).Status == FlowRunStatus.Completed &&
              battle.Sum == 44 && parallelScope.Resolve<Probe>().Battle.Sum == 5, "shared snapshot");
        Debug.Log("FLOW_ARGUMENTS_PASS");
    }

    internal sealed class LazyState : FlowStateBase, IDisposable
    {
        internal static int Creations;
        private Probe _probe;

        private readonly IFlowService _flow;

        public LazyState(IFlowService flow)
        {
            _flow = flow;
            Creations++;
        }

        [Inject]
        public void Construct(Probe probe)
        {
            Check(_flow != null, "constructor before method injection");
            _probe = probe;
            probe.Injections++;
            if (probe.Injections == 1)
                throw new InvalidOperationException("首次注入失败");
        }

        protected override UniTask<FlowTransition> OnEnterAsync(CancellationToken token) =>
            Complete;

        public void Dispose() => _probe.Disposals++;
    }

    private static async UniTask CheckLazyStatesAsync()
    {
        LazyState.Creations = 0;
        var scope = BuildContainer();
        var flow = scope.Resolve<IFlowService>();
        var probe = scope.Resolve<Probe>();
        var external = await flow.RunAsync<ExternalState>(42L);
        if (external.Status != FlowRunStatus.Completed)
            throw new InvalidOperationException("external factory with current scope", external.ExecutionError);
        using (var another = BuildContainer())
        {
            var independent = another.Resolve<IFlowService>();
            Check((await independent.RunAsync<ExternalState>(42L)).Status == FlowRunStatus.Completed,
                "factory must not capture the first scope");
        }

        var child = flow.Create("lazy");
        var run = flow.RunAsync<WaitState>();
        var skipped = flow.ChangeAsync<LazyState>();
        flow.Change<DirectState>(42, FlowPriority.Critical);
        Check(!await skipped && (await run).Status == FlowRunStatus.Completed &&
              LazyState.Creations == 0, "no eager or superseded creation");

        run = flow.RunAsync<WaitState>();
        var failed = flow.ChangeAsync<LazyState>();
        Check(!await failed && (await run).Status == FlowRunStatus.Failed &&
              probe.Disposals == 1, "failed injection discarded");
        Check((await flow.RunAsync<LazyState>()).Status == FlowRunStatus.Completed &&
              (await flow.RunAsync<LazyState>()).Status == FlowRunStatus.Completed &&
              LazyState.Creations == 2 && probe.Injections == 2, "retry and reuse");
        Check((await child.RunAsync<LazyState>()).Status == FlowRunStatus.Completed &&
              LazyState.Creations == 3 && probe.Injections == 3, "child isolation");
        await flow.RemoveAsync("lazy");
        Check(probe.Disposals == 2, "child disposal");
        scope.Dispose();
        Check(probe.Disposals == 3, "main disposal");
        Debug.Log("FLOW_LAZY_PASS");
    }

    private static async UniTask CheckContainerAsync()
    {
        var container = BuildContainer();
        var flow = container.Resolve<IFlowService>();
        var child = flow.Create("temporary");
        var main = flow.RunAsync<WaitState>();
        var other = child.RunAsync<WaitState>();
        container.Dispose();
        Check((await main).Status == FlowRunStatus.Stopped && (await other).Status == FlowRunStatus.Stopped,
            "container cleanup");
        await UniTask.Yield();
        foreach (var runner in new[] { flow, child })
        {
            try
            {
                runner.RunAsync<WaitState>().Forget();
                throw new Exception("restarted after dispose");
            }
            catch (ObjectDisposedException) { }
        }
    }

    private static async UniTask CheckTimeoutAsync()
    {
        using var scope = BuildContainer();
        var runner = scope.Resolve<IFlowService>();
        var info = runner.Diagnostics;
        info.CancellationLimit = info.CleanupLimit = TimeSpan.FromTicks(1);
        var warnings = 0;
        runner.TimedOut += _ => warnings++;
        var run = runner.RunAsync<SlowState>();
        var slow = scope.Resolve<Probe>().Slow;
        await UniTask.DelayFrame(2);
        Check(warnings == 0 && !info.IsOverdue, "disabled execution timeout");
        info.ExecutionLimit = TimeSpan.FromTicks(1);
        await UniTask.DelayFrame(3);
        Check(warnings == 1 && info.IsOverdue, "execution timeout");
        runner.Stop();
        await UniTask.DelayFrame(3);
        Check(warnings == 2 && info.Phase == FlowPhase.Cancelling, "cancellation timeout");
        slow.Enter.TrySetResult(FlowTransition.Complete);
        await UniTask.DelayFrame(4);
        Check(warnings == 3 && info.Phase == FlowPhase.Leaving && !run.GetAwaiter().IsCompleted, "cleanup timeout");
        slow.Leave.TrySetResult();
        Check((await run).Status == FlowRunStatus.Stopped, "safe stop");
    }

    // 只测调用返回前的主线程分配，跨帧等待和外部脚本不计入样本。
    private static async UniTask MeasureSubmissionsAsync()
    {
        using var scope = BuildContainer();
        var runner = scope.Resolve<IFlowService>();
        runner.Changed += _ => { };
        runner.Changed += _ => { };
        using var lifetime = new CancellationTokenSource();
        var calibration = GC.GetAllocatedBytesForCurrentThread();
        GC.KeepAlive(new byte[4096]);
        if (GC.GetAllocatedBytesForCurrentThread() - calibration < 4096)
        {
            Debug.Log("FLOW_BENCH thread allocation counter unavailable");
            return;
        }

        long startBytes = 0;
        long changeBytes = 0;
        long naturalBytes = 0;
        for (var i = -16; i < 128; i++)
        {
            var start = GC.GetAllocatedBytesForCurrentThread();
            var run = runner.RunAsync<WaitState>(lifetime.Token);
            var submitted = GC.GetAllocatedBytesForCurrentThread();
            var change = runner.ChangeAsync<BattleState>(new BattleArgs(i, "stage"));
            var end = GC.GetAllocatedBytesForCurrentThread();
            Check(await change && (await run).Status == FlowRunStatus.Completed,
                "submission sample");

            var before = GC.GetAllocatedBytesForCurrentThread();
            var natural = runner.RunAsync<LaunchState>();
            var after = GC.GetAllocatedBytesForCurrentThread();
            Check((await natural).Status == FlowRunStatus.Completed, "natural sample");
            if (i < 0)
                continue;

            startBytes += submitted - start;
            changeBytes += end - submitted;
            naturalBytes += after - before;
        }

        Debug.Log($"FLOW_BENCH 128 samples, bytes/call: start={startBytes / 128}, change={changeBytes / 128}, natural={naturalBytes / 128}");
    }

    private static async UniTask MeasureAsync()
    {
        using var scope = BuildContainer();
        var runner = scope.Resolve<IFlowService>();
        var entry = FlowTransition.To<DirectState, int>(42);
        for (var i = 0; i < 70; i++)
            await runner.RunAsync(entry);

        var clock = Stopwatch.StartNew();
        var start = GC.GetTotalMemory(false);
        var collections = GC.CollectionCount(0);
        for (var i = 0; i < 200; i++)
            await runner.RunAsync(entry);

        clock.Stop();
        var bytes = GC.GetTotalMemory(false) - start;
        var count = GC.CollectionCount(0) - collections;
        Debug.Log($"FLOW_BENCH 200 runs {clock.Elapsed.TotalMilliseconds:F2} ms, heap delta {bytes} B, GC {count}");
        Check(runner.Diagnostics.History.Count == 64, "history limit");
    }

    internal sealed class WaitState : FlowStateBase
    {
        [Inject]
        public void Construct(Probe probe) => probe.Wait = this;

        public int Leaves { get; private set; }

        protected override async UniTask<FlowTransition> OnEnterAsync(CancellationToken token)
        {
            await UniTask.WaitUntilCanceled(token);
            return FlowTransition.Complete;
        }

        protected override async UniTask OnLeaveAsync()
        {
            await UniTask.Yield();
            Leaves++;
        }
    }

    public sealed class DirectState : IFlowState<int>
    {
        public UniTask<FlowTransition> EnterAsync(int argument, CancellationToken cancellationToken)
        {
            Check(argument == 42, "argument");
            return FlowTransition.Complete;
        }

        public UniTask LeaveAsync() => UniTask.CompletedTask;
    }

    internal sealed class BrokenState : FlowStateBase
    {
        protected override UniTask<FlowTransition> OnEnterAsync(CancellationToken token) => throw new Exception();
        protected override UniTask OnLeaveAsync() => throw new Exception();
    }

    internal sealed class SlowState : FlowStateBase
    {
        [Inject]
        public void Construct(Probe probe) => probe.Slow = this;

        public UniTaskCompletionSource<FlowTransition> Enter { get; } = new();
        public UniTaskCompletionSource Leave { get; } = new();

        protected override UniTask<FlowTransition> OnEnterAsync(CancellationToken token) => Enter.Task;
        protected override UniTask OnLeaveAsync() => Leave.Task;
    }
}
