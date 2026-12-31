using System;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;

public static class FlowValidation
{
    public static void Run()
    {
        const string path = "Assets/FlowChecks.unity";
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        if (!EditorSceneManager.SaveScene(scene, path))
            throw new InvalidOperationException(path);

        var report = BuildPipeline.BuildPlayer(new[] { path }, "Build/FlowCheck.exe",
            BuildTarget.StandaloneWindows64, BuildOptions.CleanBuildCache);
        if (report.summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException(report.summary.result.ToString());

        EditorApplication.EnterPlaymode();
    }
}
