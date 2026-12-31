using System;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Modu.UIChecks
{
    internal static partial class UIChecks
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Start() => RunAsync().Forget();

        // 仅验证工程包含此入口。
        private static async UniTask RunAsync()
        {
            var code = 1;
            try
            {
                await UniTask.NextFrame();
#if UNITY_EDITOR
                CheckRegistry();
#endif
                new GameObject("EventSystem", typeof(EventSystem));
                CheckWidgetScroll();
                await CheckLifecycleAsync();
                await CheckTypeNavigationAsync();
                await CheckNavigationAsync();
                await CheckPreloadsAsync().Timeout(TimeSpan.FromSeconds(8));
                await CheckShutdownAsync().Timeout(TimeSpan.FromSeconds(8));
                await CheckCacheAsync();
                await CheckContextsAsync();
                await CheckAssetSlotAsync();
                await CheckServicesAsync();
                await BenchmarkAsync(false);
                await BenchmarkAsync(true);
                Debug.Log("UI_CHECK_PASS");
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

#if UNITY_EDITOR
        // 只修改临时副本，故意制造错误验证注册边界。
        private static void CheckRegistry()
        {
            var source = ScriptableObject.CreateInstance<UIRegistry>();
            var views = new UIView[]
            {
                new GameObject("First", typeof(RectTransform)).AddComponent<TestPage>(),
                new GameObject("Second", typeof(RectTransform)).AddComponent<SecondPage>(),
                new GameObject("Popup", typeof(RectTransform)).AddComponent<TestPopup>(),
                new GameObject("Child", typeof(RectTransform)).AddComponent<ChildPopup>()
            };
            using var data = new UnityEditor.SerializedObject(source);
            data.FindProperty("_package").stringValue = string.Empty;
            var items = data.FindProperty("_entries");
            items.arraySize = views.Length;
            for (var i = 0; i < views.Length; i++)
            {
                var item = items.GetArrayElementAtIndex(i);
                item.FindPropertyRelative("Id").stringValue = views[i].GetType().Name;
                item.FindPropertyRelative("Prefab").objectReferenceValue = views[i];
                item.FindPropertyRelative("Popup").boolValue = i >= 2;
            }
            data.ApplyModifiedPropertiesWithoutUndo();
            var copy = Object.Instantiate(source);
            try
            {
                var serialized = new UnityEditor.SerializedObject(copy);
                var entries = serialized.FindProperty("_entries");
                var id = entries.GetArrayElementAtIndex(1).FindPropertyRelative("Id");
                id.stringValue = nameof(TestPage);
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Reject(copy.Validate, "重复");
                id.stringValue = nameof(SecondPage);
                entries.GetArrayElementAtIndex(1).FindPropertyRelative("Popup").boolValue = true;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Reject(copy.Validate, "角色");
                Reject(() => source.Build(typeof(TestPage), typeof(ThirdPage), typeof(TestPopup),
                    typeof(ChildPopup)), "类型");
                Check(source.Build() is LocalViewProvider, "本地注册表创建加载器");
                Debug.Log("UI_REGISTRY_PASS");
            }
            finally
            {
                Object.DestroyImmediate(copy);
                Object.DestroyImmediate(source);
                foreach (var view in views)
                    Object.DestroyImmediate(view.gameObject);
            }

            // 必须命中预期的校验分支。
            static void Reject(Action action, string expected)
            {
                try
                {
                    action();
                }
                catch (InvalidOperationException error) when (error.Message.Contains(expected))
                {
                    return;
                }
                throw new InvalidOperationException($"未拦截注册错误：{expected}");
            }
        }
#endif

        // 验证重叠窗口只换绑边缘项，反向滚动与不足一屏时仍保持顺序。
        private static void CheckWidgetScroll()
        {
            var host = new GameObject("滚动验证", typeof(RectTransform));
            var slots = new ScrollProbe[3];
            for (var i = 0; i < slots.Length; i++)
            {
                var row = new GameObject("行", typeof(RectTransform));
                row.transform.SetParent(host.transform, false);
                slots[i] = row.AddComponent<ScrollProbe>();
            }

            var list = new WidgetList<int>(slots);
            list.Show(new[] { 0, 1, 2, 3, 4, 5 }, 0, default);
            list.ScrollTo(1);
            list.ScrollTo(1);
            Check(slots.Sum(slot => slot.BindCount) == 4 && slots[0].Value == 3, "单行滚动只换绑一次");
            list.ScrollTo(3);
            list.ScrollTo(1);
            Check(slots.Sum(slot => slot.BindCount) == 8, "双向增量换绑");
            for (var i = 0; i < 3; i++)
                Check(host.transform.GetChild(i).GetComponent<ScrollProbe>().Value == i + 1, "滚动顺序");
            list.ScrollTo(5);
            Check(list.Count == 1 && slots.Count(slot => slot.IsBound) == 1, "尾部回收");
            list.Clear();
            Check(slots.All(slot => !slot.IsBound), "清空绑定");
            Object.Destroy(host);
        }

        // 检查回调与转场顺序、失焦恢复、取消重试和缓存复用。
        private static async UniTask CheckLifecycleAsync()
        {
            var policy = new ViewCacheSettings { ViewTypes = new[] { typeof(TestPage).AssemblyQualifiedName } };
            Check(policy.Build() == null, "默认关闭缓存");
            policy.Enabled = true;
            var whitelist = policy.Build();
            Check(whitelist.Allows(typeof(TestPage)) && !whitelist.Allows(typeof(SecondPage)), "白名单精确匹配");
            policy.Mode = ViewCacheMode.Blacklist;
            var blacklist = policy.Build();
            Check(!blacklist.Allows(typeof(TestPage)) && blacklist.Allows(typeof(SecondPage)), "黑名单排除");
            policy.Mode = ViewCacheMode.All;
            Check(policy.Build().Allows(typeof(TestPopup)), "全部允许缓存");
            var host = new GameObject("生命周期验证", typeof(RectTransform));
            var provider = new Provider();
            var animation = new Transition();
            var root = host.AddComponent<TestUIContext>();
#if UNITY_EDITOR
            using (var inspector = new UnityEditor.SerializedObject(root))
            {
                var settings = inspector.FindProperty("_cacheSettings");
                settings.FindPropertyRelative("Enabled").boolValue = true;
                settings.FindPropertyRelative("Capacity").intValue = 1;
                var types = settings.FindPropertyRelative("ViewTypes");
                types.arraySize = 1;
                types.GetArrayElementAtIndex(0).stringValue = typeof(SecondPage).AssemblyQualifiedName;
                inspector.ApplyModifiedPropertiesWithoutUndo();
            }
            root.Configure(provider, animation);
#else
            root.Configure(provider, animation, new ViewCache(1, typeof(SecondPage)));
#endif
            _ = new UIService(new[] { root });
            await root.ResetAsync<TestPage>(0);
            var handle = await root.PushAsync<SecondPage>(1);
            var page = (TestPage)provider.Latest;
            var layer = page.transform.parent;
            Check(page.Events == "创建 准备打开 进场 已打开 得焦 ", page.Events);
            page.Events = string.Empty;
            await root.OpenAsync<TestPopup>(0, handle);
            await root.BackAsync();
            Check(page.Events == "失焦 得焦 ", page.Events);
            page.Events = string.Empty;
            animation.Pause = true;
            using var cancel = new CancellationTokenSource();
            var closing = root.BackAsync(cancel.Token);
            cancel.Cancel();
            Check((await closing.SuppressCancellationThrow()).IsCanceled && !page.Display.IsCancellationRequested &&
                  page.Events == "失焦 准备关闭 退场 得焦 ", page.Events);
            page.Events = string.Empty;
            animation.Pause = false;
            await root.BackAsync();
            Check(page.Display.IsCancellationRequested && page.Events == "失焦 准备关闭 退场 已关闭 ", page.Events);
            page.Events = string.Empty;
            await root.PushAsync<SecondPage>(2);
            Check(page.transform.parent == layer, "复用页面展示层");
            await root.ShutdownAsync();
            Check(page.Events == "准备打开 进场 已打开 得焦 失焦 准备关闭 已关闭 释放 ", page.Events);
            Object.Destroy(host);
            Debug.Log("UI_LIFECYCLE_PASS");
        }

        // 自定义地址只影响加载，导航仍以实际组件类型为准。
        private static async UniTask CheckTypeNavigationAsync()
        {
            var host = new GameObject("无参导航", typeof(RectTransform));
            var root = host.AddComponent<TestUIContext>();
            var loader = new Provider();
            root.Configure(loader, new FadeTransition(0));
            var service = new UIService(new[] { root });
            var handle = await root.PushAsync<EmptyPage>();
#if UNITY_EDITOR
            Check(root.PerformanceSummary.Contains("EmptyPage"), "记录进场样本");
            root.ResetPerformance();
            Check(root.PerformanceSummary.Contains("等待首次"), "重置统计");
#endif
            Check(handle.Key == nameof(EmptyPage) && loader.Address == "Tests/Empty", "无参打开并覆盖地址");
            Check(await root.PushAsync<EmptyPage>() == handle, "重复打开无参页面复用句柄");
            var page = await root.PushAsync<TestPage>(1);
            Check(loader.Address == nameof(TestPage), "按类名加载");
            Check(await root.PushAsync<TestPage>(1) == page, "相同参数复用顶页");
            try
            {
                await root.PushAsync<TestPage>(2);
                throw new Exception("不同参数意外复用顶页");
            }
            catch (InvalidOperationException)
            {
                Check(root.Current == page && root.PageCount == 2, "拒绝不同参数后原栈保持不变");
            }
            await service.ShutdownAsync();
            Object.Destroy(host);
        }

        // 使用可控的异步加载器验证取消和代次边界。
        private static async UniTask CheckNavigationAsync()
        {
            var host = new GameObject("测试根", typeof(RectTransform));
            var loader = new Provider();
            var transition = new Transition();
            var root = host.AddComponent<TestUIContext>();
            root.Configure(loader, transition);
            _ = new UIService(new[] { root });
            var home = await root.PushAsync<TestPage>(1);
            var page = (TestPage)loader.Latest;
            var focus = page.Front;
            var display = page.Display;
            var lifetime = page.Lifetime;
            loader.Delay = new UniTaskCompletionSource();
            var pending = new UniTask<PageHandle>[10];
            for (var i = 0; i < pending.Length; i++)
                pending[i] = root.PushAsync<SecondPage>(2);
            loader.Finish();
            var handles = await UniTask.WhenAll(pending);
            Check(handles.All(handle => handle == handles[0]) && loader.Created == 2, "合并重复请求");
            Check(focus.IsCancellationRequested && !display.IsCancellationRequested && !lifetime.IsCancellationRequested,
                "隐藏仅取消前台令牌");
            var middle = (TestPage)loader.Latest;
            await root.PushAsync<ThirdPage>(3);
            await root.PopToAsync(home);
            Check(middle.Visits == 1 && middle.Closed == 1 && page.Visits == 2 && !page.Front.IsCancellationRequested,
                "跨页返回");
            Check(await root.CloseAsync(handles[0]) == BackResult.Stale, "旧句柄");

            loader.Delay = new UniTaskCompletionSource();
            using var first = new CancellationTokenSource();
            var initial = root.PushAsync<SecondPage>(2, first.Token);
            var duplicate = root.PushAsync<SecondPage>(2);
            first.Cancel();
            loader.Finish();
            Check((await initial.SuppressCancellationThrow()).IsCanceled &&
                  (await duplicate.SuppressCancellationThrow()).IsCanceled && root.Current == home, "取消共享准备");

            var parent = await root.OpenAsync<TestPopup>(1);
            var mask = loader.Latest.transform.parent;
            var dialog = await root.OpenAsync<ChildPopup>(2, parent);
            Check(loader.Latest.transform.parent != mask, "嵌套弹窗独立遮罩");
            Check(!mask.GetComponent<Image>().raycastTarget &&
                  loader.Latest.transform.parent.GetComponent<Image>().raycastTarget, "仅栈顶弹窗遮罩响应射线");
            await root.CloseAsync(parent);
            Check((await dialog.WaitClosedAsync()).Reason == CloseReason.OwnerClosed &&
                  (await parent.WaitClosedAsync()).Reason == CloseReason.Dismissed && root.Current == home,
                "按所属关系逆序关闭");
            var original = await root.OpenAsync<TestPopup>(3, home);
            var reentry = ReopenAsync();
            await root.CloseAsync(original);
            var opened = await reentry;

            async UniTask<PopupHandle<bool>> ReopenAsync()
            {
                Check((await original.WaitClosedAsync()).Reason == CloseReason.Dismissed, "交付原弹窗结果");
                var next = await root.OpenAsync<TestPopup>(3, home);
                await root.CloseAsync(next);
                Check((await next.WaitClosedAsync()).Reason == CloseReason.Dismissed, "交付嵌套重入结果");
                return await root.OpenAsync<TestPopup>(3, home);
            }

            var view = (TestPopup)loader.Latest;
            Check(view.transform.parent == mask && mask.GetComponent<Image>().raycastTarget, "复用弹窗遮罩并恢复射线");
            Check(view.Submit() && !view.Submit() && (await opened.WaitClosedAsync()).Value, "重复提交");
            using var cancel = new CancellationTokenSource();
            var cancellable = await root.OpenAsync<TestPopup>(4, home, cancel.Token);
            var observer = cancellable.WaitClosedAsync();
            var answer = cancellable.WaitClosedAsync(cancel.Token);
            cancel.Cancel();
            try
            {
                await answer;
                throw new Exception("未取消弹窗等待");
            }
            catch (OperationCanceledException error) when (error.CancellationToken == cancel.Token)
            {
                Check(!root.IsBusy && root.Current == home, "取消后恢复");
                Check((await observer).Reason == CloseReason.Cancelled, "其他等待者获得取消原因");
            }

            try
            {
                await root.PushAsync<SecondPage>(-1);
                throw new Exception("未报告绑定错误");
            }
            catch (UIException error)
            {
                var failed = (TestPage)loader.Latest;
                Check(failed.Events == "创建 准备打开 准备关闭 已关闭 释放 ", failed.Events);
                Check(error.Step == "绑定" && root.Current == home && !root.IsBusy, "回滚");
            }

            loader.Delay = new UniTaskCompletionSource();
            var late = root.PushAsync<ThirdPage>(2);
            Check(await root.BackAsync() == BackResult.Handled, "加载中返回");
            loader.Finish();
            Check((await late.SuppressCancellationThrow()).IsCanceled && root.Current == home, "迟到回收");
            transition.Pause = true;
            using var source = new CancellationTokenSource();
            var fade = root.PushAsync<ThirdPage>(4, source.Token);
            source.Cancel();
            Check((await fade.SuppressCancellationThrow()).IsCanceled && root.Current == home &&
                  !page.Front.IsCancellationRequested, "转场取消");
            transition.Pause = false;
            var replacement = await root.ReplaceAsync<SecondPage>(4);
            Check(lifetime.IsCancellationRequested && display.IsCancellationRequested && page.Closed == 1,
                "展示和实例令牌");
            var resetPopup = await root.OpenAsync<TestPopup>(7, replacement);
            var waiting = resetPopup.WaitClosedAsync();
            await root.ResetAsync<ThirdPage>(0);
            Check((await waiting).Reason == CloseReason.OwnerClosed && root.PageCount == 1, "重置清场");
            loader.Delay = new UniTaskCompletionSource();
            var stale = root.PushAsync<TestPage>(9);
            var reset = root.ResetAsync<SecondPage>(10);
            loader.Finish();
            Check((await stale.SuppressCancellationThrow()).IsCanceled && await reset == root.Current,
                "重置抢占旧请求");
            var baseline = root.Current;
            await root.PushAsync<TestPage>(3);
            ((TestPage)loader.Latest).FailClose = true;
            try
            {
                await root.BackAsync();
                throw new Exception("未报告退出错误");
            }
            catch (UIException error)
            {
                Check(error.Step == "退出清理" && root.Current == baseline && !root.IsBusy, "清理失败后恢复");
            }
            await root.ShutdownAsync();
            await root.ShutdownAsync();
            Check(loader.Created == loader.Released && root.Current == null && !root.IsBusy, "资源余额");
            Object.Destroy(host);
            Debug.Log("UI_NAVIGATION_PASS");
        }

        // 验证按具体类型注册、独立输入和场景卸载。
        private static async UniTask CheckContextsAsync()
        {
            var host = new GameObject("主界面", typeof(RectTransform));
            var battle = new GameObject("战斗", typeof(RectTransform));
            var provider = new Provider();
            var main = host.AddComponent<TestUIContext>();
            var other = battle.AddComponent<BattleUIContext>();
            var transition = new FadeTransition(0);
            var local = new LocalViewProvider();
            main.Configure(local, transition);
            other.Configure(provider, transition);
            var duplicate = new GameObject("重复", typeof(RectTransform)).AddComponent<TestUIContext>();
            try
            {
                _ = new UIService(new[] { main, duplicate });
                throw new Exception("允许重复的上下文类型");
            }
            catch (InvalidOperationException)
            {
                Check(host.transform.childCount == 0, "拒绝重复类型时不创建导航层");
            }
            var service = new UIService(new IUIContext[] { main, other });
            Check(service.Get<TestUIContext>() == main && service.TryGet<BattleUIContext>(out var found) &&
                  found == other && !service.Contains<IUIContext>(), "按实际类型索引");
            var prefab = new GameObject("本地首页", typeof(RectTransform)).AddComponent<TestPage>();
            prefab.gameObject.SetActive(false);
            local.Register(prefab);
            var home = await main.ResetAsync<TestPage>(0);
            var hud = await other.ResetAsync<TestPage>(1);
            Check(provider.Created == 1 && !main.IsInputBlocked && !other.IsInputBlocked, "各上下文独立加载并接收输入");
            await other.ShutdownAsync();
            Check(hud.IsClosed && !home.IsClosed && !service.Contains<BattleUIContext>() && battle, "按类型移除");
            await main.SignOutAsync();
            Check(home.IsClosed && !host.activeSelf && !service.Contains<TestUIContext>(), "退出账号移除登记");
            var second = new UIService(new[] { duplicate });
            Object.Destroy(duplicate.gameObject);
            await UniTask.NextFrame();
            Check(!second.TryGet<TestUIContext>(out _), "销毁组件后移除上下文");
            await second.ShutdownAsync();
            await service.ShutdownAsync();
            Check(service.Contexts.Count == 0 && provider.Created == provider.Released, "全部根释放");
            Object.Destroy(prefab.gameObject);
            Object.Destroy(host);
            Object.Destroy(battle);
            Debug.Log("UI_ROOTS_PASS");
        }

        // 验证代次隔离、快照恢复失败与重试、复用及淘汰。
        private static async UniTask CheckCacheAsync()
        {
            var host = new GameObject("缓存验证", typeof(RectTransform));
            var provider = new Provider();
            var root = host.AddComponent<TestUIContext>();
            root.Configure(provider, new FadeTransition(0), new ViewCache(1, typeof(SecondPage), typeof(ThirdPage)));
            _ = new UIService(new[] { root });
            var home = await root.ResetAsync<TestPage>(0);
            var first = (TestPage)provider.Latest;
            first.Scroll = 36;
            var previous = await root.PushAsync<SecondPage>(1);
            var visible = (TestPage)provider.Latest;
            Check(await root.EvictHiddenAsync(home) && !home.IsClosed && first.Lifetime.IsCancellationRequested,
                "释放挂起页");
            TestPage.RejectRestore = true;
            try
            {
                await root.BackAsync();
                throw new Exception("未报告恢复失败");
            }
            catch (UIException error)
            {
                Check(error.Step == "恢复快照" && root.Current == previous && !home.IsClosed, "保留原栈");
            }
            finally
            {
                TestPage.RejectRestore = false;
            }
            await root.BackAsync();
            Check(root.Current == home && ((TestPage)provider.Latest).Scroll == 36, "恢复原始快照");
            var restored = (TestPage)provider.Latest;
            Check(restored.Events == "创建 准备打开 已打开 得焦 ", restored.Events);
            var oldToken = visible.Display;
            for (var i = 0; i < 100; i++)
            {
                var handle = await root.PushAsync<SecondPage>(i);
                Check(handle != previous && await root.CloseAsync(previous) == BackResult.Stale, "旧句柄失效");
                Check(oldToken.IsCancellationRequested && !visible.Display.IsCancellationRequested,
                    "展示令牌隔离");
                oldToken = visible.Display;
                await root.BackAsync();
            }
            Check(root.CacheHits == 100 && visible.Visits == 101 && visible.Closed == 101, "重复复用");
            await root.PushAsync<ThirdPage>(0);
            await root.BackAsync();
            Check(root.CachedCount == 1 && visible.Lifetime.IsCancellationRequested, "超限淘汰");
            await root.PushAsync<ThirdPage>(0);
            await root.ClearCacheAsync(true);
            await root.BackAsync();
            Check(root.CachedCount == 0, "清理旧版本");
            await root.PushAsync<SecondPage>(1);
            await root.PushAsync<ThirdPage>(2);
            var top = await root.PushAsync<FourthPage>(3);
            await root.EvictHiddenAsync(home);
            TestPage.RejectRestore = true;
            try
            {
                await root.PopToAsync(home);
                throw new Exception("跨页恢复未报错");
            }
            catch (UIException)
            {
                Check(root.Current == top && root.PageCount == 4, "跨页恢复失败保留完整栈");
            }
            finally
            {
                TestPage.RejectRestore = false;
            }
            await root.PopToAsync(home);
            Check(root.PageCount == 1 && root.Current == home && root.CachedCount == 1, "跨页恢复重试");
            await root.SignOutAsync();
            Check(!host.activeSelf && home.IsClosed && root.CachedCount == 0, "旧账号已清场");
            Check(provider.Created == provider.Released, "缓存资源归零");
            var guest = new GameObject("游客", typeof(RectTransform));
            var login = guest.AddComponent<TestUIContext>();
            login.Configure(provider, new FadeTransition(0));
            _ = new UIService(new[] { login });
            try
            {
                await login.ResetAsync<TestPage>(-1);
                throw new Exception("登录失败未报错");
            }
            catch (UIException)
            {
                await login.ResetAsync<SecondPage>(0);
            }
            Check(login.Current.Key == nameof(SecondPage) && !host.activeSelf && root.Current == null, "登录失败安全兜底");
            await login.ResetAsync<TestPage>(0);
            await login.ShutdownAsync();
            Object.Destroy(guest);
            Debug.Log("UI_SIGNOUT_PASS");
            Object.Destroy(host);
            Debug.Log("UI_CACHE_PASS");
        }

        // 旧图标加载晚于新图标，释放顺序和显示都不能受影响。
        private static async UniTask CheckAssetSlotAsync()
        {
            Texture2D current = null;
            var releases = 0;
            using var slot = new AssetSlot<Texture2D>(asset => current = asset);
            var late = new UniTaskCompletionSource<AssetLease<Texture2D>>();
            var pending = slot.BindAsync(_ => late.Task, default);
            await slot.BindAsync(_ => UniTask.FromResult(new AssetLease<Texture2D>(
                Texture2D.whiteTexture, () => releases++)), default);
            late.TrySetResult(new AssetLease<Texture2D>(Texture2D.blackTexture, () => releases++));
            await pending;
            Check(current == Texture2D.whiteTexture && releases == 1, "旧图不覆盖新图");
            slot.Clear();
            slot.Clear();
            Check(!current && releases == 2, "幂等释放");
            Debug.Log("UI_SLOT_PASS");
        }

        // 验证加载租约、排队、超时和观察器隔离。
        private static async UniTask CheckServicesAsync()
        {
            var host = new GameObject("服务验证", typeof(RectTransform));
            var provider = new Provider();
            var root = host.AddComponent<TestUIContext>();
            root.Configure(provider, new FadeTransition(0));
            _ = new UIService(new[] { root });
            root.CreateHud(Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));
            var page = await root.ResetAsync<TestPage>(0);
            var button = new GameObject("焦点", typeof(RectTransform), typeof(Button)).GetComponent<Button>();
            button.transform.SetParent(provider.Latest.transform, false);
            EventSystem.current.SetSelectedGameObject(button.gameObject);
            var first = root.BeginLoading("库存", true);
            var last = root.BeginLoading("余额", true);
            var passive = root.BeginLoading("后台", false);
            first.Dispose();
            first.Dispose();
            Check(root.IsInputBlocked && !button.IsInteractable() && !EventSystem.current.currentSelectedGameObject &&
                  await root.BackAsync() == BackResult.Blocked, "第二份阻塞租约仍有效");
            for (var i = 0; i < 4; i++)
                root.Toast("提示", 0.02f);
            Check(root.ToastCount == 3, "提示限量");
            var labels = host.GetComponentsInChildren<Text>(true).Where(text => text.name == "短提示").ToArray();
            Check(labels.Length == 3 && labels.All(text => !text.raycastTarget), "提示复用且不阻挡射线");
            using var cancelled = new CancellationTokenSource();
            var skipped = root.EnqueueAsync<TestPopup>(0, "撤销", page, token: cancelled.Token);
            cancelled.Cancel();
            Check((await skipped.SuppressCancellationThrow()).IsCanceled && root.PendingCount == 0, "取消排队请求");
            var low = root.EnqueueAsync<TestPopup>(1, "甲", page);
            var high = root.EnqueueAsync<ChildPopup>(2, "乙", page, 5);
            Check((await root.EnqueueAsync<TestPopup>(1, "甲", page)).Reason == CloseReason.Duplicate, "重复入队");
            Check((await root.EnqueueAsync<TestPopup>(3, "丙", page, seconds: 0)).Reason == CloseReason.Expired, "排队过期");
            await UniTask.Delay(60, true);
            Check(root.PendingCount == 2 && root.ToastCount == 0, "加载期间不弹出");
            root.Toast("复用", 60);
            Check(labels.Any(text => text.gameObject.activeSelf && text.text == "复用"), "回收后复用提示标签");
            root.SimulateLowMemory();
            Check(root.ToastCount == 1 && root.IsInputBlocked && root.Current == page, "低内存保留活动提示、页面和加载锁");
            Check(host.GetComponentsInChildren<Text>(true).Count(text => text.name == "短提示") <= 3, "提示池容量");
#if UNITY_EDITOR
            Check(root.Describe().Contains("优先") && root.History.Any(), "编辑器快照");
            root.ClearHistory();
            Check(!root.History.Any() && root.PendingCount == 2, "清除记录不改变队列");
#endif
            last.Dispose();
            Check(!root.IsInputBlocked && button.IsInteractable() && root.LoadingCount == 1 &&
                  EventSystem.current.currentSelectedGameObject == button.gameObject, "恢复焦点");
            passive.Dispose();
            await WaitForPopupAsync(root);
            Check((await root.EnqueueAsync<ChildPopup>(2, "乙", page)).Reason == CloseReason.Duplicate, "展示期间去重");
            using (root.BeginLoading("提交", true))
                Check(!((TestPopup)provider.Latest).Submit(), "阻塞期间禁止提交");
            Check(root.Current.Key == nameof(ChildPopup) && ((TestPopup)provider.Latest).Submit(), "高优先级先展示");
            Check((await high).Value, "优先弹窗提交");
            await WaitForPopupAsync(root);
            Check(root.Current.Key == nameof(TestPopup), "普通弹窗接续");
            await root.BackAsync();
            Check((await low).Reason == CloseReason.Back, "返回结束等待");
            Check((await root.EnqueueAsync<TestPopup>(4, "条件", page, eligible: () => false)).Reason ==
                  CloseReason.Ineligible, "不符合条件时跳过");
            using (root.BeginLoading("换页", true))
            {
                await root.PushAsync<SecondPage>(0);
                Check(!provider.Latest.GetComponent<CanvasGroup>().interactable, "换页保留输入锁");
            }
            Check(provider.Latest.GetComponent<CanvasGroup>().interactable, "换页后恢复输入");
            await root.BackAsync();
            using var displayed = new CancellationTokenSource();
            var queued = root.EnqueueAsync<TestPopup>(4, "已展示", page, token: displayed.Token);
            await WaitForPopupAsync(root);
            displayed.Cancel();
            Check((await queued.SuppressCancellationThrow()).IsCanceled && root.Current == page && !root.IsBusy,
                "排队弹窗展示后取消并恢复页面");
            var pending = root.EnqueueAsync<TestPopup>(4, "丁", page);
            await root.ShutdownAsync();
            Check((await pending).Reason == CloseReason.OwnerClosed && provider.Created == provider.Released,
                "清场结束等待");
            Object.Destroy(host);
            Debug.Log("UI_SERVICES_PASS");
        }

        // 两组使用同一加载器和零时长转场，逐次采样，避免把帧间等待计入耗时。
        private static async UniTask BenchmarkAsync(bool cache)
        {
            const int warmup = 10;
            const int count = 100;
            var host = new GameObject("导航基准", typeof(RectTransform));
            var root = host.AddComponent<TestUIContext>();
            var loader = new Provider();
            root.Configure(loader, new FadeTransition(0), cache ? new ViewCache(1, typeof(EmptyPage)) : null);
            var service = new UIService(new[] { root });
            try
            {
                await root.PushAsync<TestPage>(0);
                var home = (TestPage)loader.Latest;
                var times = new double[count];
                long allocated = 0;
                var created = 0;
                var hits = 0;
                for (var i = -warmup; i < count; i++)
                {
                    await UniTask.NextFrame();
                    if (i == 0)
                    {
                        created = loader.Created;
                        hits = root.CacheHits;
                    }
                    home.Events = string.Empty;
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    var start = System.Diagnostics.Stopwatch.GetTimestamp();
                    await root.PushAsync<EmptyPage>();
                    var back = await root.BackAsync();
                    var ticks = System.Diagnostics.Stopwatch.GetTimestamp() - start;
                    var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                    Check(back == BackResult.Handled && root.PageCount == 1, "基准返回根页面");
                    if (i < 0)
                        continue;
                    times[i] = ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    allocated += bytes;
                }

                Array.Sort(times);
                created = loader.Created - created;
                hits = root.CacheHits - hits;
                Check(created == (cache ? 0 : count) && hits == (cache ? count : 0), "基准实例复用次数");
                Debug.Log($"UI_BENCHMARK_PASS cache={cache} cycles={count} mean={times.Average():F3}ms " +
                          $"p95={times[94]:F3}ms alloc={allocated / count}B/cycle created={created} hits={hits}");
            }
            finally
            {
                await service.ShutdownAsync();
                Object.Destroy(host);
            }
        }

        // 等待队列真正展示下一弹窗，调度器可能在本帧的测试续体之后运行。
        private static async UniTask WaitForPopupAsync(IUIContext root)
        {
            var deadline = Time.realtimeSinceStartup + 8;
            do
            {
                await UniTask.NextFrame();
                Check(Time.realtimeSinceStartup < deadline, "导航超时");
            } while (root.IsBusy || root.PopupCount == 0);
        }

        // 测试失败直接中止批处理。
        private static void Check(bool ok, string message)
        {
            if (!ok)
                throw new InvalidOperationException(message);
        }

        private sealed class Transition : IViewTransition
        {
            internal bool Pause { get; set; }

            public async UniTask PlayAsync(CanvasGroup group, bool entering, CancellationToken token)
            {
                if (group.TryGetComponent<TestPage>(out var page))
                    page.Events += entering ? "进场 " : "退场 ";
                if (Pause)
                    await UniTask.Delay(5000, cancellationToken: token);
            }
        }

        private sealed class Provider : IViewProvider
        {
            internal int Created { get; private set; }
            internal int Released { get; private set; }
            internal string Address { get; private set; }
            internal UIView Latest { get; private set; }
            internal UniTaskCompletionSource Delay { get; set; }

            internal void Finish()
            {
                var pending = Delay;
                Delay = null;
                pending.TrySetResult();
            }

            public async UniTask<UIView> CreateAsync(ViewKey key, Transform staging, CancellationToken token)
            {
                if (Delay != null)
                    await Delay.Task;
                Address = key.Address;
                var go = new GameObject(key.Id, typeof(RectTransform));
                go.transform.SetParent(staging, false);
                Latest = (UIView)go.AddComponent(key.ViewType);
                Created++;
                return Latest;
            }

            public UniTask ReleaseAsync(UIView view)
            {
                Released++;
                Object.Destroy(view.gameObject);
                return UniTask.CompletedTask;
            }
        }
    }
}
