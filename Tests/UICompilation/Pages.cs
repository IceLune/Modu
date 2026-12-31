using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.UI;

namespace Modu.NavigationChecks
{
    public sealed class BagModel { }
    public readonly struct ShopArgs { }

    public abstract class ModelPage<T> : PageView<T>
    {
        protected override UniTask OnWillOpen(T args, CancellationToken token) => UniTask.CompletedTask;
    }

    public sealed class BagPage : ModelPage<BagModel> { }
    public sealed class OtherBagPage : ModelPage<BagModel> { }
    public sealed class ShopPage : ModelPage<ShopArgs> { }
    public sealed class HomePage : PageView { }
    public sealed class NoticePopup : PopupView<bool> { }
    public sealed class ChoicePopup : PopupView<int> { }

    public abstract class ShopPopup<T> : PopupView<ShopArgs, T>
    {
        protected override UniTask OnWillOpen(ShopArgs args, CancellationToken token) => UniTask.CompletedTask;
    }

    public sealed class BuyPopup : ShopPopup<bool> { }
    public sealed class PricePopup : ShopPopup<int> { }
}
