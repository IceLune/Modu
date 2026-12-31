using System;
using UnityEngine;

namespace Modu.Audio
{
    /// <summary>指向指定库中的一条音频，改名和排序不影响引用。</summary>
    [Serializable]
    public struct SoundID : IEquatable<SoundID>
    {
        [SerializeField] private AudioLibrary _library;
        [SerializeField] private string _key;

        /// <summary>该声音所属的音频库。</summary>
        public AudioLibrary Library => _library;

        internal string Key => _key;

        internal SoundID(AudioLibrary library, string key)
        {
            _library = library;
            _key = key;
        }

        /// <summary>按库和稳定标识比较。</summary>
        public bool Equals(SoundID other) => _library == other._library && _key == other._key;

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is SoundID other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() => HashCode.Combine(_library, _key);

        /// <summary>显示最新名称，缺失引用时显示提示。</summary>
        public override string ToString() =>
            _library && _library.TryGetCue(this, out var cue) ? cue.Id : "未绑定或已删除";
    }
}
