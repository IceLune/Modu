#if UNITY_EDITOR
using System.Text;
using UnityEngine;

namespace Modu.Audio
{
    public sealed partial class AudioService
    {
        private readonly float[] _samples = new float[512];

        /// <summary>音频服务的宿主是否仍可用。</summary>
        public bool IsAvailable => Available;

        /// <summary>音源所属宿主的名称。</summary>
        public string HostName => _host ? _host.name : "已销毁";

        /// <summary>只读采样分组中的最大单音源峰值及当前混音倍率，供编辑器电平表使用。</summary>
        public (float peak, float gain, int count, bool muted, bool paused) Measure(AudioBus bus)
        {
            var channel = GetChannel(bus);
            var gain = Volume * channel.Volume * (bus == AudioBus.Music ? _musicGain : 1);
            var muted = Mute || channel.Mute;
            var peak = 0f;
            var count = 0;
            foreach (var item in _active)
            {
                if (item.Channel != channel)
                    continue;
                count++;
                if (!AudioListener.pause && !muted && !channel.Paused)
                    peak = Mathf.Max(peak, item.ReadPeak(_samples));
            }
            return (peak, gain, count, muted, channel.Paused);
        }

        /// <summary>生成只读调试快照，不向外暴露池内音源。</summary>
        public string Describe()
        {
            var text = new StringBuilder();
            text.AppendLine($"{HostName}    使用 {ActiveCount} / {_capacity}    空闲 {IdleCount}");
            text.AppendLine($"总音量 {Volume:P0}{(Mute ? "（静音）" : "")}    预加载条目 {_preloads?.Count ?? 0}");
            foreach (var item in _active)
                text.AppendLine(item.Description);
            return text.ToString();
        }
    }
}
#endif
