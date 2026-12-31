using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Modu.UI
{
    /// <summary>管理独立的导航栈、弹窗队列、界面提示和视图缓存。</summary>
    public interface IUIContext
    {
        #region 状态

        /// <summary>由场景或业务持有的界面宿主。</summary>
        RectTransform Host { get; }
        /// <summary>栈顶页面或弹窗的句柄，空栈时为空。</summary>
        UIHandle Current { get; }
        /// <summary>导航栈中的页面数量，不含弹窗。</summary>
        int PageCount { get; }
        /// <summary>导航栈中尚未关闭的弹窗数量。</summary>
        int PopupCount { get; }
        /// <summary>是否仍有导航操作等待完成。</summary>
        bool IsBusy { get; }

        #endregion

        #region 页面导航

        /// <summary>压入页面，同参数的顶页复用已有展示。仅用于无参页面。</summary>
        UniTask<PageHandle> PushAsync<TPage>(CancellationToken token = default) where TPage : PageView;
        /// <summary>压入页面，同参数的顶页复用已有展示。通常通过生成的单泛型扩展调用。</summary>
        UniTask<PageHandle> PushAsync<TPage, TArgs>(TArgs args, CancellationToken token = default)
            where TPage : PageView<TArgs>;
        /// <summary>替换顶页，不增加返回深度。仅用于无参页面。</summary>
        UniTask<PageHandle> ReplaceAsync<TPage>(CancellationToken token = default) where TPage : PageView;
        /// <summary>替换顶页，不增加返回深度。通常通过生成的单泛型扩展调用。</summary>
        UniTask<PageHandle> ReplaceAsync<TPage, TArgs>(TArgs args, CancellationToken token = default)
            where TPage : PageView<TArgs>;
        /// <summary>打开新根页，成功后清理旧栈。仅用于无参页面。</summary>
        UniTask<PageHandle> ResetAsync<TPage>(CancellationToken token = default) where TPage : PageView;
        /// <summary>打开新根页，成功后清理旧栈。通常通过生成的单泛型扩展调用。</summary>
        UniTask<PageHandle> ResetAsync<TPage, TArgs>(TArgs args, CancellationToken token = default)
            where TPage : PageView<TArgs>;
        /// <summary>退出当前页面，顶层存在弹窗时不越过弹窗。</summary>
        UniTask<BackResult> PopAsync(CancellationToken token = default);
        /// <summary>逆序关闭目标以上的页面，不让中间页依次获得焦点。</summary>
        UniTask<BackResult> PopToAsync(PageHandle target, CancellationToken token = default);

        #endregion

        #region 弹窗与队列

        /// <summary>进场后返回句柄。需要结果时调用句柄的 WaitClosedAsync。</summary>
        /// <param name="args">本次展示传入 OnWillOpen 的业务数据。</param>
        /// <param name="owner">所属界面，省略时捕获提交请求时的栈顶。</param>
        /// <param name="token">取消本次请求的令牌。</param>
        UniTask<PopupHandle<TResult>> OpenAsync<TPopup, TArgs, TResult>(TArgs args,
            UIHandle owner = null, CancellationToken token = default) where TPopup : PopupView<TArgs, TResult>;

        /// <summary>当前等待调度的弹窗请求数。</summary>
        int PendingCount { get; }
        /// <summary>按优先级排队，等待所属页面回到前台再展示弹窗。</summary>
        /// <param name="args">本次展示传入 OnWillOpen 的业务数据。</param>
        /// <param name="eventId">与所属页面和弹窗类型共同用于去重的事件编号。</param>
        /// <param name="owner">等待回到前台的所属页面。</param>
        /// <param name="priority">数值越大越优先，同级按入队顺序展示。</param>
        /// <param name="seconds">排队有效期，按真实秒数计算，不限制展示时长。</param>
        /// <param name="eligible">展示前复核业务条件，留空表示无需复核。</param>
        /// <param name="token">取消本次请求的令牌。</param>
        UniTask<PopupOutcome<TResult>> EnqueueAsync<TPopup, TArgs, TResult>(TArgs args,
            string eventId, PageHandle owner, int priority = 0, float seconds = 30,
            Func<bool> eligible = null, CancellationToken token = default) where TPopup : PopupView<TArgs, TResult>;

        #endregion

        #region 返回与关闭

        /// <summary>处理一次系统返回，优先关闭顶层弹窗。</summary>
        UniTask<BackResult> BackAsync(CancellationToken token = default);
        /// <summary>关闭指定展示及所属子弹窗，过期句柄不会影响新展示。</summary>
        UniTask<BackResult> CloseAsync(UIHandle handle);

        #endregion

        #region 常驻界面、提示与加载

        /// <summary>当前上下文是否因阻塞加载而暂停输入。</summary>
        bool IsInputBlocked { get; }
        /// <summary>尚未释放的加载请求数，包含非阻塞请求。</summary>
        int LoadingCount { get; }
        /// <summary>当前显示的短提示数量。</summary>
        int ToastCount { get; }
        /// <summary>创建常驻界面容器，使用指定字体显示系统提示。</summary>
        RectTransform CreateHud(Font font);
        /// <summary>展示短提示，持续时间以秒为单位。</summary>
        void Toast(string message, float seconds = 2);
        /// <summary>开始一次加载提示，释放返回的句柄以结束本次请求。</summary>
        IDisposable BeginLoading(string message, bool blocking);

        #endregion

        #region 预加载、缓存与快照

        /// <summary>本上下文待用的预制体数量，包含仍在加载的请求。</summary>
        int PreloadCount { get; }
        /// <summary>预加载页面或弹窗，业务数据在打开时传入。</summary>
        UniTask PreloadAsync<TView>(CancellationToken token = default) where TView : UIView;

        /// <summary>上下文内等待复用的空闲视图数量。</summary>
        int CachedCount { get; }
        /// <summary>当前上下文从缓存成功复用视图的累计次数。</summary>
        int CacheHits { get; }
        /// <summary>清空预加载与空闲缓存，可同时阻止当前活跃实例退场后重新入池。</summary>
        UniTask ClearCacheAsync(bool invalidateActive = false);
        /// <summary>回收支持快照的隐藏页面，保留导航句柄以便返回时重建。</summary>
        UniTask<bool> EvictHiddenAsync(PageHandle handle);

        #endregion

        #region 生命周期

        /// <summary>停止接收导航请求，等待视图和缓存资源释放。</summary>
        UniTask ShutdownAsync();
        /// <summary>立即隐藏账号宿主并永久关闭当前上下文。</summary>
        UniTask SignOutAsync();

        #endregion
    }
}
