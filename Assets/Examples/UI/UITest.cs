#if UNITY_EDITOR
using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.UI;
using UnityEngine;

namespace Test
{
    /// <summary>演示页面导航、弹窗交互和返回结果处理。</summary>
    public sealed class UITest : UIContext
    {
        private static async UniTask RunAsync(IUIService service, CancellationToken token)
        {
            // 1. 正式业务中注入 IUIService，按类型获取自己的上下文。
            var ui = service.Get<UITest>();
            var home = await ui.ResetAsync<HomePage>(token);

            // 2. 预加载不传业务参数。打开背包时传入药水数量。
            await ui.PreloadAsync<BagPage>(token);
            var bag = await ui.PushAsync<BagPage>(3, token);

            // 3. OpenAsync 等到弹窗进场。需要玩家选择时再等待关闭结果。
            var popup = await ui.OpenAsync<NoticePopup>(owner: bag, token: token);
            var result = await popup.WaitClosedAsync(token);
            if (result.Reason == CloseReason.Submitted && result.Value)
                Debug.Log("[UI] 已使用一瓶药水");
            else
                Debug.Log($"[UI] 未使用药水，关闭原因为 {result.Reason}");

            // 4. 返回上一页。跨多层返回可使用 await ui.PopToAsync(home, token)。
            await ui.BackAsync(token);
            Debug.Log($"[UI] 已回到首页 {ui.Current == home}，剩余页面数 {ui.PageCount}");
        }

        /// <summary>在播放模式下使用临时宿主和本地模板运行示例，不改变游戏中的导航栈。</summary>
        public static void Run()
        {
            if (!Application.isPlaying || FindObjectOfType<UITest>())
            {
                Debug.Log("[UI] 请进入播放模式，并先关闭已打开的示例。");
                return;
            }
            RunExampleAsync().Forget();
        }

        private static async UniTask RunExampleAsync()
        {
            var host = new GameObject(nameof(UITest), typeof(RectTransform));
            try
            {
                var ui = host.AddComponent<UITest>();
                var provider = new LocalViewProvider();
                Register<HomePage>();
                Register<BagPage>();
                Register<NoticePopup>();
                ui.Configure(provider);
                var service = new UIService(new[] { ui });
                try
                {
                    await RunAsync(service, host.GetCancellationTokenOnDestroy());
                }
                finally
                {
                    await service.ShutdownAsync();
                }

                void Register<T>() where T : UIView
                {
                    var template = new GameObject(typeof(T).Name, typeof(RectTransform));
                    template.SetActive(false);
                    template.transform.SetParent(host.transform, false);
                    provider.Register(template.AddComponent<T>());
                }
            }
            finally
            {
                Destroy(host);
            }
        }
    }

    internal sealed class HomePage : PageView { }

    internal sealed class BagPage : PageView<int>
    {
        protected override UniTask OnWillOpen(int count, CancellationToken token)
        {
            Debug.Log($"[UI] 打开背包，当前有 {count} 瓶药水。请在 Game 窗口选择。");
            return UniTask.CompletedTask;
        }
    }

    internal sealed class NoticePopup : PopupView<bool>
    {
        // 用两个临时按钮代替预制体，实际业务可在按钮监听中调用相同的方法。
        private void OnGUI()
        {
            if (Context.IsBusy || Context.Current != Handle)
                return;
            var x = (Screen.width - 280) / 2f;
            var y = (Screen.height - 100) / 2f;
            GUI.Box(new Rect(x, y, 280, 100), "使用一瓶药水？");
            if (GUI.Button(new Rect(x + 16, y + 42, 116, 38), "取消"))
                TryDismiss();
            if (GUI.Button(new Rect(x + 148, y + 42, 116, 38), "确认"))
                TrySubmit(true);
        }
    }
}
#endif
