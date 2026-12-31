using System;
using System.Collections.Generic;

namespace Modu.Save
{
    /// <summary>按消息类型管理业务版本和迁移步骤。</summary>
    public sealed class SaveMigration
    {
        private readonly Dictionary<Type, List<Action<object>>> _steps = new();
        private bool _frozen;

        internal void Freeze() => _frozen = true;

        /// <summary>创建服务前按版本顺序登记相邻版本的升级步骤。</summary>
        public void Register<T>(int fromVersion, Action<T> upgrade) where T : class
        {
            if (upgrade == null)
                throw new ArgumentNullException(nameof(upgrade));
            if (_frozen)
                throw new InvalidOperationException("迁移配置已交给存档服务，不能再修改。");
            if (fromVersion != Version<T>())
                throw new ArgumentException($"请从版本 {Version<T>()} 开始注册。", nameof(fromVersion));
            if (!_steps.TryGetValue(typeof(T), out var steps))
            {
                steps = new List<Action<object>>();
                _steps.Add(typeof(T), steps);
            }
            steps.Add(data => upgrade((T)data));
        }

        // 每一步只负责一个相邻版本。
        internal int Version<T>() => _steps.TryGetValue(typeof(T), out var steps) ? steps.Count + 1 : 1;

        // 业务迁移错误不能被误判为磁盘损坏。
        internal void Upgrade<T>(T data, int version)
        {
            if (!_steps.TryGetValue(typeof(T), out var steps))
                return;
            for (var i = version - 1; i < steps.Count; i++)
            {
                try
                {
                    steps[i](data);
                }
                catch (Exception error)
                {
                    throw new InvalidOperationException($"{typeof(T).Name} 从版本 {i + 1} 升级失败。", error);
                }
            }
        }
    }
}
