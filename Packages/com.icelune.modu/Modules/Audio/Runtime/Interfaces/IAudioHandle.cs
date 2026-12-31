using System.Threading;
using Cysharp.Threading.Tasks;

namespace Modu.Audio
{
    /// <summary>只控制一次播放，回收后失效。</summary>
    public interface IAudioHandle
    {
        /// <summary>包含暂停和淡出中的声音。</summary>
        bool IsActive { get; }
        /// <summary>自然播完返回 true，中途停止返回 false。取消只影响本次等待。</summary>
        UniTask<bool> WaitForCompletionAsync(CancellationToken token = default);
        /// <summary>独立暂停。</summary>
        void Pause();
        /// <summary>解除独立暂停。</summary>
        void Resume();
        /// <summary>立即停止或指定淡出秒数。</summary>
        void Stop(float fade = 0);
    }
}
