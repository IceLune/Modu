using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Test
{
    /// <summary>启动场景自动运行流程示例，退出播放时通过应用令牌请求取消。</summary>
    public class FlowTest : MonoBehaviour
    {
        private void Start()
        {
            FlowExamples.RunAsync(Application.exitCancellationToken).Forget();
        }

    }

}
