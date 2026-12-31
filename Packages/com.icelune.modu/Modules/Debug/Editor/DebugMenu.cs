using UnityEditor;
using UnityEngine;

namespace Modu.Diagnostics.Editor
{
    internal static class DebugMenu
    {
        [MenuItem("Modu/Debug/运行时调试")]
        private static void Open()
        {
            var console = Object.FindFirstObjectByType<DebugConsole>();
            if (!console)
            {
                var temporary = new GameObject("运行时调试").AddComponent<DebugLifetimeScope>();
                Object.DontDestroyOnLoad(temporary.gameObject);
                console = temporary.GetComponentInChildren<DebugConsole>();
            }
            console.Open();
        }

        [MenuItem("Modu/Debug/运行时调试", true)]
        private static bool CanOpen() => EditorApplication.isPlaying;
    }
}
