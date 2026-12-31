using Modu.UI;
using VContainer;
using VContainer.Unity;

/// <summary>验证显式指定本地加载器时的容器注入。</summary>
public sealed class LocalTestUIContext : UIContext
{
    /// <summary>使用测试作用域注入页面依赖。</summary>
    [Inject]
    private void Inject(IObjectResolver resolver) =>
        ConfigureInjection(resolver.InjectGameObject, type => resolver.Resolve(type));
}
