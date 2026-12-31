using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

namespace Modu.Audio
{
    /// <summary>独立控制的声音分组。</summary>
    public enum AudioBus
    {
        /// <summary>短音效。</summary>
        Sfx,
        /// <summary>互斥背景音乐。</summary>
        Music,
        /// <summary>对白。</summary>
        Voice
    }

    /// <summary>同一条目的片段选择方式。</summary>
    public enum ClipOrder
    {
        /// <summary>按列表循环。</summary>
        Sequence,
        /// <summary>随机抽取。</summary>
        Random
    }

    /// <summary>音频库中的一条播放配置。</summary>
    [Serializable]
    public sealed class AudioCue
    {
        [SerializeField, HideInInspector] private string _key;

        internal string Key => _key;

        /// <summary>库内唯一名称。</summary>
        public string Id;
        /// <summary>所属分组。</summary>
        public AudioBus Bus;
        /// <summary>本地片段，与地址列表二选一。</summary>
        public AudioClip[] Clips = Array.Empty<AudioClip>();
        /// <summary>外部资源地址。</summary>
        public string[] Addresses = Array.Empty<string>();
        /// <summary>片段选择方式。</summary>
        public ClipOrder Order;
        /// <summary>可选混音器输出。</summary>
        public AudioMixerGroup Output;
        /// <summary>基础音量。</summary>
        [Range(0, 1)] public float Volume = 1;
        /// <summary>是否循环播放。</summary>
        public bool Loop;
        /// <summary>数值越小越优先。</summary>
        [Range(0, 255)] public int Priority = 128;
        /// <summary>同名并发上限，零表示只受全局限制。</summary>
        [Min(0)] public int Limit;
        /// <summary>成功播放后的冷却秒数。</summary>
        [Min(0)] public float Cooldown;
        /// <summary>淡入秒数，音乐切换时也用于旧曲淡出。</summary>
        [Min(0)] public float Fade;
        /// <summary>从片段的指定秒数开始播放。</summary>
        [Min(0)] public float StartTime;
        /// <summary>播放结束秒数，零表示片段末尾。</summary>
        [Min(0)] public float EndTime;
        /// <summary>播放区间末尾的淡出秒数。</summary>
        [Min(0)] public float FadeOut;

        // 多片段条目共享区间，外部资源加载完成后再验证实际长度。
        internal bool Fits(AudioClip clip) => StartTime < clip.length &&
            (EndTime == 0 || EndTime <= clip.length);
    }

    /// <summary>可在多个场景共享的只读播放配置。</summary>
    [CreateAssetMenu(menuName = "Modu/Audio/音频库")]
    public sealed class AudioLibrary : ScriptableObject
    {
        [SerializeField] private AudioCue[] _entries = Array.Empty<AudioCue>();

        /// <summary>按当前名称获取稳定引用，适合初始化时缓存。</summary>
        public SoundID GetSound(string id)
        {
            foreach (var cue in _entries)
                if (cue.Id == id && !string.IsNullOrEmpty(cue.Key))
                    return new SoundID(this, cue.Key);
            throw new KeyNotFoundException($"音频不存在或缺少标识：{id}");
        }

        /// <summary>查找最新配置，跨库和已删除的引用返回失败。</summary>
        public bool TryGetCue(SoundID sound, out AudioCue result)
        {
            if (sound.Library == this && !string.IsNullOrEmpty(sound.Key))
                foreach (var cue in _entries)
                    if (cue.Key == sound.Key)
                    {
                        result = cue;
                        return true;
                    }
            result = null;
            return false;
        }

        /// <summary>检查配置并生成索引，运行状态由各播放器独立维护。</summary>
        public Dictionary<string, AudioCue> CreateIndex()
        {
            var index = new Dictionary<string, AudioCue>();
            var keys = new HashSet<string>();
            foreach (var cue in _entries)
            {
                if (cue == null || string.IsNullOrWhiteSpace(cue.Id) || !index.TryAdd(cue.Id, cue))
                    throw new InvalidOperationException($"音频 ID 为空或重复：{cue?.Id}");
                if (!string.IsNullOrEmpty(cue.Key) && !keys.Add(cue.Key))
                    throw new InvalidOperationException($"{cue.Id} 标识重复，请在音频库管理器中修复。");
                if ((cue.Clips.Length == 0) == (cue.Addresses.Length == 0) ||
                    Array.Exists(cue.Clips, clip => !clip) || Array.Exists(cue.Addresses, string.IsNullOrWhiteSpace))
                    throw new InvalidOperationException($"{cue.Id} 请填写一组有效的片段或地址。");
                if (cue.StartTime < 0 || (cue.EndTime != 0 && cue.EndTime <= cue.StartTime) ||
                    Array.Exists(cue.Clips, clip => !cue.Fits(clip)))
                    throw new InvalidOperationException($"{cue.Id} 播放区间无效，请检查最短片段。");
            }
            return index;
        }
    }
}
