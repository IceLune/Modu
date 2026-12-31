using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.Scenes;
using UnityEngine;
using UnityEngine.SceneManagement;

// 测试入口只编入临时工程。
internal static class SceneChecks
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static async void Run()
    {
        var code = 1;
        try
        {
            await CheckAsync().Timeout(TimeSpan.FromSeconds(40));
            Debug.Log("SCENE_CHECK_PASS");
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

    // 真实场景覆盖暂停激活、竞态、同名实例、外部卸载和生命周期令牌。
    private static async UniTask CheckAsync()
    {
        const string PORT = "VoyagePort";
        const string ISLAND = "VoyageIsland";
        const LoadSceneMode ADD = LoadSceneMode.Additive;
        await UniTask.NextFrame();
        var service = new SceneService();
        var other = new SceneService();
        var home = SceneManager.GetActiveScene();
        Check(home.name == "SceneChecks", "启动场景");
        await ExpectAsync<ArgumentException>(async () => { await service.LoadAsync("MissingScene"); });
        Check(service.Phase == ScenePhase.Idle, "加载失败释放队列");
        var report = new ProgressProbe();
        var pending = await service.PreloadAsync(ISLAND, report);
        Check(pending.IsPending && service.Phase == ScenePhase.Pending && report.Last == 0.9f &&
              SceneManager.GetActiveScene() == home && SceneManager.loadedSceneCount == 1, "挂起且保留原场景");
        await ExpectAsync<InvalidOperationException>(async () => { await other.LoadAsync(PORT, ADD); });
        await pending.CancelAsync();
        Check(!pending.IsPending && service.Loaded.Count == 0 && SceneManager.loadedSceneCount == 1, "取消挂起");
        await ExpectAsync<InvalidOperationException>(async () => { await pending.ActivateAsync(); });

        await using (var unused = await service.PreloadAsync(PORT))
            Check(unused.IsPending, "等待作用域自动取消");
        Check(service.Phase == ScenePhase.Idle && service.Loaded.Count == 0 &&
              SceneManager.loadedSceneCount == 1, "作用域退出等待回收");
        await CheckRetryAsync(other);
        await CheckReplacementAsync(home);

        using var cancel = new CancellationTokenSource();
        var request = service.LoadAsync(PORT, ADD, token: cancel.Token);
        cancel.Cancel();
        var cancelled = await request.SuppressCancellationThrow();
        Check(cancelled.IsCanceled && SceneManager.loadedSceneCount == 1, "在途加载取消");
        var early = await service.LoadAsync(ISLAND, token: cancel.Token).SuppressCancellationThrow();
        Check(early.IsCanceled && home.isLoaded, "单场景提交前取消");
        ISceneHandle island;
        await using (var prepared = await service.PreloadAsync(ISLAND))
            island = await prepared.ActivateAsync();
        Check(island.IsLoaded && SceneManager.GetActiveScene() == island.Scene, "预载激活");

        var first = await service.LoadAsync(PORT, ADD);
        Check(first.IsLoaded && service.Phase == ScenePhase.Idle, "叠加加载完成");
        var second = await service.LoadAsync(PORT, ADD, report = new ProgressProbe());
        Check(first.Scene != second.Scene && report.Last == 1 && report.Ordered, "独立的同名实例与进度");
        second.SetActive();
        Check(SceneManager.GetActiveScene() == second.Scene, "手动切换活动场景");
        var cancellations = 0;
        using var registration = first.Lifetime.Register(() => cancellations++);
        await first.UnloadAsync();
        await first.UnloadAsync();
        Check(cancellations == 1 && first.Lifetime.IsCancellationRequested && second.IsLoaded, "重复卸载仅取消一次");
        await SceneManager.UnloadSceneAsync(second.Scene);
        Check(second.Lifetime.IsCancellationRequested && service.Loaded.Count == 1, "外部卸载");
        var single = await service.LoadAsync(PORT);
        Check(island.Lifetime.IsCancellationRequested && single.IsLoaded && SceneManager.loadedSceneCount == 1, "单场景替换");
        await ExpectAsync<InvalidOperationException>(single.UnloadAsync);
        var back = await service.LoadAsync("SceneChecks");
        await UniTask.NextFrame();
        Check(back.IsLoaded && back.Scene == SceneManager.GetActiveScene() && SceneManager.loadedSceneCount == 1, "返回初始场景");
        var abandoned = await service.PreloadAsync(ISLAND);
        await service.CloseAsync();
        Check(!abandoned.IsPending && back.Lifetime.IsCancellationRequested && service.Phase == ScenePhase.Closed &&
              SceneManager.loadedSceneCount == 1, "关闭服务回收挂起");
        var after = await other.LoadAsync(PORT, ADD);
        await after.UnloadAsync();
        var port = await other.LoadAsync(PORT);
        Check(port.IsLoaded && SceneManager.GetActiveScene() == port.Scene, "默认模式切换活动场景");
        var interrupted = await other.PreloadAsync(ISLAND);
        var activation = await interrupted.ActivateAsync(token: cancel.Token).SuppressCancellationThrow();
        Check(activation.IsCanceled && SceneManager.loadedSceneCount == 1, "激活取消并回收");
        var inFlight = other.PreloadAsync(ISLAND);
        await other.CloseAsync();
        var stopped = await inFlight.SuppressCancellationThrow();
        Check(stopped.IsCanceled && SceneManager.loadedSceneCount == 1, "预加载期间关闭服务");
    }

    private static async UniTask CheckReplacementAsync(Scene home)
    {
        var service = new SceneService();
        var previous = await service.LoadAsync("VoyagePort", LoadSceneMode.Additive);
        previous.SetActive();
        var overlay = await service.LoadAsync("VoyagePort", LoadSceneMode.Additive);
        var cancellations = 0;
        using var previousRegistration = previous.Lifetime.Register(() => cancellations++);
        using var overlayRegistration = overlay.Lifetime.Register(() => cancellations++);
        await using (var cancelled = await service.PreloadAsync("VoyageIsland"))
        {
            var result = await cancelled.ReplaceAsync(new CancellationToken(true)).SuppressCancellationThrow();
            Check(result.IsCanceled && cancellations == 0 && service.Loaded.Count == 2 &&
                  SceneManager.GetActiveScene() == previous.Scene, "取消替换保留旧场景");
        }
        await using (var stale = await service.PreloadAsync("VoyageIsland"))
        {
            SceneManager.SetActiveScene(home);
            await ExpectAsync<InvalidOperationException>(async () => { await stale.ReplaceAsync(); });
            Check(cancellations == 0 && service.Loaded.Count == 2 && previous.IsLoaded && overlay.IsLoaded &&
                  SceneManager.GetActiveScene() == home, "活动场景改变后拒绝过期替换");
            previous.SetActive();
        }
        await using var pending = await service.PreloadAsync("VoyageIsland");
        var current = await pending.ReplaceAsync();
        Check(cancellations == 1 && previous.Lifetime.IsCancellationRequested &&
              overlay.IsLoaded && current.Scene == SceneManager.GetActiveScene(), "替换不影响同名叠加实例");
        SceneManager.SetActiveScene(home);
        await overlay.UnloadAsync();
        await current.UnloadAsync();
        await service.CloseAsync();
        Check(cancellations == 2, "每个实例仅取消一次");
    }

    // 放行失败不能遗失请求，也不能让其他服务抢占仍被阻塞的队列。
    private static async UniTask CheckRetryAsync(ISceneService other)
    {
        var service = new SceneService(new RetryProvider());
        var pending = await service.PreloadAsync("VoyagePort");
        await ExpectAsync<InvalidOperationException>(pending.CancelAsync);
        Check(pending.IsPending && service.Phase == ScenePhase.Pending, "放行失败保留请求");
        await ExpectAsync<InvalidOperationException>(async () => { await other.LoadAsync("VoyageIsland", LoadSceneMode.Additive); });
        await service.CloseAsync();
        Check(!pending.IsPending && service.Phase == ScenePhase.Closed &&
              SceneManager.loadedSceneCount == 1, "关闭重试放行并回收");
        await pending.DisposeAsync();

        var closing = new SceneService(new RetryProvider());
        var loading = closing.PreloadAsync("VoyagePort");
        var close = closing.CloseAsync();
        await ExpectAsync<InvalidOperationException>(async () => { await loading; });
        await close;
        Check(closing.Phase == ScenePhase.Closed && SceneManager.loadedSceneCount == 1,
            "在途关闭遇到放行失败后重试");
    }

    private sealed class RetryProvider : ISceneProvider, ISceneOperation
    {
        private ISceneOperation _operation;
        private bool _retried;

        public ISceneOperation BeginLoad(string location, LoadSceneMode mode, bool allowActivation)
        {
            _operation = new UnitySceneProvider().BeginLoad(location, mode, allowActivation);
            return this;
        }

        public bool IsDone => _operation.IsDone;
        public bool IsReady => _operation.IsReady;
        public float Progress => _operation.Progress;
        public Scene Result => _operation.Result;
        public UniTask UnloadAsync() => _operation.UnloadAsync();

        public void AllowActivation()
        {
            if (!_retried)
            {
                _retried = true;
                throw new InvalidOperationException("模拟首次放行失败");
            }
            _operation.AllowActivation();
        }
    }

    // 断言指定错误必须传播给业务。
    private static async UniTask ExpectAsync<T>(Func<UniTask> action) where T : Exception
    {
        try
        {
            await action();
        }
        catch (T)
        {
            return;
        }
        throw new InvalidOperationException($"预期异常：{typeof(T).Name}");
    }

    // 记录失败的场景行为。
    private static void Check(bool passed, string message)
    {
        if (!passed)
            throw new InvalidOperationException(message);
    }

    private sealed class ProgressProbe : IProgress<float>
    {
        internal bool Ordered { get; private set; } = true;
        internal float Last { get; private set; }
        public void Report(float value)
        {
            Ordered &= value >= Last && value <= 1;
            Last = value;
        }
    }
}
