using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.UI;

namespace Modu.NavigationChecks
{
    // 单独编译此文件，验证调用方能使用另一程序集中的页面。
    internal static class PageCalls
    {
        internal static async UniTask CheckAsync(IUIContext ui, BagModel model, ShopArgs shop, CancellationToken token)
        {
            await ui.ResetAsync<HomePage>(token);
            await ui.PreloadAsync<BagPage>(token);
            await ui.PushAsync<BagPage>(model);
            await ui.PushAsync<BagPage>(null);
            await ui.ReplaceAsync<OtherBagPage>(model, token);
            var owner = await ui.ResetAsync<ShopPage>(shop, token);
            await ui.PreloadAsync<NoticePopup>(token);
            var noticePopup = await ui.OpenAsync<NoticePopup>();
            PopupOutcome<bool> notice = await noticePopup.WaitClosedAsync();
            var choicePopup = await ui.OpenAsync<ChoicePopup>(owner, token);
            PopupOutcome<int> choice = await choicePopup.WaitClosedAsync(token);
            PopupHandle<bool> buy = await ui.OpenAsync<BuyPopup>(shop, owner, token);
            await ui.CloseAsync(buy);
            PopupOutcome<int> price = await ui.EnqueueAsync<PricePopup>(shop, "price", owner, token: token);
            _ = (notice, choice, price);
#if UI_INVALID_CALLS
            await ui.PushAsync<BagPage>(shop);
            await ui.PushAsync<ShopPage>(model);
            await ui.PushAsync<BagPage>();
            await ui.ReplaceAsync<HomePage>(model);
            await ui.ResetAsync<ShopPage>();
            await ui.OpenAsync<BuyPopup>();
            await ui.OpenAsync<BuyPopup>(model);
            await ui.OpenAsync<NoticePopup>(shop);
            await ui.OpenAsync<HomePage>();
            await ui.EnqueueAsync<PricePopup>(model, "price", owner);
#endif
        }
    }
}
