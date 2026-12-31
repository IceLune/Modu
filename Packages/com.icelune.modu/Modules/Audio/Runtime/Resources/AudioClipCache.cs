using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Modu.Audio
{
    /// <summary>主线程音频缓存。预加载和播放共用地址请求，最后一个持有者释放时归还底层租约。</summary>
    public sealed class AudioClipCache : IAudioClipProvider, IDisposable
    {
        private readonly IAudioClipProvider _provider;
        private readonly Dictionary<string, Entry> _entries = new();
        private bool _disposed;

        /// <summary>包装宿主提供的加载器，不接管其生命周期。</summary>
        public AudioClipCache(IAudioClipProvider provider) =>
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));

        /// <summary>包含加载中和仍被使用的地址数量。</summary>
        public int Count => _entries.Count;

        /// <summary>持有指定地址直到调用 Release 或 Dispose。重复预加载不会叠加持有次数。</summary>
        public async UniTask PreloadAsync(string address, CancellationToken token = default)
        {
            var entry = Acquire(address, token);
            var version = entry.Version;
            try
            {
                await entry.Ready.Task.AttachExternalCancellation(token);
                token.ThrowIfCancellationRequested();
                if (!_disposed && entry.Version == version)
                    entry.Pinned = true;
            }
            finally
            {
                Return(address, entry);
            }
        }

        /// <summary>借出单次播放租约，释放缓存不会打断已借出的声音。</summary>
        public async UniTask<AudioLease> LoadAsync(string address, CancellationToken token = default)
        {
            var entry = Acquire(address, token);
            try
            {
                var lease = await entry.Ready.Task.AttachExternalCancellation(token);
                token.ThrowIfCancellationRequested();
                if (_disposed)
                    throw new ObjectDisposedException(nameof(AudioClipCache));
                return new AudioLease(lease.Clip, () => Return(address, entry));
            }
            catch
            {
                Return(address, entry);
                throw;
            }
        }

        /// <summary>取消地址的预加载持有，同时废弃之前尚未完成的预加载。</summary>
        public void Release(string address)
        {
            if (!_entries.TryGetValue(address, out var entry))
                return;
            entry.Version++;
            entry.Pinned = false;
            TryRemove(address, entry);
        }

        /// <summary>关闭缓存；未完成的加载结束后自动清理。</summary>
        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            foreach (var address in new List<string>(_entries.Keys))
                Release(address);
        }

        // 每个等待者独立计数，单个取消不能终止其他调用者的请求。
        private Entry Acquire(string address, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (_disposed)
                throw new ObjectDisposedException(nameof(AudioClipCache));
            if (string.IsNullOrWhiteSpace(address))
                throw new ArgumentException("音频地址不能为空。", nameof(address));
            if (_entries.TryGetValue(address, out var entry))
            {
                entry.Users++;
                return entry;
            }
            // 首个等待者和加载任务各持有一次，所有等待者取消后仍能接收并释放结果。
            entry = new Entry { Users = 2 };
            _entries.Add(address, entry);
            FetchAsync(address, entry).Forget();
            return entry;
        }

        // 共享完成源允许多个调用方等待同一个底层加载。
        private async UniTask FetchAsync(string address, Entry entry)
        {
            try
            {
                entry.Lease = await _provider.LoadAsync(address, CancellationToken.None);
                entry.Ready.TrySetResult(entry.Lease);
            }
            catch (Exception error)
            {
                entry.Ready.TrySetException(error);
            }
            finally
            {
                Return(address, entry);
            }
        }

        // 归还等待者或播放方的引用。
        private void Return(string address, Entry entry)
        {
            entry.Users--;
            TryRemove(address, entry);
        }

        // 从索引移除后再释放，避免释放回调重入时取得旧对象。
        private void TryRemove(string address, Entry entry)
        {
            if (entry.Pinned || entry.Users != 0)
                return;
            _entries.Remove(address);
            entry.Lease?.Dispose();
        }

        // 按地址记录共享资源和预加载版本。
        private sealed class Entry
        {
            internal readonly UniTaskCompletionSource<AudioLease> Ready = new();
            internal AudioLease Lease;
            internal int Users;
            internal int Version;
            internal bool Pinned;
        }
    }
}
