#if UNITY_EDITOR
using System;
using System.Collections.Generic;

namespace Modu.Save
{
    /// <summary>编辑器格式插件负责展示模型并输出修改后的负载。</summary>
    public interface ISaveDocumentEditor
    {
        /// <summary>绘制当前工作副本。</summary>
        void Draw();
        /// <summary>将工作副本序列化为业务负载。</summary>
        byte[] Serialize();
    }

    /// <summary>仅在 Unity 编辑器中提供格式注册入口，存档管理器与各格式扩展可独立移除。</summary>
    public static class SaveEditorFormats
    {
        private static readonly Dictionary<string, Func<string, byte[], ISaveDocumentEditor>> _formats = new();

        /// <summary>按存档类型前缀登记编辑器工厂。</summary>
        public static void Register(string format, Func<string, byte[], ISaveDocumentEditor> factory) =>
            _formats[format] = factory;

        // 匹配文件头中的类型标识，不猜测未知格式。
        internal static ISaveDocumentEditor Create(string type, byte[] payload)
        {
            var slash = type.IndexOf('/');
            if (slash < 1 || !_formats.TryGetValue(type.Substring(0, slash), out var create))
                throw new NotSupportedException($"没有匹配的存档编辑器：{type}");
            return create(type.Substring(slash + 1), payload);
        }
    }
}
#endif
