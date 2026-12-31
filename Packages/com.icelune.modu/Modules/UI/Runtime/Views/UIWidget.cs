using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace Modu.UI
{
    /// <summary>父视图拥有的局部组件。每次换绑结束前一个数据周期。</summary>
    public abstract class UIWidget<T> : MonoBehaviour
    {
        private CancellationTokenSource _binding;
        /// <summary>当前是否持有一次尚未解除的绑定。</summary>
        public bool IsBound => _binding != null;

        /// <summary>绑定本轮数据，子任务应使用传入的绑定令牌。</summary>
        public void Bind(T item, CancellationToken owner)
        {
            Unbind();
            owner.ThrowIfCancellationRequested();
            _binding = CancellationTokenSource.CreateLinkedTokenSource(owner);
            try
            {
                OnBind(item, _binding.Token);
                gameObject.SetActive(true);
            }
            catch
            {
                Unbind();
                throw;
            }
        }

        /// <summary>取消组件任务并清除对上一条数据的引用。</summary>
        public void Unbind()
        {
            var previous = _binding;
            if (previous == null)
                return;
            _binding = null;
            try
            {
                previous.Cancel();
            }
            finally
            {
                previous.Dispose();
                OnUnbind();
            }
        }

        /// <summary>绑定新数据时调用，异步刷新应使用本次绑定令牌。</summary>
        protected abstract void OnBind(T item, CancellationToken token);
        /// <summary>换绑或回收时调用，移除旧数据的订阅和引用。</summary>
        protected abstract void OnUnbind();
        /// <summary>组件销毁时解除剩余绑定，重写时应调用基类实现。</summary>
        protected virtual void OnDestroy() => Unbind();
    }

    /// <summary>对父视图已有的行或卡片复用绑定。窗口外的数据不占用实例。</summary>
    public sealed class WidgetList<T>
    {
        private readonly IReadOnlyList<UIWidget<T>> _slots;
        private IReadOnlyList<T> _items;
        private CancellationToken _owner;
        private int _first;
        private int _offset;

        /// <summary>当前用于展示数据的槽位数量。</summary>
        public int Count { get; private set; }

        /// <summary>固定可见槽位由预制体提供，可以与 ScrollRect 的滚动位置联动。</summary>
        public WidgetList(IReadOnlyList<UIWidget<T>> slots) =>
            _slots = slots ?? throw new ArgumentNullException(nameof(slots));

        /// <summary>从指定数据下标开始重用槽位，隐藏未使用项。</summary>
        public void Show(IReadOnlyList<T> items, int first, CancellationToken owner)
        {
            if (first < 0 || first > items.Count)
                throw new ArgumentOutOfRangeException(nameof(first));
            owner.ThrowIfCancellationRequested();
            _items = items;
            _owner = owner;
            _first = first;
            Count = Math.Min(items.Count - first, _slots.Count);
            try
            {
                for (var i = 0; i < Count; i++)
                    Slot(i).Bind(items[first + i], owner);
                HideFrom(Count);
            }
            catch
            {
                Clear();
                throw;
            }
        }

        /// <summary>按兄弟顺序布局的连续槽位滚动时，仅换绑新进入窗口的项。数据变更后调用 Show。</summary>
        /// <param name="first">可见窗口的首个数据下标。</param>
        public void ScrollTo(int first)
        {
            if (_items == null)
                throw new InvalidOperationException("请先调用 Show 绑定列表。");
            if (first < 0 || first > _items.Count)
                throw new ArgumentOutOfRangeException(nameof(first));
            _owner.ThrowIfCancellationRequested();
            var delta = first - _first;
            if (delta == 0)
                return;
            if (Count != _slots.Count || _items.Count - first < Count || Math.Abs(delta) >= Count)
            {
                Show(_items, first, _owner);
                return;
            }

            try
            {
                var forward = delta > 0;
                var edge = forward ? Count - 1 : 0;
                var step = forward ? 1 : -1;
                for (var i = 0; i < Math.Abs(delta); i++)
                {
                    var sibling = Slot(edge).transform.GetSiblingIndex();
                    _offset = (_offset + step + Count) % Count;
                    var view = Slot(edge);
                    view.transform.SetSiblingIndex(sibling);
                    view.Bind(_items[_first + step * (i + 1) + edge], _owner);
                }
                _first = first;
            }
            catch
            {
                Clear();
                throw;
            }
        }

        private UIWidget<T> Slot(int index) => _slots[(_offset + index) % _slots.Count];

        /// <summary>结束全部绑定，不销毁父视图拥有的对象。</summary>
        public void Clear()
        {
            _items = null;
            _owner = default;
            Count = 0;
            HideFrom(0);
        }

        // 空余行退出绑定并停止接收输入。
        private void HideFrom(int index)
        {
            for (var i = index; i < _slots.Count; i++)
            {
                var view = Slot(i);
                view.Unbind();
                if (view.gameObject.activeSelf)
                    view.gameObject.SetActive(false);
            }
        }
    }
}
