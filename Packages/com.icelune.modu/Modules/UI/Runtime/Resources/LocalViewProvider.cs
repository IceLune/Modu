using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Modu.UI
{
    /// <summary>按视图类型登记并实例化本地预制体。</summary>
    public sealed class LocalViewProvider : IViewProvider
    {
        private readonly Dictionary<Type, UIView> _prefabs = new();

        /// <summary>按根组件的具体类型登记本地预制体。</summary>
        /// <param name="prefab">加载时克隆的页面或弹窗根组件。</param>
        public void Register(UIView prefab)
        {
            if (!prefab)
                throw new ArgumentNullException(nameof(prefab));
            _prefabs.Add(prefab.GetType(), prefab);
        }

        internal UIView GetPrefab(ViewKey key) =>
            _prefabs.TryGetValue(key.ViewType, out var prefab) && prefab
                ? prefab
                : throw new KeyNotFoundException($"未注册界面：{key.Id}");

        /// <summary>在隐藏父节点内实例化。</summary>
        public UniTask<UIView> CreateAsync(ViewKey key, Transform staging, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var prefab = GetPrefab(key);
            var view = Object.Instantiate(prefab, staging, false);
#if UNITY_EDITOR
            view.SourcePrefab = prefab.gameObject;
#endif
            return UniTask.FromResult(view);
        }

        /// <summary>本地预制体由场景持有，仅销毁生成的实例。</summary>
        public UniTask ReleaseAsync(UIView view)
        {
            if (view)
                Object.Destroy(view.gameObject);
            return UniTask.CompletedTask;
        }
    }
}
