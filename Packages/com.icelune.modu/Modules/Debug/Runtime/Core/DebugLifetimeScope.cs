using VContainer;
using VContainer.Unity;

namespace Modu.Diagnostics
{
    /// <summary>供独立场景使用，游戏入口已调用 RegisterDebug 时无需挂载。</summary>
    public class DebugLifetimeScope : LifetimeScope
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        protected override void Configure(IContainerBuilder builder) => builder.RegisterDebug();
#endif
    }
}
