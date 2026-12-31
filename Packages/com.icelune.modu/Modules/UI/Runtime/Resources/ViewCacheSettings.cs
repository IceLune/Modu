using System;
using System.Collections.Generic;
using UnityEngine;

namespace Modu.UI
{
    /// <summary>上下文允许复用的视图范围。</summary>
    public enum ViewCacheMode
    {
        /// <summary>允许所有页面和弹窗。</summary>
        [InspectorName("全部")] All,
        /// <summary>仅允许列表内的视图。</summary>
        [InspectorName("白名单")] Whitelist,
        /// <summary>仅允许列表外的视图。</summary>
        [InspectorName("黑名单")] Blacklist
    }

    /// <summary>每个界面上下文独立保存的缓存配置，初始化时生成策略。</summary>
    [Serializable]
    public sealed class ViewCacheSettings
    {
        /// <summary>关闭时离栈直接释放，保留列表方便再次启用。</summary>
        public bool Enabled;
        /// <summary>所有页面和弹窗共享的空闲实例上限。</summary>
        [Min(1)] public int Capacity = 10;
        /// <summary>默认仅允许明确选中的视图。</summary>
        public ViewCacheMode Mode = ViewCacheMode.Whitelist;
        /// <summary>编辑器选择的类型名，包含程序集名称，不引用预制体。</summary>
        public string[] ViewTypes = Array.Empty<string>();

        /// <summary>只解析已选择的类型，关闭缓存时不创建策略。</summary>
        public IViewCachePolicy Build()
        {
            if (!Enabled)
                return null;

            var types = new HashSet<Type>();
            if (Mode != ViewCacheMode.All)
            {
                foreach (var name in ViewTypes)
                {
                    if (string.IsNullOrEmpty(name))
                        continue;
                    var type = Type.GetType(name, false);
                    if (type != null && typeof(UIView).IsAssignableFrom(type))
                        types.Add(type);
                    else
                        Debug.LogWarning($"找不到缓存视图 {name}，请检查 UIContext 的缓存列表。");
                }
            }
            return new ViewCache(Capacity, Mode, types);
        }
    }
}
