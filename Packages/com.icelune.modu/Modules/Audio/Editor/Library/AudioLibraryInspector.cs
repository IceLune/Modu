using System;
using UnityEditor;
using UnityEngine;

namespace Modu.Audio.Editor
{
    // 编辑音频库时直接显示错误条目。
    [CustomEditor(typeof(AudioLibrary))]
    internal sealed class AudioLibraryInspector : UnityEditor.Editor
    {
        /// <summary>保留原生序列化编辑和撤销操作。</summary>
        public override void OnInspectorGUI()
        {
            if (GUILayout.Button("打开音频库管理器"))
                AudioLibraryWindow.Open((AudioLibrary)target);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (DrawDefaultInspector())
                {
                    serializedObject.Update();
                    AudioLibraryWindow.RepairKeys(serializedObject.FindProperty("_entries"));
                    serializedObject.ApplyModifiedProperties();
                }
            }
            try
            {
                var index = ((AudioLibrary)target).CreateIndex();
                EditorGUILayout.HelpBox($"共 {index.Count} 条音频", MessageType.Info);
            }
            catch (InvalidOperationException error)
            {
                EditorGUILayout.HelpBox(error.Message, MessageType.Error);
            }
        }
    }
}
