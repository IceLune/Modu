using System;

namespace Modu.UI
{
    /// <summary>滚动控制和分页通知，不暴露视图池与数据源。</summary>
    public interface IVirtualList : IDisposable
    {
        /// <summary>当前持有的可见行及缓冲行数量。</summary>
        int VisibleCount { get; }
        /// <summary>累计创建的行实例数量，复用行不重复计数。</summary>
        int CreatedCount { get; }
        /// <summary>沿滚动轴相对起点的偏移量，单位为内容容器的本地坐标单位。</summary>
        float Offset { get; }
        /// <summary>渲染范围触及数据末尾时通知分页，避免同一长度重复请求。</summary>
        event Action EndReached;
        /// <summary>根据当前视口和数据重新计算可见行。</summary>
        void Refresh();
        /// <summary>沿滚动轴定位到指定偏移量。</summary>
        void ScrollToOffset(float offset);
        /// <summary>按数据下标定位到对应行。</summary>
        void ScrollTo(int index);
    }
}
