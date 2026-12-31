using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Compilation;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Modu.Installer
{
    /// <summary>先核对程序集和插件，再决定是否补装。已有依赖只读，不自动升级或移除。</summary>
    internal sealed class DependencyChecker
    {
        internal const string CORE = "com.icelune.modu";
        internal const string INSTALLER = CORE + ".installer";

        internal readonly List<string> Missing = new();
        internal readonly List<string> Details = new();
        internal readonly List<string> Conflicts = new();

        private readonly PackageInfo[] _packages = PackageInfo.GetAllRegisteredPackages();
        private readonly PluginImporter[] _plugins = PluginImporter.GetAllImporters();
        private readonly HashSet<string> _assemblies = new(CompilationPipeline.GetAssemblies(AssembliesType.Player)
            .Select(assembly => assembly.name));

        internal readonly List<PackageEntry> Entries = PackageEntry.Create();

        internal DependencyChecker()
        {
            foreach (var entry in Entries)
            {
                var count = Conflicts.Count;
                var package = Find(entry.Id);
                if (entry.Optional)
                    CheckOptional(entry, package);
                else if (entry.Id == CORE)
                {
                    if (package != null && Directory.Exists(Path.Combine(package.resolvedPath, "ThirdParty/com.cysharp.unitask")))
                        Conflicts.Add("当前 Modu 内置了旧依赖，请先迁移。");
                    else if (package == null && HasCoreSources())
                        Conflicts.Add("已有独立的 Modu 程序集，请先确认来源。");
                    else if (package != null)
                        entry.Location = package.resolvedPath;
                }
                else
                {
                    var type = entry.Id switch
                    {
                        PackageEntry.TASK => "Cysharp.Threading.Tasks.UniTask",
                        PackageEntry.CONTAINER => "VContainer.IContainerBuilder",
                        PackageEntry.PROTOBUF => "Google.Protobuf.IMessage",
                        _ => null
                    };
                    Check(entry, type, entry.Id == PackageEntry.PROTOBUF || entry.Id == PackageEntry.UNSAFE);
                }

                if (Conflicts.Count > count)
                    entry.Conflict = Conflicts[count];
                if (entry.Id == CORE || entry.Optional)
                    entry.Version = package?.version ?? entry.Version;
                if (!entry.Optional && entry.Available)
                    Missing.Add(entry.Id);
                Details.Add($"{entry.Name} {entry.Version}  {entry.Conflict ?? entry.Location ?? "未安装"}");
            }
        }

        private void CheckOptional(PackageEntry entry, PackageInfo package)
        {
            if (package != null || _assemblies.Contains(entry.Assembly))
            {
                entry.Location = package?.resolvedPath ?? "项目程序集";
                entry.Version = package?.version ?? "未知";
                return;
            }

            var binaries = entry.Id == PackageEntry.R3
                ? new[] { "R3", "Microsoft.Bcl.AsyncInterfaces", "Microsoft.Bcl.TimeProvider",
                    "System.Threading.Channels", "System.ComponentModel.Annotations" }
                : new[] { entry.Name, entry.Assembly };
            var duplicate = _plugins.FirstOrDefault(plugin =>
                binaries.Contains(Path.GetFileNameWithoutExtension(plugin.assetPath), StringComparer.OrdinalIgnoreCase));
            if (duplicate != null)
                entry.Conflict = $"已存在 {duplicate.assetPath}，请先确认是否重复。";
        }

        internal List<PackageEntry> Resolve(IEnumerable<string> selected)
        {
            var result = new List<PackageEntry>();
            var visited = new HashSet<string>();
            foreach (var id in selected)
                Include(id);
            return result;

            void Include(string id)
            {
                if (!visited.Add(id))
                    return;
                var entry = Entries.First(item => item.Id == id);
                if (entry.Conflict != null)
                    throw new InvalidOperationException(entry.Conflict);
                foreach (var dependency in entry.Requires)
                    Include(dependency);
                if (!entry.Installed)
                    result.Add(entry);
            }
        }

        private PackageInfo Find(string name) => _packages.FirstOrDefault(package => package.name == name);

        private bool HasCoreSources() => _assemblies.Overlaps(new[]
        {
            "Modu.Audio", "Modu.Debug", "Modu.Flow", "Modu.Save", "Modu.Scene", "Modu.UI"
        });

        private void Check(PackageEntry entry, string type, bool binary)
        {
            var name = entry.Name;
            var package = Find(entry.Id);
            var files = _plugins.Where(plugin =>
                string.Equals(Path.GetFileName(plugin.assetPath), name + ".dll", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var source = _assemblies.Contains(name);
            if (files.Length > 1 || source && files.Length != 0)
            {
                Conflicts.Add($"{name} 存在多个副本，请先处理重复程序集。");
                return;
            }

            if (files.Length == 1)
            {
                var plugin = files[0];
                if (!binary)
                {
                    Conflicts.Add($"{plugin.assetPath} 已存在，请改用包含 {name}.asmdef 的源码包。");
                    return;
                }
                if (!SupportsProject(plugin))
                {
                    Conflicts.Add($"{plugin.assetPath} 未同时启用编辑器与当前构建平台。");
                    return;
                }

                // 读取文件元数据，不把第三方程序集加载进编辑器进程。
                var assembly = AssemblyName.GetAssemblyName(FileUtil.GetPhysicalPath(plugin.assetPath));
                if (assembly.Name != name)
                    Conflicts.Add($"{plugin.assetPath} 的程序集名称与文件名不一致。");
                else
                    Reuse(entry, assembly.Version, plugin.assetPath);
                return;
            }

            if (source && !binary)
            {
                if (package == null)
                {
                    entry.Version = "未知";
                    entry.Location = "项目程序集";
                }
                else if (Version.TryParse(package.version.Split('-')[0], out var version))
                    Reuse(entry, version, package.name);
                else
                    Conflicts.Add($"{name} 版本 {package.version} 无法识别，请检查。");
                return;
            }

            if (source || package != null || type != null && AppDomain.CurrentDomain.GetAssemblies()
                    .Any(assembly => assembly.GetType(type) != null))
            {
                Conflicts.Add($"已发现 {name}，但缺少可用的 {name}{(binary ? ".dll" : ".asmdef")}。请先检查现有集成。");
                return;
            }
        }

        // Any Platform 使用排除列表，单独平台的勾选状态此时不代表实际可用性。
        private static bool SupportsProject(PluginImporter plugin)
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            return plugin.GetCompatibleWithAnyPlatform()
                ? !plugin.GetExcludeEditorFromAnyPlatform() && !plugin.GetExcludeFromAnyPlatform(target)
                : plugin.GetCompatibleWithEditor() && plugin.GetCompatibleWithPlatform(target);
        }

        private void Reuse(PackageEntry entry, Version version, string location)
        {
            var expected = new Version(entry.Version);
            if (version.Major != expected.Major || version < expected)
                Conflicts.Add($"{entry.Name} {version} 超出自动复用范围，验证基准为 {expected}。请手动确认版本。");
            else
                entry.Location = location;
            entry.Version = version.Build < 0 ? version.ToString() : version.ToString(3);
        }
    }
}
