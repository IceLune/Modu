using Modu.UI;
using VContainer;
using VContainer.Unity;

namespace Game.Bootstrap
{
    /// <summary>主场景界面上下文。</summary>
    public sealed class MainUIContext : UIContext
    {
        /// <summary>为新建视图提供当前作用域的依赖和模型。</summary>
        [Inject]
        private void Inject(IObjectResolver resolver) =>
            ConfigureInjection(resolver.InjectGameObject, type => resolver.Resolve(type));
    }
}
