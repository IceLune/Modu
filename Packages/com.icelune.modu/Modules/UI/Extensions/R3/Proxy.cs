using System;
using R3;

namespace Modu.UI
{
    /// <summary>代理持有一份业务数据，修改完成后主动通知观察者。读写和通知应在同一线程执行。</summary>
    public abstract class Proxy<TModel> : IDisposable where TModel : class
    {
        private readonly ReactiveProperty<TModel> _state;

        /// <summary>业务方法直接读写的原始数据。</summary>
        protected TModel Model => _state.Value;

        /// <summary>使用传入的数据实例，不复制或接管其释放责任。</summary>
        protected Proxy(TModel model)
        {
            _state = new ReactiveProperty<TModel>(model ?? throw new ArgumentNullException(nameof(model)));
        }

        /// <summary>订阅时立即读取当前值，以后仅在选取结果变化时推送。选择器只读取数据。</summary>
        public Observable<T> Observe<T>(Func<TModel, T> selector)
        {
            if (selector == null)
                throw new ArgumentNullException(nameof(selector));
            return _state.Select(selector).DistinctUntilChanged();
        }

        /// <summary>一组修改完成后调用一次，让所有活跃订阅重新读取各自的值。</summary>
        protected void Notify() => _state.ForceNotify();

        /// <summary>由代理的所有者结束数据流。视图只释放自身订阅。</summary>
        public virtual void Dispose() => _state.Dispose();
    }
}
