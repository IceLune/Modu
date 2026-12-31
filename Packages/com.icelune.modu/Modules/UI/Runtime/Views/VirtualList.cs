using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Modu.UI
{
    /// <summary>按行虚拟化，无需 LayoutGroup。每种模板独立回收，行高取本行最大值。</summary>
    public sealed class VirtualList<T> : IVirtualList
    {
        private readonly ScrollRect _scroll;
        private readonly IReadOnlyObservableList<T> _items;
        private readonly Func<int, UIWidget<T>> _factory;
        private readonly Func<T, int> _template;
        private readonly Func<T, float> _measure;
        private readonly CancellationToken _token;
        private readonly int _columns;
        private readonly float _size;
        private readonly bool _horizontal;
        private readonly Dictionary<int, (int type, UIWidget<T> view)> _visible = new();
        private readonly Dictionary<int, Stack<UIWidget<T>>> _pools = new();
        private readonly List<int> _remove = new();
        // 逐行累计尺寸，最后一项是内容总长度，滚动时用二分查找定位行。
        private readonly List<float> _offsets = new();
        private bool _disposed;
        // 记录上次触发分页时的数据量，防止停在末尾时重复发出请求。
        private int _lastRequest = -1;
        private float _cross;
        /// <summary>当前持有的可见行及缓冲行数量。</summary>
        public int VisibleCount => _visible.Count;
        /// <summary>累计创建的行实例数量，复用行不重复计数。</summary>
        public int CreatedCount { get; private set; }
        /// <summary>渲染范围触及数据末尾时发出分页通知。</summary>
        public event Action EndReached;
        // 持有复用行的滚动内容容器。
        private RectTransform Content => _scroll.content;
        // 视口沿滚动方向的可见长度。
        private float Extent => _horizontal ? _scroll.viewport.rect.width : _scroll.viewport.rect.height;
        /// <summary>沿当前滚动轴读取的内容偏移量。</summary>
        public float Offset => _horizontal ? -Content.anchoredPosition.x : Content.anchoredPosition.y;

        #region 初始化与布局

        /// <summary>工厂按模板编号创建独立行。横向时 columns 表示每列数量。</summary>
        public VirtualList(ScrollRect scroll, IReadOnlyObservableList<T> items, Func<int, UIWidget<T>> factory,
            CancellationToken token, float size = 64, int columns = 1, bool horizontal = false,
            Func<T, float> measure = null, Func<T, int> template = null)
        {
            if (!scroll || !scroll.viewport || !scroll.content || size <= 0 || columns < 1)
                throw new ArgumentException("需要有效的视口、内容容器、单元尺寸和列数。");
            token.ThrowIfCancellationRequested();
            _items = items;
            _factory = factory;
            _scroll = scroll;
            _token = token;
            _size = size;
            _columns = columns;
            _horizontal = horizontal;
            _measure = measure;
            _template = template;
            _scroll.horizontal = horizontal;
            _scroll.vertical = !horizontal;
            Content.pivot = Content.anchorMin = Content.anchorMax = new Vector2(0, 1);
            _scroll.onValueChanged.AddListener(Scrolled);
            _items.Changed += Changed;
            try
            {
                Refresh();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>在视口尺寸或行高度变化后重排，自动限制当前位置。</summary>
        public void Refresh()
        {
            if (_disposed || _token.IsCancellationRequested)
                return;
            _offsets.Clear();
            _offsets.Add(0);
            for (var i = 0; i < _items.Count; i += _columns)
            {
                var height = _size;
                if (_measure != null)
                {
                    height = 1;
                    for (var j = i; j < Math.Min(i + _columns, _items.Count); j++)
                        height = Mathf.Max(height, _measure(_items[j]));
                }
                _offsets.Add(_offsets[^1] + height);
            }
            _cross = _horizontal ? _scroll.viewport.rect.height : _scroll.viewport.rect.width;
            Content.sizeDelta = Axis(_cross, _offsets[^1]);
            SetOffset(Offset);
            Draw(true);
        }

        /// <summary>恢复像素位置。</summary>
        public void ScrollToOffset(float offset)
        {
            _scroll.StopMovement();
            SetOffset(offset);
            Draw(false);
        }

        /// <summary>将指定项滚到视口起点，末尾自动对齐。</summary>
        public void ScrollTo(int index)
        {
            if ((uint)index >= _items.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            ScrollToOffset(_offsets[index / _columns]);
        }

        // 统一横竖轴计算。
        private Vector2 Axis(float cross, float main) =>
            _horizontal ? new Vector2(main, cross) : new Vector2(cross, main);

        // 限制滚动位置。
        private void SetOffset(float value)
        {
            var position = Mathf.Clamp(value, 0, Mathf.Max(0, _offsets[^1] - Extent));
            Content.anchoredPosition = _horizontal ? new Vector2(-position, 0) : new Vector2(0, position);
        }

        // 根据像素位置二分查找行号。
        private int Row(float position)
        {
            var result = _offsets.BinarySearch(position);
            return Mathf.Max(0, result >= 0 ? result : ~result - 1);
        }

        #endregion

        #region 增量刷新与复用

        // 固定尺寸下替换单项只刷新可见行。
        private void Changed(ListChange change, int index, int count)
        {
            if (_disposed || _token.IsCancellationRequested)
                return;
            if (change == ListChange.Replace && _measure == null)
            {
                if (_visible.ContainsKey(index))
                {
                    Recycle(index);
                    Show(index);
                }
                return;
            }
            Refresh();
        }

        // 快速滚动仅换绑进入视口的项。
        private void Scrolled(Vector2 position)
        {
            var cross = _horizontal ? _scroll.viewport.rect.height : _scroll.viewport.rect.width;
            if (!Mathf.Approximately(_cross, cross))
                Refresh();
            else
                Draw(false);
        }

        // 上下各保留一行缓冲。
        private void Draw(bool rebuild)
        {
            if (_disposed || _token.IsCancellationRequested)
                return;
            var first = Math.Max(0, Row(Offset) - 1) * _columns;
            var end = Math.Min(_items.Count, (Row(Offset + Extent) + 2) * _columns);
            _remove.Clear();
            foreach (var pair in _visible)
                if (rebuild || pair.Key < first || pair.Key >= end)
                    _remove.Add(pair.Key);
            foreach (var index in _remove)
                Recycle(index);
            for (var i = first; i < end; i++)
                if (!_visible.ContainsKey(i))
                    Show(i);
            if (end == _items.Count && _lastRequest != end && EndReached != null)
            {
                _lastRequest = end;
                EndReached.Invoke();
            }
        }

        // 每次绑定先完成布局，避免行组件读取到旧尺寸。
        private void Show(int index)
        {
            var data = _items[index];
            var type = _template?.Invoke(data) ?? 0;
            if (!_pools.TryGetValue(type, out var pool))
                _pools[type] = pool = new Stack<UIWidget<T>>();
            UIWidget<T> view;
            if (pool.Count > 0)
                view = pool.Pop();
            else
            {
                view = _factory(type);
                CreatedCount++;
                view.transform.SetParent(Content, false);
            }
            var rect = (RectTransform)view.transform;
            rect.pivot = rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            var row = index / _columns;
            var width = _cross / _columns;
            var column = index % _columns * width;
            rect.sizeDelta = Axis(width, _offsets[row + 1] - _offsets[row]);
            rect.anchoredPosition = _horizontal ? new Vector2(_offsets[row], -column) : new Vector2(column, -_offsets[row]);
            _visible.Add(index, (type, view));
            view.Bind(data, _token);
        }

        // 行离开缓冲区时立即解除订阅。
        private void Recycle(int index)
        {
            var item = _visible[index];
            _visible.Remove(index);
            _pools[item.type].Push(item.view);
            item.view.Unbind();
            item.view.gameObject.SetActive(false);
        }

        /// <summary>解除滚动与集合监听，销毁工厂创建的行。</summary>
        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _items.Changed -= Changed;
            if (_scroll)
                _scroll.onValueChanged.RemoveListener(Scrolled);
            foreach (var item in _visible.Values)
                if (item.view)
                {
                    item.view.Unbind();
                    Object.Destroy(item.view.gameObject);
                }
            foreach (var pool in _pools.Values)
                foreach (var view in pool)
                    if (view)
                        Object.Destroy(view.gameObject);
            _visible.Clear();
            _pools.Clear();
            EndReached = null;
        }

        #endregion
    }
}
