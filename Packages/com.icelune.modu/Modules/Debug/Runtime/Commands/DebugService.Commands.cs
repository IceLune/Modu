using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Modu.Diagnostics
{
    public sealed partial class DebugService
    {
        private readonly Dictionary<string, Registration> _commands = new(StringComparer.OrdinalIgnoreCase);
        internal int Revision { get; private set; }
        public bool IsConsoleOpen { get; internal set; }

        public IDisposable Register(string name, string description, Func<string, string> handler) =>
            Register(new DebugCommand(name, description, Type.EmptyTypes, null,
                legacy: handler ?? throw new ArgumentNullException(nameof(handler))));

        public IDisposable Register(DebugCommand command)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(DebugService));
            if (!Enabled)
                return EmptyRegistration.Instance;
            if (_commands.ContainsKey(command.Name))
                throw new InvalidOperationException($"调试命令重复：{command.Name}");
            var registration = new Registration(this, command);
            Insert(registration);
            _commands.Add(command.Name, registration);
            Revision++;
            return registration;
        }

        public bool TryExecute(string input, out string result)
        {
            var (Success, Text) = Execute(input, false, default).GetAwaiter().GetResult();
            result = Text;
            return Success;
        }

        public UniTask<(bool Success, string Text)> ExecuteAsync(string input, CancellationToken token = default) =>
            Execute(input, true, token);

        private async UniTask<(bool Success, string Text)> Execute(string input, bool allowAsync, CancellationToken token)
        {
            if (_disposed || !Enabled)
                return (false, "调试服务已关闭。");
            Registration registration;
            object[] values;
            string args;
            try
            {
                registration = Resolve(input?.Trim() ?? string.Empty, out values, out args);
            }
            catch (FormatException error)
            {
                return (false, error.Message);
            }
            var command = registration.Command;
            if (command.Async && !allowAsync)
                return (false, "异步命令请使用 ExecuteAsync。");
            if (registration.Busy)
                return (false, "该命令正在执行。");
            registration.Busy = true;
            try
            {
                token.ThrowIfCancellationRequested();
                if (command.Raw)
                    return (true, command.Legacy(args) ?? string.Empty);
                if (!command.Async)
                    return (true, command.Invoke(values, token).GetAwaiter().GetResult() ?? string.Empty);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, registration.Token);
                var result = await command.Invoke(values, linked.Token);
                await UniTask.SwitchToMainThread();
                linked.Token.ThrowIfCancellationRequested();
                return (true, result ?? string.Empty);
            }
            catch (OperationCanceledException)
            {
                if (command.Async)
                    await UniTask.SwitchToMainThread();
                return (false, "命令已取消。");
            }
            catch (Exception error)
            {
                if (command.Async)
                    await UniTask.SwitchToMainThread();
                Capture(error.Message, error.ToString(), LogType.Exception);
                return (false, error.Message);
            }
            finally
            {
                registration.Busy = false;
            }
        }

        private static string Describe(DebugCommand command) => $"{command.Usage}    {command.Description}";

        private sealed class Registration : IDisposable
        {
            private readonly DebugService _owner;
            private CancellationTokenSource _lifetime;
            internal readonly DebugCommand Command;
            internal bool Busy;
            internal CancellationToken Token => (_lifetime ??= new CancellationTokenSource()).Token;

            internal Registration(DebugService owner, DebugCommand command)
            {
                _owner = owner;
                Command = command;
            }

            public void Dispose()
            {
                // 同名命令可能已经重新注册，旧句柄只能移除自己创建的记录。
                if (!_owner._commands.TryGetValue(Command.Name, out var current) || current != this)
                    return;
                _owner._commands.Remove(Command.Name);
                _owner.RemovePath(Command);
                _owner.Revision++;
                if (_lifetime == null)
                    return;
                try
                {
                    _lifetime.Cancel();
                }
                catch (AggregateException error)
                {
                    _owner.Capture(error.Message, error.ToString(), LogType.Exception);
                }
                finally
                {
                    _lifetime.Dispose();
                }
            }
        }
    }
}
