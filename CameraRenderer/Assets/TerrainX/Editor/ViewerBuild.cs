using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>Builds the viewer as a Windows program.</summary>
public static class ViewerBuild
{
    const string ScenePath = "Assets/Scenes/SampleScene.unity";
    const string ExePath = "Build/TerrainXViewer/TerrainXViewer.exe";

    [MenuItem("TerrainX/Build Windows Viewer")]
    public static void Build()
    {
        PlayerSettings.companyName = "TerrainX";
        PlayerSettings.productName = "TerrainX Viewer";
        PlayerSettings.runInBackground = true;
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 1600;
        PlayerSettings.defaultScreenHeight = 900;
        PlayerSettings.resizableWindow = true;
        AssetDatabase.SaveAssets();

        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = ExePath,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        });

        if (report.summary.result != BuildResult.Succeeded)
            throw new BuildFailedException("Viewer build failed: " + report.summary.result);
        Debug.Log("TerrainX viewer built: " + ExePath);
    }
}
