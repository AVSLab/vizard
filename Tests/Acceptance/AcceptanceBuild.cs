// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class AcceptanceBuild
{
    // Installed only in Assets/Editor of a disposable copy by build.py.
    public static void Run()
    {
        string destination = Environment.GetEnvironmentVariable("VIZARD_TEST_BUILD");
        if (string.IsNullOrEmpty(destination) || Directory.Exists(destination) || DataManager.UseVR)
            throw new InvalidOperationException("Expected a new destination and a non-VR project.");

#if USE_NATIVE_FILE_BROWSER
        var prefab = Resources.Load<GameObject>("Prefabs/FileBrowser");
        if (!prefab || !prefab.GetComponent<Crosstales.FB.FileBrowser>())
            throw new InvalidOperationException("Missing native file browser prefab.");
        Debug.Log("Acceptance player includes native file browser");
#endif
        var scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled)
            .Select(scene => scene.path)
            .Append("Assets/Scenes/ScriptsAndDepthMapTestScene.unity")
            .Distinct().ToArray();

        UnityEditor.AddressableAssets.Settings.AddressableAssetSettings.BuildPlayerContent(out var content);
        if (!string.IsNullOrEmpty(content.Error))
            throw new InvalidOperationException(content.Error);

        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = scenes,
            target = BuildTarget.StandaloneOSX,
            locationPathName = destination,
            options = BuildOptions.None
        });
        if (report.summary.result != BuildResult.Succeeded || report.summary.totalErrors != 0)
            throw new InvalidOperationException("Diagnostic player build failed.");
        Debug.Log($"Acceptance build succeeded for {PlayerSettings.bundleVersion}");
    }
}
