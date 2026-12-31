namespace Modu.UI
{
    /// <summary>只保存视图状态，返回时重新读取业务数据。</summary>
    public interface IPageSnapshot
    {
        /// <summary>保存重建页面所需的业务状态，不保留视图实例。</summary>
        object Capture();
        /// <summary>在页面重建后应用先前保存的业务状态。</summary>
        void Restore(object snapshot);
    }
}
