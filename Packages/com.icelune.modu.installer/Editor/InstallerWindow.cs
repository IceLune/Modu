using System;
using UnityEditor;
using UnityEngine;

namespace Modu.Installer
{
    internal sealed class InstallerWindow : EditorWindow
    {
        private DependencyChecker _plan;
        private string _error;
        private Vector2 _scroll;

        [MenuItem("Modu/安装与依赖检查")]
        internal static void Open()
        {
            var window = GetWindow<InstallerWindow>("Modu 安装器");
            window.minSize = new Vector2(430, 320);
            window.Refresh();
        }

        internal static void RefreshOpenWindow()
        {
            if (HasOpenInstances<InstallerWindow>())
                GetWindow<InstallerWindow>().Refresh();
        }

        private void OnEnable() => EditorApplication.delayCall += Refresh;
        private void OnDisable() => EditorApplication.delayCall -= Refresh;

        private void Refresh()
        {
            _plan = null;
            _error = null;
            try
            {
                _plan = new DependencyChecker();
            }
            catch (Exception error)
            {
                _error = error.Message;
            }
            Repaint();
        }

        private void OnGUI()
        {
            using var padding = new EditorGUILayout.VerticalScope(EditorStyles.inspectorDefaultMargins);
            EditorGUILayout.LabelField("Modu", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("仅添加缺失的包，不升级或删除已有依赖。R3 和 YooAsset 可按需另行安装。", MessageType.Info);
            using (var scroll = new EditorGUILayout.ScrollViewScope(_scroll))
            {
                _scroll = scroll.scrollPosition;
                if (_plan != null)
                {
                    foreach (var detail in _plan.Details)
                        EditorGUILayout.LabelField(detail, EditorStyles.wordWrappedLabel);
                    foreach (var conflict in _plan.Conflicts)
                        EditorGUILayout.HelpBox(conflict, MessageType.Warning);
                }
                if (_error != null)
                    EditorGUILayout.HelpBox(_error, MessageType.Error);
            }

            using var disabled = new EditorGUI.DisabledScope(ModuInstaller.Busy);
            if (GUILayout.Button("重新检查"))
                Refresh();
            if (_plan == null || _plan.Conflicts.Count != 0)
                return;
            if (_plan.Missing.Count == 0)
            {
                EditorGUILayout.HelpBox("Modu 和所需依赖已安装。", MessageType.Info);
                return;
            }
            if (!GUILayout.Button(ModuInstaller.Busy ? "正在安装…" : $"安装缺失的包（{_plan.Missing.Count}）"))
                return;
            try
            {
                ModuInstaller.Install();
                Refresh();
            }
            catch (Exception error)
            {
                _error = error.Message;
            }
        }
    }
}
