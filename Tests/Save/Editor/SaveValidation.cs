using System;
using System.IO;
using System.Reflection;
using Modu.Save;
using Modu.Save.Demo;
using Modu.Save.Editor;
using Google.Protobuf;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;

internal static class SaveValidation
{
    /// <summary>只在隔离工程构建示例及回归入口。</summary>
    public static void Run()
    {
        const string PATH = "Assets/SaveChecks.unity";
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        if (!EditorSceneManager.SaveScene(scene, PATH))
            throw new InvalidOperationException(PATH);
        CheckEditor();
        var report = BuildPipeline.BuildPlayer(new[] { PATH }, "Build/SaveCheck.exe",
            BuildTarget.StandaloneWindows64, BuildOptions.None);
        if (report.summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException(report.summary.result.ToString());
        EditorApplication.EnterPlaymode();
    }

    // 使用与管理器相同的工作副本和提交逻辑，不修改用户存档。
    private static void CheckEditor()
    {
        const BindingFlags INSTANCE = BindingFlags.NonPublic | BindingFlags.Instance;
        var document = typeof(SaveManagerWindow).Assembly.GetType("Modu.Save.Editor.SaveDocument");
        var envelope = typeof(SaveService).Assembly.GetType("Modu.Save.SaveEnvelope");
        var pack = envelope.GetMethod("Pack", BindingFlags.NonPublic | BindingFlags.Static);
        var path = Path.GetFullPath("Library/SaveEditor-" + Guid.NewGuid().ToString("N") + ".sav");
        var data = new VoyageData { Credits = 42 };
        data.Cargo.Add("样本");
        var original = (byte[])pack.Invoke(null, new object[]
        {
            "protobuf/" + VoyageData.Descriptor.FullName, data.ToByteArray(), 2
        });
        File.WriteAllBytes(path, original);
        var first = Open(false);
        var stale = Open(false);
        var model = Model(first);
        model.Credits = 100;
        model.Cargo.Add("燃料");
        var commit = document.GetMethod("Commit", INSTANCE);
        commit.Invoke(first, null);
        var current = Open(false);
        if (Model(current).Credits != 100 || Model(current).Cargo.Count != 2 ||
            (int)document.GetProperty("Revision", INSTANCE).GetValue(current) != 2)
            throw new InvalidOperationException("编辑未保存或版本被覆盖。");
        try
        {
            commit.Invoke(stale, null);
            throw new InvalidOperationException("过期编辑未被拦截。");
        }
        catch (TargetInvocationException error) when (error.InnerException is IOException)
        {
            // 第二个工作副本不允许覆盖第一个副本的修改。
        }
        commit.Invoke(Open(true), null);
        if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(original))
            throw new InvalidOperationException("编辑器恢复失败。");
        // 仅备份可读时允许查看，但没有主档基准时必须禁止恢复。
#if UNITY_EDITOR_WIN
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var preview = Open(true);
            if (Model(preview).Credits != 42)
                throw new InvalidOperationException("被占用的主档阻止了备份预览。");
            ExpectConflict(preview);
        }
#endif
        using (var stream = File.OpenWrite(path))
            stream.SetLength(32 * 1024 * 1024 + 1);
        var large = Open(true);
        using (var stream = File.OpenWrite(path))
            stream.WriteByte(0);
        ExpectConflict(large);
        commit.Invoke(Open(true), null);
        if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(original))
            throw new InvalidOperationException("超限主档恢复失败。");
        var changedBackup = Open(true);
        File.WriteAllBytes(path + ".bak", new byte[] { 1 });
        ExpectConflict(changedBackup);
        File.WriteAllBytes(path + ".bak", original);
        File.Delete(path);
        var missing = Open(true);
        File.WriteAllBytes(path, original);
        ExpectConflict(missing);
        File.Delete(path);
        commit.Invoke(Open(true), null);
        if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(original))
            throw new InvalidOperationException("缺失主档恢复失败。");
        UnityEngine.Debug.Log("SAVE_EDITOR_PASS");

        void ExpectConflict(object source)
        {
            try
            {
                commit.Invoke(source, null);
                throw new InvalidOperationException("恢复前的文件变化未被拦截。");
            }
            catch (TargetInvocationException error) when (error.InnerException is IOException)
            {
                // 已拒绝覆盖。
            }
        }

        object Open(bool backup) =>
            Activator.CreateInstance(document, INSTANCE, null, new object[] { path, backup }, null);

        VoyageData Model(object item)
        {
            var editor = document.GetProperty("Editor", INSTANCE).GetValue(item);
            return (VoyageData)editor.GetType().GetField("_message", INSTANCE).GetValue(editor);
        }
    }
}
