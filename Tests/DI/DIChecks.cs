using System;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.Audio;
using Modu.Diagnostics;
using Modu.Flow;
using Modu.Save;
using Modu.Save.Demo;
using Modu.Scenes;
using Modu.UI;
using Game.Bootstrap;
using UnityEngine;
using UnityEngine.UI;
using VContainer;
using VContainer.Unity;
using Object = UnityEngine.Object;

internal static class DIChecks
{
    // 仅编入测试工程，异常和超时均向脚本返回失败。
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static async void Run()
    {
        var code = 1;
        try
        {
            await VerifyAsync().Timeout(TimeSpan.FromSeconds(30));
            Debug.Log("DI_CHECK_PASS");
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

    // 真实容器验证接口共享、构造注入、子作用域和释放责任。
    private static async UniTask VerifyAsync()
    {
        await UniTask.NextFrame();
        CheckListLayouts();
        var host = new GameObject("界面宿主", typeof(RectTransform));
        var startupScene = host.scene;
        var expectedMain = host.AddComponent<MainUIContext>();
        var localRoot = new GameObject("本地测试上下文", typeof(RectTransform)).AddComponent<LocalTestUIContext>();
        localRoot.transform.SetParent(host.transform, false);
        var home = new GameObject("首页", typeof(RectTransform)).AddComponent<LocalHome>();
        home.gameObject.SetActive(false);
        var prefab = new GameObject("本地预制体", typeof(RectTransform), typeof(Text)).AddComponent<LocalPage>();
        prefab.gameObject.SetActive(false);
        var local = new LocalViewProvider();
        local.Register(home);
        local.Register(prefab);
        localRoot.Configure(local, new FadeTransition(0), new ViewCache(1, typeof(LocalPage)));
        var key = Guid.NewGuid().ToString("N");
        GameLifetimeScope scope;
        using (LifetimeScope.Enqueue(InstallTestDependencies))
            scope = host.AddComponent<GameLifetimeScope>();
        var root = scope.Container;
        var audio = root.Resolve<IAudioService>();
        var debug = root.Resolve<IDebugService>();
        using var command = debug.Register("scopecheck", "验证作用域", _ => "ok");

        // 追加第二个上下文，验证同一接口的集合注入。
        void InstallTestDependencies(IContainerBuilder builder)
        {
            builder.RegisterComponent(localRoot).As<IUIContext>();
            builder.Register(_ => new WalletProxy(new WalletData()), Lifetime.Scoped);
        }

        var flow = root.Resolve<IFlowService>();
        var ui = root.Resolve<IUIService>();
        var main = ui.Get<MainUIContext>();
        Check(host.scene != startupScene && main == expectedMain && ui.Contexts.Count == 2, "常驻上下文构造注入");
        Check(ui.Get<LocalTestUIContext>() == localRoot, "按类型获取第二个上下文");
        var wallet = root.Resolve<WalletProxy>();
        await localRoot.ResetAsync<LocalHome>();
        var opened = await localRoot.PushAsync<LocalPage>(wallet);
        Check(localRoot.Current == opened && LocalPage.Text == "42" && main.Current == null, "本地根独立加载并注入");
        Check(LocalPage.GoldUpdates == 1 && LocalPage.TotalUpdates == 1, "首次绑定立即回显");
        wallet.Add(0, 3);
        Check(LocalPage.GoldUpdates == 1 && LocalPage.TotalUpdates == 2, "未变化的金币不刷新");
        wallet.Add(5, 1);
        Check(LocalPage.Text == "47" && LocalPage.GoldUpdates == 2 && LocalPage.TotalUpdates == 3,
            "多字段提交只刷新一次");
        await localRoot.PopAsync();
        wallet.Add(1, 0);
        Check(LocalPage.Text == "47" && LocalPage.TotalUpdates == 3, "关闭后停止监听");
        using (var next = new WalletProxy(new WalletData { Gold = 100 }))
        {
            await localRoot.PushAsync<LocalPage>(next);
            wallet.Add(1, 0);
            Check(localRoot.CacheHits == 1 && LocalPage.Text == "100" && LocalPage.TotalUpdates == 1,
                "缓存复用后不接收旧代理的通知");
            next.Add(2, 0);
            Check(LocalPage.Text == "102" && LocalPage.TotalUpdates == 2, "复用后只监听新代理");
            await localRoot.ShutdownAsync();
        }
        Debug.Log("R3_UI_CHECK_PASS");
        Object.Destroy(home.gameObject);
        UnityEngine.Object.Destroy(localRoot.gameObject);
        UnityEngine.Object.Destroy(prefab.gameObject);
        var save = root.Resolve<ISaveService>();
        var scene = root.Resolve<ISceneService>();
        Check(audio.Provider == null && !root.TryResolve<AudioService>(out _) &&
              root.Resolve<DebugService>() == debug && host.GetComponentInChildren<DebugConsole>(true) &&
              debug.TryExecute("scopecheck", out var reply) && reply == "ok", "音频和调试入口");
        Check(!root.TryResolve<IFlowRunner>(out _), "仅注册流程服务");
        Check((await flow.RunAsync<Boot>()).Status == FlowRunStatus.Completed && Boot.Scene == scene, "阶段构造注入");
        Check(ui.TryGet<MainUIContext>(out var registered) && main == registered && main.Host == host.transform && ui.Contexts.Count == 1, "默认界面上下文");
        Check(root.Resolve<IUIService>() == ui, "界面服务为全局单例");
        Check(scene.Phase == ScenePhase.Idle && scene.Location == null && scene.Progress == 0 &&
              scene.Loaded.Count == 0, "直接读取场景服务的初始状态");
        var diagnostics = root.Resolve<ISaveDiagnostics>();
        Check(ReferenceEquals(save, diagnostics) && diagnostics.WriteCount == 0, "读写和诊断共享同一存档服务");
        WalletProxy otherWallet;
        using (var child = root.CreateScope())
        {
            otherWallet = child.Resolve<WalletProxy>();
            Check(child.Resolve<IUIService>() == ui, "子作用域共享界面服务");
            Check(otherWallet != wallet && otherWallet == child.Resolve<WalletProxy>() &&
                  scene == child.Resolve<ISceneService>(), "子作用域代理隔离");
        }
        Check(otherWallet.IsDisposed && !wallet.IsDisposed, "子作用域释放");
        var entry = await save.LoadOrDefaultAsync<VoyageData>(key);
        entry.Level = 42;
        await save.SaveAsync(key, entry);
        Check(diagnostics.WriteCount == 1, "诊断接口反映实际写入");
        var childFlow = flow.Create("Child");
        var childRunning = childFlow.RunAsync<Waiting>();
        var running = flow.RunAsync<Waiting>();
        scope.DisposeCore();
        Check((await running).Status == FlowRunStatus.Stopped && Waiting.Left, "释放时停止主流程");
        Check((await childRunning).Status == FlowRunStatus.Stopped, "释放时停止子流程");
        Check(wallet.IsDisposed && scene.Phase == ScenePhase.Closed, "根作用域释放");
        Check(!debug.TryExecute("scopecheck", out _), "调试命令随容器释放");
        await ui.ShutdownAsync();
        Check(ui.Contexts.Count == 0, "释放全部界面上下文");
        var otherHost = new GameObject("无面板宿主", typeof(RectTransform));
        otherHost.AddComponent<MainUIContext>();
        var other = otherHost.AddComponent<GameLifetimeScope>();
        var reader = other.Container.Resolve<ISaveService>();
        Check((await reader.LoadAsync<VoyageData>(key)).Level == 42, "独立容器读回默认 Protobuf 存档");
        await reader.DeleteAsync(key);
        Check(!reader.Exists(key), "清理测试存档");
        var owned = other.Container.Resolve<IDebugService>();
        other.Dispose();
        Check(!owned.TryExecute("help", out _), "容器创建的调试服务已释放");
        UnityEngine.Object.Destroy(otherHost);
        UnityEngine.Object.Destroy(host);
    }

    // 验证横向网格、变高、分页、模板复用和恢复像素偏移。
    private static void CheckListLayouts()
    {
        var viewport = new GameObject("测试滚动区", typeof(RectTransform), typeof(ScrollRect));
        var scroll = viewport.GetComponent<ScrollRect>();
        scroll.viewport = (RectTransform)viewport.transform;
        scroll.viewport.sizeDelta = new Vector2(300, 300);
        scroll.content = (RectTransform)new GameObject("内容", typeof(RectTransform)).transform;
        scroll.content.SetParent(scroll.viewport, false);
        var items = new ObservableList<string>();
        items.AddRange(Enumerable.Range(1, 500).Select(i => i.ToString()));
        using (var list = new VirtualList<string>(scroll, items, Create, default, 48, 2, true,
                   value => value.Length * 20, value => value.Length % 2))
        {
            var pages = 0;
            list.EndReached += () => pages++;
            list.ScrollTo(230);
            var offset = list.Offset;
            list.ScrollTo(499);
            list.ScrollTo(499);
            Check(pages == 1 && list.VisibleCount < 20, "分页与可见范围");
            list.ScrollToOffset(offset);
            Check(Mathf.Approximately(list.Offset, offset), "滚动位置恢复");
            items.Clear();
            Check(list.VisibleCount == 0, "集合清空");
            items.Add("重新绑定");
            Check(list.VisibleCount == 1, "清空后重建");
        }
        Object.Destroy(viewport);
        Debug.Log("UI_LAYOUT_PASS");

        // 测试模板由列表拥有。
        static UIWidget<string> Create(int type) =>
            new GameObject("行" + type, typeof(RectTransform)).AddComponent<ProbeRow>();
    }

    // 在验证日志中指出失败的生命周期。
    private static void Check(bool passed, string label)
    {
        if (!passed)
            throw new InvalidOperationException(label);
    }

    internal sealed class Boot : IParameterlessFlowState
    {
        internal static ISceneService Scene { get; private set; }

        /// <summary>首次进入时注入游戏服务。</summary>
        public Boot(ISceneService scene) => Scene = scene;

        /// <inheritdoc/>
        public UniTask<FlowTransition> EnterAsync(CancellationToken cancellationToken) =>
            FlowTransition.Complete;

        /// <inheritdoc/>
        public UniTask LeaveAsync() => UniTask.CompletedTask;
    }

    internal sealed class Waiting : IParameterlessFlowState
    {
        internal static bool Left { get; private set; }

        /// <inheritdoc/>
        public async UniTask<FlowTransition> EnterAsync(CancellationToken cancellationToken)
        {
            Left = false;
            await UniTask.WaitUntilCanceled(cancellationToken);
            return FlowTransition.Complete;
        }

        /// <inheritdoc/>
        public UniTask LeaveAsync()
        {
            Left = true;
            return UniTask.CompletedTask;
        }
    }

}
