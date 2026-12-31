namespace Modu.Audio
{
    /// <summary>分组控制，不改变单个声音的暂停意图。</summary>
    public interface IAudioChannel
    {
        /// <summary>分组音量。</summary>
        float Volume { get; set; }
        /// <summary>静音时仍推进播放。</summary>
        bool Mute { get; set; }
        /// <summary>暂停也影响之后加入的声音。</summary>
        bool Paused { get; set; }
        /// <summary>停止该组并废弃加载中的请求。</summary>
        void Stop();
        /// <summary>按秒淡出，立即取消预约和加载中的播放请求。</summary>
        void Stop(float fade);
    }
}
