using System;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;

public static class UIValidation
{
    /// <summary>在隔离工程中构建包含交互回归入口的验证程序。</summary>
    public static void Run()
    {
        const string path = "Assets/UIChecks.unity";
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        if (!EditorSceneManager.SaveScene(scene, path))
            throw new InvalidOperationException(path);
        var report = BuildPipeline.BuildPlayer(new[] { path }, "Build/UICheck.exe",
            BuildTarget.StandaloneWindows64, BuildOptions.None);
        if (report.summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException(report.summary.result.ToString());
        EditorApplication.EnterPlaymode();
    }
}
