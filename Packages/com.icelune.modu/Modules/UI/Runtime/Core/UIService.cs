using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Cysharp.Threading.Tasks;
#if MODU_YOOASSET
using DefaultViewProvider = Modu.UI.YooAssetViewProvider;
#else
using DefaultViewProvider = Modu.UI.LocalViewProvider;
#endif

namespace Modu.UI
{
    /// <summary>按具体类型管理界面上下文，未安装 YooAsset 时默认使用本地预制体。</summary>
    public sealed class UIService : IUIService, IDisposable
    {
        private readonly Dictionary<Type, IUIContext> _contexts = new();
        private UniTaskCompletionSource _shutdown;

        /// <inheritdoc/>
        public IReadOnlyDictionary<Type, IUIContext> Contexts { get; }

        /// <summary>先校验全部上下文，再初始化各自的导航层级。</summary>
        /// <param name="contexts">容器提供的上下文集合，每种具体类型只允许一个实例。</param>
        public UIService(IEnumerable<IUIContext> contexts)
        {
            if (contexts == null)
                throw new ArgumentNullException(nameof(contexts));
            foreach (var context in contexts)
            {
                if (context == null || context is UnityEngine.Object obj && !obj)
                    throw new ArgumentException("界面上下文不能为空或已销毁。", nameof(contexts));
                if (!_contexts.TryAdd(context.GetType(), context))
                    throw new InvalidOperationException($"界面上下文 {context.GetType().FullName} 重复。");
                if (context is UIContext component)
                    component.EnsureUnbound();
            }

            Contexts = new ReadOnlyDictionary<Type, IUIContext>(_contexts);
            DefaultViewProvider defaultProvider = null;
            foreach (var context in _contexts.Values)
            {
                if (context is not UIContext component)
                    continue;
                var provider = component.Provider;
                if (provider == null)
                    provider = defaultProvider ??= new DefaultViewProvider();
                component.Initialize(provider, OnContextClosed);
            }
        }

        /// <inheritdoc/>
        public T Get<T>() where T : class, IUIContext => (T)_contexts[typeof(T)];

        /// <inheritdoc/>
        public bool TryGet<T>(out T context) where T : class, IUIContext
        {
            var found = _contexts.TryGetValue(typeof(T), out var value);
            context = (T)value;
            return found;
        }

        /// <inheritdoc/>
        public bool Contains<T>() where T : class, IUIContext => _contexts.ContainsKey(typeof(T));

        private void OnContextClosed(IUIContext context) => _contexts.Remove(context.GetType());

        /// <inheritdoc/>
        public UniTask ShutdownAsync()
        {
            if (_shutdown != null)
                return _shutdown.Task;
            _shutdown = new UniTaskCompletionSource();
            CloseAllAsync().Forget();
            return _shutdown.Task;
        }

        // 先向所有上下文发送关闭请求，单个上下文清理失败也要等待其余上下文完成。
        private async UniTask CloseAllAsync()
        {
            var tasks = new List<UniTask>();
            List<Exception> errors = null;
            foreach (var context in new List<IUIContext>(_contexts.Values))
            {
                try
                {
                    tasks.Add(context.ShutdownAsync());
                }
                catch (Exception error)
                {
                    (errors ??= new List<Exception>()).Add(error);
                }
            }
            foreach (var task in tasks)
            {
                try
                {
                    await task;
                }
                catch (Exception error)
                {
                    (errors ??= new List<Exception>()).Add(error);
                }
            }
            _contexts.Clear();
            if (errors == null)
                _shutdown.TrySetResult();
            else
                _shutdown.TrySetException(new AggregateException(errors));
        }

        void IDisposable.Dispose() => ShutdownAsync().Forget();
    }
}
