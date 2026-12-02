using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

/// <summary>On-screen test of ARCore depth: support, resolution, coverage, distance and a preview.</summary>
public class DepthCheck : MonoBehaviour
{
    public AROcclusionManager occlusion;
    public Camera arCamera;

    Texture2D preview;
    Color32[] pixels;
    string depthInfo = "Waiting for the first depth image. Move the phone slowly.";
    double lastTimestamp;
    int newFrames;
    float rateWindowStart, nextLog, depthRate;
    GUIStyle style;

    void Start()
    {
        Screen.sleepTimeout = SleepTimeout.NeverSleep;
        occlusion.requestedEnvironmentDepthMode = EnvironmentDepthMode.Best;
        occlusion.environmentDepthTemporalSmoothingRequested = false;
    }

    void Update()
    {
        if (Time.unscaledTime - rateWindowStart >= 2f)
        {
            depthRate = newFrames / (Time.unscaledTime - rateWindowStart);
            newFrames = 0;
            rateWindowStart = Time.unscaledTime;
        }

        if (occlusion.TryAcquireEnvironmentDepthCpuImage(out XRCpuImage image))
        {
            using (image)
            {
                if (image.timestamp != lastTimestamp)
                {
                    lastTimestamp = image.timestamp;
                    newFrames++;
                    Analyse(image);
                }
            }
        }

        if (Time.unscaledTime >= nextLog)
        {
            nextLog = Time.unscaledTime + 2f;
            Debug.Log("TXDEPTH " + Status().Replace("\n", " | "));
        }
    }

    void Analyse(XRCpuImage image)
    {
        int width = image.width, height = image.height;
        var plane = image.GetPlane(0);
        NativeArray<byte> data = plane.data;
        bool millimetres = image.format == XRCpuImage.Format.DepthUint16;
        if (!millimetres && image.format != XRCpuImage.Format.DepthFloat32)
        {
            depthInfo = "Unexpected depth format: " + image.format;
            return;
        }

        if (preview == null || preview.width != width || preview.height != height)
        {
            preview = new Texture2D(width, height, TextureFormat.RGBA32, false);
            pixels = new Color32[width * height];
        }

        int valid = 0;
        float min = float.MaxValue, max = 0f, centre = 0f;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int i = y * plane.rowStride + x * plane.pixelStride;
            float metres = millimetres
                ? (data[i] | (data[i + 1] << 8)) * 0.001f
                : BitConverter.Int32BitsToSingle(data[i] | (data[i + 1] << 8) | (data[i + 2] << 16) | (data[i + 3] << 24));

            Color32 colour = new Color32(0, 0, 0, 255);
            if (metres > 0f && !float.IsInfinity(metres))
            {
                valid++;
                min = Mathf.Min(min, metres);
                max = Mathf.Max(max, metres);
                // Red is near, blue is far (5 m or more).
                colour = Color.HSVToRGB(Mathf.Clamp01(metres / 5f) * 0.66f, 1f, 1f);
                if (x == width / 2 && y == height / 2) centre = metres;
            }
            pixels[(height - 1 - y) * width + x] = colour; // textures start at the bottom row
        }
        preview.SetPixels32(pixels);
        preview.Apply(false);

        depthInfo = $"Depth image: {width} x {height} ({image.format})\n" +
                    $"Pixels with depth: {100f * valid / (width * height):F0}%\n" +
                    (valid > 0 ? $"Range: {min:F2} - {max:F2} m\n" : "Range: none\n") +
                    (centre > 0f ? $"CENTRE: {centre:F2} m" : "CENTRE: no depth");
    }

    string Status()
    {
        var descriptor = occlusion.descriptor;
        string support = descriptor == null ? "checking" : descriptor.environmentDepthImageSupported.ToString();
        string reason = ARSession.notTrackingReason == NotTrackingReason.None ? "" : $" ({ARSession.notTrackingReason})";
        Vector3 p = arCamera.transform.position;
        return $"AR session: {ARSession.state}{reason}\n" +
               $"Depth supported: {support}\n" +
               $"New depth images: {depthRate:F1} per second\n" +
               $"Phone position: {p.x:F2}, {p.y:F2}, {p.z:F2} m\n" +
               depthInfo;
    }

    void OnGUI()
    {
        style ??= new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, wordWrap = true };
        style.fontSize = Screen.width / 28;
        style.normal.textColor = Color.white;
        GUI.Box(new Rect(20, 120, Screen.width - 40, style.fontSize * 12), Status(), style);

        // Cross marks the point measured by CENTRE.
        var cross = new GUIStyle(GUI.skin.label) { fontSize = style.fontSize * 2, alignment = TextAnchor.MiddleCenter };
        GUI.Label(new Rect(Screen.width / 2f - 50, Screen.height / 2f - 50, 100, 100), "+", cross);

        if (preview == null) return;
        // The sensor image is landscape; rotate it a quarter turn for a portrait screen.
        float w = Screen.width * 0.4f, h = w * preview.height / preview.width;
        var centre = new Vector2(Screen.width - h / 2f - 20, Screen.height - w / 2f - 80);
        Matrix4x4 saved = GUI.matrix;
        GUIUtility.RotateAroundPivot(90f, centre);
        GUI.DrawTexture(new Rect(centre.x - w / 2f, centre.y - h / 2f, w, h), preview, ScaleMode.StretchToFill, false);
        GUI.matrix = saved;
    }
}
