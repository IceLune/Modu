using System;

namespace Modu.UI
{
    /// <summary>为本地预制体或资源包提供注册数据。</summary>
    public interface IUIRegistry
    {
        /// <summary>资源包名称，本地预制体模式下可为空。</summary>
        string Package { get; }
        /// <summary>是否直接使用本地预制体。</summary>
        bool IsLocal { get; }
        /// <summary>校验键、资源来源和预制体角色，配置错误时抛出异常。</summary>
        void Validate();
        /// <summary>校验界面键并创建当前上下文使用的加载器，不加载资源。</summary>
        /// <param name="keys">资源包条目对应的具体视图类型。本地模式可省略，由预制体推导。</param>
        /// <returns>配置好的本地或资源包加载器。</returns>
        IViewProvider Build(params Type[] keys);
    }
}
