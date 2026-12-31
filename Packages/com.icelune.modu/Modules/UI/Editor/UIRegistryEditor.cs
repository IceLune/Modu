using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Modu.UI.Editor
{
    /// <summary>根据本地或资源包模式提示配置要求并即时校验。</summary>
    [CustomEditor(typeof(UIRegistry))]
    internal sealed class UIRegistryEditor : UnityEditor.Editor
    {
        /// <summary>随编辑检查配置，在运行之前提示错误。</summary>
        public override void OnInspectorGUI()
        {
            var registry = (UIRegistry)target;
            EditorGUILayout.HelpBox(registry.IsLocal
                ? "本地模式 · 将预制体根上的页面或弹窗组件拖入 Prefab，Address 留空。"
                : "资源包模式 · 只填 Address，不引用本地预制体。实际地址在加载清单后验证。", MessageType.Info);
            DrawDefaultInspector();
            try
            {
                registry.Validate();
                EditorGUILayout.HelpBox("配置检查通过，类型键在业务组装时核对。", MessageType.Info);
            }
            catch (InvalidOperationException error)
            {
                EditorGUILayout.HelpBox(error.Message, MessageType.Error);
            }
        }
    }

    /// <summary>在构建前遍历注册表，阻止无效配置进入构建。</summary>
    internal sealed class UIRegistryCheck : IPreprocessBuildWithReport
    {
        /// <summary>注册表校验在构建回调中的执行顺序。</summary>
        public int callbackOrder => 0;

        /// <summary>构建前发现无效配置时报告资产路径。</summary>
        public void OnPreprocessBuild(BuildReport report) => CheckAll();

        // 可在构建前手动检查全部注册表。
        [MenuItem("Modu/UI/检查界面注册表")]
        private static void CheckAll()
        {
            var assets = AssetDatabase.FindAssets("t:UIRegistry", new[] { "Assets" });
            foreach (var guid in assets)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var registry = AssetDatabase.LoadAssetAtPath<UIRegistry>(path);
                try
                {
                    registry.Validate();
                }
                catch (InvalidOperationException error)
                {
                    throw new BuildFailedException($"{path}  {error.Message}");
                }
            }
            Debug.Log($"界面注册表检查通过，共 {assets.Length} 份。");
        }
    }
}
