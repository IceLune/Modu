using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Modu.UI
{
    /// <summary>使用真实时间，时长为零时立即完成。</summary>
    public sealed class FadeTransition : IViewTransition
    {
        private readonly float _duration;

        /// <summary>指定单次淡入或淡出的秒数。</summary>
        public FadeTransition(float duration = 0.15f) => _duration = Mathf.Max(0, duration);

        /// <summary>完成或取消时将透明度恢复为稳定状态。</summary>
        public async UniTask PlayAsync(CanvasGroup group, bool entering, CancellationToken token)
        {
            var start = Time.realtimeSinceStartup;
            try
            {
                while (Time.realtimeSinceStartup - start < _duration)
                {
                    token.ThrowIfCancellationRequested();
                    var t = (Time.realtimeSinceStartup - start) / _duration;
                    group.alpha = entering ? t : 1 - t;
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                }
                token.ThrowIfCancellationRequested();
                group.alpha = entering ? 1 : 0;
            }
            catch
            {
                if (group)
                    group.alpha = 1;
                throw;
            }
        }
    }
}
