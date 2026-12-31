using System;

namespace Modu.UI
{
    /// <summary>保留界面展示、失败步骤和附加清理错误的异常。</summary>
    public sealed class UIException : Exception
    {
        /// <summary>发生错误时关联的展示句柄。</summary>
        public UIHandle Handle { get; }
        /// <summary>发生错误的生命周期或导航步骤。</summary>
        public string Step { get; }
        /// <summary>处理原始异常时发生的清理异常，没有则为空。</summary>
        public Exception CleanupError { get; }

        // 保留原始异常并附上展示编号和失败步骤。
        internal UIException(UIHandle handle, string step, Exception error, Exception cleanup = null)
            : base($"{handle.Key} #{handle.Id} {step}失败：{error.Message}", error)
        {
            Handle = handle;
            Step = step;
            CleanupError = cleanup;
        }
    }
}
