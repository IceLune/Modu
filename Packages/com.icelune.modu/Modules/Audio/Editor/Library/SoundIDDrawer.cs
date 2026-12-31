using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Modu.Audio.Editor
{
    // 第一行选择库，第二行按分组选择声音。
    [CustomPropertyDrawer(typeof(SoundID))]
    internal sealed class SoundIDDrawer : PropertyDrawer
    {
        /// <inheritdoc/>
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) =>
            EditorGUIUtility.singleLineHeight * 2 + EditorGUIUtility.standardVerticalSpacing;

        /// <inheritdoc/>
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            using var scope = new EditorGUI.PropertyScope(position, label, property);
            var asset = property.FindPropertyRelative("_library");
            var key = property.FindPropertyRelative("_key");
            position.height = EditorGUIUtility.singleLineHeight;
            var row = EditorGUI.PrefixLabel(position, scope.content);
            var indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            try
            {
                EditorGUI.BeginChangeCheck();
                EditorGUI.PropertyField(row, asset, GUIContent.none);
                if (EditorGUI.EndChangeCheck())
                    key.stringValue = string.Empty;
                row.y += row.height + EditorGUIUtility.standardVerticalSpacing;
                var library = asset.objectReferenceValue as AudioLibrary;
                if (!library || asset.hasMultipleDifferentValues)
                {
                    EditorGUI.LabelField(row, "请先选择同一音频库", EditorStyles.miniLabel);
                    return;
                }

                AudioClip clip = null;
                using var data = new SerializedObject(library);
                var entries = data.FindProperty("_entries");
                var names = new List<string> { "无" };
                var keys = new List<string> { string.Empty };
                for (var i = 0; i < entries.arraySize; i++)
                {
                    var entry = entries.GetArrayElementAtIndex(i);
                    var id = entry.FindPropertyRelative("Id").stringValue;
                    var value = entry.FindPropertyRelative("_key").stringValue;
                    if (string.IsNullOrEmpty(value) || string.IsNullOrWhiteSpace(id))
                        continue;
                    var bus = (AudioBus)entry.FindPropertyRelative("Bus").intValue;
                    names.Add($"{AudioLibraryWindow.GroupName(bus)}/{id}");
                    keys.Add(value);
                    if (value != key.stringValue)
                        continue;
                    var clips = entry.FindPropertyRelative("Clips");
                    if (clips.arraySize > 0)
                        clip = clips.GetArrayElementAtIndex(0).objectReferenceValue as AudioClip;
                }

                var selected = keys.IndexOf(key.stringValue);
                if (selected < 0)
                {
                    selected = names.Count;
                    names.Add("引用已失效，请重选");
                }
                if (keys.Count == 1 && selected == 0)
                    names[0] = "请在管理器中添加或补齐标识";
                var popup = new Rect(row.x, row.y, Mathf.Max(20, row.width - 83), row.height);
                var mixed = EditorGUI.showMixedValue;
                EditorGUI.showMixedValue = key.hasMultipleDifferentValues;
                EditorGUI.BeginChangeCheck();
                var choice = EditorGUI.Popup(popup, selected, names.ToArray());
                if (EditorGUI.EndChangeCheck() && choice >= 0 && choice < keys.Count)
                    key.stringValue = keys[choice];
                EditorGUI.showMixedValue = mixed;
                using (new EditorGUI.DisabledScope(!clip || !AudioPreview.Available || key.hasMultipleDifferentValues ||
                                                   EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    var playing = clip && AudioPreview.Current == clip;
                    if (GUI.Button(new Rect(popup.xMax + 2, row.y, 40, row.height), playing ? "停止" : "试听"))
                    {
                        if (playing)
                            AudioPreview.Stop();
                        else
                            AudioPreview.Play(clip);
                    }
                }
                if (GUI.Button(new Rect(popup.xMax + 44, row.y, 39, row.height), "定位"))
                    AudioLibraryWindow.Open(library, key.stringValue);
            }
            finally
            {
                EditorGUI.indentLevel = indent;
            }
        }
    }
}
