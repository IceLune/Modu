using System;
using TMPro;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace Modu.Diagnostics
{
    /// <summary>注册时复制配置。之后修改原对象不会改变已创建的控制台。</summary>
    public sealed class DebugSettings
    {
        /// <summary>切换控制台显示状态的按键。</summary>
        public KeyCode ConsoleKey = KeyCode.BackQuote;
        /// <summary>日志查询最多保留的事件数。</summary>
        public int LogCapacity = 500;
        /// <summary>可用方向键回看的命令数，连续重复的输入只记一次。</summary>
        public int HistoryCapacity = 100;
        /// <summary>控制台环形缓冲区的行数，多行输出会占用多条记录。</summary>
        public int OutputCapacity = 300;
        /// <summary>控制台字体。显示中文命令说明时需包含相应字形。</summary>
        public TMP_FontAsset Font;
    }

    public static class DebugRegistration
    {
        /// <summary>在游戏根作用域注册一次。正式包只保留禁用的服务。</summary>
        public static void RegisterDebug(this IContainerBuilder builder, DebugSettings settings = null)
        {
            settings ??= new DebugSettings();
            if (settings.HistoryCapacity < 1 || settings.OutputCapacity < 1 || settings.LogCapacity < 1)
                throw new ArgumentOutOfRangeException(nameof(settings), "调试缓存容量必须大于零。");
            var config = new DebugSettings
            {
                ConsoleKey = settings.ConsoleKey,
                LogCapacity = settings.LogCapacity,
                HistoryCapacity = settings.HistoryCapacity,
                OutputCapacity = settings.OutputCapacity,
                Font = settings.Font
            };
            builder.Register(_ => new DebugService(config.LogCapacity), Lifetime.Singleton)
                .AsSelf().As<IDebugService>();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            builder.RegisterBuildCallback(container =>
            {
                var scope = container.Resolve<LifetimeScope>();
                var root = new GameObject("Debug Console");
                root.transform.SetParent(scope.transform, false);
                root.AddComponent<DebugConsole>().Initialize(container.Resolve<DebugService>(), config);
            });
#endif
        }
    }
}
