using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Pool;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Modu.UI
{
    /// <summary>管理常驻界面、短提示和可嵌套的加载遮罩。</summary>
    public partial class UIContext
    {
        /// <summary>以独立句柄管理每次加载提示，释放时只撤销本次请求。</summary>
        private sealed class LoadingLease : IDisposable
        {
            internal UIContext Context;
            internal bool Blocking;
            internal string Message;

            /// <summary>仅归还当前操作的租约。</summary>
            public void Dispose()
            {
                EnsureMainThread();
                if (Context == null)
                    return;
                var root = Context;
                Context = null;
                root._leases.Remove(this);
                root.RefreshLoading();
            }
        }

        private readonly List<LoadingLease> _leases = new();
        private const int ToastLimit = 3;
        private readonly List<(Text label, double deadline)> _toasts = new(ToastLimit);
        private ObjectPool<Text> _toastPool;
        private bool _expiring;
        private Image _activeMask;
        private GameObject _hud;
        private GameObject _notice;
        private Image _shade;
        private Text _caption;
        private GameObject _savedSelection;
        private bool _pendingUnlock;
        private Font _overlayFont;

        /// <inheritdoc/>
        public bool IsInputBlocked { get; private set; }
        /// <summary>尚未释放的加载请求数，包含非阻塞请求。</summary>
        public int LoadingCount => _leases.Count;
        /// <summary>当前显示的短提示数量。</summary>
        public int ToastCount => _toasts.Count;

        #region 公共接口

        /// <summary>创建常驻信息层，返回可挂载自定义内容的容器。提示文字使用调用方提供的字体。</summary>
        public RectTransform CreateHud(Font font)
        {
            EnsureAvailable();
            _overlayFont = font ? font : throw new ArgumentNullException(nameof(font));
            if (!_hud)
            {
                _hud = Layer("常驻信息", false);
                var group = _hud.AddComponent<CanvasGroup>();
                group.interactable = false;
                group.blocksRaycasts = false;
                _notice = Layer("提示", false);
                _toastPool = new ObjectPool<Text>(() => Label(_notice.transform, "短提示"),
                    actionOnRelease: HideToast, actionOnDestroy: text => Object.Destroy(text.gameObject),
                    defaultCapacity: ToastLimit, maxSize: ToastLimit);
                _shade = Layer("加载遮罩", true).GetComponent<Image>();
                _caption = Label(_shade.transform, "加载状态");
                _shade.gameObject.SetActive(false);
                SortOverlays();
            }
            return (RectTransform)_hud.transform;
        }

        /// <summary>最多同时显示三条提示，真实时间到期后移除。</summary>
        public void Toast(string message, float seconds = 2)
        {
            CheckOverlays();
            if (seconds <= 0 || float.IsNaN(seconds) || float.IsInfinity(seconds))
                throw new ArgumentOutOfRangeException(nameof(seconds));
            if (_toasts.Count == ToastLimit)
                RemoveToast(0);
            var text = _toastPool.Get();
            text.font = _overlayFont;
            text.text = message;
            text.gameObject.SetActive(true);
            _toasts.Add((text, Time.realtimeSinceStartupAsDouble + seconds));
            ArrangeToasts();
            if (!_expiring)
                ExpireAsync().Forget();
        }

        /// <summary>调用方通过 using 控制操作寿命。任一阻塞租约存在时禁止下层交互。</summary>
        public IDisposable BeginLoading(string message, bool blocking)
        {
            CheckOverlays();
            var lease = new LoadingLease { Context = this, Message = message, Blocking = blocking };
            _leases.Add(lease);
            RefreshLoading();
            return lease;
        }

        #endregion

        #region 层级与输入

        // 字体由宿主管理，避免框架假设系统安装了特定字体。
        private void CheckOverlays()
        {
            EnsureAvailable();
            if (!_shade)
                throw new InvalidOperationException("请先调用 CreateHud 配置提示字体。");
        }

        // 常驻信息在页面之上、模态层之下。
        private void SortOverlays()
        {
            // 只有最上面的全屏模态遮罩需要接收射线。业务控件的设置保持不变。
            var mask = PopupCount > 0 ? Top.Layer.GetComponent<Image>() : null;
            if (_activeMask != mask)
            {
                if (_activeMask)
                    _activeMask.raycastTarget = false;
                _activeMask = mask;
                if (mask)
                    mask.raycastTarget = true;
            }
            if (!_hud)
                return;
            _hud.transform.SetAsLastSibling();
            for (var i = PageCount; i < _stack.Count; i++)
                _stack[i].Layer.transform.SetAsLastSibling();
            _notice.transform.SetAsLastSibling();
            _shade.transform.SetAsLastSibling();
            _blocker.transform.SetAsLastSibling();
        }

        // 阻塞期间保留展示与焦点令牌，只暂停实际输入。
        private void RefreshLoading()
        {
            var wasBlocked = IsInputBlocked;
            var blocker = _leases.FindLast(item => item.Blocking);
            IsInputBlocked = blocker != null;
            if (_shade)
            {
                _shade.gameObject.SetActive(_leases.Count > 0);
                _shade.raycastTarget = IsInputBlocked;
                _shade.color = blocker != null ? new Color(0, 0, 0, 0.72f) : Color.clear;
                _caption.text = _leases.Count == 0 ? string.Empty : (blocker ?? _leases[^1]).Message;
            }
            var system = EventSystem.current;
            if (IsInputBlocked)
            {
                if (Top != null && Top.View)
                    Top.View.SetInput(false);
                if (!system || system.alreadySelecting)
                    return;
                var selected = system.currentSelectedGameObject;
                if (selected && selected.transform.IsChildOf(_host))
                {
                    _savedSelection = selected;
                    system.SetSelectedGameObject(null);
                }
            }
            else if (wasBlocked || _pendingUnlock)
            {
                _pendingUnlock = IsBusy;
                if (_pendingUnlock)
                    return;
                if (Top != null && Top.View)
                {
                    Top.View.SetInput(true);
                    Top.View.RestoreSelection(_savedSelection);
                }
                _savedSelection = null;
            }
        }

        // 清场后旧租约可安全重复释放。
        private void DisposeOverlays()
        {
            foreach (var lease in _leases)
                lease.Context = null;
            _leases.Clear();
            _toasts.Clear();
            _toastPool?.Clear();
            _toastPool = null;
            _activeMask = null;
            IsInputBlocked = false;
            if (_shade)
                Object.Destroy(_shade.gameObject);
            if (_notice)
                Object.Destroy(_notice);
            if (_hud)
                Object.Destroy(_hud);
        }

        #endregion

        #region 提示布局

        // 提示文字只显示纯文本，禁止拦截射线。
        private Text Label(Transform parent, string title)
        {
            var text = new GameObject(title, typeof(RectTransform), typeof(Text), typeof(Outline)).GetComponent<Text>();
            var rect = text.rectTransform;
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(0.05f, 0.5f);
            rect.anchorMax = new Vector2(0.95f, 0.5f);
            rect.sizeDelta = new Vector2(0, 54);
            text.font = _overlayFont;
            text.fontSize = 24;
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;
            text.supportRichText = false;
            return text;
        }

        // 只在有提示时运行一个计时循环，复用标签后不会被上一条提示的定时器移除。
        private async UniTask ExpireAsync()
        {
            _expiring = true;
            try
            {
                while (_toasts.Count > 0)
                {
                    await UniTask.NextFrame();
                    var now = Time.realtimeSinceStartupAsDouble;
                    var count = _toasts.Count;
                    for (var i = count - 1; i >= 0; i--)
                        if (now >= _toasts[i].deadline)
                            RemoveToast(i);
                    if (count != _toasts.Count)
                        ArrangeToasts();
                }
            }
            finally
            {
                _expiring = false;
            }
        }

        private static void HideToast(Text text)
        {
            text.gameObject.SetActive(false);
            text.text = string.Empty;
        }

        private void RemoveToast(int index)
        {
            var label = _toasts[index].label;
            _toasts.RemoveAt(index);
            if (label)
                _toastPool.Release(label);
        }

        // 最新一条靠近屏幕中心。
        private void ArrangeToasts()
        {
            for (var i = 0; i < _toasts.Count; i++)
                _toasts[i].label.rectTransform.anchoredPosition = new Vector2(0, 48 * (_toasts.Count - i));
        }

        #endregion
    }
}
