using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Modu.UI
{
    /// <summary>每次打开创建一个新句柄。引用身份同时隔离根和展示代次。</summary>
    public abstract class UIHandle
    {
        /// <summary>本次展示使用的界面键标识。</summary>
        public string Key { get; }
        /// <summary>当前界面根为本次展示分配的编号。</summary>
        public long Id { get; }
        /// <summary>本次展示是否已经结束，重新打开会分配新句柄。</summary>
        public bool IsClosed { get; internal set; }

        // 保存稳定键和本次展示编号以隔离不同展示。
        internal UIHandle(string key, long id)
        {
            Key = key;
            Id = id;
        }

        // 为需要交付关闭结果的句柄提供完成入口。
        internal virtual void Complete(CloseReason reason, object value, Exception error) { }
    }

    /// <summary>用于返回、关闭或恢复指定页面的展示句柄。</summary>
    public sealed class PageHandle : UIHandle
    {
        // 创建与本次页面展示关联的句柄。
        internal PageHandle(string key, long id) : base(key, id) { }
    }

    /// <summary>弹窗关闭原因以及提交成功时的业务值。</summary>
    public readonly struct PopupOutcome<T>
    {
        private readonly T _value;
        /// <summary>本次弹窗展示或排队结束的原因。</summary>
        public CloseReason Reason { get; }
        /// <summary>仅提交成功时可读取，其他关闭原因下访问将抛出异常。</summary>
        public T Value => Reason == CloseReason.Submitted
            ? _value
            : throw new InvalidOperationException("未提交的弹窗没有业务返回值。");

        // 将关闭原因与可能存在的业务值一起传给等待者。
        internal PopupOutcome(CloseReason reason, T value)
        {
            Reason = reason;
            _value = value;
        }
    }

    /// <summary>供调用方独立等待本次弹窗结果的句柄。</summary>
    public sealed class PopupHandle<T> : UIHandle
    {
        private readonly UniTaskCompletionSource<PopupOutcome<T>> _closed = new();

        private UIContext _context;

        internal PopupHandle(UIContext context, string key, long id) : base(key, id) => _context = context;

        /// <summary>等待弹窗退出清理和焦点恢复，支持多个等待者。</summary>
        /// <param name="token">取消时请求关闭本次弹窗，清理完成后向发起取消的等待者抛出取消异常。</param>
        public UniTask<PopupOutcome<T>> WaitClosedAsync(CancellationToken token = default) =>
            token.CanBeCanceled && !IsClosed ? WaitWithCancellationAsync(token) : _closed.Task;

        private async UniTask<PopupOutcome<T>> WaitWithCancellationAsync(CancellationToken token)
        {
            using var registration = token.Register(() => UniTask.Post(() => _context?.CancelPopup(this)));
            var outcome = await _closed.Task;
            if (outcome.Reason == CloseReason.Cancelled)
                token.ThrowIfCancellationRequested();
            return outcome;
        }

        // 把关闭错误或带类型的结果交给所有等待者。
        internal override void Complete(CloseReason reason, object value, Exception error)
        {
            _context = null;
            if (error != null)
                _closed.TrySetException(error);
            else
                _closed.TrySetResult(new PopupOutcome<T>(reason, reason == CloseReason.Submitted ? (T)value : default));
        }
    }
}
