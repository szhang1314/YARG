using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace YARG.Editor
{
    /// <summary>
    /// QoL fork: headless version of File > Make Test Build (which opens a folder picker).
    /// Usage: Unity.exe -batchmode -quit -projectPath &lt;fork&gt; -executeMethod YARG.Editor.BatchTestBuild.Build
    ///        [-buildOutput &lt;path\YARG.exe&gt;]   (default: &lt;fork&gt;\Builds\YARG.exe)
    /// Same YARG_TEST_BUILD define as the menu item, so the build uses the "dev" data folder.
    /// </summary>
    public static class BatchTestBuild
    {
        public static void Build()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-buildOutput");
            string output = i >= 0 && i + 1 < args.Length
                ? args[i + 1]
                : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath)!, "Builds", "YARG.exe");

            var options = new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                extraScriptingDefines = new[] { "YARG_TEST_BUILD" },
                options = BuildOptions.None,
            };

            var report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"[BatchTestBuild] {report.summary.result} -> {output} " +
                $"({report.summary.totalErrors} errors, {report.summary.totalTime})");
            EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
