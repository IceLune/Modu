using System;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;

internal static class DIValidation
{
    /// <summary>在独立工程构建 Windows 测试程序并启动播放验证。</summary>
    public static void Run()
    {
        const string PATH = "Assets/Scope.unity";
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        if (!EditorSceneManager.SaveScene(scene, PATH))
            throw new InvalidOperationException(PATH);
        var result = BuildPipeline.BuildPlayer(new[] { PATH }, "Build/Check.exe",
            BuildTarget.StandaloneWindows64, BuildOptions.Development);
        if (result.summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException("构建失败");
        EditorApplication.EnterPlaymode();
    }
}
