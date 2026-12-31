using System;
using UnityEditor;
using UnityEngine;

namespace Modu.Diagnostics.Editor
{
    internal static class DebugCommandChecks
    {
        [MenuItem("Modu/Debug/验证命令解析")]
        private static void Run()
        {
            using var service = new DebugService();
            using var commands = new DebugCommandGroup(service);
            commands.Register<int>("count", "整数", value => value.ToString());
            commands.Register<string, int>("count item", "物品", (id, count) => $"{id}:{count}");
            commands.Register<KeyCode>("key", "枚举", key => key.ToString());
            commands.Register<bool>("toggle", "布尔", enabled => enabled.ToString());
            using var raw = service.Register("raw", "原始参数", args => args);
            Check("COUNT -2", "-2");
            Check("count   item \"iron ore\" 10", "iron ore:10");
            Check("count item \"\" 3", ":3");
            Check("key f1", "F1");
            Check("toggle off", "False");
            Check("raw a   b", "a   b");
            Check("count abc", null);
            Check("count item \"iron 10", null);
            Check("count 1 2", null);
            Check("key unknown", null);
            commands.Register("player list", "列表", () => "all");
            commands.Register<string>("player <id>", "玩家", id => id);
            var add = commands.Register<string, int>("player <id> gold add <amount>", "金币",
                (id, amount) => $"{id}:{amount}");
            commands.Register<string, string, int>("player <id> item give <item> <count>", "物品",
                (id, item, count) => $"{id}:{item}:{count}");
            Check("player list", "all");
            Check("player \"list\"", "list");
            Check("player Steve GOLD add 1000", "Steve:1000");
            Check("player \"Alex Smith\" item give \"iron ore\" 3", "Alex Smith:iron ore:3");
            Check("player Steve gold add", null);
            Check("player Steve gold add bad", null);
            Check("player Steve item give iron 2 extra", null);
            Check("player \"Steve gold add 1000", null);
            add.Dispose();
            Check("player Steve gold add 1", null);
            Check("player Steve item give iron 2", "Steve:iron:2");
            commands.Dispose();
            Check("count 1", null);
            Check("player Steve", null);
            using var replacement = service.Register<int>("count", "重新注册", value => (value + 1).ToString());
            commands.Dispose();
            Check("count 1", "2");
            Debug.Log("Debug 命令解析与注销检查通过。");

            void Check(string line, string expected)
            {
                var success = service.TryExecute(line, out var result);
                if (success != (expected != null) || success && result != expected)
                    throw new InvalidOperationException($"命令验证失败：{line} → {result}");
            }
        }
    }
}
