using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Modu.Audio
{
    // 按声音持有独立租约，地址级共享和迟到结果由 AudioClipCache 处理。
    internal sealed class AudioPreloads : IDisposable
    {
        private readonly Dictionary<SoundID, Entry> _entries = new();
        private readonly bool _ownsCache;

        internal AudioClipCache Cache { get; }
        internal int Count => _entries.Count;

        internal AudioPreloads(IAudioClipProvider provider)
        {
            _ownsCache = provider is not AudioClipCache;
            Cache = provider as AudioClipCache ?? new AudioClipCache(provider);
        }

        internal async UniTask LoadAsync(SoundID sound, string[] addresses, CancellationToken token)
        {
            if (!_entries.TryGetValue(sound, out var entry))
            {
                entry = new Entry();
                _entries.Add(sound, entry);
                FillAsync(entry, addresses).Forget();
            }

            entry.Waiters++;
            try
            {
                await entry.Ready.Task.AttachExternalCancellation(token);
            }
            finally
            {
                entry.Waiters--;
                // 仅最后一个等待者退出时清理未完成的加载，避免误释放同一声音的新请求。
                if (entry.Waiters == 0 && !entry.Loaded &&
                    _entries.TryGetValue(sound, out var current) && current == entry)
                    Release(sound);
            }
        }

        private async UniTask FillAsync(Entry entry, string[] addresses)
        {
            var token = entry.Lifetime.Token;
            try
            {
                foreach (var address in new HashSet<string>(addresses))
                {
                    var lease = await Cache.LoadAsync(address, token);
                    entry.Leases.Add(lease);
                }
                entry.Loaded = true;
                entry.Ready.TrySetResult();
            }
            catch (OperationCanceledException error)
            {
                entry.Ready.TrySetCanceled(error.CancellationToken);
            }
            catch (Exception error)
            {
                entry.Ready.TrySetException(error);
            }
        }

        internal void Release(SoundID sound)
        {
            if (!_entries.Remove(sound, out var entry))
                return;
            entry.Lifetime.Cancel();
            entry.Lifetime.Dispose();
            foreach (var lease in entry.Leases)
                lease.Dispose();
        }

        public void Dispose()
        {
            foreach (var sound in new List<SoundID>(_entries.Keys))
                Release(sound);
            if (_ownsCache)
                Cache.Dispose();
        }

        private sealed class Entry
        {
            internal readonly CancellationTokenSource Lifetime = new();
            internal readonly UniTaskCompletionSource Ready = new();
            internal readonly List<AudioLease> Leases = new();
            internal int Waiters;
            internal bool Loaded;
        }
    }
}
