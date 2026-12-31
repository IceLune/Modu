using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.UIElements;

namespace Modu.Installer
{
    internal sealed class InstallerWindow : EditorWindow
    {
        private const string PRESET = "Modu.Installer.Favorites";
        private readonly HashSet<string> _selected = new();
        private DependencyChecker _plan;
        private VisualElement _list;
        private Label _notice;
        private Button _install;
        private TextField _extra;
        private string _filter = "";
        private bool _onlyMissing;

        [MenuItem("Modu/安装与依赖检查")]
        internal static void Open()
        {
            var window = GetWindow<InstallerWindow>("Modu 安装器");
            window.minSize = new Vector2(490, 390);
            window.Refresh();
        }

        internal static void RefreshOpenWindow()
        {
            foreach (var window in Resources.FindObjectsOfTypeAll<InstallerWindow>())
                window.Refresh();
        }

        private void OnEnable() => Events.registeredPackages += PackagesChanged;
        private void OnDisable() => Events.registeredPackages -= PackagesChanged;
        private void PackagesChanged(PackageRegistrationEventArgs args) => EditorApplication.delayCall += RefreshOpenWindow;

        public void CreateGUI()
        {
            _extra = null;
            var root = rootVisualElement;
            root.Clear();
            root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(
                "Packages/com.icelune.modu.installer/Editor/Installer.uss"));
            root.AddToClassList("modu");
            root.EnableInClassList("light", !EditorGUIUtility.isProSkin);
            var header = Block(root, "line", "header");
            Text(header, "M", "logo");
            Text(header, "Modu", "title");
            Text(header, "插件管理", "subtitle", "grow");
            ActionButton(header, "刷新", Refresh);
            var tools = Block(root, "line", "tools");
            var search = new UnityEditor.UIElements.ToolbarSearchField { value = _filter };
            search.AddToClassList("grow");
            search.RegisterValueChangedCallback(evt =>
            {
                _filter = evt.newValue.Trim();
                DrawList();
            });
            tools.Add(search);
            var toggle = new Toggle("仅未安装") { value = _onlyMissing };
            toggle.RegisterValueChangedCallback(evt =>
            {
                _onlyMissing = evt.newValue;
                DrawList();
            });
            tools.Add(toggle);
            ActionButton(tools, "常用组合", Presets);
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            root.Add(scroll);
            _list = Block(scroll, "list");
            _notice = Text(root, "", "notice");
            var footer = Block(root, "line", "footer");
            ActionButton(footer, "+ Git 地址", ToggleGit);
            Block(footer, "grow");
            ActionButton(footer, "清空", () =>
            {
                _selected.Clear();
                DrawList();
            });
            _install = ActionButton(footer, "安装所选", () => Install(_selected), "primary");
            Refresh();
        }

        private void ToggleGit()
        {
            if (_extra != null)
            {
                _extra.parent.RemoveFromHierarchy();
                _extra = null;
                return;
            }
            var row = Block(rootVisualElement, "line", "tools");
            _extra = new TextField { tooltip = "https://github.com/组织/仓库.git?path=/包目录#版本" };
            _extra.AddToClassList("grow");
            row.Add(_extra);
            ActionButton(row, "安装 Git 包", () =>
            {
                var url = _extra.value.Trim();
                if (url.Length != 0 && EditorUtility.DisplayDialog("安装外部 Git 包",
                        $"请确认来源可信。此操作可能改变已有包的版本。\n\n{url}", "安装", "取消"))
                    Install(Array.Empty<string>(), url);
            });
            _extra.Focus();
        }

