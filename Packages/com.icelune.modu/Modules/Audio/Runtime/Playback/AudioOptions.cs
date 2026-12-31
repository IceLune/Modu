using System;
using UnityEngine;

namespace Modu.Audio
{
    /// <summary>单次播放参数。链式调用返回新值，默认音量和音调均为 1。</summary>
    public readonly struct AudioOptions
    {
        private readonly float? _volume;
        private readonly float? _pitch;

        internal float Volume => _volume ?? 1;
        internal float Pitch => _pitch ?? 1;
        internal float Delay { get; }
        internal Transform Target { get; }
        internal bool Tracking { get; }

        private AudioOptions(float volume, float pitch, float delay, Transform target, bool tracking)
        {
            _volume = volume;
            _pitch = pitch;
            Delay = delay;
            Target = target;
            Tracking = tracking;
        }

        /// <summary>设置单次音量倍率，范围 0 到 1。</summary>
        public AudioOptions WithVolume(float volume) =>
            new(Mathf.Clamp01(volume), Pitch, Delay, Target, Tracking);

        /// <summary>调整音调和播放速度，范围 0.1 到 3。</summary>
        public AudioOptions WithPitch(float pitch) =>
            new(Volume, Mathf.Clamp(pitch, 0.1f, 3), Delay, Target, Tracking);

        /// <summary>加载完成后延迟指定秒数，暂停期间不计时。</summary>
        public AudioOptions WithDelay(float seconds) =>
            new(Volume, Pitch, Mathf.Max(0, seconds), Target, Tracking);

        /// <summary>按目标的位置播放三维声音，目标销毁时停止。</summary>
        public AudioOptions Follow(Transform target) => target
            ? new AudioOptions(Volume, Pitch, Delay, target, true)
            : throw new ArgumentNullException(nameof(target));
    }
}
