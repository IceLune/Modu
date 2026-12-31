using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace Modu.UI
{
    /// <summary>实例、展示、前台三种寿命独立管理。界面绑定不依赖 Unity 的启用回调。</summary>
    [RequireComponent(typeof(CanvasGroup))]
    public abstract partial class UIView : MonoBehaviour
    {
        [SerializeField, Tooltip("获得前台时优先选中的控件。")]
        private Selectable _defaultFocus;
        [SerializeField, Tooltip("是否允许系统返回键关闭此界面。")]
        private bool _allowBack = true;

        // 生命周期状态与令牌源分离，未读取令牌的界面无需分配或取消令牌源。
        private struct Lifetime
        {
            private CancellationTokenSource _source;
            public bool Active { get; private set; }
            public CancellationToken Token => Active
                ? (_source ??= new CancellationTokenSource()).Token
                : new CancellationToken(true);

            public void Begin() => Active = true;

            public void End()
            {
                Active = false;
                var source = _source;
                _source = null;
                if (source == null)
                    return;
                try
                {
                    source.Cancel();
                }
                catch (Exception error)
                {
                    Debug.LogException(error);
                }
                finally
                {
                    source.Dispose();
                }
            }
        }

        private Lifetime _instance;
        private Lifetime _open;
        private Lifetime _focus;
        private GameObject _selection;
        private bool _opened;
        private bool _closePrepared;
        private Exception _closeFailure;

        // 内部宿主负责弹窗结果交付，业务层只访问公共导航入口。
        internal UIContext Host { get; private set; }
        /// <summary>当前展示所属的界面上下文，提供导航和界面服务。</summary>
        protected IUIContext Context => Host;
        /// <summary>本次展示的句柄，关闭后清空，复用实例时会重新分配。</summary>
        protected UIHandle Handle { get; private set; }
        /// <summary>从创建实例持续到最终释放，进入缓存时仍有效。</summary>
        protected CancellationToken InstanceToken => _instance.Token;
        /// <summary>本次打开期间有效，关闭时在 OnDidClose 前取消。</summary>
        protected CancellationToken OpenToken => _open.Token;
        /// <summary>仅在前台有效，失去焦点时取消，再次获得焦点时重新创建。</summary>
        protected CancellationToken FocusToken => _focus.Token;
        // 统一控制当前视图的交互与射线拦截。
        internal CanvasGroup Group { get; private set; }
        // 该视图是否响应系统返回操作。
        internal bool AllowBack => _allowBack;

        /// <summary>请求关闭当前上下文。生命周期回调应随即结束，由外部流程等待关闭完成。</summary>
        protected void RequestShutdown() => Host.ShutdownAsync().Forget();

        /// <summary>立即隐藏当前宿主并请求退出账号。生命周期回调不等待清场。</summary>
        protected void RequestSignOut() => Host.SignOutAsync().Forget();

        #region 业务生命周期

        /// <summary>实例首次创建时调用一次，适合缓存组件和登记常驻监听。</summary>
        protected virtual void OnCreate() { }
        /// <summary>本次展示首次获得焦点前调用一次，从遮挡中恢复时不会重复调用。</summary>
        protected virtual void OnDidOpen() { }
        /// <summary>每次进入前台时调用，可恢复输入和前台任务。</summary>
        protected virtual void OnGainFocus() { }
        /// <summary>离开前台时调用，此时焦点令牌已取消，界面仍可能保持打开。</summary>
        protected virtual void OnLoseFocus() { }

        /// <summary>准备退场，操作仍可能取消，最终解绑应放在 OnDidClose。</summary>
        /// <param name="reason">发起本次关闭的原因。</param>
        /// <param name="token">关闭准备的取消信号，与本次展示的 OpenToken 相互独立。</param>
        protected virtual UniTask OnWillClose(CloseReason reason, CancellationToken token) => UniTask.CompletedTask;
        /// <summary>本次展示已结束，释放此次打开建立的订阅和资源。</summary>
        protected virtual void OnDidClose(CloseReason reason) { }
        /// <summary>实例最终释放时调用，清理跨多次展示持有的资源。</summary>
        protected virtual void OnDispose() { }

        // 用于核对视图实例和导航键的角色是否一致。
        internal abstract bool IsPopup { get; }

        #endregion

        #region 运行器调用

        /// <summary>从当前上下文所属容器获取外部持有的模型。</summary>
        protected T ResolveModel<T>() => (T)Host.ResolveModel(typeof(T));

        // 初始化实例令牌和输入状态，注入依赖后执行创建回调。
        internal void Create(UIContext context)
        {
            Host = context;
            Group = GetComponent<CanvasGroup>();
            if (!Group)
                throw new InvalidOperationException("根视图缺少 CanvasGroup。");
            _instance.Begin();
            SetInput(false);
            Host.InjectView(gameObject);
            OnCreate();
        }

        // 为本次展示建立独立令牌并开始绑定参数。
        internal void BeginOpen(UIHandle handle)
        {
            Handle = handle;
            _open.Begin();
        }

        // 同步切换交互能力和射线拦截，避免输入穿透。
        internal void SetInput(bool enabled)
        {
            Group.interactable = enabled;
            Group.blocksRaycasts = enabled;
        }

        // 区分首次打开和恢复前台，随后恢复控件选中状态。
        internal void Focus()
        {
            if (_focus.Active)
                return;

            // 快照重建可能先在后台准备，直到首次真正展示才报告打开完成。
            if (!_opened)
            {
                _opened = true;
                Notify(OnDidOpen);
            }
            _focus.Begin();
            SetInput(!Context.IsInputBlocked);
            Notify(OnGainFocus);
            if (!Context.IsInputBlocked)
                RestoreSelection(_selection);
        }

        // 优先恢复上次选中的有效子控件，不可用时尝试默认控件。
        internal void RestoreSelection(GameObject selection)
        {
            var system = UnityEngine.EventSystems.EventSystem.current;
            if (!system || system.alreadySelecting)
                return;

            var selected = selection && selection.transform.IsChildOf(transform) ? selection.GetComponent<Selectable>() : null;
            if (!selected || !selected.isActiveAndEnabled || !selected.IsInteractable())
                selected = _defaultFocus;
            system.SetSelectedGameObject(selected && selected.isActiveAndEnabled && selected.IsInteractable()
                ? selected.gameObject : null);
        }

        // 保存选中项并取消前台任务，保留本次打开的资源。
        internal void Blur()
        {
            if (!_focus.Active)
                return;

            var system = UnityEngine.EventSystems.EventSystem.current;
            if (system && !system.alreadySelecting)
            {
                var item = system.currentSelectedGameObject;
                _selection = item && item.transform.IsChildOf(transform) ? item : null;
                if (_selection)
                    system.SetSelectedGameObject(null);
            }

            SetInput(false);
            _focus.End();
            Notify(OnLoseFocus);
        }

        // 暂时隐藏实例，保留本次展示的绑定。
        internal void Suspend() => gameObject.SetActive(false);

        // 重新激活隐藏实例，焦点由导航器单独恢复。
        internal void Resume() => gameObject.SetActive(true);

        // 执行可取消的关闭准备，暂存失败以便最终关闭时报告。
        internal async UniTask PrepareCloseAsync(CloseReason reason, CancellationToken token)
        {
            try
            {
                await OnWillClose(reason, token);
            }
            catch (Exception error)
            {
                // 已经发起的关闭仍需完成结果交付，错误实例禁止入池。
                await UniTask.SwitchToMainThread();
                token.ThrowIfCancellationRequested();
                _closeFailure = error;
            }
            await UniTask.SwitchToMainThread();
            _closePrepared = true;
        }

        // 撤销本轮关闭准备，清除临时错误和准备标记。
        internal void CancelClose()
        {
            _closePrepared = false;
            _closeFailure = null;
        }

        // 结束前台和打开寿命，确保失败路径也会清空句柄。
        internal async UniTask CloseAsync(CloseReason reason)
        {
            Blur();
            if (!_open.Active)
                return;

            // 强制清场和打开回滚没有退场动画，仍然成对执行关闭回调。
            if (!_closePrepared)
                await PrepareCloseAsync(reason, CancellationToken.None);
            var failure = _closeFailure;

            _open.End();
            try
            {
                OnDidClose(reason);
            }
            catch (Exception error) when (failure != null)
            {
                throw new AggregateException(failure, error);
            }
            finally
            {
                _opened = false;
                CancelClose();
                _selection = null;
                Handle = null;
            }
            if (failure != null)
                throw failure;
        }

        // 终止实例寿命并触发一次最终释放回调。
        internal void DisposeView()
        {
            if (!_instance.Active)
                return;
            _instance.End();
            Notify(OnDispose);
        }

        // 隔离通知错误，避免焦点或取消监听器打断栈清理。
        private static void Notify(Action action)
        {
            try
            {
                action();
            }
            catch (Exception error)
            {
                Debug.LogException(error);
            }
        }

        #endregion
    }
}
