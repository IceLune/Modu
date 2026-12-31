using System.Threading;
using Cysharp.Threading.Tasks;

namespace Modu.UI
{
    /// <summary>所有页面的公共基类，用于页面识别与预加载。</summary>
    public abstract class PageViewBase : UIView
    {
        internal sealed override bool IsPopup => false;
    }

    /// <summary>无参页面，只有此分支允许省略业务参数。</summary>
    public abstract class PageView : PageView<Unit>
    {
        /// <summary>不需要本次打开参数时准备内容。</summary>
        protected virtual UniTask OnWillOpen(CancellationToken token) => UniTask.CompletedTask;

        protected sealed override UniTask OnWillOpen(Unit args, CancellationToken token) => OnWillOpen(token);
    }

    /// <summary>将本次打开参数交给强类型回调。</summary>
    public abstract class PageView<T> : PageViewBase
    {
        /// <summary>在展示前根据本次参数准备内容。</summary>
        protected abstract UniTask OnWillOpen(T args, CancellationToken token);

        internal UniTask BindAsync(T args, CancellationToken token) => OnWillOpen(args, token);
    }
}
