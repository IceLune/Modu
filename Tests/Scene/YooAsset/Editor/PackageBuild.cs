using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using YooAsset;
using YooAsset.Editor;

public static class PackageBuild
{
    /// <summary>仅在隔离工程中构建真实资源包和验证程序。</summary>
    public static void Run()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        if (!EditorSceneManager.SaveScene(scene, "Assets/BundleScenes/BundleDock.unity"))
            throw new InvalidOperationException("测试场景保存失败。");
        AssetDatabase.Refresh();
        const string package = "ModuScene";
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
        SceneValidation.Run();
    }
}
