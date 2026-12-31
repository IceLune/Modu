using Modu.UI;

namespace Modu.UIChecks
{
    /// <summary>用于验证导航栈和缓存的独立上下文。</summary>
    public sealed class TestUIContext : UIContext
    {
        /// <summary>仅对当前测试上下文触发低内存清理。</summary>
        public void SimulateLowMemory() => OnLowMemory();
    }
}
