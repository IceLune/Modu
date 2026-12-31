using System;
using System.Collections.Generic;

namespace Modu.UI
{
    /// <summary>向列表控件暴露数据和变化通知，不开放集合修改权限。</summary>
    public interface IReadOnlyObservableList<out T> : IReadOnlyList<T>
    {
        /// <summary>通知变化类型、受影响的起始下标和元素数量。</summary>
        event Action<ListChange, int, int> Changed;
    }

    /// <summary>允许修改数据并通知只读观察者的有序集合。</summary>
    public interface IObservableList<T> : IReadOnlyObservableList<T>
    {
        /// <summary>按下标读写元素，替换时通知观察者。</summary>
        new T this[int index] { get; set; }
        /// <summary>向集合末尾追加元素。</summary>
        void Add(T item);
        /// <summary>在指定下标插入元素。</summary>
        void Insert(int index, T item);
        /// <summary>批量追加元素，合并为一次通知。</summary>
        void AddRange(IEnumerable<T> items);
        /// <summary>删除首个匹配项，返回是否成功删除。</summary>
        bool Remove(T item);
        /// <summary>按下标删除元素。</summary>
        void RemoveAt(int index);
        /// <summary>将元素移动到指定位置并通知受影响范围。</summary>
        void Move(int from, int to);
        /// <summary>按比较规则排序并通知观察者重读集合。</summary>
        void Sort(Comparison<T> comparison);
        /// <summary>移除全部元素。</summary>
        void Clear();
        /// <summary>以新数据替换整个集合并发送重置通知。</summary>
        void Reset(IEnumerable<T> items);
    }
}
