using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Modu.UI.Editor
{
    internal static class UIPrefabCheck
    {
        /// <summary>检查视图根、焦点和序列化引用，不修改预制体。</summary>
        [MenuItem("Modu/UI/检查预制体绑定")]
        public static void Validate()
        {
            var count = 0;
            var errors = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (!prefab || !prefab.TryGetComponent<UIView>(out var view))
                    continue;
                count++;
                var data = new SerializedObject(view);
                var focus = data.FindProperty("_defaultFocus").objectReferenceValue as Selectable;
                if (!view.GetComponent<CanvasGroup>() || !view.GetComponent<RectTransform>() ||
                    (focus && !focus.transform.IsChildOf(view.transform)))
                {
                    Debug.LogError($"界面根组件或焦点归属错误 {path}", view);
                    errors++;
                }
                // 仅提示可能重复命中的装饰文字，不改写带有自定义交互的预制体。
                foreach (var text in view.GetComponentsInChildren<Text>(true))
                {
                    if (!text.raycastTarget || !text.transform.parent)
                        continue;
                    var button = text.GetComponentInParent<Button>(true);
                    if (button && button.targetGraphic && button.targetGraphic != text &&
                        button.targetGraphic.raycastTarget)
                    {
                        Debug.LogWarning($"请核对按钮文字的 Raycast Target，按钮已有射线目标 {path} / {text.name}", text);
                        errors++;
                    }
                }
                var field = data.GetIterator();
                while (field.NextVisible(true))
                {
                    if (field.propertyType != SerializedPropertyType.ObjectReference || field.objectReferenceValue)
                        continue;
                    Debug.LogWarning($"请核对空引用 {path}  {field.propertyPath}", view);
                    errors++;
                }
            }
            Debug.Log($"界面绑定检查完成，共 {count} 个预制体，{errors} 项需核对。");
        }
    }
}
