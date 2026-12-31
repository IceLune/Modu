using Cysharp.Threading.Tasks;

namespace Modu.Save
{
    /// <summary>一个账号和存档槽的访问入口。在 Unity 主线程调用，省略键时使用稳定类型标识。</summary>
    public interface ISaveService
    {
        /// <summary>读取默认键的独立数据副本。无存档时返回空，损坏时抛出异常。</summary>
        UniTask<T> LoadAsync<T>() where T : class;

        /// <summary>从指定键重新读取数据。无存档时返回空。</summary>
        UniTask<T> LoadAsync<T>(string key) where T : class;

        /// <summary>读取默认键。仅在主档和备份都不存在时创建新对象，不写入空档。</summary>
        UniTask<T> LoadOrDefaultAsync<T>() where T : class, new();

        /// <summary>读取指定键。仅缺档时创建新对象，读取失败仍抛出异常。</summary>
        UniTask<T> LoadOrDefaultAsync<T>(string key) where T : class, new();

        /// <summary>立即截取快照，等待写入成功。</summary>
        UniTask SaveAsync<T>(T data) where T : class;

        /// <summary>立即截取指定键的快照，等待写入成功。</summary>
        UniTask SaveAsync<T>(string key, T data) where T : class;

        /// <summary>查询默认键是否有正式文件或备份。</summary>
        bool Exists<T>() where T : class;

        /// <summary>查询正式文件或备份是否存在，不检查内容。</summary>
        bool Exists(string key);

        /// <summary>删除默认键及其备份。</summary>
        UniTask DeleteAsync<T>() where T : class;

        /// <summary>删除指定键和备份。</summary>
        UniTask DeleteAsync(string key);

        /// <summary>等待已排队的操作结束。重复调用共享关闭结果，写入异常由原请求报告。</summary>
        UniTask CloseAsync();
    }
}
