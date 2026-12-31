#if UNITY_EDITOR && MODU_YOOASSET
using System.Collections.Generic;
using System.Text;
using YooAsset;

namespace Modu.UI
{
    /// <summary>仅在编辑器中记录租约对应的资源地址和加载版本。</summary>
    public sealed partial class YooAssetViewProvider : IResourceDiagnostics
    {
        private readonly Dictionary<AssetHandle, string> _resources = new();
        private string _leaseDetails;

        /// <summary>实时读取包状态和计数，仅在租约变化后重新汇总明细。</summary>
        public string ResourceSummary
        {
            get
            {
                var package = FindPackage();
                var version = package != null && package.PackageValid ? package.GetPackageVersion() : "未就绪";
                _leaseDetails ??= BuildLeaseDetails();
                return $"包 {_packageName}    版本 {version}    加载中 {LoadingCount}    实例 {InstanceCount}    租约 {LeaseCount}{_leaseDetails}";
            }
        }

        partial void TrackLease(AssetHandle handle, string address, ResourcePackage package)
        {
            _resources.Add(handle, $"{address} · {package.GetPackageVersion()}");
            _leaseDetails = null;
        }

        partial void UntrackLease(AssetHandle handle)
        {
            _resources.Remove(handle);
            _leaseDetails = null;
        }

        // 同一地址的不同资源版本分别计数。
        private string BuildLeaseDetails()
        {
            if (_resources.Count == 0)
                return string.Empty;
            var counts = new Dictionary<string, int>();
            foreach (var address in _resources.Values)
                counts[address] = counts.GetValueOrDefault(address) + 1;
            var details = new StringBuilder();
            foreach (var pair in counts)
                details.Append("\n    ").Append(pair.Key).Append("    × ").Append(pair.Value);
            return details.ToString();
        }
    }
}
#endif
