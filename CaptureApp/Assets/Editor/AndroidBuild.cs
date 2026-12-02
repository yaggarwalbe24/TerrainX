using System.IO;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Management;

public static class AndroidBuild
{
    const string ScenePath = "Assets/Scenes/Main.unity";

    [MenuItem("TerrainX/Build Android APK")]
    public static void Build() => BuildApk("Build/TerrainXCapture.apk", BuildOptions.Development);

    /// <summary>The APK to share: no development label or on-screen console.</summary>
    [MenuItem("TerrainX/Build Release APK")]
    public static void BuildRelease() => BuildApk("Build/TerrainXCapture-release.apk", BuildOptions.None);

    static void BuildApk(string apkPath, BuildOptions options)
    {
        EnableArCore();
        if (!File.Exists(ScenePath)) CreateScene();
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

        PlayerSettings.companyName = "TerrainX";
        PlayerSettings.productName = "TerrainX Capture";
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.terrainx.capture");
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.forceInternetPermission = true;
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
        AssetDatabase.SaveAssets();

        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = apkPath,
            target = BuildTarget.Android,
            options = options
        });

        if (report.summary.result != BuildResult.Succeeded)
            throw new BuildFailedException("Android build failed: " + report.summary.result);
    }

    static void EnableArCore()
    {
        if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget settings))
        {
            Directory.CreateDirectory("Assets/XR");
            settings = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
            AssetDatabase.CreateAsset(settings, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
            EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, settings, true);
        }
        if (!settings.HasSettingsForBuildTarget(BuildTargetGroup.Android))
            settings.CreateDefaultSettingsForBuildTarget(BuildTargetGroup.Android);
        if (!settings.HasManagerSettingsForBuildTarget(BuildTargetGroup.Android))
            settings.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);

        var manager = settings.ManagerSettingsForBuildTarget(BuildTargetGroup.Android);
        if (!XRPackageMetadataStore.AssignLoader(manager, "UnityEngine.XR.ARCore.ARCoreLoader", BuildTargetGroup.Android))
            throw new BuildFailedException("Could not enable the ARCore loader.");
        EditorUtility.SetDirty(settings);
    }

    static void CreateScene()
    {
        Directory.CreateDirectory("Assets/Scenes");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        new GameObject("AR Session", typeof(ARSession), typeof(ARInputManager));

        var origin = new GameObject("XR Origin").AddComponent<XROrigin>();
        var offset = new GameObject("Camera Offset");
        offset.transform.SetParent(origin.transform, false);
        var cameraObject = new GameObject("AR Camera", typeof(Camera), typeof(ARCameraManager), typeof(ARCameraBackground));
        cameraObject.transform.SetParent(offset.transform, false);
        cameraObject.tag = "MainCamera";
        var camera = cameraObject.GetComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        camera.nearClipPlane = 0.1f;

        var driver = cameraObject.AddComponent<TrackedPoseDriver>();
        driver.positionInput = new InputActionProperty(new InputAction("Position", binding: "<HandheldARInputDevice>/devicePosition", expectedControlType: "Vector3"));
        driver.rotationInput = new InputActionProperty(new InputAction("Rotation", binding: "<HandheldARInputDevice>/deviceRotation", expectedControlType: "Quaternion"));

        origin.Camera = camera;
        origin.CameraFloorOffsetObject = offset;

        var check = new GameObject("Depth Check").AddComponent<DepthCheck>();
        check.occlusion = cameraObject.AddComponent<AROcclusionManager>();
        check.arCamera = camera;

        var sender = check.gameObject.AddComponent<PointSender>();
        sender.occlusion = check.occlusion;
        sender.cameraManager = cameraObject.GetComponent<ARCameraManager>();
        sender.arCamera = camera;

        EditorSceneManager.SaveScene(scene, ScenePath);
    }
}
