using System;
using System.Collections.Generic;

namespace Modu.Installer
{
    internal sealed class PackageEntry
    {
        internal const string TASK = "com.cysharp.unitask";
        internal const string CONTAINER = "jp.hadashikick.vcontainer";
        internal const string UNSAFE = DependencyChecker.CORE + ".unsafe";
        internal const string PROTOBUF = DependencyChecker.CORE + ".protobuf";
        internal const string PIPE = "com.cysharp.messagepipe";
        internal const string TWEEN = "com.kyrylokuzyk.primetween";
        internal const string R3 = "com.cysharp.r3";

        internal readonly string Id;
        internal readonly string Name;
        internal readonly string Description;
        internal readonly string[] Requires;
        internal readonly string Assembly;
        internal string Version;
        internal string Location;
        internal string Conflict;
        internal bool Optional => Assembly != null;
        internal bool Installed => Location != null;
        internal bool Available => !Installed && Conflict == null;

        private PackageEntry(string id, string name, string version, string description, string assembly,
            params string[] requires)
        {
            Id = id;
            Name = name;
            Version = version;
            Description = description;
            Assembly = assembly;
            Requires = requires;
        }

        internal static List<PackageEntry> Create() => new()
        {
            new(DependencyChecker.CORE, "Modu", "0.1.0", "框架核心", null, TASK, CONTAINER, PROTOBUF, UNSAFE),
            new(TASK, "UniTask", "2.5.0", "异步任务", null),
            new(CONTAINER, "VContainer", "1.20.0", "依赖注入", null),
            new(PROTOBUF, "Google.Protobuf", "3.37.1", "数据序列化", null, UNSAFE),
            new(UNSAFE, "System.Runtime.CompilerServices.Unsafe", "6.0.0", "Protobuf 运行库", null),
            new(R3, "R3", "1.3.1", "响应式编程", "R3.Unity", UNSAFE),
            new("com.tuyoogame.yooasset", "YooAsset", "3.0.7", "资源管理", "YooAsset"),
            new(PIPE, "MessagePipe", "2.1.0", "消息总线", "MessagePipe", TASK),
            new(PIPE + ".vcontainer", "MessagePipe.VContainer", "2.1.0", "依赖注入适配", "MessagePipe.VContainer",
                PIPE, TASK, CONTAINER),
            new(TWEEN, "PrimeTween", "1.5.3", "补间动画", "PrimeTween"),
            new("com.cysharp.zlinq", "ZLinq", "1.6.1", "集合查询", "ZLinq.Unity"),
            new("com.code-philosophy.luban", "Luban", "1.2.0", "配置表运行库", "Luban.Runtime")
        };
    }
}
