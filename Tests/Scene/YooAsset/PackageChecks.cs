using System;
using Cysharp.Threading.Tasks;
using Modu.Scenes;
using Modu.Scenes.YooAssetIntegration;
using UnityEngine.SceneManagement;
using UnityEngine;
using YooAsset;

/// <summary>在模拟包和离线包中验证场景加载、激活与卸载。</summary>
public static class PackageChecks
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Start() => RunAsync().Forget();

    // 用真实的资源包验证挂起、激活、取消和卸载。
    private static async UniTask RunAsync()
    {
        var code = 1;
        try
        {
            const string name = "ModuScene";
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
            var service = new SceneService(new YooSceneProvider(package));
            const string DOCK = "BundleDock";
            var home = SceneManager.GetActiveScene();
            await using (var pending = await service.PreloadAsync(DOCK))
                Check(pending.IsPending && SceneManager.loadedSceneCount == 1, "预加载");
            Check(SceneManager.loadedSceneCount == 1, "取消");
            var next = await service.PreloadAsync(DOCK);
            var dock = await next.ActivateAsync(false);
            Check(dock.IsLoaded && SceneManager.GetActiveScene() == home, "保留原活动场景");
            await dock.UnloadAsync();
            Check(dock.Lifetime.IsCancellationRequested, "卸载");
            var another = await service.LoadAsync(DOCK, LoadSceneMode.Additive);
            Check(another.IsLoaded && service.Phase == ScenePhase.Idle, "再次叠加加载完成");
            await another.UnloadAsync();
            await service.CloseAsync();
            var destroy = package.DestroyPackageAsync();
            await destroy;
            Check(destroy.Status == EOperationStatus.Succeeded, destroy.Error);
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

    // 失败时将详细原因写入批处理日志。
    private static void Check(bool ok, string message)
    {
        if (!ok)
            throw new InvalidOperationException(message);
    }
}

