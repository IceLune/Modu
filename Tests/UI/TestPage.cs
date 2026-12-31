using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.UI;

namespace Modu.UIChecks
{
    public class TestPage : PageView<int>, IPageSnapshot
    {
        internal int Scroll { get; set; }

        /// <summary>保存模拟滚动位置。</summary>
        public object Capture() => Scroll;

        /// <summary>模拟无法重建的页面。</summary>
        public void Restore(object snapshot)
        {
            Scroll = (int)snapshot;
            if (RejectRestore)
                throw new InvalidOperationException("快照恢复失败");
        }

        internal static bool RejectRestore { get; set; }
        internal bool FailClose { get; set; }
        internal int Visits { get; private set; }
        internal int Blurs { get; private set; }
        internal int Closed { get; private set; }
        internal CancellationToken Front => FocusToken;
        internal CancellationToken Display => OpenToken;
        internal CancellationToken Lifetime => InstanceToken;

        internal string Events { get; set; } = string.Empty;

        protected override void OnCreate() => Events += "创建 ";

        protected override UniTask OnWillOpen(int args, CancellationToken token)
        {
            Events += "准备打开 ";
            if (args < 0)
                throw new InvalidOperationException("模拟绑定失败");
            return UniTask.CompletedTask;
        }

        protected override void OnDidOpen() => Events += "已打开 ";

        protected override void OnGainFocus()
        {
            Visits++;
            Events += "得焦 ";
        }

        protected override void OnLoseFocus()
        {
            Blurs++;
            Events += "失焦 ";
        }

        protected override UniTask OnWillClose(CloseReason reason, CancellationToken token)
        {
            Events += "准备关闭 ";
            if (FailClose)
                throw new InvalidOperationException("模拟退场准备异常");
            return UniTask.CompletedTask;
        }

        protected override void OnDidClose(CloseReason reason)
        {
            Events += "已关闭 ";
            Closed++;
            if (FailClose)
                throw new InvalidOperationException("模拟退出异常");
        }

        protected override void OnDispose() => Events += "释放 ";
    }
}
