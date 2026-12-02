using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using TerrainX.Protocol;
using Unity.Collections;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

/// <summary>Turns depth frames into coloured points and streams them to the relay over UDP.</summary>
public class PointSender : MonoBehaviour
{
    public AROcclusionManager occlusion;
    public ARCameraManager cameraManager;
    public Camera arCamera;
    public int port = 5000;
    public float framesPerSecond = 10f;
    public int minConfidence = 30;
    public float minDepth = 0.2f, maxDepth = 5f;

    const string HostKey = "terrainx.host";

    readonly PacketPoint[] points = new PacketPoint[160 * 90 * 4];
    string host = "";
    string status = "Enter the laptop's IP address, then tap LIVE. No network? Tap RECORD.";
    bool sending;
    uint session, frame;
    float nextCapture;
    double lastTimestamp;
    int lastPoints;
    volatile int sendErrors;
    UdpClient client;
    BlockingCollection<List<byte[]>> queue;
    Thread thread;
    TouchScreenKeyboard keyboard;
    ScanRecorder recorder;

    void Start()
    {
        Screen.orientation = ScreenOrientation.Portrait;
        recorder = gameObject.AddComponent<ScanRecorder>();
        host = PlayerPrefs.GetString(HostKey, "");
        session = (uint)Guid.NewGuid().GetHashCode();
    }

    void OnDestroy() => StopSending();

    void OnApplicationPause(bool paused)
    {
        if (!paused) return;
        StopSending();
        if (recorder == null) return;
        recorder.StopRecording();
        recorder.CancelUpload();
    }

    bool TryGetAddress(out IPAddress address)
    {
        if (!IPAddress.TryParse(host.Trim(), out address) || address.AddressFamily != AddressFamily.InterNetwork)
        {
            status = "That is not an IP address, for example 192.168.1.20";
            return false;
        }
        PlayerPrefs.SetString(HostKey, host.Trim());
        PlayerPrefs.Save();
        return true;
    }

    void StartSending()
    {
        if (recorder.IsUploading || !TryGetAddress(out IPAddress address)) return;

        client = new UdpClient();
        client.Connect(address, port);
        queue = new BlockingCollection<List<byte[]>>(3);
        UdpClient socket = client;
        BlockingCollection<List<byte[]>> frames = queue;
        thread = new Thread(() => Send(socket, frames)) { IsBackground = true };
        thread.Start();
        sendErrors = 0;
        sending = true;
        status = $"LIVE to {address}";
        recorder.ClearMessage();
    }

    void StopSending()
    {
        if (!sending) return;
        sending = false;
        queue.CompleteAdding();
        thread.Join(500);
        client.Close();
        status = "Stopped.";
    }

    void Send(UdpClient socket, BlockingCollection<List<byte[]>> frames)
    {
        foreach (List<byte[]> packets in frames.GetConsumingEnumerable())
        {
            for (int i = 0; i < packets.Count; i++)
            {
                try { socket.Send(packets[i], packets[i].Length); }
                catch (SocketException) { sendErrors++; }
                catch (ObjectDisposedException) { return; }
                if (i % 8 == 7) Thread.Sleep(3); // avoid one large burst
            }
        }
    }

    void Update()
    {
        if (keyboard != null)
        {
            host = keyboard.text;
            if (keyboard.status != TouchScreenKeyboard.Status.Visible) keyboard = null;
        }
        if (!(sending || recorder.IsRecording) || Time.unscaledTime < nextCapture || ARSession.state != ARSessionState.SessionTracking) return;
        if (!occlusion.TryAcquireRawEnvironmentDepthCpuImage(out XRCpuImage depth)) return;
        using (depth)
        {
            if (depth.timestamp == lastTimestamp) return;
            if (!cameraManager.TryGetIntrinsics(out XRCameraIntrinsics intrinsics)) return;
            if (!cameraManager.TryAcquireLatestCpuImage(out XRCpuImage colour)) return;
            using (colour)
            {
                lastTimestamp = depth.timestamp;
                nextCapture = Time.unscaledTime + 1f / framesPerSecond;
                bool hasConfidence = occlusion.TryAcquireEnvironmentDepthConfidenceCpuImage(out XRCpuImage confidence);
                try
                {
                    lastPoints = BuildPoints(depth, colour, confidence, hasConfidence, intrinsics);
                }
                finally
                {
                    if (hasConfidence) confidence.Dispose();
                }
            }
        }
        if (lastPoints > 0) Queue(lastPoints);
    }

