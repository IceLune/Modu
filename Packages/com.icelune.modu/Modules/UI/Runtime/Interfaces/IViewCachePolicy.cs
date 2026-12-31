using System;

namespace Modu.UI
{
    /// <summary>指定允许复用的视图和正整数容量。</summary>
    public interface IViewCachePolicy
    {
        /// <summary>该策略允许保留的最大空闲实例数。</summary>
        int Capacity { get; }
        /// <summary>指定界面键是否允许复用实例。</summary>
        bool Allows(Type key);
    }
}
