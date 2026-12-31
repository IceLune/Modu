using Cysharp.Threading.Tasks;

namespace Modu.Save
{
    /// <summary>按键读写完整的存档文件。实现负责隔离路径和提交替换。</summary>
    public interface ISaveStorage
    {
        /// <summary>正式文件或备份是否存在。</summary>
        bool Exists(string key);
        /// <summary>读取指定副本，仅在文件不存在时返回空。</summary>
        UniTask<byte[]> ReadAsync(string key, bool backup);
        /// <summary>正常提交时保留上一版，修复时保留已有备份。</summary>
        UniTask WriteAsync(string key, byte[] bytes, bool repair);
        /// <summary>删除该键的正式文件和备份。</summary>
        UniTask DeleteAsync(string key);
    }
}
