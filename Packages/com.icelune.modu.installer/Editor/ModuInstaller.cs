using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;
using UnityEngine.Networking;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Modu.Installer
{
    /// <summary>在一次包管理请求中安装所选插件和缺失的依赖。</summary>
    [InitializeOnLoad]
    internal static class ModuInstaller
    {
        private static AddAndRemoveRequest _request;
        private static UnityWebRequest _download;
        internal static bool Busy => _request != null || _download != null;
        internal static string Error { get; private set; }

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

        internal static AddAndRemoveRequest Install()
        {
            var plan = new DependencyChecker();
            if (plan.Conflicts.Count != 0)
                throw new InvalidOperationException(string.Join("\n", plan.Conflicts));
            return Install(plan.Missing);
        }

        internal static AddAndRemoveRequest Install(IEnumerable<string> ids, string extra = null)
        {
            if (Busy || EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请等待 Unity 完成编译、刷新或退出播放模式。");

            Error = null;
            var entries = new DependencyChecker().Resolve(ids);
            var installer = PackageInfo.FindForPackageName(DependencyChecker.INSTALLER);
            var urls = entries.Where(entry => entry.Id != PackageEntry.TWEEN)
                .Select(entry => GetSource(installer, entry.Id)).ToList();
            if (!string.IsNullOrWhiteSpace(extra))
            {
                if (!Uri.TryCreate(extra, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
                    !uri.AbsolutePath.EndsWith(".git", StringComparison.OrdinalIgnoreCase) || uri.UserInfo.Length != 0)
                    throw new InvalidOperationException("请填写 HTTPS Git 仓库地址，支持 .git?path=…#版本。");
                urls.Add(extra);
            }

            if (entries.Any(entry => entry.Id == PackageEntry.TWEEN))
            {
                DownloadPrimeTween(urls);
                return null;
            }
            return Submit(urls);
        }

        private static AddAndRemoveRequest Submit(List<string> urls)
        {
            if (urls.Count == 0)
                return null;
            _request = Client.AddAndRemove(urls.ToArray(), Array.Empty<string>());
            EditorApplication.update += Poll;
            return _request;
        }

        // 使用 npm 官方归档，不改动项目已有的 scopedRegistries。
        private static void DownloadPrimeTween(List<string> urls)
        {
            const string archive = "com.kyrylokuzyk.primetween-1.5.3.tgz";
            const string digest = "s/iLenys+SEfh8u4L835ngDaeM/GkftEPRSmzedo7Y+1nI+pm2Dl1OpOUTbDB0kRkLv+M1QTm30+o/gjd+VS8w==";
            var download = UnityWebRequest.Get("https://registry.npmjs.org/com.kyrylokuzyk.primetween/-/" + archive);
            download.timeout = 60;
            _download = download;
            download.SendWebRequest().completed += _ =>
            {
                _download = null;
                try
                {
                    if (download.result != UnityWebRequest.Result.Success)
                        throw new IOException(download.error);
                    var bytes = download.downloadHandler.data;
                    using var sha = SHA512.Create();
                    if (Convert.ToBase64String(sha.ComputeHash(bytes)) != digest)
                        throw new IOException("PrimeTween 下载校验失败。");
                    var path = Path.Combine("Packages", archive);
                    if (!File.Exists(path))
                        File.WriteAllBytes(path, bytes);
                    else if (!File.ReadAllBytes(path).SequenceEqual(bytes))
                        throw new IOException($"已有不同内容的 {path}，请先检查。");
                    urls.Add("file:" + archive);
                    Submit(urls);
                }
                catch (Exception error)
                {
                    Error = error.Message;
                    InstallerWindow.RefreshOpenWindow();
                }
                finally
                {
                    download.Dispose();
                }
            };
        }

        private static string GetSource(PackageInfo installer, string id)
        {
            if (id == PackageEntry.PIPE || id == PackageEntry.PIPE + ".vcontainer")
            {
                var folderName = id == PackageEntry.PIPE ? "MessagePipe" : "MessagePipe.VContainer";
                return "https://github.com/Cysharp/MessagePipe.git?path=src/MessagePipe.Unity/Assets/Plugins/" +
                       folderName + "#0ef056b7f3d0e15e886f70d06efcbe63053a4c77";
            }

            if (installer.source == PackageSource.Embedded && !File.Exists($"Packages/{id}/package.json"))
                return $"https://github.com/IceLune/Modu.git?path=/Packages/{id}#bf3986b1d83458d0b10c67e59a342c20cc723345";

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
            {
                Error = request.Error.message;
                Debug.LogError($"[Modu] 安装失败。{Error}");
            }
            else
                Debug.Log("[Modu] Package Manager 已完成安装请求。");
            InstallerWindow.RefreshOpenWindow();
        }
    }
}
