namespace Modu.Save
{
    /// <summary>格式适配接口。数据解码失败时抛出 InvalidDataException。</summary>
    public interface ISaveSerializer
    {
        /// <summary>用于防止同一存档键被不同协议误读的稳定标识。</summary>
        string TypeId<T>() where T : class;
        /// <summary>生成不受后续模型变更影响的快照。</summary>
        byte[] Serialize<T>(T data) where T : class;
        /// <summary>解析已校验的负载。</summary>
        T Deserialize<T>(byte[] bytes) where T : class;
    }

    /// <summary>保证可回读自身输出，允许会话在覆盖相同内容前省略重复解析。</summary>
    public interface IReusableSaveSerializer : ISaveSerializer { }
}
