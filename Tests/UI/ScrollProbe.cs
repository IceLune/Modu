using System.Threading;
using Modu.UI;

namespace Modu.UIChecks
{
    /// <summary>记录可见槽位的绑定次数和数据。</summary>
    public sealed class ScrollProbe : UIWidget<int>
    {
        internal int BindCount { get; private set; }
        internal int Value { get; private set; }

        protected override void OnBind(int item, CancellationToken token)
        {
            BindCount++;
            Value = item;
        }

        protected override void OnUnbind() => Value = -1;
    }
}
