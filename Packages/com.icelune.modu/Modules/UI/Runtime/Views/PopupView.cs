using System.Threading;
using Cysharp.Threading.Tasks;

namespace Modu.UI
{
    /// <summary>无参弹窗基类，向调用方提交指定类型的结果。</summary>
    public abstract class PopupView<TResult> : PopupView<Unit, TResult>
    {
        /// <summary>不需要本次打开参数时准备内容。</summary>
        protected virtual UniTask OnWillOpen(CancellationToken token) => UniTask.CompletedTask;

        protected sealed override UniTask OnWillOpen(Unit args, CancellationToken token) => OnWillOpen(token);
    }

    /// <summary>接收强类型参数并提交指定类型的结果。</summary>
    public abstract class PopupView<TArgs, TResult> : UIView
    {
        internal sealed override bool IsPopup => true;

        /// <summary>在展示前根据本次参数准备内容。</summary>
        protected abstract UniTask OnWillOpen(TArgs args, CancellationToken token);

        internal UniTask BindAsync(TArgs args, CancellationToken token) => OnWillOpen(args, token);

        /// <summary>尝试提交本次弹窗的业务值，返回请求是否被接受。</summary>
        protected bool TrySubmit(TResult value) => Host.TrySubmit((PopupHandle<TResult>)Handle, value);
        /// <summary>尝试不带业务值关闭弹窗，返回请求是否被接受。</summary>
        protected bool TryDismiss() => Host.TryDismiss(Handle);
    }
}