        private void Presets()
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("选择框架与依赖"), false, () => Select(_plan.Missing));
            menu.AddItem(new GUIContent("选择全部可装项"), false,
                () => Select(_plan.Entries.Where(item => item.Available).Select(item => item.Id)));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("保存当前勾选为常用组合"), false, () => Save(_selected));
            menu.AddItem(new GUIContent("保存本项目已安装的目录项"), false,
                () => Save(_plan.Entries.Where(item => item.Installed).Select(item => item.Id)));
            if (EditorPrefs.HasKey(PRESET))
                menu.AddItem(new GUIContent("载入常用组合"), false,
                    () => Select(EditorPrefs.GetString(PRESET).Split(';')));
            else
                menu.AddDisabledItem(new GUIContent("载入常用组合"));
            menu.ShowAsContext();
        }

        private void Save(IEnumerable<string> ids)
        {
            var value = string.Join(";", ids);
            if (value.Length == 0)
            {
                _notice.text = "请先勾选插件。";
                return;
            }
            EditorPrefs.SetString(PRESET, value);
            _notice.text = "已保存到本机，可在其他项目中载入。";
        }

        private void Select(IEnumerable<string> ids)
        {
            _selected.Clear();
            _selected.UnionWith(ids.Intersect(_plan.Entries.Where(item => item.Available).Select(item => item.Id)));
            DrawList();
        }

        private void Refresh()
        {
            if (_list == null)
                return;
            try
            {
                var first = _plan == null;
                _plan = new DependencyChecker();
                if (first && _plan.Conflicts.Count == 0)
                    _selected.UnionWith(_plan.Missing);
                _selected.IntersectWith(_plan.Entries.Where(item => item.Available).Select(item => item.Id));
                DrawList();
                if (ModuInstaller.Error != null)
                    _notice.text = ModuInstaller.Error;
            }
            catch (Exception error)
            {
                _notice.text = error.Message;
            }
        }

        private void DrawList()
        {
            _list.Clear();
            var matches = _plan.Entries.Where(item => (!_onlyMissing || !item.Installed) &&
                (item.Name + item.Description + item.Id).IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0);
            foreach (var group in matches.GroupBy(item => item.Optional))
            {
                var heading = Block(_list, "line", "heading");
                Text(heading, group.Key ? "可选插件" : "框架与依赖", "bold");
                Text(heading, $"{group.Count(item => item.Installed)} / {group.Count()} 已安装", "muted", "grow");
                var available = group.Where(item => item.Available).ToList();
                if (available.Count != 0)
                {
                    var all = available.All(item => _selected.Contains(item.Id));
                    ActionButton(heading, all ? "取消全选" : "全选", () =>
                    {
                        foreach (var item in available)
                            SetSelection(item.Id, !all);
                        DrawList();
                    }, "link");
                }
                var panel = Block(_list, "panel");
                foreach (var item in group)
                    DrawEntry(panel, item);
            }
            if (_list.childCount == 0)
                Text(_list, "没有符合条件的插件", "notice");
            _list.SetEnabled(!ModuInstaller.Busy);
            try
            {
                var pending = _plan.Resolve(_selected);
                var added = pending.Where(item => !_selected.Contains(item.Id)).Select(item => item.Name).ToArray();
                _notice.text = ModuInstaller.Busy ? "正在安装，请等待 Unity 完成解析与编译…" :
                    added.Length > 0 ? "同时安装依赖  " + string.Join("、", added) :
                    $"已安装 {_plan.Entries.Count(item => item.Installed)} / {_plan.Entries.Count}    ·    已选 {pending.Count} 项";
                _install.text = ModuInstaller.Busy ? "安装中…" : $"安装所选  ({pending.Count})";
                _install.SetEnabled(!ModuInstaller.Busy && pending.Count > 0);
            }
            catch (InvalidOperationException error)
            {
                _notice.text = error.Message;
                _install.SetEnabled(false);
            }
        }

        private void SetSelection(string id, bool selected)
        {
            if (selected)
                _selected.Add(id);
            else
                _selected.Remove(id);
        }

        private void DrawEntry(VisualElement panel, PackageEntry item)
        {
            var row = Block(panel, "line", "entry");
            row.tooltip = item.Conflict ?? item.Location ?? item.Id;
            var selected = _selected.Contains(item.Id);
            row.EnableInClassList("selected", selected);
            if (item.Available)
            {
                var check = new Toggle { value = selected };
                check.RegisterValueChangedCallback(evt =>
                {
                    SetSelection(item.Id, evt.newValue);
                    DrawList();
                });
                row.Add(check);
            }
            else
                Block(row, "dot", item.Installed ? "ok" : "warn");
            var words = Block(row, "grow", "words");
            var title = item.Id == PackageEntry.UNSAFE ? "Unsafe" : item.Name;
            Text(words, title, "bold").tooltip = item.Name;
            Text(words, item.Description, "muted");
            Text(row, item.Version, "version");
            if (item.Available)
                ActionButton(row, "安装", () => Install(new[] { item.Id }), "single");
            else if (item.Conflict != null)
                ActionButton(row, "查看冲突", () => _notice.text = item.Conflict, "single");
            else
                Text(row, "已安装", "installed");
        }

        private void Install(IEnumerable<string> ids, string extra = null)
        {
            try
            {
                var pending = _plan.Resolve(ids);
                if (pending.Any(item => !ids.Contains(item.Id)) &&
                    !EditorUtility.DisplayDialog("同时安装依赖", string.Join("\n", pending.Select(item => item.Name)),
                        "安装", "取消"))
                    return;
                ModuInstaller.Install(ids, extra);
                DrawList();
            }
            catch (Exception error)
            {
                _notice.text = error.Message;
            }
        }

        private static VisualElement Block(VisualElement parent, params string[] classes) =>
            Add(parent, new VisualElement(), classes);

        private static Label Text(VisualElement parent, string value, params string[] classes) =>
            Add(parent, new Label(value), classes);

        private static Button ActionButton(VisualElement parent, string text, Action action, params string[] classes) =>
            Add(parent, new Button(action) { text = text }, classes);

        private static T Add<T>(VisualElement parent, T element, params string[] classes) where T : VisualElement
        {
            foreach (var name in classes)
                element.AddToClassList(name);
            parent.Add(element);
            return element;
        }
    }
}
