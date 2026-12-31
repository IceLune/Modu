using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.UI;
using Modu.UIChecks;
using UnityEngine;
using YooAsset;

public static class PackageChecks
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Start() => RunAsync().Forget();

    // 用真实的资源包验证实例缓存、资源失效和关闭清理。
    private static async UniTask RunAsync()
    {
        var code = 1;
        try
        {
            const string name = YooAssetViewProvider.DefaultPackageName;
            var direct = new GameObject("默认资源包", typeof(RectTransform)).AddComponent<TestUIContext>();
            var directService = new UIService(new[] { direct });
            YooAssets.Initialize();
            var package = YooAssets.CreatePackage(name);
#if UNITY_EDITOR
            var simulation = EditorSimulateBuildInvoker.Build(name, (int)EBundleType.VirtualAssetBundle);
            var options = new EditorSimulateModeOptions
            {
                EditorFileSystemParameters =
                    FileSystemParameters.CreateDefaultEditorFileSystemParameters(simulation.PackageRootDirectory)
            };
#else
            var options = new OfflinePlayModeOptions
            {
                BuiltinFileSystemParameters = FileSystemParameters.CreateDefaultBuiltinFileSystemParameters()
            };
#endif
            var init = package.InitializePackageAsync(options);
            await init;
            Check(init.Status == EOperationStatus.Succeeded, init.Error);
            var version = package.RequestPackageVersionAsync();
            await version;
            Check(version.Status == EOperationStatus.Succeeded, version.Error);
            var manifest = package.LoadPackageManifestAsync(new LoadPackageManifestOptions(version.PackageVersion, 30));
            await manifest;
            Check(manifest.Status == EOperationStatus.Succeeded, manifest.Error);
            const int data = 1;
            await direct.ResetAsync<TestPage>(data);
            Check(direct.PageCount == 1, "清单加载前注册，清单就绪后按键加载");
            await directService.ShutdownAsync();
            UnityEngine.Object.Destroy(direct.gameObject);
            var registry = Resources.Load<UIRegistry>("PackageRegistry");
            var mapped = new GameObject("注册表映射", typeof(RectTransform)).AddComponent<TestUIContext>();
            var cache = new ViewCache(1, typeof(SecondPage), typeof(TestPopup), typeof(ChildPopup));
            var mappedProvider = registry.Build(typeof(TestPage), typeof(SecondPage),
                typeof(TestPopup), typeof(ChildPopup));
            mapped.Configure(mappedProvider, cache: cache);
            var mappedService = new UIService(new[] { mapped });
            await mapped.ResetAsync<TestPage>(data);
            await mapped.PushAsync<SecondPage>(data);
            await mapped.BackAsync();
            Check(mapped.CachedCount == 1, "注册根时应用地址映射和缓存策略");
            await mappedService.ShutdownAsync();
            UnityEngine.Object.Destroy(mapped.gameObject);

            var loader = registry.Build(typeof(TestPage), typeof(SecondPage), typeof(TestPopup), typeof(ChildPopup));
            var provider = (YooAssetViewProvider)loader;
            var host = new GameObject("验证", typeof(RectTransform));
            var root = host.AddComponent<TestUIContext>();
            root.Configure(provider, new FadeTransition(0), cache);
            var service = new UIService(new[] { root });
            await root.ResetAsync<TestPage>(data);
            var current = root.Current;
            await UniTask.WhenAll(root.PreloadAsync<SecondPage>(), root.PreloadAsync<SecondPage>());
            Check(root.PreloadCount == 1 && provider.LeaseCount == 2 && provider.InstanceCount == 1 &&
                  root.Current == current && !root.IsBusy, "预加载合并且不创建界面");
            await root.PushAsync<SecondPage>(data);
            Check(root.PreloadCount == 0 && provider.LeaseCount == 2 && provider.InstanceCount == 2, "接管预加载租约");
            await root.BackAsync();
#if UNITY_EDITOR
            var snapshot = root.Describe();
            Check(snapshot.Contains("SecondPage · ") && snapshot.Contains(version.PackageVersion) &&
                  snapshot.Contains("租约 2"), "包版本及缓存资源诊断");
            using (var extra = await provider.LoadAsync<GameObject>("SecondPage"))
                Check(provider.ResourceSummary.Contains($"SecondPage · {version.PackageVersion}    × 2"), "重复租约合并");
            Check(provider.ResourceSummary.Contains($"SecondPage · {version.PackageVersion}    × 1"), "释放后更新租约明细");
#endif
            Check(root.CachedCount == 1 && provider.LeaseCount == 2, "缓存应保留句柄");
            await root.PushAsync<SecondPage>(data);
            Check(root.CacheHits == 1, "缓存复用");
            await root.PreloadAsync<TestPopup>();
            Check(root.PreloadCount == 1 && provider.LeaseCount == 3, "弹窗预加载");
            await root.ClearCacheAsync(true);
            Check(root.PreloadCount == 0 && provider.LeaseCount == 2, "仅归还未使用的预加载");
            await root.BackAsync();
            Check(root.CachedCount == 0 && provider.LeaseCount == 1, "旧代次不回池");
#if UNITY_EDITOR
            Check(!provider.ResourceSummary.Contains("SecondPage · "), "已回收的资源不再显示");
#endif
            using var source = new CancellationTokenSource();
            var pending = provider.LoadAsync<GameObject>("TestPopup", source.Token);
            source.Cancel();
            var cancelled = await pending.SuppressCancellationThrow();
            cancelled.Result?.Dispose();
            await root.PreloadAsync<TestPopup>();
            root.SimulateLowMemory();
            Check(root.PreloadCount == 0 && provider.LeaseCount == 1 && root.Current == current &&
                  !current.IsClosed, "低内存清理保留前台页面");
            await root.PreloadAsync<TestPopup>();
            await root.ShutdownAsync();
            Check(provider.InstanceCount == 0 && provider.LoadingCount == 0 && provider.LeaseCount == 0, "资源余额");
            await service.ShutdownAsync();
            UnityEngine.Object.Destroy(host);
            var destroy = package.DestroyPackageAsync();
            await destroy;
            Check(destroy.Status == EOperationStatus.Succeeded, destroy.Error);
            Debug.Log("UI_PACKAGE_PASS");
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

    // 失败时将详细原因写入批处理日志。
    private static void Check(bool ok, string message)
    {
        if (!ok)
            throw new InvalidOperationException(message);
    }
}
