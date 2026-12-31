using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using YooAsset;
using UnityEngine;

namespace Modu.Audio.YooAssetIntegration
{
    /// <summary>使用宿主已初始化的资源包，由 YooAsset 共享底层资源。</summary>
    public sealed class YooAudioProvider : IAudioClipProvider
    {
        private readonly ResourcePackage _package;

        /// <summary>绑定指定资源包。</summary>
        public YooAudioProvider(ResourcePackage package) =>
            _package = package ?? throw new ArgumentNullException(nameof(package));

        /// <summary>等待底层请求完成，再向调用者移交句柄或清理取消的请求。</summary>
        public async UniTask<AudioLease> LoadAsync(string address, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var handle = _package.LoadAssetAsync<AudioClip>(address);
            try
            {
                await handle;
                token.ThrowIfCancellationRequested();
                if (handle.Status != EOperationStatus.Succeeded)
                    throw new InvalidOperationException($"{address} 加载失败：{handle.Error}");
                var lease = new AudioLease(handle.GetAssetObject<AudioClip>(), handle.Release);
                handle = null;
                return lease;
            }
            finally
            {
                handle?.Release();
            }
        }
    }
}
