using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Modu.UI
{
    /// <summary>持有一个资源引用，重复释放安全。</summary>
    public sealed class AssetLease<T> : IDisposable where T : UnityEngine.Object
    {
        private Action _release;
        /// <summary>本次租约持有的资源，归还租约后调用方不应继续使用。</summary>
        public T Asset { get; }

        /// <summary>接收已加载资源及其归还操作。</summary>
        public AssetLease(T asset, Action release)
        {
            Asset = asset ? asset : throw new ArgumentNullException(nameof(asset));
            _release = release ?? throw new ArgumentNullException(nameof(release));
        }

        /// <summary>只归还一次底层句柄。</summary>
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }

    /// <summary>为单个动态图标等控件管理租约。只允许最新一次绑定修改显示。</summary>
    public sealed class AssetSlot<T> : IDisposable where T : UnityEngine.Object
    {
        private readonly Action<T> _set;
        private CancellationTokenSource _binding;
        private AssetLease<T> _lease;
        private CancellationTokenRegistration _registration;
        private bool _disposed;

        /// <summary>设置控件引用，接收 null 表示清空。</summary>
        public AssetSlot(Action<T> set) => _set = set ?? throw new ArgumentNullException(nameof(set));

        /// <summary>替换当前资源。即使提供者不支持中途取消，迟到的资源也会归还。</summary>
        public async UniTask BindAsync(Func<CancellationToken, UniTask<AssetLease<T>>> load, CancellationToken owner)
        {
            if (!_disposed)
            {
                Clear();
                if (_disposed || _binding != null)
                    return;
                owner.ThrowIfCancellationRequested();
                var binding = CancellationTokenSource.CreateLinkedTokenSource(owner);
                _binding = binding;
                var token = binding.Token;
                _registration = owner.Register(() => UniTask.Post(() => ClearIfCurrent(binding)));
                AssetLease<T> loaded = null;
                try
                {
                    loaded = await load(token);
                    await UniTask.SwitchToMainThread();
                    // 复用视图后旧请求仍可能返回。只有当前绑定接管租约，其余结果由 finally 释放。
                    if (_binding != binding || token.IsCancellationRequested)
                        return;
                    _lease = loaded;
                    loaded = null;
                    _set(_lease.Asset);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    await UniTask.SwitchToMainThread();
                    ClearIfCurrent(binding);
                }
                catch
                {
                    await UniTask.SwitchToMainThread();
                    ClearIfCurrent(binding);
                    throw;
                }
                finally
                {
                    loaded?.Dispose();
                }
            }
            else  throw new ObjectDisposedException(nameof(AssetSlot<T>));
        }

        // 取消回调可能迟于下一次绑定到达。
        private void ClearIfCurrent(CancellationTokenSource binding)
        {
            if (_binding == binding)
                Clear();
        }

        /// <summary>换绑前先移除控件引用，再释放旧资源。</summary>
        public void Clear()
        {
            var previous = _binding;
            if (previous == null)
                return;
            _binding = null;
            _registration.Dispose();
            var lease = _lease;
            _lease = null;
            try
            {
                _set(null);
            }
            finally
            {
                try
                {
                    previous.Cancel();
                }
                finally
                {
                    previous.Dispose();
                    lease?.Dispose();
                }
            }
        }

        /// <summary>终止后续绑定并释放当前资源。</summary>
        public void Dispose()
        {
            _disposed = true;
            Clear();
        }
    }
}
