using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Runs only in the disposable project assembled by BuildClient.ps1.
public static class LLSubmitBuild
{
    public static void BuildWindows()
    {
        string output = Environment.GetEnvironmentVariable("LL_SUBMIT_OUT");
        if (string.IsNullOrWhiteSpace(output) || !Path.IsPathRooted(output))
            throw new InvalidOperationException("Missing LL_SUBMIT_OUT");
        if (!LLGameIconSetup.Apply()) throw new InvalidOperationException("Missing LLClient icon");
        var result = BuildPipeline.BuildPlayer(new[] { "Assets/Scenes/SampleScene.unity" },
            Path.Combine(output, "LLClient.exe"), BuildTarget.StandaloneWindows64, BuildOptions.None);
        if (result == null || result.summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException("Windows build failed");
        File.WriteAllText(Path.Combine(output, "version.txt"), PlayerSettings.bundleVersion);
        Debug.Log("[LLSubmit] OK " + result.summary.totalSize);
    }
}
