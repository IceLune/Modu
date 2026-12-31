using System;
using System.Collections.Generic;
using System.Reflection;
using Modu.Audio;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

internal static class AudioValidation
{
    /// <summary>在隔离工程中构建并运行示例场景。</summary>
    public static void Run()
    {
        const string PATH = "Assets/AudioChecks.unity";
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var scope = new GameObject("AudioCheck").AddComponent<Modu.Audio.Checks.AudioTestScope>();
        new GameObject("Listener").AddComponent<AudioListener>();
        var library = AssetDatabase.LoadAssetAtPath<AudioLibrary>("Assets/Clips/Station.asset");
        using var data = new SerializedObject(scope);
        data.FindProperty("_audioSettings._library").objectReferenceValue = library;
        // 默认倍率为 1，测试场景需显式开启语音压低，才能验证压低和恢复过程。
        data.FindProperty("_audioSettings._voiceMusicGain").floatValue = 0.25f;
        var fields = new[] { "_dawn", "_night", "_ping", "_notice", "_radio" };
        using var libraryData = new SerializedObject(library);
        var entries = libraryData.FindProperty("_entries");
        for (var i = 0; i < fields.Length; i++)
        {
            data.FindProperty(fields[i] + "._library").objectReferenceValue = library;
            data.FindProperty(fields[i] + "._key").stringValue = entries.GetArrayElementAtIndex(i).FindPropertyRelative("_key").stringValue;
        }
        data.ApplyModifiedPropertiesWithoutUndo();
        if (!EditorSceneManager.SaveScene(scene, PATH))
            throw new InvalidOperationException(PATH);
        CheckLibrary();
        var report = BuildPipeline.BuildPlayer(new[] { PATH }, "Build/AudioCheck.exe",
            BuildTarget.StandaloneWindows64, BuildOptions.None);
        if (report.summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException(report.summary.result.ToString());
        EditorApplication.EnterPlaymode();
    }

    // 在临时副本中验证引用稳定性、失效和旧库迁移。
    private static void CheckLibrary()
    {
        var scope = Object.FindObjectOfType<Modu.Audio.Checks.AudioTestScope>();
        using var sceneData = new SerializedObject(scope);
        var source = (AudioLibrary)sceneData.FindProperty("_ping._library").objectReferenceValue;
        var index = source.CreateIndex();
        var names = new[] { "启航", "夜航", "声呐", "提示", "通讯" };
        var fields = new[] { "_dawn", "_night", "_ping", "_notice", "_radio" };
        for (var i = 0; i < names.Length; i++)
        {
            var binding = (SoundID)scope.GetType().GetField(fields[i], BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(scope);
            if (!source.TryGetCue(binding, out var entry) || entry != index[names[i]])
                throw new InvalidOperationException($"未绑定：{names[i]}");
        }
        var copy = Object.Instantiate(source);
        try
        {
            using var data = new SerializedObject(copy);
            var entries = data.FindProperty("_entries");
            var sound = copy.GetSound("启航");
            entries.GetArrayElementAtIndex(0).FindPropertyRelative("Id").stringValue = "改名";
            entries.MoveArrayElement(0, 2);
            data.ApplyModifiedPropertiesWithoutUndo();
            if (source.TryGetCue(sound, out _) || !copy.TryGetCue(sound, out var cue) || cue.Id != "改名")
                throw new InvalidOperationException("改名、移动或跨库隔离失败。");
            entries.DeleteArrayElementAtIndex(2);
            entries.GetArrayElementAtIndex(0).FindPropertyRelative("_key").stringValue = string.Empty;
            entries.arraySize++;
            var window = typeof(Modu.Audio.Editor.AudioLibraryWindow);
            const BindingFlags FLAGS = BindingFlags.Static | BindingFlags.NonPublic;
            window.GetMethod("RepairKeys", FLAGS).Invoke(null, new object[] { entries });
            entries.GetArrayElementAtIndex(entries.arraySize - 1).FindPropertyRelative("Id").stringValue = "复制";
            data.ApplyModifiedPropertiesWithoutUndo();
            copy.CreateIndex();
            if (copy.TryGetCue(sound, out _) || copy.GetSound("夜航").ToString() != "夜航")
                throw new InvalidOperationException("删除或旧库修复失败。");
            var preview = window.Assembly.GetType("Modu.Audio.Editor.AudioPreview");
            if (!(bool)preview.GetProperty("Available", FLAGS).GetValue(null))
                throw new InvalidOperationException("Unity 试听接口不可用。");
            var clip = index["启航"].Clips[0];
            var waveform = window.Assembly.GetType("Modu.Audio.Editor.AudioWaveform");
            var peaks = (float[])waveform.GetMethod("Read", FLAGS).Invoke(null, new object[] { clip });
            if (peaks.Length == 0 || !Array.Exists(peaks, peak => peak > 0))
                throw new InvalidOperationException("未读取到有效波形。");
            var seek = waveform.GetMethod("SeekTime", FLAGS);
            var left = (float)seek.Invoke(null, new object[] { -1f, clip, 0.2f, 0.5f });
            var right = (float)seek.Invoke(null, new object[] { 2f, clip, 0.2f, 0.5f });
            if (left != 0.2f || right >= 0.5f || right < 0.49f)
                throw new InvalidOperationException("波形定位超过选区。");
            preview.GetMethod("PlayRange", FLAGS).Invoke(null, new object[] { clip, 0.2f, 0.5f });
            var position = (float)preview.GetProperty("Position", FLAGS).GetValue(null);
            if (position < 0.2f || position > 0.5f)
                throw new InvalidOperationException("播放指针超出区间。");
            var batch = window.Assembly.GetType("Modu.Audio.Editor.AudioBatchEditor");
            var selection = new HashSet<string>();
            for (var i = 0; i < 2; i++)
                selection.Add(entries.GetArrayElementAtIndex(i).FindPropertyRelative("_key").stringValue);
            var fieldsToEdit = new HashSet<string> { "Volume", "Limit" };
            var values = new AudioCue { Volume = 0.35f, Limit = 7, Priority = 99 };
            Undo.IncrementCurrentGroup();
            batch.GetMethod("Apply", FLAGS).Invoke(null, new object[] { entries, selection, fieldsToEdit, values });
            data.ApplyModifiedProperties();
            var changed = copy.CreateIndex();
            if (changed["夜航"].Volume != 0.35f || changed["声呐"].Limit != 7 ||
                changed["夜航"].Priority != 16 || changed["提示"].Volume != 1)
                throw new InvalidOperationException("批量修改范围错误。");
            Undo.FlushUndoRecordObjects();
            Undo.PerformUndo();
            data.Update();
            if (copy.CreateIndex()["夜航"].Volume != 1 || copy.CreateIndex()["声呐"].Limit != 2)
                throw new InvalidOperationException("批量修改撤销失败。");
            Debug.Log("AUDIO_EDITOR_PASS");
            var manager = ScriptableObject.CreateInstance<Modu.Audio.Editor.AudioLibraryWindow>();
            try
            {
                var add = window.GetMethod("Add", BindingFlags.Instance | BindingFlags.NonPublic);
                var count = entries.arraySize;
                for (var i = 0; i < 2; i++)
                    add.Invoke(manager, new object[] { entries, clip });
                data.ApplyModifiedPropertiesWithoutUndo();
                var imported = copy.CreateIndex();
                if (imported.Count != count + 2 || imported[clip.name + "_2"].Clips[0] != clip ||
                    copy.GetSound(clip.name).Equals(copy.GetSound(clip.name + "_2")))
                    throw new InvalidOperationException("同名素材导入失败。");
                preview.GetMethod("Play", FLAGS).Invoke(null, new object[] { clip });
                if ((AudioClip)preview.GetProperty("Current", FLAGS).GetValue(null) != clip)
                    throw new InvalidOperationException("未启动试听。");
            }
            finally
            {
                Object.DestroyImmediate(manager);
            }
            if ((AudioClip)preview.GetProperty("Current", FLAGS).GetValue(null))
                throw new InvalidOperationException("关闭窗口后未清理试听。");
            Debug.Log("AUDIO_LIBRARY_PASS");
        }
        finally
        {
            Object.DestroyImmediate(copy);
        }
    }
}
