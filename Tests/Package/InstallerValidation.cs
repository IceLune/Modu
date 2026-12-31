using System;
using UnityEditor;
using UnityEngine;

namespace Modu.Installer
{
    internal static class InstallerValidation
    {
        public static void Install()
        {
            EditorApplication.delayCall += () =>
            {
                try
                {
                    var plan = new DependencyChecker();
                    Debug.Log(string.Join("\n", plan.Details));
                    var request = ModuInstaller.Install();
                    if (request == null)
                        throw new InvalidOperationException("No missing packages in the test project.");
                    // 包解析可能先触发域重载，下一次启动还会独立核对清单和程序集。
                    EditorApplication.update += Check;

                    void Check()
                    {
                        if (!request.IsCompleted)
                            return;
                        EditorApplication.update -= Check;
                        if (request.Error != null)
                            Fail(new InvalidOperationException(request.Error.message));
                        else
                            EditorApplication.Exit(0);
                    }
                }
                catch (Exception error)
                {
                    Fail(error);
                }
            };
        }

        private static void Fail(Exception error)
        {
            Debug.LogError(error.ToString());
            EditorApplication.Exit(1);
        }

        public static void VerifyConflict()
        {
            var plan = new DependencyChecker();
            if (!plan.Conflicts.Exists(message => message.Contains("UniTask 1.0.0")))
                throw new InvalidOperationException("Expected the old UniTask package to block installation.");
            try
            {
                ModuInstaller.Install();
            }
            catch (InvalidOperationException error) when (error.Message.Contains("UniTask 1.0.0"))
            {
                Debug.Log("INSTALLER_CONFLICT_PASS");
                return;
            }
            throw new InvalidOperationException("Conflicting package was not protected.");
        }

        public static void Verify()
        {
            var plan = new DependencyChecker();
            Debug.Log(string.Join("\n", plan.Details));
            if (plan.Conflicts.Count != 0 || plan.Missing.Count != 0 || ModuInstaller.Install() != null)
                throw new InvalidOperationException("Unexpected plan: " + string.Join("\n", plan.Conflicts));
            Debug.Log("INSTALLER_REPEAT_PASS");
        }
    }
}
