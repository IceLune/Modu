using System;
using System.Collections.Generic;
using System.Reflection;

namespace Modu.UI
{
    /// <summary>覆盖默认的 YooAsset 地址。未标注时使用具体视图类名。</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class UIAddressAttribute : Attribute
    {
        /// <summary>资源包中的预制体地址。</summary>
        public string Address { get; }

        /// <summary>指定非空的预制体地址。</summary>
        public UIAddressAttribute(string address) => Address = !string.IsNullOrWhiteSpace(address)
            ? address : throw new ArgumentException("界面地址不能为空。", nameof(address));
    }

    /// <summary>由具体视图类型生成的加载信息，业务导航无需构造。</summary>
    public sealed class ViewKey
    {
        private static readonly Dictionary<Type, ViewKey> Keys = new();

        /// <summary>预制体根组件的具体类型。</summary>
        public Type ViewType { get; }
        /// <summary>诊断和注册表中显示的类名。</summary>
        public string Id => ViewType.Name;
        /// <summary>默认资源地址或视图指定的地址。</summary>
        public string Address { get; }
        internal bool IsPopup => !typeof(PageViewBase).IsAssignableFrom(ViewType);

        private ViewKey(Type type)
        {
            if (type.IsAbstract || type.ContainsGenericParameters || !typeof(UIView).IsAssignableFrom(type))
                throw new ArgumentException($"需要具体的界面类型：{type}");
            ViewType = type;
            Address = type.GetCustomAttribute<UIAddressAttribute>(false)?.Address ?? type.Name;
        }

        internal static ViewKey For(Type type)
        {
            if (Keys.TryGetValue(type, out var key))
                return key;
            key = new ViewKey(type);
            Keys.Add(type, key);
            return key;
        }

        internal bool Accepts(UIView view) => view && view.GetType() == ViewType;
    }
}
