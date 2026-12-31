using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Pool;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Modu.UI
{
    /// <summary>独立界面上下文。栈底为页面，模态弹窗按所属关系连续压在顶部。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public abstract partial class UIContext : MonoBehaviour, IUIContext
    {
        /// <summary>导航操作决定进场成功后如何处理旧栈。</summary>
        private enum Operation
        {
            /// <summary>保留现有页面并将新页压栈。</summary>
            Push,
            /// <summary>用新页替换当前页面。</summary>
            Replace,
            /// <summary>建立新根页并清理原导航栈。</summary>
            Reset,
            /// <summary>在所属视图上方展示模态弹窗。</summary>
            Popup
        }

        /// <summary>保存一次展示的句柄、视图、快照和关闭进度。</summary>
        private abstract class Entry
        {
            internal UIHandle Handle;
            internal UIView View;
            internal ViewKey Key;
            internal object Snapshot;
            internal int Version;
            internal GameObject Layer;
            internal UniTaskCompletionSource<BackResult> Closing;

            internal abstract UniTask OpenAsync(CancellationToken token);

            internal virtual Entry CopyForRestore(int version) =>
                throw new InvalidOperationException("只有页面可以恢复快照。");
        }

        // 异构栈只保存记录引用，参数始终保留在对应类型的字段中。
        private sealed class PageEntry<T> : Entry
        {
            internal T Args;

            internal bool Matches(ViewKey key, T args) =>
                Key == key && (typeof(T) == typeof(Unit) || EqualityComparer<T>.Default.Equals(Args, args));

            internal override UniTask OpenAsync(CancellationToken token)
            {
                View.BeginOpen(Handle);
                return ((PageView<T>)View).BindAsync(Args, token);
            }

            internal override Entry CopyForRestore(int version) =>
                new PageEntry<T> { Handle = Handle, Key = Key, Args = Args, Version = version };
        }

        private sealed class PopupEntry<TArgs, TResult> : Entry
        {
            internal TArgs Args;

            internal override UniTask OpenAsync(CancellationToken token)
            {
                View.BeginOpen(Handle);
                return ((PopupView<TArgs, TResult>)View).BindAsync(Args, token);
            }
        }

        private readonly List<Entry> _stack = new();
        // 关闭结果延后交付，避免等待者在导航栈调整期间发起新的操作。
        private List<(UIHandle handle, CloseReason reason, object value, Exception error)> _deliveries;
        private IViewProvider _provider;
        private IViewTransition _transition;
        private RectTransform _host;
        private Transform _staging;
        private ObjectPool<GameObject> _pageLayers;
        private ObjectPool<GameObject> _popupLayers;
        private GameObject _blocker;
        private Action<IUIContext> _closed;

        /// <inheritdoc/>
        public RectTransform Host => (RectTransform)transform;

        // 串行导航队列的末尾信号，后续操作等待前一项释放。
        private UniTaskCompletionSource _tail;
        private UniTaskCompletionSource _shutdown;
        private CancellationTokenSource _preparing;
        private long _nextId;
        // 重置或关停时递增，使排队中的旧请求失效。
        private int _generation;
        // 标记正在执行的界面回调，防止回调重入导航调度器。
        private bool _hook;
        private bool _loading;
        // 仅连续同意图的 Push 共享准备过程，任何其它入队操作都会截断共享。
        private Entry _pushEntry;
        private UniTaskCompletionSource<PageHandle> _push;
        private Action<GameObject> _inject;
        private Func<Type, object> _resolve;

        /// <summary>由上下文接入容器，视图首次创建时注入，模型按需解析。</summary>
        protected void ConfigureInjection(Action<GameObject> inject, Func<Type, object> resolve)
        {
            _inject = inject;
            _resolve = resolve;
        }

        internal void InjectView(GameObject view) => _inject?.Invoke(view);

        internal object ResolveModel(Type type) => _resolve?.Invoke(type) ??
            throw new InvalidOperationException($"{GetType().Name} 未提供 {type.Name}，请配置容器或传入模型。");

        // 当前栈顶记录，空栈时没有前台展示。
        private Entry Top => _stack.Count > 0 ? _stack[^1] : null;
        /// <summary>栈顶页面或弹窗的句柄，空栈时为空。</summary>
        public UIHandle Current => Top?.Handle;
        /// <summary>导航栈中的页面数量，不含弹窗。</summary>
        public int PageCount { get; private set; }
        /// <summary>导航栈中尚未关闭的弹窗数量。</summary>
        public int PopupCount => _stack.Count - PageCount;
        /// <summary>是否仍有导航操作等待完成。</summary>
        public bool IsBusy => _tail != null;

        // 通知诊断模块开始观察当前上下文。
        partial void Observe();
        // 通知诊断模块移除当前上下文。
        partial void Unobserve();
        // 记录指定句柄的导航动作。
        partial void Trace(UIHandle handle, string action);
        partial void BeginSample();
        partial void MarkPrefabReady(bool warmed);
        partial void MarkViewReady(bool reused);
        partial void MarkBound();
        partial void MarkAnimating();
        partial void MarkAnimated();
        partial void EndSample(string key, bool reset);

        #region 组装与导航

        /// <summary>在创建 UIService 前指定该上下文的加载、转场和缓存策略。</summary>
        /// <param name="provider">安装 YooAsset 时默认使用资源包，否则请传入已注册预制体的本地提供者。</param>
        /// <param name="transition">默认使用淡入淡出转场。</param>
        /// <param name="cache">显式传入时覆盖 Inspector，省略时使用当前上下文的缓存设置。</param>
        public void Configure(IViewProvider provider = null, IViewTransition transition = null,
            IViewCachePolicy cache = null)
        {
            EnsureUnbound();
            if (cache != null && cache.Capacity < 1)
                throw new ArgumentOutOfRangeException(nameof(cache));
            _provider = provider;
            _transition = transition;
            _cache = cache;
        }

        internal IViewProvider Provider => _provider;

        internal void EnsureUnbound()
        {
            EnsureMainThread();
            if (_shutdown != null)
                throw new ObjectDisposedException(GetType().Name);
            if (_closed != null)
                throw new InvalidOperationException($"界面上下文 {GetType().Name} 已绑定服务。");
        }

        internal void Initialize(IViewProvider provider, Action<IUIContext> closed)
        {
            _cache ??= _cacheSettings.Build();
            _host = Host;
            _provider = provider;
            _transition ??= new FadeTransition();
            _closed = closed;
            _staging = Layer("准备区", false).transform;
            _staging.gameObject.SetActive(false);
            _pageLayers = CreateLayerPool(false);
            _popupLayers = CreateLayerPool(true);
            _blocker = Layer("转场输入锁", true, true);
            _blocker.SetActive(false);
            Application.lowMemory += OnLowMemory;
            Observe();
        }

        /// <inheritdoc/>
        public UniTask<PageHandle> PushAsync<TPage>(CancellationToken token = default) where TPage : PageView =>
            PushAsync<TPage, Unit>(Unit.Value, token);

        /// <inheritdoc/>
        public UniTask<PageHandle> PushAsync<TPage, TArgs>(TArgs args, CancellationToken token = default)
            where TPage : PageView<TArgs>
        {
            EnsureAvailable();
            var key = ViewKey.For(typeof(TPage));
            if (_pushEntry is PageEntry<TArgs> pending && pending.Matches(key, args))
                return _push.Task.AttachExternalCancellation(token);

            var result = new UniTaskCompletionSource<PageHandle>();
            _push = result;
            var entry = new PageEntry<TArgs> { Key = key, Args = args };
            _pushEntry = entry;
            PushOnceAsync().Forget();
            return result.Task;

            // 首个调用控制事务，后来的等待者只控制自己的等待。
            async UniTask PushOnceAsync()
            {
                try
                {
                    var handle = await NavigateAsync(entry, Operation.Push, token);
                    ClearPush(result);
                    result.TrySetResult(handle);
                }
                catch (OperationCanceledException error)
                {
                    ClearPush(result);
                    result.TrySetCanceled(error.CancellationToken);
                }
                catch (Exception error)
                {
                    ClearPush(result);
                    result.TrySetException(error);
                }
            }
        }

        // 不允许旧请求完成时清除已替换的请求。
        private void ClearPush(UniTaskCompletionSource<PageHandle> request)
        {
            if (request != _push)
                return;
            _push = null;
            _pushEntry = null;
        }

        /// <inheritdoc/>
        public UniTask<PageHandle> ReplaceAsync<TPage>(CancellationToken token = default) where TPage : PageView =>
            ReplaceAsync<TPage, Unit>(Unit.Value, token);

        /// <inheritdoc/>
        public UniTask<PageHandle> ReplaceAsync<TPage, TArgs>(TArgs args, CancellationToken token = default)
            where TPage : PageView<TArgs> =>
            NavigateAsync(new PageEntry<TArgs> { Key = ViewKey.For(typeof(TPage)), Args = args },
                Operation.Replace, token);

        /// <inheritdoc/>
        public UniTask<PageHandle> ResetAsync<TPage>(CancellationToken token = default) where TPage : PageView =>
            ResetAsync<TPage, Unit>(Unit.Value, token);

        /// <inheritdoc/>
        public UniTask<PageHandle> ResetAsync<TPage, TArgs>(TArgs args, CancellationToken token = default)
            where TPage : PageView<TArgs>
        {
            EnsureAvailable();
            token.ThrowIfCancellationRequested();
            var entry = new PageEntry<TArgs> { Key = ViewKey.For(typeof(TPage)), Args = args };
            _generation++;
            _preparing?.Cancel();
            return NavigateAsync(entry, Operation.Reset, token);
        }

        // 在执行时检查栈，避免排队期间重复创建页面。
        private UniTask<PageHandle> NavigateAsync<T>(PageEntry<T> entry, Operation operation,
            CancellationToken token)
        {
            EnsureAvailable();
            var key = entry.Key;
            if (operation != Operation.Push)
                ClearPush(_push);
            return ScheduleAsync(ExecuteAsync, token);

            // 同名不同参数须显式替换，禁止偷偷复用旧参数。
            async UniTask<PageHandle> ExecuteAsync()
            {
                if (operation != Operation.Reset)
                {
                    if (PopupCount != 0)
                        throw new InvalidOperationException("存在模态弹窗，先关闭弹窗或显式重置。");
                    var index = _stack.FindIndex(item => item.Key == key);
                    if (index >= 0)
                    {
                        if (index != PageCount - 1)
                            throw new InvalidOperationException("页面已在栈中，请使用 PopToAsync。");
                        if (operation == Operation.Push)
                        {
                            if (Top is PageEntry<T> page && page.Matches(key, entry.Args))
                                return (PageHandle)Current;
                            throw new InvalidOperationException("顶页参数不同，请使用 ReplaceAsync。");
                        }
                    }
                }

                var handle = new PageHandle(key.Id, ++_nextId);
                entry.Handle = handle;
                await EnterAsync(entry, operation, token);
                return handle;
            }
        }

        /// <inheritdoc/>
        public UniTask<PopupHandle<TResult>> OpenAsync<TPopup, TArgs, TResult>(TArgs args,
            UIHandle owner = null, CancellationToken token = default) where TPopup : PopupView<TArgs, TResult>
        {
            EnsureAvailable();
            var key = ViewKey.For(typeof(TPopup));
            owner ??= Current;
            ClearPush(_push);
            return ScheduleAsync(ExecuteAsync, token);

            // 每个弹窗的直接拥有者必须是当时的栈顶。
            async UniTask<PopupHandle<TResult>> ExecuteAsync()
            {
                if (owner == null || owner != Current || owner.IsClosed)
                    throw new InvalidOperationException("弹窗所属界面已失效或不在前台。");
                if (_stack.Exists(item => item.Key == key))
                    throw new InvalidOperationException("当前窗口栈已打开此弹窗。");
                var handle = new PopupHandle<TResult>(this, key.Id, ++_nextId);
                var entry = new PopupEntry<TArgs, TResult> { Key = key, Handle = handle, Args = args };
                await EnterAsync(entry, Operation.Popup, token);
                return handle;
            }
        }

        // 取消可能来自后台线程，回到主线程后再次确认展示身份。
        internal void CancelPopup(UIHandle handle)
        {
            if (!handle.IsClosed && _shutdown == null)
                CloseCoreAsync(handle, CloseReason.Cancelled, null).Forget();
        }

        /// <summary>仅返回页面，不越过弹窗。</summary>
        public UniTask<BackResult> PopAsync(CancellationToken token = default)
        {
            EnsureAvailable();
            if (IsBusy)
                return UniTask.FromResult(BackResult.Busy);
            if (PopupCount != 0)
                return UniTask.FromResult(BackResult.Blocked);
            return BackAsync(token);
        }

        /// <summary>优先关闭顶层弹窗，根页面返回 AtRoot。</summary>
        public UniTask<BackResult> BackAsync(CancellationToken token = default)
        {
            EnsureMainThread();
            token.ThrowIfCancellationRequested();
            if (IsInputBlocked)
                return UniTask.FromResult(BackResult.Blocked);
            if (_loading && _shutdown == null && _preparing != null && !_preparing.IsCancellationRequested)
            {
                _preparing.Cancel();
                return UniTask.FromResult(BackResult.Handled);
            }
            if (IsBusy || _shutdown != null)
                return UniTask.FromResult(BackResult.Busy);
            if (Top == null || _stack.Count == 1)
                return UniTask.FromResult(BackResult.AtRoot);
            if (!Top.View.AllowBack)
                return UniTask.FromResult(BackResult.Blocked);
            return CloseCoreAsync(Current, CloseReason.Back, null, token);
        }

        /// <summary>返回指定页面，中间页按逆序关闭，不恢复中间焦点。</summary>
        public UniTask<BackResult> PopToAsync(PageHandle target, CancellationToken token = default)
        {
            EnsureAvailable();
            if (IsBusy || PopupCount > 0)
                return UniTask.FromResult(IsBusy ? BackResult.Busy : BackResult.Blocked);
            var index = _stack.FindIndex(entry => entry.Handle == target);
            if (index < 0 || target == Current)
                return UniTask.FromResult(BackResult.Stale);
            return CloseCoreAsync(_stack[index + 1].Handle, CloseReason.Back, null, token);
        }

        /// <summary>关闭指定展示及其子弹窗，旧句柄不会影响重新打开的实例。</summary>
        public UniTask<BackResult> CloseAsync(UIHandle handle)
        {
            EnsureMainThread();
            if (handle == null || handle.IsClosed || _shutdown != null || !_stack.Exists(item => item.Handle == handle))
                return UniTask.FromResult(BackResult.Stale);
            if (handle is PageHandle && handle != Current)
                return UniTask.FromResult(BackResult.Blocked);
            EnsureAvailable();
            return CloseCoreAsync(handle, CloseReason.Dismissed, null);
        }

        // 校验弹窗句柄后按已提交状态交付结果。
        internal bool TrySubmit<T>(PopupHandle<T> handle, T value) =>
            TryFinish(handle, CloseReason.Submitted, value);

        // 使用未提交结果的关闭原因结束弹窗。
        internal bool TryDismiss(UIHandle handle) => TryFinish(handle, CloseReason.Dismissed, null);

        // 按钮只有在成为当前展示时才可提交，第一次提交立即取得关闭权。
        private bool TryFinish(UIHandle handle, CloseReason reason, object value)
        {
            if (handle == null || handle != Current || IsBusy || IsInputBlocked || Top.Closing != null || _shutdown != null)
                return false;
            CloseCoreAsync(handle, reason, value).Forget();
            return true;
        }

        #endregion

        #region 进入与回滚

        // 提交之前始终保留旧栈，失败只释放新实例。
        private async UniTask EnterAsync(Entry next, Operation operation, CancellationToken token)
        {
            using var pending = CancellationTokenSource.CreateLinkedTokenSource(token);
            _preparing = pending;
            var old = Top;
            var key = next.Key;
            var handle = next.Handle;
            next.Version = _version;
            Trace(handle, "开始加载");
            var step = "加载";
            var blurred = false;
            try
            {
                _loading = true;
                BeginSample();
                next.View = operation == Operation.Reset ? null : await TakeCachedAsync(key.ViewType);
                var reused = next.View != null;
                if (!reused)
                    next.View = await CreateViewAsync(key, pending.Token);
                await UniTask.SwitchToMainThread();
                pending.Token.ThrowIfCancellationRequested();
                _loading = false;
                if (!key.Accepts(next.View))
                    throw new InvalidOperationException($"期望组件 {key.ViewType.FullName}");

                MarkViewReady(reused);
                step = "初始化";
                _hook = true;
                if (!reused)
                    next.View.Create(this);
                Trace(handle, reused ? "缓存命中" : "实例创建");
                step = "绑定";
                await next.OpenAsync(pending.Token);
                await UniTask.SwitchToMainThread();
                pending.Token.ThrowIfCancellationRequested();
                _hook = false;
                MarkBound();
                Trace(handle, "绑定完成");
                step = "进场";
                next.Layer = RentLayer(key.Id, operation == Operation.Popup);
                if (_notice)
                {
                    _notice.transform.SetAsLastSibling();
                    _shade.transform.SetAsLastSibling();
                }
                _blocker.transform.SetAsLastSibling();
                next.View.transform.SetParent(next.Layer.transform, false);
                next.View.Group.alpha = 0;
                next.View.gameObject.SetActive(true);
                old?.View.Blur();
                blurred = true;
                MarkAnimating();
                await _transition.PlayAsync(next.View.Group, true, pending.Token);
                await UniTask.SwitchToMainThread();
                pending.Token.ThrowIfCancellationRequested();
                next.View.Group.alpha = 1;
                MarkAnimated();
            }
            catch (Exception error)
            {
                await UniTask.SwitchToMainThread();
                Trace(handle, "回滚 " + step + " " + error.GetType().Name);
                var cleanup = await ReleaseAsync(next, CloseReason.Rollback);
                if (blurred && _shutdown == null)
                    old?.View.Focus();
                if (cleanup == null && error is OperationCanceledException && pending.IsCancellationRequested)
                    throw new OperationCanceledException(token.IsCancellationRequested ? token : pending.Token);
                throw new UIException(handle, step, error, cleanup);
            }
            finally
            {
                _loading = false;
                _preparing = null;
                _hook = false;
            }

            // 提交后不再接受本次调用令牌的取消。
            Exception cleanupFailure = null;
            if (operation == Operation.Reset)
            {
                cleanupFailure = await RemoveAsync(0, CloseReason.OwnerClosed, null);
                try
                {
                    await TrimAsync(0);
                }
                catch (Exception error)
                {
                    cleanupFailure = cleanupFailure == null ? error : new AggregateException(cleanupFailure, error);
                }
            }
            else if (operation == Operation.Replace && old != null)
                cleanupFailure = await RemoveAsync(_stack.Count - 1, CloseReason.Replaced, null);
            else if (operation == Operation.Push)
                old?.View.Suspend();

            _stack.Add(next);
            EndSample(key.Id, operation == Operation.Reset);
            Trace(handle, "进入前台");
            if (operation != Operation.Popup)
                PageCount++;
            if (_shutdown == null)
                next.View.Focus();
            if (cleanupFailure != null)
                throw new UIException(handle, "已提交，旧界面清理", cleanupFailure);
        }

        #endregion

        #region 退出与资源回收

        // 同一次展示的多个关闭调用共享结果，禁止重复执行退出钩子。
        private UniTask<BackResult> CloseCoreAsync(UIHandle handle, CloseReason reason, object value,
            CancellationToken token = default)
        {
            ClearPush(_push);
            var entry = _stack.Find(item => item.Handle == handle);
            if (entry == null)
                return UniTask.FromResult(BackResult.Stale);
            if (entry.Closing != null)
                return entry.Closing.Task;
            if (entry == _stack[0])
                return UniTask.FromResult(BackResult.AtRoot);
            var completion = new UniTaskCompletionSource<BackResult>();
            entry.Closing = completion;
            CloseOnceAsync().Forget();
            return completion.Task;

            // 关闭失败后允许重试，不保留已取消的完成源。
            async UniTask CloseOnceAsync()
            {
                try
                {
                    completion.TrySetResult(await ScheduleAsync(ExitAsync, token));
                }
                catch (OperationCanceledException error)
                {
                    entry.Closing = null;
                    completion.TrySetCanceled(error.CancellationToken);
                }
                catch (Exception error)
                {
                    entry.Closing = null;
                    completion.TrySetException(error);
                }
            }

            // 仅动画完成后才移除记录，动画取消需要恢复旧焦点。
            async UniTask<BackResult> ExitAsync()
            {
                var index = _stack.IndexOf(entry);
                if (index < 1)
                    return BackResult.Stale;
                var previous = Top.View;
                var restorePage = index < PageCount;
                if (restorePage && !_stack[index - 1].View)
                    await RestoreAsync(_stack[index - 1], token);
                Trace(entry.Handle, "开始退场");
                previous.Blur();
                try
                {
                    // 跨页返回时，只有最顶层播放动画。其余记录在移除时依次清理。
                    _hook = true;
                    var cause = entry == Top ? reason : CloseReason.OwnerClosed;
                    await previous.PrepareCloseAsync(cause, token);
                    _hook = false;
                    token.ThrowIfCancellationRequested();
                    await _transition.PlayAsync(previous.Group, false, token);
                    await UniTask.SwitchToMainThread();
                    token.ThrowIfCancellationRequested();
                }
                catch
                {
                    await UniTask.SwitchToMainThread();
                    _hook = false;
                    previous.CancelClose();
                    previous.Group.alpha = 1;
                    previous.Focus();
                    throw;
                }

                var cleanup = await RemoveAsync(index, reason, value);
                if (_shutdown == null)
                {
                    if (restorePage)
                        Top.View.Resume();
                    Top.View.Focus();
                    Trace(Top.Handle, "恢复前台");
                }
                if (cleanup != null && entry.Handle is PageHandle)
                    throw cleanup;
                return BackResult.Handled;
            }
        }

        // 从最上层开始清理，直到指定记录，结果延迟到调度器释放后交付。
        private async UniTask<Exception> RemoveAsync(int index, CloseReason reason, object value)
        {
            Exception failure = null;
            while (_stack.Count > index)
            {
                var item = Top;
                var cause = _stack.Count == index + 1 ? reason : CloseReason.OwnerClosed;
                _stack.RemoveAt(_stack.Count - 1);
                if (item.Handle is PageHandle)
                    PageCount--;
                var error = await ReleaseAsync(item, cause);
                Trace(item.Handle, error == null ? "退出 " + cause : "清理异常 " + error.GetType().Name);
                if (error != null)
                    failure = failure == null ? error : new AggregateException(failure, error);
                if (item.Handle is PageHandle)
                    continue;
                _deliveries ??= ListPool<(UIHandle, CloseReason, object, Exception)>.Get();
                _deliveries.Add((item.Handle, cause, value, error));
            }
            return failure;
        }

        // 无论绑定或退出在哪一步失败，都尝试归还提供者的实例。
        private async UniTask<Exception> ReleaseAsync(Entry entry, CloseReason reason, bool closeHandle = true)
        {
            if (closeHandle)
                entry.Handle.IsClosed = true;
            Exception error = null;
            _hook = true;
            try
            {
                if (entry.View)
                    await entry.View.CloseAsync(reason);
            }
            catch (Exception exception)
            {
                error = exception;
            }
            try
            {
                await UniTask.SwitchToMainThread();
                if (entry.View && error == null && CanCache(entry, reason))
                {
                    entry.View.gameObject.SetActive(false);
                    entry.View.transform.SetParent(_staging, false);
                    entry.View.SetInput(false);
                    entry.View.Group.alpha = 1;
                    _idle.Add((entry.Key.ViewType, entry.View));
                    await TrimAsync(_cache.Capacity);
                }
                else if (!ReferenceEquals(entry.View, null))
                {
                    if (entry.View)
                    {
                        entry.View.DisposeView();
                        // 本地提供者可能在帧末才销毁视图，先解除与展示层的关联。
                        if (entry.Layer && _staging && entry.View.transform.parent == entry.Layer.transform)
                            entry.View.transform.SetParent(_staging, false);
                    }
                    await _provider.ReleaseAsync(entry.View);
                }
            }
            catch (Exception exception)
            {
                error = error == null ? exception : new AggregateException(error, exception);
            }
            finally
            {
                if (entry.Layer)
                {
                    entry.Layer.SetActive(false);
                    if (_shutdown == null && error == null && entry.Layer.transform.childCount == 0)
                        (entry.Key.IsPopup ? _popupLayers : _pageLayers).Release(entry.Layer);
                    else
                        Object.Destroy(entry.Layer);
                    entry.Layer = null;
                }
                _hook = false;
            }
            return error == null ? null : new UIException(entry.Handle, "退出清理", error);
        }

        /// <summary>停止接收请求，清理整个根并等待所有实例归还。</summary>
        public UniTask ShutdownAsync() => StopAsync(false);

        /// <summary>立即隐藏账号专属宿主并永久关闭旧根。登录界面须使用独立宿主。</summary>
        public UniTask SignOutAsync() => StopAsync(true);

        /// <summary>场景销毁时兜底关闭，派生类重写时须调用基类。</summary>
        protected virtual void OnDestroy()
        {
            if (_shutdown == null && _closed != null)
                ShutdownAsync().Forget();
        }

        // 先拒绝旧账号请求，再触发宿主的禁用回调。
        private UniTask StopAsync(bool hideHost)
        {
            EnsureMainThread();
            if (hideHost && _shutdown != null && _host)
                _host.gameObject.SetActive(false);
            if (_shutdown != null)
                return _shutdown.Task;
            Application.lowMemory -= OnLowMemory;
            _shutdown = new UniTaskCompletionSource();
            ClosePendingTickets();
            if (hideHost && _host)
                _host.gameObject.SetActive(false);
            _generation++;
            _preparing?.Cancel();
            ShutdownCoreAsync().Forget();
            return _shutdown.Task;
        }

        // 销毁容器之前先排空正在执行的操作。
        private async UniTask ShutdownCoreAsync()
        {
            Exception shutdownError = null;
            try
            {
                var error = await ScheduleAsync(async () =>
                {
                    if (_reclaiming != null)
                        await _reclaiming.Task;
                    var draining = ClearPreloadsAsync();
                    var failure = await RemoveAsync(0, CloseReason.Shutdown, null);
                    await draining;
                    await WaitForAbandonedAsync();
                    try
                    {
                        await TrimAsync(0);
                    }
                    catch (Exception cleanup)
                    {
                        return failure == null ? cleanup : new AggregateException(failure, cleanup);
                    }
                    return failure;
                }, default);
                if (error != null)
                    throw error;
            }
            catch (Exception error)
            {
                shutdownError = error;
            }
            try
            {
                _pageLayers.Clear();
                _popupLayers.Clear();
                DisposeOverlays();
                Unobserve();
                if (_blocker)
                    Object.Destroy(_blocker);
                if (_staging)
                    Object.Destroy(_staging.gameObject);
            }
            catch (Exception error)
            {
                shutdownError = shutdownError == null ? error : new AggregateException(shutdownError, error);
            }
            var closed = _closed;
            _closed = null;
            _provider = null;
            _transition = null;
            _cache = null;
            try
            {
                closed?.Invoke(this);
            }
            catch (Exception error)
            {
                shutdownError = shutdownError == null ? error : new AggregateException(shutdownError, error);
            }
            if (shutdownError == null)
                _shutdown.TrySetResult();
            else
                _shutdown.TrySetException(shutdownError);
        }

        #endregion

        #region 串行调度

        // 每个操作等待前一个操作的完成信号，异常不污染后续请求。
        private async UniTask<T> ScheduleAsync<T>(Func<UniTask<T>> operation, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var generation = _generation;
            var previous = _tail;
            var gate = new UniTaskCompletionSource();
            _tail = gate;
            if (previous != null)
                await previous.Task;
            try
            {
                token.ThrowIfCancellationRequested();
                if (generation != _generation)
                    throw new OperationCanceledException("界面上下文已重置。");
                if (_blocker)
                {
                    _blocker.transform.SetAsLastSibling();
                    _blocker.SetActive(true);
                }
                return await operation();
            }
            finally
            {
                if (_tail == gate)
                {
                    _tail = null;
                    if (_shutdown == null)
                    {
                        SortOverlays();
                        if (IsInputBlocked || _pendingUnlock)
                            RefreshLoading();
                    }
                    if (_blocker)
                        _blocker.SetActive(false);
                }
                // 释放调度门可能同步进入下一次操作，先移交当前批次的所有权。
                var deliveries = _deliveries;
                _deliveries = null;
                gate.TrySetResult();
                if (deliveries != null)
                {
                    try
                    {
                        foreach (var item in deliveries)
                            item.handle.Complete(item.reason, item.value, item.error);
                    }
                    finally
                    {
                        ListPool<(UIHandle, CloseReason, object, Exception)>.Release(deliveries);
                    }
                }
            }
        }

        // 限制生命周期内部递归等待自身操作。
        private void EnsureAvailable()
        {
            EnsureMainThread();
            if (_shutdown != null)
                throw new ObjectDisposedException(GetType().Name);
            if (_closed == null)
                throw new InvalidOperationException($"请先将 {GetType().Name} 传入 UIService 构造函数。");
            if (_hook)
                throw new InvalidOperationException("生命周期回调内不可等待同一上下文导航。");
        }

        // Unity 层级和事件系统仅在主线程访问。
        private static void EnsureMainThread()
        {
            if (!PlayerLoopHelper.IsMainThread)
                throw new InvalidOperationException("界面导航必须在主线程调用。");
        }

        // 只保留空层，页面与带遮罩的弹窗分池，不持有视图和资源租约。
        private ObjectPool<GameObject> CreateLayerPool(bool popup) =>
            new(() => Layer(string.Empty, popup), actionOnDestroy: layer => Object.Destroy(layer),
                defaultCapacity: 2, maxSize: 8);

        private GameObject RentLayer(string label, bool popup)
        {
            var layer = (popup ? _popupLayers : _pageLayers).Get();
            layer.name = label;
            layer.transform.SetAsLastSibling();
            layer.SetActive(true);
            return layer;
        }

        // 创建铺满根节点的展示容器，模态层与输入锁独立拦截射线。
        private GameObject Layer(string label, bool intercept, bool transparent = false)
        {
            var layer = new GameObject(label, typeof(RectTransform));
            var rect = (RectTransform)layer.transform;
            rect.SetParent(_host, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            if (intercept)
                layer.AddComponent<Image>().color = transparent ? Color.clear : new Color(0, 0, 0, 0.56f);
            return layer;
        }

        #endregion
    }
}
