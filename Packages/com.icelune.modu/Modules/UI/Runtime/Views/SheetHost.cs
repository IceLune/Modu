using System;
using System.Collections.Generic;
using System.Threading;

namespace Modu.UI
{
    /// <summary>父窗口内部的互斥页签，不进入根导航栈。页签内容可驱动同一个列表。</summary>
    public sealed class SheetHost<T> : IDisposable
    {
        private readonly Dictionary<T, Action<CancellationToken>> _tabs = new();
        private readonly CancellationToken _owner;
        private CancellationTokenSource _selection;

#if UNITY_EDITOR
        /// <summary>页签选择代次，供异步回调识别过期结果。</summary>
        public int Generation { get; private set; }
        /// <summary>已登记的页签数量。</summary>
        public int Count => _tabs.Count;
#endif
        /// <summary>最近选中的页签键，使用前应检查 Active。</summary>
        public T Current { get; private set; }
        /// <summary>当前页签是否仍持有未取消的选择令牌。</summary>
        public bool Active => _selection != null && !_selection.IsCancellationRequested;

        /// <summary>使用所属窗口的展示令牌，不因弹窗覆盖而丢失选择。</summary>
        public SheetHost(CancellationToken owner) => _owner = owner;

        /// <summary>注册进入行为，退出时通过取消令牌解除绑定。</summary>
        public void Add(T key, Action<CancellationToken> enter) =>
            _tabs.Add(key, enter ?? throw new ArgumentNullException(nameof(enter)));

        /// <summary>选择页签，同一页签重复点击不会重复绑定。</summary>
        public void Select(T key)
        {
            _owner.ThrowIfCancellationRequested();
            var enter = _tabs[key];
            if (Active && EqualityComparer<T>.Default.Equals(Current, key))
                return;
            Leave();
            Current = key;
            _selection = CancellationTokenSource.CreateLinkedTokenSource(_owner);
            try
            {
                enter(_selection.Token);
#if UNITY_EDITOR
                Generation++;
#endif
            }
            catch
            {
                Leave();
                throw;
            }
        }

        // 切换页签前先结束上一组异步工作。
        private void Leave()
        {
            var previous = _selection;
            _selection = null;
            if (previous == null)
                return;
            try
            {
                previous.Cancel();
            }
            finally
            {
                previous.Dispose();
            }
        }

        /// <summary>释放全部页签及其回调。</summary>
        public void Dispose()
        {
            Leave();
            _tabs.Clear();
        }
    }
}
