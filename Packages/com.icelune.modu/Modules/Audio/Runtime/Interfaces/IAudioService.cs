using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Modu.Audio
{
    /// <summary>场景内的播放入口，所有操作在主线程执行。</summary>
    public interface IAudioService
    {
        /// <summary>外部音频加载器，仅播放本地片段时可留空。</summary>
        IAudioClipProvider Provider { get; set; }
        /// <summary>本服务的总音量，范围 0 到 1。</summary>
        float Volume { get; set; }
        /// <summary>本服务静音，保留各组设置并继续播放进度。</summary>
        bool Mute { get; set; }
        /// <summary>持有条目的全部外部片段，重复调用只需释放一次。本地片段无需加载。</summary>
        UniTask PreloadAsync(SoundID sound, CancellationToken token = default);
        /// <summary>撤销该条目的预加载，不打断已开始的播放。</summary>
        void Release(SoundID sound);
        /// <summary>音乐分组。</summary>
        IAudioChannel Music { get; }
        /// <summary>音效分组。</summary>
        IAudioChannel Sfx { get; }
        /// <summary>语音分组。</summary>
        IAudioChannel Voice { get; }
        /// <summary>按分组访问混音控制。</summary>
        IAudioChannel this[AudioBus bus] { get; }
        /// <summary>同步播放本地片段。省略位置时使用二维播放，规则拒绝时返回空。外部地址请用 PlayAsync。</summary>
        IAudioHandle Play(string id, Vector3? position = null, AudioOptions options = default);
        /// <summary>同步播放稳定引用对应的本地片段。资源来源可能变化时请用 PlayAsync。</summary>
        IAudioHandle Play(SoundID sound, Vector3? position = null, AudioOptions options = default);
        /// <summary>本地片段同步返回结果，外部地址等待加载。过期或规则拒绝时返回空，不等待播放结束。</summary>
        UniTask<IAudioHandle> PlayAsync(string id, Vector3? position = null, CancellationToken token = default,
            AudioOptions options = default);
        /// <summary>按稳定引用播放。本地片段同步返回结果，外部地址等待加载，不等待播放结束。</summary>
        UniTask<IAudioHandle> PlayAsync(SoundID sound, Vector3? position = null, CancellationToken token = default,
            AudioOptions options = default);
        /// <summary>停止全部声音并废弃未完成的请求。</summary>
        void StopAll();
    }
}
