using System;
using System.IO;
using System.Linq;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.UI;
using UnityEngine;

internal static class PackageValidation
{
    public static void Run()
    {
        const string packageName = "com.icelune.modu";
        var package = PackageInfo.FindForAssetPath($"Packages/{packageName}/package.json");
        if (package == null || package.source != PackageSource.Git)
            throw new InvalidOperationException("Expected a Git package.");

        if (Sample.FindByPackage(package.name, package.version).Any() ||
            Directory.Exists(Path.Combine(package.resolvedPath, "Samples~")))
            throw new InvalidOperationException("Examples must stay in the development project.");

        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
        foreach (var type in new[] { "Test.AudioTest", "Test.SaveTest", "Test.UITest", "Modu.Samples.WelcomeFlow" })
        {
            if (assemblies.Any(assembly => assembly.GetType(type) != null))
                throw new InvalidOperationException($"Unexpected example type {type}.");
        }

        foreach (var module in new[] { "Audio", "Debug", "Flow", "Save", "Scene", "UI" })
        {
            if (!assemblies.Any(assembly => assembly.GetName().Name == "Modu." + module))
                throw new InvalidOperationException(module);
        }

        if (assemblies.Any(assembly => assembly.GetType("Modu.UI.YooAssetViewProvider") != null))
            throw new InvalidOperationException("Unexpected YooAsset integration.");
        if (assemblies.Any(assembly => assembly.GetName().Name is "R3" or "R3.Unity" or "Modu.UI.R3" ||
                                       assembly.GetType("Modu.UI.Proxy`1") != null))
            throw new InvalidOperationException("Unexpected R3 dependency in the base package.");
        Debug.Log("PACKAGE_CHECK_PASS");
    }
}
