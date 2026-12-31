using System;
using UnityEngine;

namespace Modu.Diagnostics.Checks
{
    /// <summary>演示注册业务命令和场景退出时注销命令。</summary>
    public sealed class DebugTestScope : DebugLifetimeScope
    {
        private IDisposable _registration;
        [SerializeField] private int _fuel = 80;

        // 进入示例时展开面板，准备可搜索的日志。
        private void OnEnable()
        {
            if (Panel == null)
                return;
            _registration = Panel.Service.Register("fuel", "查询燃料，或输入 fuel 20 设置剩余量（0～100）", Fuel);
            Panel.Visible = true;
        }

        // 禁用时立即注销，避免旧命令访问已退出的业务。
        private void OnDisable() => _registration?.Dispose();

        // 供命令注册和 Inspector 读取测试使用。
        private string Fuel(string args)
        {
            if (int.TryParse(args, out var value))
                _fuel = value;
            return $"{_fuel}%";
        }
    }
}
