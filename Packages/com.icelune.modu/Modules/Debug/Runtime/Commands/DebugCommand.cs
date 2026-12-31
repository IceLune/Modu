using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Modu.Diagnostics
{
    /// <summary>命令声明。参数类型在注册时确定，执行时只转换文本。</summary>
    public sealed class DebugCommand
    {
        internal readonly Type[] Types;
        internal readonly string[] Path;
        internal readonly string[] Parameters;
        internal DebugCommandGroup Group { get; set; }
        internal readonly Func<object[], CancellationToken, UniTask<string>> Invoke;
        internal readonly bool Async;
        internal bool Raw => Legacy != null;
        internal readonly Func<string, string> Legacy;
        internal string Usage { get; }
        internal string Name { get; }
        internal string Description { get; }

        internal DebugCommand(string name, string description, Type[] types,
            Func<object[], CancellationToken, UniTask<string>> handler, bool isAsync = false,
            Func<string, string> legacy = null)
        {
            Name = string.Join(" ", (name ?? string.Empty).Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            if (Name.Length == 0 || Name.Contains('"'))
                throw new ArgumentException("命令名不能为空或包含引号。", nameof(name));
            Description = description;
            Types = types;
            Invoke = handler;
            Async = isAsync;
            Legacy = legacy;
            var parts = Name.Split(' ');
            var parameters = new List<string>();
            foreach (var part in parts)
            {
                if (!part.Contains('<') && !part.Contains('>'))
                    continue;
                if (part.Length < 3 || part[0] != '<' || part[^1] != '>' ||
                    part[1..^1].Contains('<') || part[1..^1].Contains('>'))
                    throw new ArgumentException($"参数应写成独立的 <名称>：{part}", nameof(name));
                parameters.Add(part[1..^1]);
            }
            if (parts[0][0] == '<' || parameters.Count > 0 && parameters.Count != types.Length)
                throw new ArgumentException($"命令须以固定词开头，模板参数数量须与类型数量一致：{Name}", nameof(name));

            var explicitParameters = parameters.Count != 0;
            if (!explicitParameters && types.Length > 0)
                Array.Resize(ref parts, parts.Length + types.Length);
            for (var i = 0; i < types.Length; i++)
            {
                var type = types[i];
                if (!type.IsEnum && type != typeof(int) && type != typeof(long) && type != typeof(float) &&
                    type != typeof(double) && type != typeof(bool) && type != typeof(string))
                    throw new NotSupportedException($"不支持参数类型 {type.Name}");
                if (explicitParameters)
                    continue;
                parameters.Add(type.Name);
                parts[parts.Length - types.Length + i] = $"<{type.Name}>";
            }
            Path = parts;
            Parameters = parameters.ToArray();
            var hints = (string[])parts.Clone();
            var index = 0;
            for (var i = 0; explicitParameters && i < hints.Length; i++)
            {
                if (parts[i][0] != '<')
                    continue;
                hints[i] = $"<{parameters[index]}:{types[index].Name}>";
                index++;
            }
            Usage = string.Join(" ", hints);
        }

        internal static object ConvertValue(Type type, string value, string name)
        {
            if (type == typeof(string))
                return value;
            if (type == typeof(int) && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
                return n;
            if (type == typeof(long) && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l))
                return l;
            if (type == typeof(float) && float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && float.IsFinite(f))
                return f;
            if (type == typeof(double) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d))
                return d;
            if (type == typeof(bool) && bool.TryParse(value, out var b))
                return b;
            if (type == typeof(bool) && (value.Equals("on", StringComparison.OrdinalIgnoreCase) ||
                                          value.Equals("off", StringComparison.OrdinalIgnoreCase)))
                return value.Length == 2;
            if (type.IsEnum && Array.Exists(Enum.GetNames(type), x => x.Equals(value, StringComparison.OrdinalIgnoreCase)))
                return Enum.Parse(type, value, true);
            throw new FormatException($"参数 {name} 需要 {type.Name}，收到 “{value}”。");
        }

        // 保留每个词在原文中的位置。补全只替换当前词，旧接口仍收到原始参数。
        internal static List<(string Value, int Start, bool Quoted)> Split(string line, out bool openQuote)
        {
            var words = new List<(string, int, bool)>();
            var text = new StringBuilder();
            openQuote = false;
            for (var i = 0; i < line.Length; i++)
            {
                if (char.IsWhiteSpace(line[i]))
                    continue;
                var start = i;
                var quoted = false;
                text.Clear();
                for (; i < line.Length; i++)
                {
                    var c = line[i];
                    if (!openQuote && char.IsWhiteSpace(c))
                        break;
                    if (c == '"')
                    {
                        quoted = true;
                        openQuote = !openQuote;
                    }
                    else if (openQuote && c == '\\' && i + 1 < line.Length && line[i + 1] is '"' or '\\')
                        text.Append(line[++i]);
                    else
                        text.Append(c);
                }
                words.Add((text.ToString(), start, quoted));
            }
            return words;
        }
    }
}
