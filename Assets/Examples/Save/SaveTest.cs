using System.IO;
using Cysharp.Threading.Tasks;
using Modu.Save;
using Google.Protobuf.WellKnownTypes;
using UnityEngine;

namespace Test
{
    /// <summary>使用独立临时目录演示业务数据与检查点，不操作玩家存档。</summary>
    public static class SaveTest
    {
        private static bool _running;

        /// <summary>在播放模式下运行存档示例。</summary>
        public static void Run()
        {
            if (!Application.isPlaying || _running)
            {
                Debug.Log("请在播放模式下运行，等待上一次示例结束。");
                return;
            }
            RunAsync().Forget(Debug.LogException);
        }

        private static async UniTask RunAsync()
        {
            _running = true;
            try
            {
                var root = Path.Combine(Application.temporaryCachePath, "ModuSaveExample");
                var save = new SaveService(new FileSaveStorage(root, "demo"));
                try
                {
                    // 用 Protobuf 自带的整数消息演示金币，正式业务可换成玩家协议。
                    var coins = await save.LoadOrDefaultAsync<Int64Value>();
                    coins.Value += 100;
                    await save.SaveAsync(coins);
                    Debug.Log($"[Save] 已保存金币 {coins.Value}");

                    // 同类型的独立检查点使用显式键，读取时返回磁盘快照。
                    await save.SaveAsync("checkpoint", coins);
                    var checkpoint = await save.LoadAsync<Int64Value>("checkpoint");
                    Debug.Log($"[Save] 检查点 {checkpoint.Value}");
                }
                finally
                {
                    await save.CloseAsync();
                }
            }
            finally
            {
                _running = false;
            }
        }
    }
}
