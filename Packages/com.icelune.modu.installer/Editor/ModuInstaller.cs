using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Modu.Installer
{
    /// <summary>只从安装器所在的 Git 提交或本地同级目录补齐依赖。</summary>
    [InitializeOnLoad]
    internal static class ModuInstaller
    {
        private static AddAndRemoveRequest _request;
        internal static bool Busy => _request != null;

        static ModuInstaller()
        {
            if (!Application.isBatchMode)
                EditorApplication.delayCall += OfferInstall;
        }

        private static void OfferInstall()
        {
            var installer = PackageInfo.FindForPackageName(DependencyChecker.INSTALLER);
            if (installer == null || installer.source == PackageSource.Embedded ||
                PackageInfo.FindForPackageName(DependencyChecker.CORE) != null)
                return;
            var key = DependencyChecker.INSTALLER + ".shown";
            if (SessionState.GetBool(key, false))
                return;
            SessionState.SetBool(key, true);
            InstallerWindow.Open();
        }

        // 点击安装时再次检查，窗口打开期间用户可能已经手动安装了依赖。
        internal static AddAndRemoveRequest Install()
        {
            if (Busy || EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请等待 Unity 完成编译、刷新或退出播放模式。");

            var plan = new DependencyChecker();
            if (plan.Conflicts.Count != 0)
                throw new InvalidOperationException(string.Join("\n", plan.Conflicts));
            if (plan.Missing.Count == 0)
                return null;

            var installer = PackageInfo.FindForPackageName(DependencyChecker.INSTALLER);
            var urls = plan.Missing.Select(id => GetSource(installer, id)).ToArray();
            _request = Client.AddAndRemove(urls, Array.Empty<string>());
            EditorApplication.update += Poll;
            return _request;
        }

        private static string GetSource(PackageInfo installer, string id)
        {
            if (installer.source == PackageSource.Git)
            {
                var prefix = installer.name + "@";
                var hash = installer.git?.hash;
                if (!installer.packageId.StartsWith(prefix, StringComparison.Ordinal) || string.IsNullOrEmpty(hash))
                    throw new InvalidOperationException("无法确定安装器的 Git 来源或提交。");
                var repository = installer.packageId.Substring(prefix.Length).Split('?', '#')[0];
                return $"{repository}?path=/Packages/{id}#{hash}";
            }

            var folder = Path.GetFullPath(Path.Combine(installer.resolvedPath, "..", id));
            if (installer.source != PackageSource.Local && installer.source != PackageSource.Embedded ||
                !File.Exists(Path.Combine(folder, "package.json")))
                throw new InvalidOperationException($"找不到 {id}，请通过 Git URL 安装或保留完整的离线 Packages 目录。");
            return "file:" + folder.Replace('\\', '/');
        }

        private static void Poll()
        {
            if (!_request.IsCompleted)
                return;
            EditorApplication.update -= Poll;
            var request = _request;
            _request = null;
            if (request.Status == StatusCode.Failure)
                Debug.LogError($"[Modu] 安装失败。{request.Error.message}");
            else
                Debug.Log("[Modu] Package Manager 已完成安装请求。");
            InstallerWindow.RefreshOpenWindow();
        }
    }
}
