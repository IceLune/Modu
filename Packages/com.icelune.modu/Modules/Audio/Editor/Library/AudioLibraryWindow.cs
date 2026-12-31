using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Modu.Audio.Editor
{
    /// <summary>编辑音频库，支持分组搜索、拖入片段与逐条试听。</summary>
    public sealed class AudioLibraryWindow : EditorWindow
    {
        private static readonly string[] _groups = { "全部", "音效", "音乐", "语音" };

        [SerializeField] private AudioLibrary _library;
        [SerializeField] private int _selected;
        private string _query = string.Empty;
        private int _filter;
        private Vector2 _listScroll;
        private Vector2 _detailScroll;
        private readonly AudioWaveform _waveform = new();
        private readonly AudioBatchEditor _batch = new();
        private readonly List<int> _visible = new();
        private double _nextRepaint;

        #region 窗口生命周期

        // 优先使用当前选中的音频库。
        [MenuItem("Modu/Audio/音频库管理器")]
        private static void ShowLibrary()
        {
            var window = GetWindow<AudioLibraryWindow>("音频库管理器");
            if (Selection.activeObject is AudioLibrary library)
                window.SelectLibrary(library);
            else if (!window._library)
            {
                var assets = AssetDatabase.FindAssets("t:AudioLibrary");
                if (assets.Length == 1)
                    window.SelectLibrary(AssetDatabase.LoadAssetAtPath<AudioLibrary>(AssetDatabase.GUIDToAssetPath(assets[0])));
            }
        }

        // 从 Inspector 跳转到指定声音。
        internal static void Open(AudioLibrary library, string key = null)
        {
            var window = GetWindow<AudioLibraryWindow>("音频库管理器");
            window.SelectLibrary(library);
            if (string.IsNullOrEmpty(key))
                return;
            using var data = new SerializedObject(library);
            var entries = data.FindProperty("_entries");
            for (var i = 0; i < entries.arraySize; i++)
                if (entries.GetArrayElementAtIndex(i).FindPropertyRelative("_key").stringValue == key)
                {
                    window._selected = i;
                    window._listScroll.y = i * 26;
                    break;
                }
        }

        // 切换库时重置筛选与试听。
        private void SelectLibrary(AudioLibrary library)
        {
            AudioPreview.Stop();
            _library = library;
            _batch.Reset(false);
            _selected = _filter = 0;
            _query = string.Empty;
            _listScroll = _detailScroll = Vector2.zero;
        }

        // 确保详情区域有足够宽度。
        private void OnEnable()
        {
            minSize = new Vector2(680, 400);
            Undo.undoRedoPerformed += Repaint;
        }

        // 关闭窗口后不保留播放状态。
        private void OnDisable()
        {
            Undo.undoRedoPerformed -= Repaint;
            AudioPreview.Stop();
        }

        // 试听自然结束时同步按钮文字。
        private void OnInspectorUpdate() => Repaint();

        // 只在试听期间提高刷新频率。
        private void Update()
        {
            if (!AudioPreview.Current || EditorApplication.timeSinceStartup < _nextRepaint)
                return;
            _nextRepaint = EditorApplication.timeSinceStartup + 1d / 30;
            Repaint();
        }

        #endregion

        #region 编辑界面

        // 播放期间保持库配置只读。
        private void OnGUI()
        {
            using var locked = new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode);
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                var asset = (AudioLibrary)EditorGUILayout.ObjectField(_library, typeof(AudioLibrary), false);
                if (asset != _library)
                {
                    SelectLibrary(asset);
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button("新建库", EditorStyles.toolbarButton, GUILayout.Width(65)))
                {
                    var path = EditorUtility.SaveFilePanelInProject("新建音频库", "AudioLibrary", "asset", "选择保存位置");
                    if (!string.IsNullOrEmpty(path))
                    {
                        var library = CreateInstance<AudioLibrary>();
                        AssetDatabase.CreateAsset(library, AssetDatabase.GenerateUniqueAssetPath(path));
                        SelectLibrary(library);
                    }
                    GUIUtility.ExitGUI();
                }
                using (new EditorGUI.DisabledScope(!_library))
                    if (GUILayout.Button(_batch.Enabled ? "退出批量" : "批量编辑", EditorStyles.toolbarButton, GUILayout.Width(80)))
                    {
                        AudioPreview.Stop();
                        GUI.FocusControl(null);
                        _batch.Reset(!_batch.Enabled);
                        GUIUtility.ExitGUI();
                    }
                using (new EditorGUI.DisabledScope(!AudioPreview.Current))
                    if (GUILayout.Button("停止试听", EditorStyles.toolbarButton, GUILayout.Width(80)))
                        AudioPreview.Stop();
            }
            if (!_library)
            {
                EditorGUILayout.HelpBox("拖入已有音频库，或点击右上角新建库。", MessageType.Info);
                return;
            }

            using var data = new SerializedObject(_library);
            var entries = data.FindProperty("_entries");
            if (_batch.Enabled && !AudioBatchEditor.HasUniqueKeys(entries))
            {
                EditorGUILayout.HelpBox("请退出批量模式，先点击「补齐 / 修复标识」。", MessageType.Warning);
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(250)))
                    DrawList(entries);
                using (new EditorGUILayout.VerticalScope())
                {
                    if (_batch.Enabled)
                        _batch.Draw(entries, _visible);
                    else
                        DrawDetail(entries);
                }
            }
            if (data.ApplyModifiedProperties())
            {
                Repaint();
                GUIUtility.ExitGUI();
            }
            try
            {
                _library.CreateIndex();
            }
            catch (InvalidOperationException error)
            {
                EditorGUILayout.HelpBox(error.Message, MessageType.Error);
            }
        }

        // 搜索条目名称、外部地址和本地片段名。
        private void DrawList(SerializedProperty entries)
        {
            EditorGUI.BeginChangeCheck();
            _query = EditorGUILayout.TextField(_query, EditorStyles.toolbarSearchField);
            _filter = GUILayout.Toolbar(_filter, _groups);
            if (EditorGUI.EndChangeCheck())
            {
                _listScroll = Vector2.zero;
                _batch.Reset(_batch.Enabled);
                GUIUtility.ExitGUI();
            }
            _visible.Clear();
            for (var i = 0; i < entries.arraySize; i++)
            {
                var entry = entries.GetArrayElementAtIndex(i);
                var bus = entry.FindPropertyRelative("Bus").intValue;
                if ((_filter == 0 || bus == _filter - 1) && Matches(entry))
                    _visible.Add(i);
            }
            if (_batch.Enabled)
                _batch.DrawSelection(entries, _visible);
            else
                DrawImport(entries);
            using var scroll = new EditorGUILayout.ScrollViewScope(_listScroll);
            _listScroll = scroll.scrollPosition;
            foreach (var i in _visible)
            {
                var entry = entries.GetArrayElementAtIndex(i);
                var bus = entry.FindPropertyRelative("Bus").intValue;
                var id = entry.FindPropertyRelative("Id").stringValue;
                var title = $"{_groups[bus + 1]}    {id}";
                if (_batch.Enabled)
                    _batch.DrawRow(entry, title);
                else if (GUILayout.Toggle(i == _selected, title, "Button", GUILayout.Height(24)) && i != _selected)
                {
                    AudioPreview.Stop();
                    GUI.FocusControl(null);
                    _selected = i;
                    _detailScroll = Vector2.zero;
                    GUIUtility.ExitGUI();
                }
            }
        }

        // 批量模式中不允许增删条目。
        private void DrawImport(SerializedProperty entries)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("新增条目"))
                {
                    Add(entries, null);
                    entries.serializedObject.ApplyModifiedProperties();
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button("补齐 / 修复标识"))
                {
                    RepairKeys(entries);
                    entries.serializedObject.ApplyModifiedProperties();
                    GUIUtility.ExitGUI();
                }
            }

            var area = GUILayoutUtility.GetRect(0, 42, GUILayout.ExpandWidth(true));
            GUI.Box(area, "拖入音频片段，每个创建一条");
            var input = Event.current;
            if (area.Contains(input.mousePosition) && input.type is EventType.DragUpdated or EventType.DragPerform)
            {
                DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                if (input.type == EventType.DragPerform)
                {
                    DragAndDrop.AcceptDrag();
                    foreach (var asset in DragAndDrop.objectReferences)
                        if (asset is AudioClip clip)
                            Add(entries, clip);
                    entries.serializedObject.ApplyModifiedProperties();
                    GUIUtility.ExitGUI();
                }
                input.Use();
            }
        }

        // 同一个条目内的多个片段可以分别试听。
        private void DrawDetail(SerializedProperty entries)
        {
            if (entries.arraySize == 0)
            {
                EditorGUILayout.HelpBox("点击新增条目，或把 Project 中的 AudioClip 拖到左侧。", MessageType.Info);
                return;
            }
            _selected = Mathf.Clamp(_selected, 0, entries.arraySize - 1);
            var entry = entries.GetArrayElementAtIndex(_selected);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField($"条目 {_selected + 1} / {entries.arraySize}", EditorStyles.boldLabel);
                if (GUILayout.Button("删除", GUILayout.Width(60)) &&
                    EditorUtility.DisplayDialog("删除音频条目", $"删除「{entry.FindPropertyRelative("Id").stringValue}」后，相关引用将失效。", "删除", "取消"))
                {
                    AudioPreview.Stop();
                    entries.DeleteArrayElementAtIndex(_selected);
                    entries.serializedObject.ApplyModifiedProperties();
                    GUIUtility.ExitGUI();
                }
            }
            using var scroll = new EditorGUILayout.ScrollViewScope(_detailScroll);
            _detailScroll = scroll.scrollPosition;
            if (string.IsNullOrEmpty(entry.FindPropertyRelative("_key").stringValue))
                EditorGUILayout.HelpBox("此条目还没有稳定标识。请点击左侧「补齐 / 修复标识」。", MessageType.Warning);
            Field("Id", "名称");
            Field("Bus", "分组");
            Field("Clips", "本地片段");
            Field("Addresses", "外部地址");
            var clips = entry.FindPropertyRelative("Clips");
            _waveform.Draw(entry, clips);
            Field("StartTime", "起点秒数");
            Field("EndTime", "终点（0 为末尾）");
            Field("Fade", "淡入 / 换曲秒数");
            Field("FadeOut", "末尾淡出秒数");
            if (!AudioPreview.Available)
                EditorGUILayout.HelpBox("当前 Unity 版本不支持编辑器试听。", MessageType.Warning);
            for (var i = 0; i < clips.arraySize; i++)
            {
                var clip = clips.GetArrayElementAtIndex(i).objectReferenceValue as AudioClip;
                if (!clip)
                    continue;
                using var disabled = new EditorGUI.DisabledScope(!AudioPreview.Available);
                var playing = AudioPreview.Current == clip;
                if (GUILayout.Button($"{(playing ? "停止" : "试听")}    {clip.name}    {clip.length:F2} 秒"))
                {
                    if (playing)
                        AudioPreview.Stop();
                    else
                        AudioPreview.Play(clip);
                }
            }
            Field("Order", "片段顺序");
            Field("Output", "混音器输出");
            Field("Volume", "音量");
            Field("Loop", "循环");
            Field("Priority", "优先级（越小越高）");
            Field("Limit", "同名上限（0 不限）");
            Field("Cooldown", "冷却秒数");

            // 使用 Unity 序列化属性保留撤销和重做。
            void Field(string name, string title) =>
                EditorGUILayout.PropertyField(entry.FindPropertyRelative(name), new GUIContent(title), true);
        }

        #endregion

        #region 条目操作

        // 新增数组元素时清除 Unity 从上一项复制来的配置。
        private void Add(SerializedProperty entries, AudioClip clip)
        {
            var id = clip ? clip.name : "新声音";
            var names = new HashSet<string>();
            for (var i = 0; i < entries.arraySize; i++)
                names.Add(entries.GetArrayElementAtIndex(i).FindPropertyRelative("Id").stringValue);
            var name = id;
            for (var n = 2; names.Contains(name); n++)
                name = $"{id}_{n}";
            _selected = entries.arraySize;
            entries.arraySize++;
            var entry = entries.GetArrayElementAtIndex(_selected);
            entry.FindPropertyRelative("_key").stringValue = Guid.NewGuid().ToString("N");
            entry.FindPropertyRelative("Id").stringValue = name;
            var bus = (AudioBus)Math.Max(0, _filter - 1);
            entry.FindPropertyRelative("Bus").intValue = (int)bus;
            entry.FindPropertyRelative("Order").intValue = 0;
            entry.FindPropertyRelative("Output").objectReferenceValue = null;
            entry.FindPropertyRelative("Loop").boolValue = bus == AudioBus.Music;
            entry.FindPropertyRelative("Volume").floatValue = 1;
            entry.FindPropertyRelative("Priority").intValue = bus == AudioBus.Music ? 16 : 128;
            entry.FindPropertyRelative("Limit").intValue = 0;
            entry.FindPropertyRelative("Cooldown").floatValue = 0;
            entry.FindPropertyRelative("Fade").floatValue = 0;
            entry.FindPropertyRelative("StartTime").floatValue = 0;
            entry.FindPropertyRelative("EndTime").floatValue = 0;
            entry.FindPropertyRelative("FadeOut").floatValue = 0;
            entry.FindPropertyRelative("Addresses").ClearArray();
            var clips = entry.FindPropertyRelative("Clips");
            clips.arraySize = clip ? 1 : 0;
            if (clip)
                clips.GetArrayElementAtIndex(0).objectReferenceValue = clip;
            clips.isExpanded = true;
            _query = string.Empty;
            _listScroll.y = _selected * 26;
            _detailScroll = Vector2.zero;
        }

        // 保留首个有效标识，修复旧库与复制条目。
        internal static void RepairKeys(SerializedProperty entries)
        {
            var seen = new HashSet<string>();
            for (var i = 0; i < entries.arraySize; i++)
            {
                var key = entries.GetArrayElementAtIndex(i).FindPropertyRelative("_key");
                if (string.IsNullOrWhiteSpace(key.stringValue) || !seen.Add(key.stringValue))
                {
                    key.stringValue = Guid.NewGuid().ToString("N");
                    seen.Add(key.stringValue);
                }
            }
        }

        // 选择器与管理器共用分组名称。
        internal static string GroupName(AudioBus bus) => _groups[(int)bus + 1];

        // 忽略大小写匹配素材名称和地址。
        private bool Matches(SerializedProperty entry)
        {
            if (string.IsNullOrEmpty(_query) || Contains(entry.FindPropertyRelative("Id").stringValue))
                return true;
            var clips = entry.FindPropertyRelative("Clips");
            for (var i = 0; i < clips.arraySize; i++)
            {
                var clip = clips.GetArrayElementAtIndex(i).objectReferenceValue;
                if (clip && Contains(clip.name))
                    return true;
            }
            var addresses = entry.FindPropertyRelative("Addresses");
            for (var i = 0; i < addresses.arraySize; i++)
                if (Contains(addresses.GetArrayElementAtIndex(i).stringValue))
                    return true;
            return false;

            bool Contains(string text) => text.IndexOf(_query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        #endregion
    }
}