    int BuildPoints(XRCpuImage depth, XRCpuImage colour, XRCpuImage confidence, bool hasConfidence, XRCameraIntrinsics intrinsics)
    {
        int width = depth.width, height = depth.height;
        bool millimetres = depth.format == XRCpuImage.Format.DepthUint16;
        if (!millimetres && depth.format != XRCpuImage.Format.DepthFloat32) return 0;

        // The depth image covers a centred crop of the camera image, so scale to fill and crop.
        Vector2Int full = intrinsics.resolution;
        float scale = Mathf.Max(width / (float)full.x, height / (float)full.y);
        float fx = intrinsics.focalLength.x * scale, fy = intrinsics.focalLength.y * scale;
        float cx = intrinsics.principalPoint.x * scale - (full.x * scale - width) / 2f;
        float cy = intrinsics.principalPoint.y * scale - (full.y * scale - height) / 2f;

        float colourScale = Mathf.Max(width / (float)colour.width, height / (float)colour.height);
        var size = new Vector2Int(Mathf.RoundToInt(colour.width * colourScale), Mathf.RoundToInt(colour.height * colourScale));
        var conversion = new XRCpuImage.ConversionParams(colour, TextureFormat.RGB24, XRCpuImage.Transformation.None) { outputDimensions = size };
        using var rgb = new NativeArray<byte>(colour.GetConvertedDataSize(conversion), Allocator.Temp);
        colour.Convert(conversion, rgb);
        int offsetX = (size.x - width) / 2, offsetY = (size.y - height) / 2;

        XRCpuImage.Plane depthPlane = depth.GetPlane(0);
        NativeArray<byte> depthData = depthPlane.data;
        bool useConfidence = hasConfidence && confidence.width == width && confidence.height == height;
        XRCpuImage.Plane confidencePlane = useConfidence ? confidence.GetPlane(0) : default;
        NativeArray<byte> confidenceData = useConfidence ? confidencePlane.data : default;

        int count = 0;
        for (int v = 0; v < height; v++)
        for (int u = 0; u < width; u++)
        {
            byte sure = 255;
            if (useConfidence)
            {
                sure = confidenceData[v * confidencePlane.rowStride + u * confidencePlane.pixelStride];
                if (sure < minConfidence) continue;
            }
            int i = v * depthPlane.rowStride + u * depthPlane.pixelStride;
            float z = millimetres
                ? (depthData[i] | (depthData[i + 1] << 8)) * 0.001f
                : BitConverter.Int32BitsToSingle(depthData[i] | (depthData[i + 1] << 8) | (depthData[i + 2] << 16) | (depthData[i + 3] << 24));
            if (!(z >= minDepth && z <= maxDepth) || count >= points.Length) continue;

            float right = (u + 0.5f - cx) / fx * z;
            float up = -(v + 0.5f - cy) / fy * z;
            int c = ((v + offsetY) * size.x + u + offsetX) * 3;
            // The sensor image is landscape. In portrait, image-up is screen-right and image-right is screen-down.
            points[count++] = new PacketPoint
            {
                X = Millimetres(up),
                Y = Millimetres(-right),
                Z = Millimetres(z),
                R = rgb[c], G = rgb[c + 1], B = rgb[c + 2],
                Confidence = sure
            };
        }
        return count;
    }

    static short Millimetres(float metres) => (short)Mathf.Clamp(Mathf.RoundToInt(metres * 1000f), short.MinValue, short.MaxValue);

    void Queue(int count)
    {
        int chunks = (count + PointPacket.MaxPoints - 1) / PointPacket.MaxPoints;
        var packets = new List<byte[]>(chunks);
        var header = new PacketHeader
        {
            Session = session,
            Frame = frame++,
            ChunkCount = (ushort)chunks,
            Timestamp = (ulong)(Time.realtimeSinceStartupAsDouble * 1e6),
            Position = arCamera.transform.position,
            Rotation = arCamera.transform.rotation.normalized
        };
        for (int chunk = 0; chunk < chunks; chunk++)
        {
            header.Chunk = (ushort)chunk;
            int first = chunk * PointPacket.MaxPoints;
            int n = Math.Min(PointPacket.MaxPoints, count - first);
            var data = new byte[PointPacket.HeaderSize + n * PointPacket.PointSize];
            PointPacket.Encode(header, new ReadOnlySpan<PacketPoint>(points, first, n), data);
            packets.Add(data);
        }
        recorder.Write(packets);
        if (sending) queue.TryAdd(packets); // drop the frame if the network is behind
    }

    void OnGUI()
    {
        int font = Screen.width / 26;
        var box = new GUIStyle(GUI.skin.box) { fontSize = font, wordWrap = true, alignment = TextAnchor.MiddleCenter };
        var button = new GUIStyle(GUI.skin.button) { fontSize = font + 6 };
        box.normal.textColor = Color.white;
        float width = Screen.width - 40, row = font * 2.6f, top = Screen.height * 0.6f;

        if (GUI.Button(new Rect(20, top, width, row), "Laptop IP: " + (host.Length > 0 ? host : "tap to enter"), button) && !sending)
            keyboard = TouchScreenKeyboard.Open(host, TouchScreenKeyboardType.NumbersAndPunctuation);

        float half = (width - 10) / 2f;
        if (GUI.Button(new Rect(20, top + row + 10, half, row), sending ? "STOP" : "LIVE", button))
        {
            if (sending) StopSending();
            else StartSending();
        }
        if (GUI.Button(new Rect(30 + half, top + row + 10, half, row), recorder.IsRecording ? "STOP REC" : "RECORD", button))
        {
            if (recorder.IsRecording) recorder.StopRecording();
            else recorder.StartRecording();
        }
        if (GUI.Button(new Rect(20, top + 2 * row + 20, width, row), recorder.IsUploading ? "CANCEL SENDING" : "SEND SAVED SCAN", button))
        {
            if (recorder.IsUploading) recorder.CancelUpload();
            else if (!sending && !recorder.IsRecording && TryGetAddress(out IPAddress address)) recorder.Upload(address, port);
        }

        string detail;
        if (sending)
        {
            detail = $"{status}\nframe {frame}, {lastPoints} points\nerrors {sendErrors}";
            if (recorder.IsRecording) detail += "\n" + recorder.Detail;
        }
        else if (recorder.Detail.Length > 0 && !status.StartsWith("That is not")) detail = recorder.Detail;
        else detail = status;
        box.fontSize = font * 3 / 4; // smaller than the buttons, so several lines fit
        GUI.Box(new Rect(20, top + 3 * row + 30, width * 0.55f, row * 2.2f), detail, box);
    }
}
