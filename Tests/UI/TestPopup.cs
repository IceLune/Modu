using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.UI;

namespace Modu.UIChecks
{
    public class TestPopup : PopupView<int, bool>
    {
        internal bool Submit() => TrySubmit(true);
        protected override UniTask OnWillOpen(int args, CancellationToken token) => UniTask.CompletedTask;
    }
}
