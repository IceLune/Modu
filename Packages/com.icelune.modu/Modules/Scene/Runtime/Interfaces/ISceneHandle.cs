using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace Modu.Scenes
{
    /// <summary>控制一次加载得到的场景实例。同名场景的实例互相独立。</summary>
    public interface ISceneHandle
    {
        /// <summary>传入提供者的地址。</summary>
        string Location { get; }
        /// <summary>Unity 场景实例。</summary>
        Scene Scene { get; }
        /// <summary>当前实例有效且完成加载。</summary>
        bool IsLoaded { get; }
        /// <summary>开始退出时取消。底层卸载失败重试时令牌保持取消。</summary>
        CancellationToken Lifetime { get; }
        /// <summary>将已加载场景设为 Unity 当前活动场景。</summary>
        void SetActive();
        /// <summary>卸载本实例。最后一个已加载场景不能卸载。</summary>
        UniTask UnloadAsync();
    }
}
