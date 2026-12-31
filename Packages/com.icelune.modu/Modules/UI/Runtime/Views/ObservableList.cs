using System;
using System.Collections;
using System.Collections.Generic;

namespace Modu.UI
{
    /// <summary>集合通知所描述的变更类型。</summary>
    public enum ListChange
    {
        /// <summary>在指定位置新增一项或多项。</summary>
        Add,
        /// <summary>从指定位置移除元素。</summary>
        Remove,
        /// <summary>原位置上的元素被替换。</summary>
        Replace,
        /// <summary>元素在集合内改变位置。</summary>
        Move,
        /// <summary>集合整体更新，观察者应重新读取数据。</summary>
        Reset
    }

    /// <summary>通知最先受影响的下标和变化数量。批量操作只发一次通知。</summary>
    public sealed class ObservableList<T> : IObservableList<T>
    {
        private readonly List<T> _items = new();
        /// <summary>通知变更类型、起始下标和影响数量。</summary>
        public event Action<ListChange, int, int> Changed;
        /// <summary>当前集合中的元素总数。</summary>
        public int Count => _items.Count;
        /// <summary>按下标读取或替换元素，相等的值不触发通知。</summary>
        public T this[int index]
        {
            get => _items[index];
            set
            {
                if (EqualityComparer<T>.Default.Equals(_items[index], value))
                    return;
                _items[index] = value;
                Changed?.Invoke(ListChange.Replace, index, 1);
            }
        }

        #region 增删与排序

        /// <summary>追加单项。</summary>
        public void Add(T item) => Insert(Count, item);

        /// <summary>插入元素。</summary>
        public void Insert(int index, T item)
        {
            _items.Insert(index, item);
            Changed?.Invoke(ListChange.Add, index, 1);
        }

        /// <summary>批量追加。</summary>
        public void AddRange(IEnumerable<T> items)
        {
            var start = Count;
            _items.AddRange(items);
            if (start != Count)
                Changed?.Invoke(ListChange.Add, start, Count - start);
        }

        /// <summary>移除首个匹配项。</summary>
        public bool Remove(T item)
        {
            var index = _items.IndexOf(item);
            if (index < 0)
                return false;
            RemoveAt(index);
            return true;
        }

        /// <summary>按下标移除。</summary>
        public void RemoveAt(int index)
        {
            _items.RemoveAt(index);
            Changed?.Invoke(ListChange.Remove, index, 1);
        }

        /// <summary>移动元素，目标下标按移动后位置计算。</summary>
        public void Move(int from, int to)
        {
            if ((uint)to >= Count)
                throw new ArgumentOutOfRangeException(nameof(to));
            var value = _items[from];
            if (from == to)
                return;
            _items.RemoveAt(from);
            _items.Insert(to, value);
            Changed?.Invoke(ListChange.Move, Math.Min(from, to), Math.Abs(from - to) + 1);
        }

        /// <summary>转为筛选快照，保留原始集合。</summary>
        public IReadOnlyList<T> Filter(Predicate<T> predicate) => _items.FindAll(predicate);

        /// <summary>按照业务规则排序。</summary>
        public void Sort(Comparison<T> comparison)
        {
            _items.Sort(comparison);
            Changed?.Invoke(ListChange.Reset, 0, Count);
        }

        /// <summary>清空所有项。</summary>
        public void Clear()
        {
            _items.Clear();
            Changed?.Invoke(ListChange.Reset, 0, 0);
        }

        /// <summary>替换整个集合，允许从自身延迟查询重建。</summary>
        public void Reset(IEnumerable<T> items)
        {
            var copy = new List<T>(items);
            _items.Clear();
            _items.AddRange(copy);
            Changed?.Invoke(ListChange.Reset, 0, Count);
        }

        /// <summary>枚举当前数据。</summary>
        public IEnumerator<T> GetEnumerator() => _items.GetEnumerator();
        // 为非泛型调用方提供相同顺序的枚举器。
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        #endregion
    }
}
