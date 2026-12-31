using System.Threading;
using Cysharp.Threading.Tasks;

namespace Modu.Audio
{
    /// <summary>按地址获取一次播放所需的资源。</summary>
    public interface IAudioClipProvider
    {
        /// <summary>返回独立租约。失败或取消时由提供者清理。</summary>
        UniTask<AudioLease> LoadAsync(string address, CancellationToken token);
    }
}
