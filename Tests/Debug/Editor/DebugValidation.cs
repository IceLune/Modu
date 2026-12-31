using System;
using Modu.Diagnostics.Checks;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

internal static class DebugValidation
{
    /// <summary>在隔离工程生成示例并测试两种构建。</summary>
    public static void Run()
    {
        const string PATH = "Assets/DebugChecks.unity";
        if (!AssetDatabase.LoadAssetAtPath<SceneAsset>(PATH))
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("面板测试").AddComponent<DebugTestScope>();
            new GameObject("背景").AddComponent<Camera>().clearFlags = CameraClearFlags.SolidColor;
            if (!EditorSceneManager.SaveScene(scene, PATH))
                throw new InvalidOperationException(PATH);
        }
        EditorSceneManager.OpenScene(PATH);
        Build(PATH, "Development", BuildOptions.Development);
        Build(PATH, "Release", BuildOptions.None);
        EditorApplication.EnterPlaymode();
    }

    // 每种构建使用独立的数据目录。
    private static void Build(string path, string folder, BuildOptions options)
    {
        var report = BuildPipeline.BuildPlayer(new[] { path }, folder + "/Check.exe", BuildTarget.StandaloneWindows64, options);
        if (report.summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException(folder);
    }
}
