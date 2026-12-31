using System;
using System.Collections.Generic;
using UnityEngine;
using VContainer;

namespace Modu.Diagnostics
{
    /// <summary>有界日志记录和显式注册的本地命令。正式包禁用采集与执行。</summary>
    public sealed partial class DebugService : IDebugService
    {
        private readonly Queue<DebugEntry> _logs = new();
        private readonly int _capacity;
        private bool _disposed;
        internal event Action<DebugEntry> Captured;

        /// <summary>当前构建是否允许调试。</summary>
        public static bool Enabled => Application.isEditor || Debug.isDebugBuild;

        /// <summary>日志变更序号，供控制台按需刷新。</summary>
        public int Version { get; private set; }

        #region 日志采集

        /// <summary>使用默认日志容量。</summary>
        [Inject]
        public DebugService() : this(500) { }

        /// <summary>以指定容量监听 Unity 主线程派发的日志。</summary>
        public DebugService(int capacity)
        {
            if (capacity < 1)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            _capacity = capacity;
            if (!Enabled)
                return;
            Register("help", "列出可用命令", Help);
            Application.logMessageReceived += Capture;
        }

        // 限制单条日志长度，防止连续的大文本占满内存。
        private static string Limit(string value) => value.Length <= 8192 ? value : value[..8192] + "…";

        // 采集期间不向 Unity 回写，避免递归。
        private void Capture(string message, string stack, LogType type)
        {
            if (_disposed)
                return;
            if (_logs.Count == _capacity)
                _logs.Dequeue();
            var entry = new DebugEntry(type, Limit(message ?? string.Empty), Limit(stack ?? string.Empty));
            _logs.Enqueue(entry);
            Version++;
            Captured?.Invoke(entry);
        }

        /// <inheritdoc/>
        public void CopyLogs(List<DebugEntry> target, string keyword = null, LogType? type = null)
        {
            target.Clear();
            foreach (var entry in _logs)
            {
                if (type.HasValue && type != entry.Type)
                    continue;
                if (!string.IsNullOrEmpty(keyword) &&
                    entry.Message.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0 &&
                    entry.StackTrace.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                target.Add(entry);
            }
            target.Reverse();
        }

        /// <inheritdoc/>
        public void Clear()
        {
            _logs.Clear();
            Version++;
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            Application.logMessageReceived -= Capture;
            Captured = null;
            foreach (var registration in new List<Registration>(_commands.Values))
                registration.Dispose();
            Clear();
        }

        #endregion

        // 正式包不持有业务委托，调用方仍可直接释放注册。
        private sealed class EmptyRegistration : IDisposable
        {
            internal static readonly EmptyRegistration Instance = new();

            /// <summary>空注册无需清理。</summary>
            public void Dispose() { }
        }
    }
}
