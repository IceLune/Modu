using System;
using System.Collections.Generic;
using System.Text;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Profiling;

namespace Modu.Diagnostics
{
    /// <summary>管理一次控制台会话的内置命令、输入历史和输出缓冲区。</summary>
    internal sealed class DebugConsoleSession : IDisposable
    {
        private readonly DebugService _service;
        private readonly DebugSettings _settings;
        private readonly DebugCommandGroup _commands;
        private readonly List<string> _history = new();
        private readonly Line[] _output;
        private int _position;
        private string _draft;
        private bool _disposed;
        private int _next;

        internal int Version { get; private set; }
        internal int Count { get; private set; }
        internal int Offset { get; private set; }
        internal bool StatsVisible { get; private set; }

        internal readonly struct Line
        {
            internal readonly string Text;
            internal readonly DebugEntry? Log;
            internal readonly bool Error;

            internal Line(string text, bool error = false, DebugEntry? log = null)
            {
                Text = text;
                Log = log;
                Error = error;
            }

            internal string Display => Log is { } entry ? $"{entry.Time:HH:mm:ss}   [{entry.Type}]   {Text}" : Text;
            internal string Detail => Log is { } entry ? Display + "\n" + entry.StackTrace : Text;
        }

        internal DebugConsoleSession(DebugService service, DebugSettings settings)
        {
            _output = new Line[settings.OutputCapacity];
            _service = service;
            _settings = settings;
            _commands = new DebugCommandGroup(service);
            _commands.Register("clear", "清空控制台输出", Clear);
            _commands.Register("history", "查看输入历史", () => string.Join("\n", _history));
            _commands.Register("stats", "切换性能悬浮窗", () =>
            {
                StatsVisible = !StatsVisible;
                return StatsVisible ? "性能悬浮窗已开启" : "性能悬浮窗已关闭";
            });
            _commands.Register("info", "运行环境", () =>
                $"{Application.platform}  Unity {Application.unityVersion}  {Screen.width} × {Screen.height}");
            _commands.Register("fps", "上一帧耗时和帧率", () =>
                $"{1f / Mathf.Max(Time.unscaledDeltaTime, 0.000001f):F1} FPS   {Time.unscaledDeltaTime * 1000:F2} ms");
            _commands.Register("memory", "Unity 已分配内存", () =>
                $"{Profiler.GetTotalAllocatedMemoryLong() / 1048576f:F1} MiB");
            _commands.Register("resources", "已加载资源统计", DebugSnapshot.ResourcesReport);
            _commands.Register("log", "查看最近日志", () => Replay());
            _commands.Register("log warning", "查看警告", () => Replay(LogType.Warning));
            _commands.Register("log error", "查看错误、断言和异常", () => Replay(LogType.Error));
            _commands.Register<string>("log find", "搜索日志和堆栈", keyword => Replay(keyword: keyword));
            _commands.Register("log clear", "清空采集记录和控制台输出", () =>
            {
                _service.Clear();
                Clear();
            });
            _commands.Register("hierarchy", "场景对象层级", Hierarchy);
            _commands.Register<string>("inspect", "查看对象，请输入名称或路径", Inspect);
            var initial = new List<DebugEntry>();
            service.CopyLogs(initial);
            for (var i = Math.Min(initial.Count, settings.OutputCapacity) - 1; i >= 0; i--)
                Capture(initial[i]);
            service.Captured += Capture;
        }

        private void Capture(DebugEntry entry) => Append(new Line(entry.Message, log: entry));

        private string Replay(LogType? type = null, string keyword = null)
        {
            var logs = new List<DebugEntry>();
            _service.CopyLogs(logs, keyword);
            if (type == LogType.Error)
                logs.RemoveAll(entry => entry.Type is LogType.Log or LogType.Warning);
            else if (type.HasValue)
                logs.RemoveAll(entry => entry.Type != type);
            var count = Math.Min(20, logs.Count);
            for (var i = count - 1; i >= 0; i--)
                Capture(logs[i]);
            return $"匹配 {logs.Count} 条，显示最近 {count} 条";
        }

        private static string Hierarchy()
        {
            var objects = new List<GameObject>();
            DebugSnapshot.Hierarchy(objects);
            var text = new StringBuilder();
            foreach (var item in objects)
            {
                if (text.Length >= 8192)
                    break;
                for (var parent = item.transform.parent; parent; parent = parent.parent)
                    text.Append("  ");
                text.AppendLine(item.name);
            }
            return text.ToString().TrimEnd();
        }

        private static string Inspect(string name)
        {
            var target = GameObject.Find(name);
            return target ? DebugSnapshot.Inspect(target) : "未找到激活的对象。";
        }

        internal void Submit(string input)
        {
            var line = input.Trim();
            if (line.Length == 0 || _disposed)
                return;
            if (_history.Count == 0 || _history[^1] != line)
            {
                if (_history.Count >= _settings.HistoryCapacity)
                    _history.RemoveAt(0);
                _history.Add(line);
            }
            _position = _history.Count;
            Offset = 0;
            Write("> " + line);
            ExecuteAsync(line).Forget();
        }

        private async UniTask ExecuteAsync(string line)
        {
            var task = _service.ExecuteAsync(line);
            var pending = !task.Status.IsCompleted();
            if (pending)
                Write("[...] " + line);
            var (success, text) = await task;
            await UniTask.SwitchToMainThread();
            if (_disposed || line.Equals("clear", StringComparison.OrdinalIgnoreCase))
                return;
            Write((success ? "" : "[ERROR] ") + (pending ? line + "  " : "") + text, !success);
        }

        internal string Browse(string input, int step)
        {
            // 历史末尾代表尚未提交的输入，向下翻回末尾时恢复草稿。
            if (_position == _history.Count)
                _draft = input;
            _position = Math.Clamp(_position + step, 0, _history.Count);
            return _position == _history.Count ? _draft : _history[_position];
        }

        private void Write(string text, bool error = false)
        {
            if (text.Length > 8192)
                text = text[..8192] + "…";
            foreach (var line in text.Replace("\r", "").Split('\n'))
                Append(new Line(line, error));
        }

        private void Append(Line line)
        {
            _output[_next] = line;
            _next = (_next + 1) % _output.Length;
            Count = Math.Min(Count + 1, _output.Length);
            // 回看旧内容时随新增行移动偏移量，停在底部时则跟随最新输出。
            if (Offset > 0)
                Offset = Math.Min(Offset + 1, Count);
            Version++;
        }

        internal Line FromBottom(int index) =>
            _output[(_next + _output.Length - 1 - index) % _output.Length];

        internal void Scroll(int step, int rows) =>
            Offset = Math.Clamp(Offset + step, 0, Math.Max(0, Count - rows));

        internal string CopyOutput()
        {
            var text = new StringBuilder();
            for (var i = Count - 1; i >= 0; i--)
                text.AppendLine(FromBottom(i).Display);
            return text.ToString();
        }

        internal void Clear()
        {
            Array.Clear(_output, 0, _output.Length);
            Count = 0;
            Offset = 0;
            _next = 0;
            Version++;
        }

        public void Dispose()
        {
            _disposed = true;
            _service.Captured -= Capture;
            _commands.Dispose();
            _history.Clear();
            Clear();
        }
    }
}
