using System;
using UnityEngine;

namespace Modu.Audio
{
    /// <summary>音频片段及其一次性释放操作。</summary>
    public sealed class AudioLease : IDisposable
    {
        private Action _release;

        /// <summary>租约持有的片段。</summary>
        public AudioClip Clip { get; }

        /// <summary>绑定有效片段与资源归还操作。</summary>
        public AudioLease(AudioClip clip, Action release)
        {
            Clip = clip ? clip : throw new ArgumentNullException(nameof(clip));
            _release = release;
        }

        /// <summary>只归还一次。</summary>
        public void Dispose()
        {
            var release = _release;
            _release = null;
            release?.Invoke();
        }
    }
}
