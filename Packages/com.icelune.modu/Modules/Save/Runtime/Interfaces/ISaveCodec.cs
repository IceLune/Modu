namespace Modu.Save
{
    /// <summary>单层存档编码。实现必须支持在线程池中调用。</summary>
    public interface ISaveCodec
    {
        /// <summary>区分不同编码及其格式版本的唯一编号。</summary>
        byte Format { get; }
        /// <summary>将完整文件编码。</summary>
        byte[] Encode(string key, byte[] data);
        /// <summary>验证并解码，输出不得超过指定长度。</summary>
        byte[] Decode(string key, byte[] data, int limit);
    }
}
