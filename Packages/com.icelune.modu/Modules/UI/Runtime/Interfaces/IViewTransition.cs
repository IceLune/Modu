using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Modu.UI
{
    /// <summary>可取消的转场。实现收到取消后应停止写入目标。</summary>
    public interface IViewTransition
    {
        /// <summary>按进场或退场方向播放转场，收到取消请求时结束等待。</summary>
        UniTask PlayAsync(CanvasGroup group, bool entering, CancellationToken token);
    }
}
