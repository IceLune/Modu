using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Modu.Diagnostics
{
    /// <summary>服务和命令组共用的注册入口。</summary>
    public interface IDebugCommands
    {
        /// <summary>释放返回的句柄可单独注销命令，并请求取消正在执行的异步操作。</summary>
        IDisposable Register(DebugCommand command);
    }

    /// <summary>随业务作用域释放整组命令，同时取消尚未完成的命令。</summary>
    public sealed class DebugCommandGroup : IDebugCommands, IDisposable
    {
        private readonly IDebugService _service;
        private readonly List<IDisposable> _registrations = new();
        private readonly Dictionary<string, Func<IReadOnlyList<string>, IEnumerable<string>>> _suggestions =
            new(StringComparer.OrdinalIgnoreCase);
        private bool _disposed;

        public DebugCommandGroup(IDebugService service) =>
            _service = service ?? throw new ArgumentNullException(nameof(service));

        /// <summary>为本组同名占位符提供候选值，回调收到已经输入的参数，不含固定词。</summary>
        public void Suggest(string parameter, Func<IReadOnlyList<string>, IEnumerable<string>> provider)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(DebugCommandGroup));
            _suggestions.Add(parameter, provider ?? throw new ArgumentNullException(nameof(provider)));
        }

        internal IEnumerable<string> Candidates(string parameter, IReadOnlyList<string> values) =>
            _suggestions.TryGetValue(parameter, out var provider) ? provider(values) : Array.Empty<string>();

        /// <inheritdoc/>
        public IDisposable Register(DebugCommand command)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(DebugCommandGroup));
            command.Group = this;
            var registration = _service.Register(command);
            _registrations.Add(registration);
            return registration;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            foreach (var registration in _registrations)
                registration.Dispose();
            _registrations.Clear();
            _suggestions.Clear();
        }
    }

    public static class DebugCommandExtensions
    {
        public static IDisposable Register(this IDebugCommands commands, string name, string description, Action handler) =>
            commands.Register(new DebugCommand(name, description, Type.EmptyTypes, (_, _) => Run(handler)));

        public static IDisposable Register(this IDebugCommands commands, string name, string description, Func<string> handler) =>
            commands.Register(new DebugCommand(name, description, Type.EmptyTypes, (_, _) => UniTask.FromResult(handler())));

        public static IDisposable Register<T>(this IDebugCommands commands, string name, string description, Action<T> handler) =>
            commands.Register(new DebugCommand(name, description, new[] { typeof(T) },
                (args, _) => Run(() => handler((T)args[0]))));

        public static IDisposable Register<T>(this IDebugCommands commands, string name, string description, Func<T, string> handler) =>
            commands.Register(new DebugCommand(name, description, new[] { typeof(T) },
                (args, _) => UniTask.FromResult(handler((T)args[0]))));

        public static IDisposable Register<T1, T2>(this IDebugCommands commands, string name, string description,
            Func<T1, T2, string> handler) =>
            commands.Register(new DebugCommand(name, description, new[] { typeof(T1), typeof(T2) },
                (args, _) => UniTask.FromResult(handler((T1)args[0], (T2)args[1]))));

        public static IDisposable Register<T1, T2>(this IDebugCommands commands, string name, string description,
            Action<T1, T2> handler) =>
            commands.Register(new DebugCommand(name, description, new[] { typeof(T1), typeof(T2) },
                (args, _) => Run(() => handler((T1)args[0], (T2)args[1]))));

        public static IDisposable RegisterAsync(this IDebugCommands commands, string name, string description,
            Func<CancellationToken, UniTask<string>> handler) =>
            commands.Register(new DebugCommand(name, description, Type.EmptyTypes, (_, token) => handler(token), true));

        public static IDisposable RegisterAsync<T>(this IDebugCommands commands, string name, string description,
            Func<T, CancellationToken, UniTask<string>> handler) =>
            commands.Register(new DebugCommand(name, description, new[] { typeof(T) },
                (args, token) => handler((T)args[0], token), true));

        public static IDisposable Register<T1, T2, T3>(this IDebugCommands commands, string name, string description,
            Func<T1, T2, T3, string> handler) =>
            commands.Register(new DebugCommand(name, description, new[] { typeof(T1), typeof(T2), typeof(T3) },
                (args, _) => UniTask.FromResult(handler((T1)args[0], (T2)args[1], (T3)args[2]))));

        public static IDisposable Register<T1, T2, T3>(this IDebugCommands commands, string name, string description,
            Action<T1, T2, T3> handler) =>
            commands.Register(new DebugCommand(name, description, new[] { typeof(T1), typeof(T2), typeof(T3) },
                (args, _) => Run(() => handler((T1)args[0], (T2)args[1], (T3)args[2]))));

        public static IDisposable RegisterAsync<T1, T2>(this IDebugCommands commands, string name, string description,
            Func<T1, T2, CancellationToken, UniTask<string>> handler) =>
            commands.Register(new DebugCommand(name, description, new[] { typeof(T1), typeof(T2) },
                (args, token) => handler((T1)args[0], (T2)args[1], token), true));

        private static UniTask<string> Run(Action handler)
        {
            handler();
            return UniTask.FromResult("OK");
        }
    }
}
