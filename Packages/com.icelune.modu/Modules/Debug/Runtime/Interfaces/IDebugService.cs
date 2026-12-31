using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Modu.Diagnostics
{
    /// <summary>主线程使用的调试服务。业务模块自行持有和释放命令注册。</summary>
    public interface IDebugService : IDebugCommands, IDisposable
    {
        /// <summary>日志内容变化时递增，供控制台按需更新。</summary>
        int Version { get; }
        /// <summary>打开时由业务输入层跳过地图、快捷键等输入。</summary>
        bool IsConsoleOpen { get; }
        /// <summary>支持同步和异步命令。取消时返回失败和提示。</summary>
        UniTask<(bool Success, string Text)> ExecuteAsync(string input, CancellationToken token = default);
        /// <summary>注册命令，回调收到命令名之后的完整参数文本。</summary>
        IDisposable Register(string name, string description, Func<string, string> handler);
        /// <summary>执行已注册命令，返回结果或错误原因。</summary>
        bool TryExecute(string input, out string result);
        /// <summary>按时间倒序复制符合条件的日志，包括堆栈匹配。</summary>
        void CopyLogs(List<DebugEntry> target, string keyword = null, LogType? type = null);
        /// <summary>清空当前服务中的日志。</summary>
        void Clear();
    }
}
