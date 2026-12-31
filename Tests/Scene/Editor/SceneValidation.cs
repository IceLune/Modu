using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;

internal static class SceneValidation
{
    /// <summary>只在临时工程中构建三场景验证程序。</summary>
    public static void Run()
    {
        var paths = new[] { "Assets/SceneChecks.unity", "Assets/VoyagePort.unity", "Assets/VoyageIsland.unity" };
        foreach (var path in paths)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (!EditorSceneManager.SaveScene(scene, path))
                throw new InvalidOperationException(path);
        }
        EditorBuildSettings.scenes = paths.Select(path => new EditorBuildSettingsScene(path, true)).ToArray();
        EditorSceneManager.OpenScene(paths[0], OpenSceneMode.Single);
        var report = BuildPipeline.BuildPlayer(paths, "Build/SceneCheck.exe", BuildTarget.StandaloneWindows64, BuildOptions.None);
        if (report.summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException(report.summary.result.ToString());
        EditorApplication.EnterPlaymode();
    }
}
