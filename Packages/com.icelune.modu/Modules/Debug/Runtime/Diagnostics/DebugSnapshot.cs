using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.Profiling;
using Object = UnityEngine.Object;

namespace Modu.Diagnostics
{
    /// <summary>按需采样，资源快照仅保留文本和数值。</summary>
    public static class DebugSnapshot
    {
        #region 层级和组件

        /// <summary>按父子顺序列出场景对象，包含未激活对象及常驻对象。</summary>
        public static void Hierarchy(List<GameObject> target, string keyword = null)
        {
            target.Clear();
            if (!DebugService.Enabled)
                return;
            var stack = new Stack<Transform>();
            foreach (var item in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!item.parent)
                    stack.Push(item);
            }
            while (stack.Count > 0)
            {
                var item = stack.Pop();
                if (string.IsNullOrEmpty(keyword) || item.name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                    target.Add(item.gameObject);
                for (var i = item.childCount - 1; i >= 0; i--)
                    stack.Push(item.GetChild(i));
            }
        }

        /// <summary>查看基础属性及脚本的简单序列化字段，不执行脚本属性访问器。</summary>
        public static string Inspect(GameObject target)
        {
            if (!DebugService.Enabled || !target)
                return "请选择场景对象。";
            var node = target.transform;
            var text = new StringBuilder();
            text.AppendLine(target.name).AppendLine($"场景  {target.scene.name}    层  {target.layer}")
                .AppendLine($"自身启用  {target.activeSelf}    实际启用  {target.activeInHierarchy}")
                .AppendLine($"世界位置  {node.position}").AppendLine($"局部位置  {node.localPosition}")
                .AppendLine($"局部旋转  {node.localEulerAngles}").AppendLine($"局部缩放  {node.localScale}");
            foreach (var component in target.GetComponents<Component>())
            {
                if (!component)
                {
                    text.AppendLine("脚本缺失");
                    continue;
                }
                text.Append("\n").Append(component.GetType().Name);
                if (component is Behaviour behaviour)
                    text.Append(behaviour.enabled ? "  已启用" : "  已禁用");
                text.AppendLine();
                if (component is MonoBehaviour script)
                    AppendFields(text, script);
            }
            return text.ToString();
        }

        // 限定字段类型，避免递归遍历复杂对象或调用自定义格式化逻辑。
        private static void AppendFields(StringBuilder text, MonoBehaviour script)
        {
            const BindingFlags FLAGS = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var field in script.GetType().GetFields(FLAGS))
            {
                if (field.IsInitOnly || field.IsNotSerialized || !field.IsPublic && !field.IsDefined(typeof(SerializeField)))
                    continue;
                var type = field.FieldType;
                if (!type.IsPrimitive && !type.IsEnum && type != typeof(string) &&
                    type != typeof(Vector2) && type != typeof(Vector3) && type != typeof(Color))
                    continue;
                text.Append("    ").Append(field.Name).Append("  ").AppendLine(field.GetValue(script)?.ToString());
            }
        }

        #endregion

        #region 手动采样

        /// <summary>汇总已加载的主要资源和占用最大的二十个对象。</summary>
        public static string ResourcesReport()
        {
            if (!DebugService.Enabled)
                return string.Empty;
            var text = new StringBuilder();
            var rows = new List<(long Bytes, string Name)>();
            Collect<Texture>("纹理", rows, text);
            Collect<Mesh>("网格", rows, text);
            Collect<Material>("材质", rows, text);
            Collect<AudioClip>("音频", rows, text);
            rows.Sort(CompareSize);
            text.AppendLine("\n占用最高的资源（最多 20 条）");
            for (var i = 0; i < Math.Min(20, rows.Count); i++)
                text.AppendLine($"{rows[i].Bytes / 1048576d:F3} MiB    {rows[i].Name}");
            return text.ToString();
        }

        // 降序排列运行时内存估算值。
        private static int CompareSize((long Bytes, string Name) left, (long Bytes, string Name) right) =>
            right.Bytes.CompareTo(left.Bytes);

        // 包含编辑器和引擎内部对象，不能直接作为业务资源的引用计数。
        private static void Collect<T>(string title, List<(long Bytes, string Name)> rows, StringBuilder text) where T : Object
        {
            var objects = Resources.FindObjectsOfTypeAll<T>();
            long total = 0;
            foreach (var item in objects)
            {
                var size = Profiler.GetRuntimeMemorySizeLong(item);
                total += size;
                rows.Add((size, $"[{title}] {item.name}"));
            }
            text.AppendLine($"{title}    {objects.Length} 个    {total / 1048576d:F2} MiB");
        }

        #endregion
    }
}
