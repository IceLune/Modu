using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Modu.Audio.Editor
{
    // 只修改勾选的字段，整批操作共用一次序列化提交。
    internal sealed class AudioBatchEditor
    {
        private readonly HashSet<string> _selected = new();
        private readonly HashSet<string> _fields = new();
        private readonly AudioCue _values = new();
        private Vector2 _scroll;

        internal bool Enabled { get; private set; }

        // 切换库或离开批量模式后丢弃待应用的选择。
        internal void Reset(bool enabled)
        {
            Enabled = enabled;
            _selected.Clear();
            _fields.Clear();
        }

        // 仅允许具有唯一稳定标识的条目参与批改。
        internal void DrawSelection(SerializedProperty entries, List<int> visible)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            if (GUILayout.Button("全选筛选结果"))
            {
                _selected.Clear();
                foreach (var index in visible)
                    _selected.Add(Key(entries.GetArrayElementAtIndex(index)));
            }
            if (GUILayout.Button("清空选择"))
                _selected.Clear();
        }

        // 通过稳定标识记录勾选，避免排序后误改其他声音。
        internal void DrawRow(SerializedProperty entry, string title)
        {
            var key = Key(entry);
            var selected = _selected.Contains(key);
            if (EditorGUILayout.ToggleLeft(title, selected, GUILayout.Height(24)) == selected)
                return;
            if (selected)
                _selected.Remove(key);
            else
                _selected.Add(key);
        }

        // 数组变动后排除已经删除或不可见的条目。
        internal void Draw(SerializedProperty entries, List<int> visible)
        {
            var keys = new HashSet<string>();
            foreach (var index in visible)
                keys.Add(Key(entries.GetArrayElementAtIndex(index)));
            _selected.IntersectWith(keys);
            EditorGUILayout.LabelField($"批量编辑    已选 {_selected.Count} / {visible.Count}", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("只修改勾选的字段。变更搜索或分组会清空条目选择。", MessageType.Info);
            using (var scroll = new EditorGUILayout.ScrollViewScope(_scroll))
            {
                _scroll = scroll.scrollPosition;
                if (Field(nameof(AudioCue.Bus), "分组"))
                    _values.Bus = (AudioBus)EditorGUILayout.EnumPopup(_values.Bus);
                if (Field(nameof(AudioCue.Volume), "音量"))
                    _values.Volume = EditorGUILayout.Slider(_values.Volume, 0, 1);
                if (Field(nameof(AudioCue.Loop), "循环"))
                    _values.Loop = EditorGUILayout.Toggle("启用循环", _values.Loop);
                if (Field(nameof(AudioCue.Priority), "优先级"))
                    _values.Priority = EditorGUILayout.IntSlider(_values.Priority, 0, 255);
                if (Field(nameof(AudioCue.Limit), "同名上限（0 不限）"))
                    _values.Limit = Mathf.Max(0, EditorGUILayout.IntField(_values.Limit));
                if (Field(nameof(AudioCue.Cooldown), "冷却秒数"))
                    _values.Cooldown = Mathf.Max(0, EditorGUILayout.FloatField(_values.Cooldown));
                if (Field(nameof(AudioCue.Fade), "淡入 / 换曲秒数"))
                    _values.Fade = Mathf.Max(0, EditorGUILayout.FloatField(_values.Fade));
                if (Field(nameof(AudioCue.FadeOut), "末尾淡出秒数"))
                    _values.FadeOut = Mathf.Max(0, EditorGUILayout.FloatField(_values.FadeOut));
            }
            using var disabled = new EditorGUI.DisabledScope(_selected.Count == 0 || _fields.Count == 0);
            if (!GUILayout.Button($"应用至 {_selected.Count} 条声音  ·  {_fields.Count} 个字段", GUILayout.Height(30)))
                return;
            Undo.SetCurrentGroupName("批量修改音频库");
            Apply(entries, _selected, _fields, _values);
            entries.serializedObject.ApplyModifiedProperties();
            Reset(true);
            GUIUtility.ExitGUI();
        }

        // 切换时重新布局，保持 IMGUI 控件数量一致。
        private bool Field(string field, string label)
        {
            var enabled = _fields.Contains(field);
            if (EditorGUILayout.ToggleLeft(label, enabled, EditorStyles.boldLabel) != enabled)
            {
                if (enabled)
                    _fields.Remove(field);
                else
                    _fields.Add(field);
                GUIUtility.ExitGUI();
            }
            return enabled;
        }

        // 旧库或复制出的重复标识需要先在普通模式修复。
        internal static bool HasUniqueKeys(SerializedProperty entries)
        {
            var seen = new HashSet<string>();
            for (var i = 0; i < entries.arraySize; i++)
            {
                var key = Key(entries.GetArrayElementAtIndex(i));
                if (string.IsNullOrWhiteSpace(key) || !seen.Add(key))
                    return false;
            }
            return true;
        }

        // 只写入白名单中的配置，保留名称、素材和稳定标识。
        internal static void Apply(SerializedProperty entries, HashSet<string> selected,
            HashSet<string> fields, AudioCue values)
        {
            if (!HasUniqueKeys(entries))
                return;
            for (var i = 0; i < entries.arraySize; i++)
            {
                var entry = entries.GetArrayElementAtIndex(i);
                if (!selected.Contains(Key(entry)))
                    continue;
                foreach (var field in fields)
                {
                    switch (field)
                    {
                        case nameof(AudioCue.Bus): entry.FindPropertyRelative(field).intValue = (int)values.Bus; break;
                        case nameof(AudioCue.Volume): entry.FindPropertyRelative(field).floatValue = values.Volume; break;
                        case nameof(AudioCue.Loop): entry.FindPropertyRelative(field).boolValue = values.Loop; break;
                        case nameof(AudioCue.Priority): entry.FindPropertyRelative(field).intValue = values.Priority; break;
                        case nameof(AudioCue.Limit): entry.FindPropertyRelative(field).intValue = values.Limit; break;
                        case nameof(AudioCue.Cooldown): entry.FindPropertyRelative(field).floatValue = values.Cooldown; break;
                        case nameof(AudioCue.Fade): entry.FindPropertyRelative(field).floatValue = values.Fade; break;
                        case nameof(AudioCue.FadeOut): entry.FindPropertyRelative(field).floatValue = values.FadeOut; break;
                    }
                }
            }
        }

        // 读取条目的序列化标识。
        private static string Key(SerializedProperty entry) => entry.FindPropertyRelative("_key").stringValue;
    }
}
