#if MODU_YOOASSET
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using YooAsset;
using Object = UnityEngine.Object;

namespace Modu.UI
{
    /// <summary>使用已完成初始化和清单加载的资源包。包的更新与销毁由宿主管理。</summary>
    public sealed partial class YooAssetViewProvider : IViewPreloader
    {
        /// <summary>项目资源收集器配置的默认界面包。</summary>
        public const string DefaultPackageName = "Main";

        private readonly string _packageName;
        private readonly ResourcePackage _package;
        private readonly Dictionary<Type, string> _addresses = new();
        private readonly Dictionary<UIView, AssetLease<GameObject>> _leases = new();

        // 仅编辑器实现这两个分部方法，打包时编译器会移除调用。
        partial void TrackLease(AssetHandle handle, string address, ResourcePackage package);
        partial void UntrackLease(AssetHandle handle);

        /// <summary>仍由提供者管理的视图实例数量。</summary>
        public int InstanceCount => _leases.Count;
        /// <summary>尚未结束的资源加载数量。</summary>
        public int LoadingCount { get; private set; }
        /// <summary>已申请且尚未归还的资源租约数量。</summary>
        public int LeaseCount { get; private set; }

        /// <summary>绑定指定资源包，不更改全局默认包。</summary>
        public YooAssetViewProvider(ResourcePackage package)
        {
            _package = package ?? throw new ArgumentNullException(nameof(package));
            _packageName = package.PackageName;
        }

        /// <summary>按名称绑定资源包，允许在清单就绪前创建界面上下文。</summary>
        public YooAssetViewProvider(string packageName = DefaultPackageName)
        {
            if (string.IsNullOrWhiteSpace(packageName))
                throw new ArgumentException("资源包名称不能为空。", nameof(packageName));
            _packageName = packageName;
        }

        // 按名称绑定时允许业务销毁并重新创建同名资源包。
        private ResourcePackage FindPackage()
        {
            if (_package != null)
                return _package;
            return YooAssets.IsInitialized && YooAssets.TryGetPackage(_packageName, out var package) ? package : null;
        }

        /// <summary>将业务键映射至资源包内地址。</summary>
        public void Register(Type viewType, string address)
        {
            if (string.IsNullOrWhiteSpace(address))
                throw new ArgumentException("资源地址不能为空。", nameof(address));
            _addresses.Add(viewType, address);
        }

        /// <summary>用于预热和动态图标。取消后仍等待底层请求结束并归还句柄。</summary>
        public async UniTask<AssetLease<T>> LoadAsync<T>(string address, CancellationToken token = default)
            where T : Object
        {
            token.ThrowIfCancellationRequested();
            var package = FindPackage();
            if (package == null || !package.PackageValid)
                throw new InvalidOperationException($"请先初始化 YooAsset 资源包 {_packageName} 并加载清单。");
            if (!package.GetAssetInfo(address, typeof(T)).IsValid)
                throw new InvalidOperationException($"资源包 {_packageName} 中没有 {typeof(T).Name} 地址：{address}");
            var handle = package.LoadAssetAsync<T>(address);
            LoadingCount++;
            try
            {
                await handle;
                token.ThrowIfCancellationRequested();
                if (handle.Status != EOperationStatus.Succeeded)
                    throw new InvalidOperationException($"{address} 加载失败：{handle.Error}");
                var asset = handle.GetAssetObject<T>();
                var owned = handle;
                var lease = new AssetLease<T>(asset, () => Release(owned));
                TrackLease(owned, address, package);
                LeaseCount++;
                handle = null;
                return lease;
            }
            finally
            {
                LoadingCount--;
                handle?.Release();
            }
        }

        /// <summary>预制体实例独占一份资源租约，缓存期间继续持有。</summary>
        public async UniTask<UIView> CreateAsync(ViewKey key, Transform staging, CancellationToken token)
        {
            var lease = await LoadPrefabAsync(key, token);
            return await InstantiateAsync(key, lease, staging, token);
        }

        /// <inheritdoc/>
        public UniTask<AssetLease<GameObject>> LoadPrefabAsync(ViewKey key, CancellationToken token) =>
            LoadAsync<GameObject>(_addresses.TryGetValue(key.ViewType, out var address) ? address : key.Address, token);

        /// <inheritdoc/>
        public async UniTask<UIView> InstantiateAsync(ViewKey key, AssetLease<GameObject> lease, Transform staging,
            CancellationToken token)
        {
            GameObject instance = null;
            try
            {
                token.ThrowIfCancellationRequested();
                instance = Object.Instantiate(lease.Asset, staging, false);
                if (!instance.TryGetComponent<UIView>(out var view))
                    throw new InvalidOperationException($"视图 {key.Id} 的根节点缺少 UIView。");
#if UNITY_EDITOR
                view.SourcePrefab = lease.Asset;
#endif
                _leases.Add(view, lease);
                return view;
            }
            catch
            {
                await DestroyAsync(instance, lease);
                throw;
            }
        }

        /// <summary>销毁结束后释放资源，重复归还同一实例不重复扣减。</summary>
        public async UniTask ReleaseAsync(UIView view)
        {
            if (view is null || !_leases.TryGetValue(view, out var lease))
                return;
            _leases.Remove(view);
            await DestroyAsync(view ? view.gameObject : null, lease);
        }

        // 实例在帧末销毁，销毁前不得提前卸载依赖。
        private static async UniTask DestroyAsync(GameObject instance, AssetLease<GameObject> lease)
        {
            if (instance)
            {
                Object.Destroy(instance);
                while (instance)
                    await UniTask.NextFrame();
            }
            lease.Dispose();
        }

        // 归还当前提供者签发的资源引用。
        private void Release(AssetHandle handle)
        {
            UntrackLease(handle);
            handle.Release();
            LeaseCount--;
        }
    }
}
#endif
