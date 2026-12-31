using System;
using Modu.UI;
using Modu.UIChecks;
using UnityEngine;
using UnityEditor;
using BuildResult = UnityEditor.Build.Reporting.BuildResult;
using UnityEditor.SceneManagement;
using YooAsset;
using YooAsset.Editor;

public static class PackageBuild
{
    /// <summary>仅在隔离工程中构建真实资源包和验证程序。</summary>
    public static void Run()
    {
        foreach (var type in new[] { typeof(TestPage), typeof(SecondPage), typeof(TestPopup), typeof(ChildPopup) })
        {
            var instance = new GameObject(type.Name, typeof(RectTransform), type);
            PrefabUtility.SaveAsPrefabAsset(instance, $"Assets/TestPrefabs/{type.Name}.prefab");
            UnityEngine.Object.DestroyImmediate(instance);
        }
        AssetDatabase.Refresh();
        const string package = YooAssetViewProvider.DefaultPackageName;
        var options = new ScriptableBuildParameters
        {
            BuildOutputRoot = BundleBuilderHelper.GetDefaultBuildOutputRoot(),
            BundledFileRoot = BundleBuilderHelper.GetStreamingAssetsRoot(),
            BuildPipeline = nameof(ScriptableBuildPipeline),
            BuildBundleType = (int)EBundleType.AssetBundle,
            BuildTarget = BuildTarget.StandaloneWindows64,
            PackageName = package,
            PackageVersion = "1.0.0",
            EnableSharePackRule = true,
            VerifyBuildingResult = true,
            BundledCopyOption = EBundledCopyOption.OnlyCopyAll,
            BuiltinShadersBundleName = DefaultBundlePackRule.CreateShadersPackRuleResult().GetBundleName(package, false)
        };
        if (!new ScriptableBuildPipeline().Run(options, true).Success)
            throw new InvalidOperationException("资源包构建失败。");
        AssetDatabase.Refresh();
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        const string path = "Assets/PackageCheck.unity";
        if (!EditorSceneManager.SaveScene(scene, path))
            throw new InvalidOperationException("测试场景保存失败。");
        var report = BuildPipeline.BuildPlayer(new[] { path }, "Build/PackageCheck.exe",
            BuildTarget.StandaloneWindows64, BuildOptions.None);
        if (report.summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException(report.summary.result.ToString());
        EditorApplication.EnterPlaymode();
    }
}
