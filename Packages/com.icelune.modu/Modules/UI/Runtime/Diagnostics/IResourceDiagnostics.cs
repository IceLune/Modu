#if UNITY_EDITOR
namespace Modu.UI
{
    /// <summary>供视图加载器按需实现的编辑器诊断接口，Player 中不可用。</summary>
    public interface IResourceDiagnostics
    {
        /// <summary>当前资源持有情况。返回空字符串时不显示资源摘要。</summary>
        string ResourceSummary { get; }
    }
}
#endif
