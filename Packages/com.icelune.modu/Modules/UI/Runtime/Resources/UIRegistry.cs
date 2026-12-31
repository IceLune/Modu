using System;
using System.Collections.Generic;
using UnityEngine;

namespace Modu.UI
{
    /// <summary>一份注册表对应一个本地提供者或一个资源包。跳转关系由业务代码决定。</summary>
    [CreateAssetMenu(menuName = "Modu/UI/界面注册表", fileName = "UIRegistry")]
    public sealed class UIRegistry : ScriptableObject, IUIRegistry
    {
        /// <summary>单个导航键对应的资源来源和视图角色。</summary>
        [Serializable]
        private sealed class Entry
        {
            /// <summary>对应视图的类名。</summary>
            [Tooltip("填写具体的视图类名，例如 BagPage。")] public string Id;
            /// <summary>是否按弹窗角色校验并加载。</summary>
            [Tooltip("勾选代表弹窗，否则为页面。")] public bool Popup;
            /// <summary>本地模式加载的视图根组件。</summary>
            [Tooltip("本地模式填写预制体根组件。")] public UIView Prefab;
            /// <summary>资源包模式提交给加载器的地址。</summary>
            [Tooltip("资源包模式填写加载地址。")] public string Address;
        }

#if MODU_YOOASSET
        [SerializeField, Tooltip("留空使用本地预制体，否则指定资源包名称。")] private string _package = YooAssetViewProvider.DefaultPackageName;
#else
        [SerializeField, Tooltip("未安装 YooAsset，请留空并使用本地预制体。")] private string _package = string.Empty;
#endif
        [SerializeField, Tooltip("按类名配置页面与弹窗。")] private Entry[] _entries = Array.Empty<Entry>();

        /// <summary>资源包名称，本地预制体模式下可为空。</summary>
        public string Package => _package;
        /// <summary>是否直接使用本地预制体。</summary>
        public bool IsLocal => string.IsNullOrWhiteSpace(_package);

        #region 注册与检查

        /// <summary>检查资源来源、重复键与预制体根组件。</summary>
        public void Validate()
        {
#if !MODU_YOOASSET
            if (!IsLocal)
                throw new InvalidOperationException("请安装 YooAsset，或清空 Package 并配置本地预制体。");
#endif
            if (_entries.Length == 0)
                throw new InvalidOperationException("注册表不能为空。");
            var ids = new HashSet<string>();
            foreach (var item in _entries)
            {
                if (string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id))
                    throw new InvalidOperationException($"界面键为空或重复：{item.Id}");
                if (IsLocal)
                {
                    if (!item.Prefab || item.Prefab.transform.parent || !string.IsNullOrWhiteSpace(item.Address))
                        throw new InvalidOperationException($"{item.Id} 需要本地预制体根组件，地址请留空。");
                    if (item.Id != item.Prefab.GetType().Name)
                        throw new InvalidOperationException($"{item.Id} 与预制体类型 {item.Prefab.GetType().Name} 不匹配。");
                    if (item.Popup != item.Prefab.IsPopup)
                        throw new InvalidOperationException($"{item.Id} 的页面与弹窗角色不匹配。");
                }
                else if (item.Prefab || string.IsNullOrWhiteSpace(item.Address))
                    throw new InvalidOperationException($"{item.Id} 需要资源地址，预制体引用请留空。");
            }
        }

        /// <inheritdoc/>
        public IViewProvider Build(params Type[] keys)
        {
            Validate();
            var byId = new Dictionary<string, ViewKey>();
            if (IsLocal && keys.Length == 0)
            {
                foreach (var item in _entries)
                    byId.Add(item.Prefab.GetType().Name, ViewKey.For(item.Prefab.GetType()));
            }
            else
            {
                foreach (var type in keys)
                    byId.Add(type.Name, ViewKey.For(type));
            }
            if (byId.Count != _entries.Length)
                throw new InvalidOperationException("类型键数量与注册表不一致。");
            foreach (var item in _entries)
            {
                if (!byId.TryGetValue(item.Id, out var key) || item.Popup != key.IsPopup ||
                    (IsLocal && !key.Accepts(item.Prefab)))
                    throw new InvalidOperationException($"{item.Id} 的键、角色、参数或结果类型不匹配。");
            }
            if (IsLocal)
            {
                var local = new LocalViewProvider();
                foreach (var item in _entries)
                    local.Register(item.Prefab);
                return local;
            }

#if MODU_YOOASSET
            var provider = new YooAssetViewProvider(_package);
            foreach (var item in _entries)
                provider.Register(byId[item.Id].ViewType, item.Address);
            return provider;
#else
            throw new InvalidOperationException("该注册表使用资源包，请安装 YooAsset 或改用本地预制体。");
#endif
        }

        #endregion
    }
}
