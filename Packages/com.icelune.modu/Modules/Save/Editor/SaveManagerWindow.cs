using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Modu.Save.Editor
{
    /// <summary>按账号、槽位和键查看及编辑本地存档。</summary>
    public sealed class SaveManagerWindow : EditorWindow
    {
        private readonly List<string> _paths = new();
        private readonly List<string> _titles = new();
        [SerializeField] private string _root;
        [SerializeField] private int _corruptLimit = FileSaveStorage.DEFAULT_CORRUPT_LIMIT;
        private SaveDocument _document;
        private int _index;
        private string _status;
        private Vector2 _scroll;

        // 与其他框架统一菜单位置。
        [MenuItem("Modu/Save/存档管理器")]
        private static void Open() => GetWindow<SaveManagerWindow>("存档管理器");

        // 默认定位 SaveService 存档，可另选自定义目录。
        private void OnEnable()
        {
            minSize = new Vector2(490, 350);
            if (string.IsNullOrEmpty(_root))
                _root = Path.Combine(Application.persistentDataPath, "Saves");
            Refresh();
        }

        // 只扫描文件存储规定的账号和槽位两级目录。
        private void Refresh()
        {
            var previous = _paths.Count > _index ? _paths[_index] : null;
            _paths.Clear();
            _titles.Clear();
            _document = null;
            _index = 0;
            try
            {
                if (Directory.Exists(_root))
                    foreach (var account in Directory.GetDirectories(_root))
                    {
                        if (IsLink(account))
                            continue;
                        foreach (var slot in Directory.GetDirectories(account))
                        {
                            if (IsLink(slot))
                                continue;
                            var paths = new SortedSet<string>(StringComparer.Ordinal);
                            foreach (var file in Directory.GetFiles(slot, "*.sav*"))
                            {
                                if (file.EndsWith(".sav", StringComparison.Ordinal))
                                    paths.Add(file);
                                else if (file.EndsWith(".sav.bak", StringComparison.Ordinal))
                                    paths.Add(file.Substring(0, file.Length - 4));
                            }
                            foreach (var path in paths)
                            {
                                if (IsLink(path) || IsLink(path + ".bak") || IsLink(path + ".tmp"))
                                    continue;
                                _paths.Add(path);
                                _titles.Add($"{Decode(account)}  ·  {Decode(slot)}  ·  {Decode(Path.GetFileNameWithoutExtension(path))}");
                            }
                        }
                    }
                _index = Math.Max(0, _paths.IndexOf(previous));
                if (_paths.Count == 0)
                    _status = "未找到存档。先运行远航日志并保存，或选择包含账号目录的存档根目录。";
                else
                    Read(false);
            }
            catch (Exception error)
            {
                _status = error.Message;
            }
        }

        // 忽略目录链接和文件链接。
        private static bool IsLink(string path) => (File.Exists(path) || Directory.Exists(path)) &&
                                                  (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

        // 将文件存储中的十六进制路径段还原成业务名称。
        private static string Decode(string path)
        {
            var name = Path.GetFileName(path);
            if (name.Length % 2 != 0)
                return name;
            try
            {
                var bytes = new byte[name.Length / 2];
                for (var i = 0; i < bytes.Length; i++)
                    bytes[i] = Convert.ToByte(name.Substring(i * 2, 2), 16);
                return Encoding.UTF8.GetString(bytes);
            }
            catch (FormatException)
            {
                return name;
            }
        }

        // 加载时不执行自动修复，只有用户显式提交才写入。
        private void Read(bool backup)
        {
            _document = null;
            _scroll = Vector2.zero;
            try
            {
                var path = _paths[_index];
                _document = new SaveDocument(path, backup);
                var info = new FileInfo(backup ? path + ".bak" : path);
                _status = $"{(backup ? "备份" : "正式")}  ·  {_document.Type}  ·  版本 {_document.Revision}\n" +
                          $"{info.Length} 字节    {info.LastWriteTime:yyyy-MM-dd HH:mm:ss}";
            }
            catch (Exception error)
            {
                _status = error.Message;
            }
        }

        // 确认切换时丢弃尚未写入的修改。
        private bool CanLeave() => !hasUnsavedChanges ||
            EditorUtility.DisplayDialog("放弃修改", "尚有未写入的字段，确认放弃？", "放弃", "取消");

        /// <summary>关闭窗口时 Unity 会询问是否提交未保存的修改。</summary>
        public override void SaveChanges()
        {
            if (_document == null)
                return;
            try
            {
                _document.CorruptLimit = _corruptLimit;
                _document.Commit();
                base.SaveChanges();
                Read(false);
            }
            catch (Exception error)
            {
                _status = error.Message;
                Debug.LogWarning(error.Message);
            }
        }

        // 切换来源后中断当前绘制，避免控件树在一次布局中变化。
        private void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("选择根目录", EditorStyles.toolbarButton) && CanLeave())
                {
                    var path = EditorUtility.OpenFolderPanel("选择存档根目录", _root, string.Empty);
                    if (!string.IsNullOrEmpty(path))
                    {
                        _root = path;
                        hasUnsavedChanges = false;
                        Refresh();
                    }
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button("刷新", EditorStyles.toolbarButton) && CanLeave())
                {
                    hasUnsavedChanges = false;
                    Refresh();
                    GUIUtility.ExitGUI();
                }
                using var disabled = new EditorGUI.DisabledScope(!Directory.Exists(_root));
                if (GUILayout.Button("打开目录", EditorStyles.toolbarButton))
                    EditorUtility.RevealInFinder(_root);
            }
            EditorGUILayout.SelectableLabel(_root, GUILayout.Height(20));
            if (_paths.Count > 0)
            {
                var selected = EditorGUILayout.Popup("账号 · 槽位 · 键", _index, _titles.ToArray());
                if (selected != _index && CanLeave())
                {
                    _index = selected;
                    hasUnsavedChanges = false;
                    Read(false);
                    GUIUtility.ExitGUI();
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    var primary = GUILayout.Button("读取正式存档");
                    var backup = GUILayout.Button("查看上一版备份");
                    if ((primary || backup) && CanLeave())
                    {
                        hasUnsavedChanges = false;
                        Read(backup);
                        GUIUtility.ExitGUI();
                    }
                }
            }
            EditorGUILayout.HelpBox(_status, _document == null ? MessageType.Warning : MessageType.Info);
            if (_document == null)
                return;
            if (_document.RestoreBlockedReason != null)
                EditorGUILayout.HelpBox(_document.RestoreBlockedReason, MessageType.Warning);
            var locked = EditorApplication.isPlayingOrWillChangePlaymode;
            if (locked)
                EditorGUILayout.HelpBox("运行期间只读。请刷新查看最近写入的文件。", MessageType.Info);
            using (var scroll = new EditorGUILayout.ScrollViewScope(_scroll))
            {
                _scroll = scroll.scrollPosition;
                using var disabled = new EditorGUI.DisabledScope(locked || _document.Backup);
                EditorGUI.BeginChangeCheck();
                _document.Editor.Draw();
                if (EditorGUI.EndChangeCheck() && !locked && !_document.Backup)
                {
                    hasUnsavedChanges = true;
                    saveChangesMessage = "是否写入当前存档修改？";
                }
            }
            if (_document.Backup)
                _corruptLimit = Math.Max(0, EditorGUILayout.IntField("保留隔离原件数量", _corruptLimit));
            var blocked = _document.Backup ? _document.RestoreBlockedReason != null : !hasUnsavedChanges;
            using (new EditorGUI.DisabledScope(locked || blocked))
            {
                var action = _document.Backup ? "用此备份恢复正式存档" : "写入修改并备份原件";
                if (GUILayout.Button(action, GUILayout.Height(32)) &&
                    EditorUtility.DisplayDialog("确认写入", action + "？", "继续", "取消"))
                {
                    SaveChanges();
                    GUIUtility.ExitGUI();
                }
            }
        }
    }
}
