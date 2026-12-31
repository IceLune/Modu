using System;
using System.Collections.Generic;
using Modu.Diagnostics;
using UnityEngine;
using Object = UnityEngine.Object;

internal static class DebugChecks
{
    // 使用真实场景和实际构建条件检查命令、日志和正式包开关。
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static async void Run()
    {
        var code = 1;
        try
        {
            var scope = Object.FindObjectOfType<Modu.Diagnostics.Checks.DebugTestScope>();
            var panel = scope.Panel;
            for (var i = 0; i < 8; i++)
                await System.Threading.Tasks.Task.Yield();
            using var service = new DebugService(2);
            var entries = new List<DebugEntry>();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            var deadline = Time.realtimeSinceStartup + 5;
            var stats = typeof(DebugPanel).GetField("_stats", System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic);
            while (stats.GetValue(panel) == null && Time.realtimeSinceStartup < deadline)
                await System.Threading.Tasks.Task.Yield();
            Check(stats.GetValue(panel) is string sample && sample.Contains("FPS"));
            Check(panel.Visible && panel.Service.TryExecute("fuel 20", out var result) && result.Contains("20%"));
            var child = new GameObject("InactiveProbe");
            child.transform.SetParent(scope.transform);
            child.SetActive(false);
            var objects = new List<GameObject>();
            DebugSnapshot.Hierarchy(objects);
            Check(objects.Contains(scope.gameObject) && objects.IndexOf(child) > objects.IndexOf(scope.gameObject));
            DebugSnapshot.Hierarchy(objects, "inactiveprobe");
            Check(objects.Count == 1 && objects[0] == child);
            Check(DebugSnapshot.Inspect(scope.gameObject).Contains("_fuel  20"));
            var texture = new Texture2D(8, 8);
            Check(DebugSnapshot.ResourcesReport().Contains("纹理"));
            Object.Destroy(texture);
            Object.Destroy(child);
            Debug.Log("A");
            Debug.LogWarning("B");
            Debug.Log("C");
            service.CopyLogs(entries);
            Check(entries.Count == 2 && entries[0].Message == "C");
            service.CopyLogs(entries, "b", LogType.Warning);
            Check(entries.Count == 1);
            service.Clear();
            service.CopyLogs(entries);
            Check(entries.Count == 0);
            var first = service.Register("test", "回显", Echo);
            Check(service.TryExecute("TEST  a b", out var reply) && reply == "a b");
            first.Dispose();
            Check(!service.TryExecute("test", out _));
            using var second = service.Register("test", "回显", Echo);
            first.Dispose();
            Check(service.TryExecute("test", out _));
            using var fault = service.Register("fault", "异常测试", Fail);
            Check(!service.TryExecute("fault", out var reason) && reason == "测试异常");
            service.CopyLogs(entries, "测试异常", LogType.Exception);
            Check(entries.Count == 1);
            scope.enabled = false;
            Check(!panel.Service.TryExecute("fuel", out _));
            scope.enabled = true;
            Check(panel.Service.TryExecute("fuel", out _));
            scope.DisposeCore();
            Check(!panel.Visible && !panel.Service.TryExecute("help", out _));
            service.Dispose();
            Check(!service.TryExecute("help", out _));
#else
            Check(panel == null);
            Check(DebugSnapshot.ResourcesReport().Length == 0);
            using var registration = service.Register("test", "回显", Echo);
            registration.Dispose();
            Debug.Log("正式包测试");
            service.CopyLogs(entries);
            Check(entries.Count == 0 && !service.TryExecute("test", out _) && !service.TryExecute("help", out _));
#endif
            Debug.Log("DEBUG_CHECK_PASS");
            code = 0;
        }
        catch (Exception error)
        {
            Debug.LogException(error);
        }
#if UNITY_EDITOR
        UnityEditor.EditorApplication.Exit(code);
#else
        Application.Quit(code);
#endif
    }

    // 验证参数保留空格。
    private static string Echo(string text) => text;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    // 验证业务命令异常不会中断服务。
    private static string Fail(string text) => throw new InvalidOperationException("测试异常");
#endif

    // 任一断言失败时终止验证。
    private static void Check(bool success)
    {
        if (!success)
            throw new InvalidOperationException("调试检查失败");
    }
}
