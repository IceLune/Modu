using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Modu.UI
{
    /// <summary>提供者在隐藏容器下创建实例。返回前由提供者回收失败的加载。</summary>
    public interface IViewProvider
    {
        /// <summary>在隐藏容器下创建视图，返回前发生错误时由提供者清理。</summary>
        UniTask<UIView> CreateAsync(ViewKey key, Transform staging, CancellationToken token);
        /// <summary>归还视图实例及其持有的资源，调用方等待释放结束。</summary>
        UniTask ReleaseAsync(UIView view);
    }
}
