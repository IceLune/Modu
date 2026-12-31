using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.UI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Modu.UIChecks
{
    internal static partial class UIChecks
    {
        private static async UniTask CheckPreloadsAsync()
        {
            var host = new GameObject("预加载取消", typeof(RectTransform));
            var root = host.AddComponent<TestUIContext>();
            var loader = new ControlledLoader(host);
            root.Configure(loader, new FadeTransition(0));
            var service = new UIService(new[] { root });
            var home = await root.PushAsync<TestPage>(0);

            var first = loader.Pause();
            using var partial = new CancellationTokenSource();
            var cancelled = root.PreloadAsync<SecondPage>(partial.Token);
            var kept = root.PreloadAsync<SecondPage>();
            var opening = root.PushAsync<SecondPage>(1);
            partial.Cancel();
            Check(await cancelled.SuppressCancellationThrow() && loader.Loads == 2, "共享下载独立取消");
            Check(await root.BackAsync() == BackResult.Handled, "返回取消接管");
            Check((await opening.SuppressCancellationThrow()).IsCanceled && root.Current == home &&
                  !root.IsBusy && root.PreloadCount == 1, "等待下载期间恢复导航");
            await root.PushAsync<ThirdPage>(2);
            await root.BackAsync();
            first.TrySetResult();
            await kept;
            Check(loader.Instances == 2 && loader.Live == 2, "迟到预热保留但不实例化");
            await root.PushAsync<SecondPage>(1);
            Check(loader.Loads == 3 && root.PreloadCount == 0, "复用剩余预热租约");
            await root.BackAsync();

            var abandoned = loader.Pause();
            using var all = new CancellationTokenSource();
            var old = root.PreloadAsync<SecondPage>(all.Token);
            var navigating = root.PushAsync<SecondPage>(2);
            all.Cancel();
            Check(await old.SuppressCancellationThrow(), "取消最后一个预热请求");
            await root.BackAsync();
            Check((await navigating.SuppressCancellationThrow()).IsCanceled && root.PreloadCount == 0, "无人等待");
            await root.PreloadAsync<SecondPage>();
            abandoned.TrySetResult();
            Check(root.PreloadCount == 1 && loader.Live == 2, "旧下载归还不影响同类型新请求");
            root.SimulateLowMemory();
            Check(loader.Live == 1 && root.PreloadCount == 0, "低内存回收");

            var failure = loader.Pause();
            var failed = root.PreloadAsync<SecondPage>();
            failure.TrySetException(new InvalidOperationException("下载失败"));
            try
            {
                await failed;
                throw new Exception("未交付下载失败");
            }
            catch (InvalidOperationException error) when (error.Message == "下载失败")
            {
                await root.PreloadAsync<SecondPage>();
            }
            Check(root.PreloadCount == 1, "下载失败可重试");
            await root.ClearCacheAsync();

            var completed = loader.Pause();
            using var finished = new CancellationTokenSource();
            var warmed = root.PreloadAsync<SecondPage>(finished.Token);
            completed.TrySetResult();
            finished.Cancel();
            await warmed;
            Check(root.PreloadCount == 1, "完成后取消不撤回已保留的租约");
            await root.ClearCacheAsync();

            var previous = loader.Pause();
            using var background = new CancellationTokenSource();
            var waiting = root.PreloadAsync<SecondPage>(background.Token);
            await UniTask.RunOnThreadPool(() => background.Cancel());
            Check(await waiting.SuppressCancellationThrow() && root.PreloadCount == 0, "后台取消回到主线程");
            var invalidate = root.ClearCacheAsync(true);
            Check(invalidate.Status == UniTaskStatus.Pending, "切包前等待旧下载");
            previous.TrySetResult();
            await invalidate;
            Check(loader.Live == 1, "旧版本租约已归还");

            var delayed = loader.Pause();
            using var last = new CancellationTokenSource();
            var detached = root.PreloadAsync<SecondPage>(last.Token);
            last.Cancel();
            Check(await detached.SuppressCancellationThrow(), "关闭前提前结束等待");
            var closing = service.ShutdownAsync();
            Check(closing.Status == UniTaskStatus.Pending && home.IsClosed, "先关闭栈再等待尾部下载");
            delayed.TrySetResult();
            await closing;
            Check(loader.Live == 0 && loader.Instances == loader.Released, "预加载与实例全部归还");
            Object.Destroy(host);
            Debug.Log("UI_PRELOAD_PASS");
        }

        private static async UniTask CheckShutdownAsync()
        {
            for (var mode = 0; mode < 3; mode++)
            {
                var host = new GameObject("关闭请求", typeof(RectTransform));
                var root = host.AddComponent<TestUIContext>();
                var provider = new Provider();
                root.Configure(provider, new FadeTransition(0));
                var service = new UIService(new[] { root });
                await root.PushAsync<TestPage>(1);
                var opening = root.PushAsync<LifetimePage>(mode == 0);
                if (mode == 0)
                    Check((await opening.SuppressCancellationThrow()).IsCanceled, "打开时请求关闭");
                else
                {
                    await opening;
                    var page = (LifetimePage)provider.Latest;
                    if (mode == 2)
                        page.Closing = new UniTaskCompletionSource();
                    var back = root.BackAsync();
                    if (mode == 2)
                    {
                        var stop = service.ShutdownAsync();
                        Check(stop.Status == UniTaskStatus.Pending, "外部关闭等待回调");
                        page.Closing.TrySetResult();
                        await stop;
                    }
                    else
                        Check(!host.activeSelf, "退场请求退出账号立即隐藏宿主");
                    Check(await back == BackResult.Handled, "退场完成");
                }
                await service.ShutdownAsync();
                await root.ShutdownAsync();
                Check(root.Current == null && !root.IsBusy && provider.Created == provider.Released,
                    "重复关闭只清理一次");
                Object.Destroy(host);
            }
            Debug.Log("UI_SHUTDOWN_PASS");
        }

        private sealed class ControlledLoader : IViewPreloader
        {
            private readonly GameObject _asset;
            private readonly Dictionary<UIView, AssetLease<GameObject>> _leases = new();
            private UniTaskCompletionSource _pause;
            internal int Loads { get; private set; }
            internal int Live { get; private set; }
            internal int Instances { get; private set; }
            internal int Released { get; private set; }

            internal ControlledLoader(GameObject asset) => _asset = asset;

            internal UniTaskCompletionSource Pause() => _pause = new UniTaskCompletionSource();

            public async UniTask<AssetLease<GameObject>> LoadPrefabAsync(ViewKey key, CancellationToken token)
            {
                Loads++;
                var wait = _pause;
                _pause = null;
                if (wait != null)
                    await wait.Task;
                Live++;
                return new AssetLease<GameObject>(_asset, () => Live--);
            }

            public UniTask<UIView> CreateAsync(ViewKey key, Transform staging, CancellationToken token) =>
                throw new NotSupportedException();

            public UniTask<UIView> InstantiateAsync(ViewKey key, AssetLease<GameObject> lease, Transform staging,
                CancellationToken token)
            {
                if (token.IsCancellationRequested)
                {
                    lease.Dispose();
                    return UniTask.FromCanceled<UIView>(token);
                }
                var go = new GameObject(key.Id, typeof(RectTransform));
                go.transform.SetParent(staging, false);
                var view = (UIView)go.AddComponent(key.ViewType);
                _leases.Add(view, lease);
                Instances++;
                return UniTask.FromResult(view);
            }

            public UniTask ReleaseAsync(UIView view)
            {
                _leases[view].Dispose();
                _leases.Remove(view);
                Object.Destroy(view.gameObject);
                Released++;
                return UniTask.CompletedTask;
            }
        }
    }
}
