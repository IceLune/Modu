using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.UI;

namespace Modu.UIChecks
{
    public sealed class LifetimePage : PageView<bool>
    {
        internal UniTaskCompletionSource Closing { get; set; }

        protected override async UniTask OnWillOpen(bool stop, CancellationToken token)
        {
            if (!stop)
                return;
            await UniTask.NextFrame();
            RequestShutdown();
        }

        protected override async UniTask OnWillClose(CloseReason reason, CancellationToken token)
        {
            if (Closing != null)
                await Closing.Task;
            else
                RequestSignOut();
        }
    }
}
