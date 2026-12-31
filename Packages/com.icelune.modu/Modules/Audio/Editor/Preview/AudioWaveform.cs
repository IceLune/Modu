using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Modu.Audio.Editor
{
    // 使用导入器生成的峰值数据，不将整段长音频解码到托管内存。
    internal sealed class AudioWaveform
    {
        private static readonly MethodInfo _read = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil")?
            .GetMethod("GetMinMaxData", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null, new[] { typeof(AudioImporter) }, null);
        private AudioClip _clip;
        private float[] _peaks;
        private int _index;
        private double _nextSeek;
        private float _cursor;
        private float _lastSeek;

        // 取多声道的最大绝对值，压缩为适合编辑窗口的宽度。
        internal static float[] Read(AudioClip clip)
        {
            var importer = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(clip)) as AudioImporter;
            if (!importer || _read?.Invoke(null, new object[] { importer }) is not float[] data || data.Length == 0)
                return Array.Empty<float>();
            var count = Mathf.Clamp(data.Length / (2 * clip.channels), 1, 1024);
            var peaks = new float[count];
            for (var i = 0; i < data.Length; i++)
            {
                var column = (int)((long)i * count / data.Length);
                peaks[column] = Mathf.Max(peaks[column], Mathf.Abs(data[i]));
            }
            return peaks;
        }

        // 多片段条目共用同一时间区间，可以切换参考波形。
        internal void Draw(SerializedProperty entry, SerializedProperty clips)
        {
            if (clips.arraySize == 0)
                return;
            if (clips.arraySize > 1)
                _index = EditorGUILayout.IntSlider("参考片段", _index + 1, 1, clips.arraySize) - 1;
            else
                _index = 0;
            var clip = clips.GetArrayElementAtIndex(_index).objectReferenceValue as AudioClip;
            if (!clip || clip.length <= 0)
                return;
            if (_clip != clip)
            {
                _clip = clip;
                _peaks = Read(clip);
            }

            var start = entry.FindPropertyRelative("StartTime");
            var end = entry.FindPropertyRelative("EndTime");
            var from = start.floatValue;
            var to = end.floatValue > 0 ? end.floatValue : clip.length;
            var playing = AudioPreview.Current == clip;
            var progress = playing ? $"   播放 {AudioPreview.Position:F2} 秒" :
                AudioPreview.Available ? "   单击或拖动试听" : string.Empty;
            EditorGUILayout.LabelField($"{clip.name}    {from:F3} – {to:F3} 秒    /    {clip.length:F3} 秒{progress}");
            var rect = GUILayoutUtility.GetRect(0, 86, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
                Paint(rect, clip.length, from, to, entry.FindPropertyRelative("Fade").floatValue,
                    entry.FindPropertyRelative("FadeOut").floatValue);
            Scrub(rect, clip, from, to);
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.MinMaxSlider(ref from, ref to, 0, clip.length);
            if (EditorGUI.EndChangeCheck())
            {
                start.floatValue = Mathf.Clamp(from, 0, clip.length - 1f / clip.frequency);
                end.floatValue = to >= clip.length ? 0 : Mathf.Max(start.floatValue + 1f / clip.frequency, to);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("恢复完整区间"))
                    start.floatValue = end.floatValue = 0;
                using var disabled = new EditorGUI.DisabledScope(!AudioPreview.Available || from >= to || to > clip.length);
                if (GUILayout.Button("试听选区"))
                    AudioPreview.PlayRange(clip, from, to);
            }
        }

        // 将鼠标位置限制到保留区间，右侧留出最后一个有效采样点。
        internal static float SeekTime(float ratio, AudioClip clip, float from, float to) =>
            Mathf.Clamp(ratio * clip.length, from, Mathf.Max(from, to - 1f / clip.frequency));

        // 只接管波形区域的左键，拖动时限制重新启动预览的频率。
        private void Scrub(Rect rect, AudioClip clip, float from, float to)
        {
            var id = GUIUtility.GetControlID(FocusType.Passive, rect);
            var input = Event.current;
            var dragging = GUIUtility.hotControl == id;
            var enabled = GUI.enabled && AudioPreview.Available && from >= 0 && from < to && to <= clip.length;
            if (enabled)
                EditorGUIUtility.AddCursorRect(rect, MouseCursor.SlideArrow);
            var down = input.type == EventType.MouseDown && input.button == 0 && rect.Contains(input.mousePosition);
            if (enabled && down)
            {
                GUIUtility.hotControl = id;
                dragging = true;
            }
            if (dragging && (!enabled || input.type == EventType.Ignore))
            {
                GUIUtility.hotControl = 0;
                return;
            }
            if (dragging && (down || input.type is EventType.MouseDrag or EventType.MouseUp))
            {
                _cursor = SeekTime((input.mousePosition.x - rect.x) / rect.width, clip, from, to);
                var released = input.type == EventType.MouseUp;
                if (down || (_cursor != _lastSeek && (released || EditorApplication.timeSinceStartup >= _nextSeek)))
                {
                    AudioPreview.PlayRange(clip, _cursor, to);
                    _lastSeek = _cursor;
                    _nextSeek = EditorApplication.timeSinceStartup + 0.06;
                }
                if (released)
                    GUIUtility.hotControl = 0;
                input.Use();
            }
            if (input.type != EventType.Repaint || (!dragging && AudioPreview.Current != clip))
                return;
            var time = dragging ? _cursor : AudioPreview.Position;
            var x = Mathf.Clamp(rect.x + rect.width * time / clip.length, rect.x, rect.xMax - 2);
            EditorGUI.DrawRect(new Rect(x, rect.y, 2, rect.height), Color.white);
            EditorGUI.DrawRect(new Rect(x - 2, rect.y, 6, 5), Color.white);
        }

        // 青色为保留区域，金线标出淡入淡出范围。
        private void Paint(Rect rect, float length, float from, float to, float fade, float tail)
        {
            EditorGUI.DrawRect(rect, new Color(0.07f, 0.10f, 0.14f));
            if (_peaks.Length == 0)
            {
                GUI.Label(rect, "未取得导入器波形，可直接编辑时间范围。", EditorStyles.centeredGreyMiniLabel);
                return;
            }
            var width = rect.width / _peaks.Length;
            for (var i = 0; i < _peaks.Length; i++)
            {
                var time = length * i / _peaks.Length;
                var height = Mathf.Clamp(_peaks[i] * rect.height, 1, rect.height);
                var x = rect.x + width * i;
                var active = time >= from && time <= to;
                var color = active ? new Color(0.20f, 0.80f, 0.76f) : Color.gray;
                EditorGUI.DrawRect(new Rect(x, rect.center.y - height / 2, Mathf.Max(1, width), height), color);
                if (!active)
                    continue;
                var gain = fade > 0 ? Mathf.Clamp01((time - from) / fade) : 1;
                if (tail > 0)
                    gain *= Mathf.Clamp01((to - time) / tail);
                EditorGUI.DrawRect(new Rect(x, rect.yMax - 2 - gain * (rect.height - 4), Mathf.Max(1, width), 2),
                    new Color(1, 0.75f, 0.3f));
            }
        }
    }
}
