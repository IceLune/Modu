namespace Modu.Save
{
    /// <summary>只读的服务运行状态。</summary>
    public interface ISaveDiagnostics
    {
        /// <summary>本次会话成功提交的次数，不包含备份恢复。</summary>
        int WriteCount { get; }
        /// <summary>从备份成功恢复的次数。</summary>
        int RecoveryCount { get; }
    }
}
