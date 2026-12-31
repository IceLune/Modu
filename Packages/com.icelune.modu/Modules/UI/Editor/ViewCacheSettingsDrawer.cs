using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Modu.UI.Editor
{
    /// <summary>仅在编辑器中收集具体页面与弹窗，失效选项保留原值便于修复。</summary>
    [CustomPropertyDrawer(typeof(ViewCacheSettings))]
    internal sealed class ViewCacheSettingsDrawer : PropertyDrawer
    {
        private static readonly Type[] Types = TypeCache.GetTypesDerivedFrom<UIView>()
            .Where(type => !type.IsAbstract && !type.ContainsGenericParameters)
            .OrderBy(type => type.FullName, StringComparer.Ordinal).ToArray();

        private static readonly string[] Names = Types
            .Select(type => $"{type.FullName}, {type.Assembly.GetName().Name}").ToArray();

        private static readonly string[] Options = new[] { "请选择视图" }.Concat(Types.Select((type, index) =>
            (typeof(PageViewBase).IsAssignableFrom(type) ? "页面/" : "弹窗/") + Names[index])).ToArray();

        private static float Step => EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;

        /// <inheritdoc/>
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            var rows = 1;
            if (property.FindPropertyRelative(nameof(ViewCacheSettings.Enabled)).boolValue)
            {
                rows += 2;
                if (property.FindPropertyRelative(nameof(ViewCacheSettings.Mode)).enumValueIndex != (int)ViewCacheMode.All)
                    rows += 1 + property.FindPropertyRelative(nameof(ViewCacheSettings.ViewTypes)).arraySize;
            }
            return rows * Step - EditorGUIUtility.standardVerticalSpacing;
        }

        /// <inheritdoc/>
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            using var scope = new EditorGUI.PropertyScope(position, label, property);
            using var disabled = new EditorGUI.DisabledScope(EditorApplication.isPlaying);
            var row = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            var enabled = property.FindPropertyRelative(nameof(ViewCacheSettings.Enabled));
            EditorGUI.PropertyField(row, enabled, new GUIContent("启用缓存", "上下文初始化时读取，代码传入的策略优先。"));
            if (!enabled.boolValue)
                return;

            using var indent = new EditorGUI.IndentLevelScope();
            row.y += Step;
            EditorGUI.PropertyField(row, property.FindPropertyRelative(nameof(ViewCacheSettings.Capacity)),
                new GUIContent("最大缓存数量", "所有空闲实例合计，超限时释放最早归还的实例。"));
            row.y += Step;
            var mode = property.FindPropertyRelative(nameof(ViewCacheSettings.Mode));
            EditorGUI.PropertyField(row, mode, new GUIContent("缓存模式"));
            if (mode.enumValueIndex == (int)ViewCacheMode.All)
                return;

            var list = property.FindPropertyRelative(nameof(ViewCacheSettings.ViewTypes));
            row.y += Step;
            var add = new Rect(row.xMax - 54, row.y, 54, row.height);
            EditorGUI.LabelField(new Rect(row.x, row.y, row.width - 56, row.height), $"缓存列表 ({list.arraySize})");
            if (GUI.Button(add, "添加"))
            {
                var index = list.arraySize++;
                list.GetArrayElementAtIndex(index).stringValue = string.Empty;
                return;
            }

            for (var i = 0; i < list.arraySize; i++)
            {
                row.y += Step;
                var item = list.GetArrayElementAtIndex(i);
                var selected = Array.IndexOf(Names, item.stringValue) + 1;
                var options = Options;
                if (selected == 0 && !string.IsNullOrEmpty(item.stringValue))
                {
                    options = (string[])Options.Clone();
                    options[0] = "已失效：" + item.stringValue;
                }
                var next = EditorGUI.Popup(new Rect(row.x, row.y, row.width - 56, row.height), selected, options);
                if (next != selected)
                    item.stringValue = next == 0 ? string.Empty : Names[next - 1];
                if (GUI.Button(new Rect(add.x, row.y, add.width, row.height), "移除"))
                {
                    list.DeleteArrayElementAtIndex(i);
                    break;
                }
            }
        }
    }
}
