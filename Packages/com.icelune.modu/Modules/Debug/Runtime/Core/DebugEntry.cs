using System;
using UnityEngine;

namespace Modu.Diagnostics
{
    /// <summary>调试事件快照，时间使用设备本地时间。</summary>
    public readonly struct DebugEntry
    {
        public DateTime Time { get; }
        public LogType Type { get; }
        public string Message { get; }
        public string StackTrace { get; }

        internal DebugEntry(LogType type, string message, string stackTrace)
        {
            Time = DateTime.Now;
            Type = type;
            Message = message;
            StackTrace = stackTrace;
        }
    }
}
