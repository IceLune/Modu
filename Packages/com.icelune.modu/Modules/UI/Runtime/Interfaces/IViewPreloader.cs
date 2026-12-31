using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Modu.UI
{
    /// <summary>支持把预制体加载与视图实例化分开的可选加载器能力。</summary>
    public interface IViewPreloader : IViewProvider
    {
        /// <summary>只取得预制体租约，不创建实例。</summary>
        UniTask<AssetLease<GameObject>> LoadPrefabAsync(ViewKey key, CancellationToken token);

        /// <summary>接管租约并实例化，失败或取消时也由加载器归还租约。</summary>
        UniTask<UIView> InstantiateAsync(ViewKey key, AssetLease<GameObject> lease, Transform staging,
            CancellationToken token);
    }
}
