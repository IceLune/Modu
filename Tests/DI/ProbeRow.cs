using System.Threading;
using Modu.UI;

public sealed class ProbeRow : UIWidget<string>
{
    protected override void OnBind(string item, CancellationToken token) => name = item;
    protected override void OnUnbind() => name = "空闲";
}
