using System;
using System.Collections.Generic;

namespace Modu.Diagnostics
{
    public sealed partial class DebugService
    {
        private readonly Node _root = new();

        private sealed class Node
        {
            internal readonly Dictionary<string, Node> Literals = new(StringComparer.OrdinalIgnoreCase);
            internal readonly List<DebugCommand> Commands = new();
            internal Node Argument;
            internal string Parameter;
            internal Type Type;
            internal Registration Target;

            internal Node Next(string value, bool quoted) =>
                !quoted && Literals.TryGetValue(value, out var child) ? child : Argument;

            internal string Hint => Parameter == Type.Name ? $"<{Parameter}>" : $"<{Parameter}:{Type.Name}>";
        }

        private void Insert(Registration registration)
        {
            var command = registration.Command;
            var node = _root;
            var path = new List<Node>();
            var index = 0;
            foreach (var part in command.Path)
            {
                if (part[0] == '<')
                {
                    var name = command.Parameters[index];
                    var type = command.Types[index++];
                    node.Argument ??= new Node { Parameter = name, Type = type };
                    node = node.Argument;
                    if (node.Type != type || !node.Parameter.Equals(name, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"命令 {command.Name} 与同层参数 {node.Hint} 冲突。");
                }
                else
                {
                    if (!node.Literals.TryGetValue(part, out var child))
                    {
                        child = new Node();
                        node.Literals.Add(part, child);
                    }
                    node = child;
                }
                path.Add(node);
            }
            if (node.Target != null)
                throw new InvalidOperationException($"命令路径重复：{command.Name}");
            node.Target = registration;
            foreach (var item in path)
                item.Commands.Add(command);
        }

        private void RemovePath(DebugCommand command)
        {
            var node = _root;
            foreach (var part in command.Path)
            {
                var argument = part[0] == '<';
                var next = argument ? node.Argument : node.Literals[part];
                next.Commands.Remove(command);
                if (next.Commands.Count == 0)
                {
                    if (argument)
                        node.Argument = null;
                    else
                        node.Literals.Remove(part);
                    return;
                }
                node = next;
            }
            node.Target = null;
        }

        private Registration Resolve(string line, out object[] values, out string raw)
        {
            var words = DebugCommand.Split(line, out var openQuote);
            var node = _root;
            var args = new List<object>();
            raw = string.Empty;
            foreach (var word in words)
            {
                var next = node.Next(word.Value, word.Quoted);
                if (next == null && node.Target?.Command.Raw == true)
                {
                    raw = line[word.Start..];
                    values = null;
                    return node.Target;
                }
                if (next == null)
                    throw new FormatException(node == _root ? "未知命令，输入 help 查看列表。" :
                        $"无法识别 “{word.Value}”。用法：{DescribeBranch(node)}");
                node = next;
                if (node.Type != null)
                    args.Add(DebugCommand.ConvertValue(node.Type, word.Value, node.Parameter));
            }
            if (openQuote)
                throw new FormatException("缺少结束引号。");
            if (node.Target == null)
                throw new FormatException(node == _root ? "请输入命令。" : $"命令不完整。用法：{DescribeBranch(node)}");
            values = args.ToArray();
            return node.Target;
        }

        private static string DescribeBranch(Node node) => string.Join("\n", node.Commands.ConvertAll(Describe));

        private string Help(string args)
        {
            if (args.Length == 0)
            {
                var descriptions = new List<string>(_commands.Count);
                foreach (var registration in _commands.Values)
                    descriptions.Add(Describe(registration.Command));
                return string.Join("\n", descriptions);
            }
            if (_commands.TryGetValue(args, out var exact))
                return Describe(exact.Command);
            var node = _root;
            foreach (var word in DebugCommand.Split(args, out _))
            {
                node = node.Next(word.Value, word.Quoted);
                if (node == null)
                    return $"未找到命令 {args}";
            }
            return DescribeBranch(node);
        }

        // 返回当前层的提示和完整替换行。每次只补一个词，保留原始的引号和空格。
        internal string Complete(string input, List<string> choices, out int start)
        {
            choices.Clear();
            start = input.Length;
            var words = DebugCommand.Split(input, out var openQuote);
            if (words.Count == 0)
                return string.Empty;
            var prefix = string.Empty;
            var quoted = false;
            if (openQuote || !char.IsWhiteSpace(input[^1]))
            {
                (prefix, start, quoted) = words[^1];
                words.RemoveAt(words.Count - 1);
            }
            var node = _root;
            var args = new List<string>();
            var help = words.Count > 0 && words[0].Value.Equals("help", StringComparison.OrdinalIgnoreCase);
            for (var i = help ? 1 : 0; i < words.Count; i++)
            {
                var word = words[i];
                node = node.Next(word.Value, word.Quoted);
                if (node == null)
                    return "未找到对应的子命令";
                if (node.Type == null)
                    continue;
                if (!help)
                {
                    try
                    {
                        DebugCommand.ConvertValue(node.Type, word.Value, node.Parameter);
                    }
                    catch (FormatException error)
                    {
                        return error.Message;
                    }
                }
                args.Add(word.Value);
            }

            var head = input[..start];
            if (!quoted)
                foreach (var literal in node.Literals.Keys)
                    if (literal.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        choices.Add(head + literal);
            var argument = node.Argument;
            if (argument != null)
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (argument.Type.IsEnum)
                    names.UnionWith(Enum.GetNames(argument.Type));
                if (argument.Type == typeof(bool))
                    names.UnionWith(new[] { "true", "false" });
                var groups = new HashSet<DebugCommandGroup>();
                foreach (var command in argument.Commands)
                    if (command.Group != null)
                        groups.Add(command.Group);
                try
                {
                    foreach (var group in groups)
                        names.UnionWith(group.Candidates(argument.Parameter, args));
                }
                catch (Exception error)
                {
                    return $"候选值加载失败：{error.Message}";
                }
                foreach (var name in names)
                {
                    if (name == null || !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                        name.Contains('\r') || name.Contains('\n'))
                        continue;
                    var quote = quoted || name.Length == 0 || node.Literals.ContainsKey(name) ||
                                name.Contains('"') || name.Contains(' ') || name.Contains('\t');
                    var value = quote ? "\"" + name.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"" : name;
                    choices.Add(head + value);
                }
            }
            choices.Sort(StringComparer.OrdinalIgnoreCase);
            if (argument != null)
                return argument.Hint;
            if (node.Target != null)
                return Describe(node.Target.Command);
            return string.Empty;
        }
    }
}
