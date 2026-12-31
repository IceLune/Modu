using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.UI;

namespace Modu.NavigationChecks
{
    public sealed class ShutdownPage : PageView
    {
        public IUIService Service { get; set; }

        protected override async UniTask OnWillOpen(CancellationToken token)
        {
            await UniTask.NextFrame();
#if UI_INVALID_SHUTDOWN
            await Context.ShutdownAsync();
            await Service.ShutdownAsync();
#else
            RequestShutdown();
#endif
        }

#if UI_INVALID_SHUTDOWN
        protected override UniTask OnWillClose(CloseReason reason, CancellationToken token) =>
            Context.SignOutAsync();
#else
        protected override UniTask OnWillClose(CloseReason reason, CancellationToken token)
        {
            RequestSignOut();
            return UniTask.CompletedTask;
        }
#endif
    }
}
