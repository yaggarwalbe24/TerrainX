using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using TerrainX.Protocol;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Receives point packets over UDP, merges them into a voxel map and draws the map.</summary>
public class PointCloudViewer : MonoBehaviour
{
    public int port = 5001;
    [Tooltip("Only one point is kept per cube of this size.")]
    public float voxelSize = 0.02f;
    public float pointSize = 0.03f;
    public int capacity = 1_500_000;
    public Shader shader;

    struct MapPoint { public Vector3 Position; public uint Colour; }

    readonly ConcurrentQueue<byte[]> inbox = new ConcurrentQueue<byte[]>();
    readonly HashSet<long> voxels = new HashSet<long>();
    readonly PacketPoint[] decoded = new PacketPoint[PointPacket.MaxPoints];

    UdpClient socket;
    Thread thread;
    volatile bool running;
    MapPoint[] map;
    GraphicsBuffer buffer;
    Material material;
    LineRenderer path;
    int count, uploaded;
    uint session, lastFrame;
    bool hasSession;
    int packets, rejected, packetRate, packetsThisSecond;
    float rateStart, lastPacketTime = -100f;
    string error;

    public int PointCount => count;
    public int PacketCount => packets;

    void OnEnable()
    {
        Application.runInBackground = true;
        map = new MapPoint[capacity];
        buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, 16);
        material = new Material(shader != null ? shader : Shader.Find("TerrainX/PointCloud"));
        path = CreatePath();
        Clear();

        try
        {
            socket = new UdpClient(port);
            socket.Client.ReceiveBufferSize = 8 << 20;
            running = true;
            thread = new Thread(Receive) { IsBackground = true, Name = "TerrainX receive" };
            thread.Start();
        }
        catch (SocketException e)
        {
            error = $"Cannot listen on UDP {port}: {e.Message}";
            Debug.LogError(error);
        }
    }

    void OnDisable()
    {
        running = false;
        socket?.Close();
        thread?.Join(500);
        socket = null;
        buffer?.Release();
        buffer = null;
        if (material != null) Destroy(material);
        if (path != null) Destroy(path.gameObject);
    }

    void Receive()
    {
        var from = new IPEndPoint(IPAddress.Any, 0);
        while (running)
        {
            try
            {
                byte[] data = socket.Receive(ref from);
                if (inbox.Count < 20000) inbox.Enqueue(data);
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { return; }
        }
    }

    public void Clear()
    {
        voxels.Clear();
        count = uploaded = 0;
        if (path != null) path.positionCount = 0;
    }

    void Update()
    {
        for (int i = 0; i < 3000 && inbox.TryDequeue(out byte[] data); i++)
            Add(data);

        if (Time.unscaledTime - rateStart >= 1f)
        {
            packetRate = packetsThisSecond;
            packetsThisSecond = 0;
            rateStart = Time.unscaledTime;
        }

        var keys = Keyboard.current;
        if (keys != null)
        {
            if (keys.cKey.wasPressedThisFrame) Clear();
            if (keys.equalsKey.wasPressedThisFrame) pointSize *= 1.25f;
            if (keys.minusKey.wasPressedThisFrame) pointSize /= 1.25f;
        }

        if (count > uploaded)
        {
            buffer.SetData(map, uploaded, uploaded, count - uploaded);
            uploaded = count;
        }
        if (count == 0) return;

        material.SetBuffer("_Points", buffer);
        material.SetFloat("_PointSize", pointSize);
        var parameters = new RenderParams(material) { worldBounds = new Bounds(Vector3.zero, Vector3.one * 1000f) };
        Graphics.RenderPrimitives(parameters, MeshTopology.Triangles, count * 6);
    }

    void Add(byte[] data)
    {
        if (!PointPacket.TryDecode(data, out PacketHeader header, decoded, out int n))
        {
            rejected++;
            return;
        }
        packets++;
        packetsThisSecond++;
        lastPacketTime = Time.unscaledTime;

        // A new scan starts a new map.
        if (!hasSession || header.Session != session)
        {
            hasSession = true;
            session = header.Session;
            lastFrame = uint.MaxValue;
            Clear();
        }
        if (header.Frame != lastFrame)
        {
            lastFrame = header.Frame;
            AddToPath(header.Position);
        }

        for (int i = 0; i < n && count < capacity; i++)
        {
            PacketPoint p = decoded[i];
            Vector3 world = header.Position + header.Rotation * (new Vector3(p.X, p.Y, p.Z) * 0.001f);
            if (!voxels.Add(Key(world))) continue;
            map[count++] = new MapPoint
            {
                Position = world,
                Colour = (uint)(p.R | (p.G << 8) | (p.B << 16))
            };
        }
    }

    long Key(Vector3 p)
    {
        long x = Mathf.FloorToInt(p.x / voxelSize) & 0x1FFFFF;
        long y = Mathf.FloorToInt(p.y / voxelSize) & 0x1FFFFF;
        long z = Mathf.FloorToInt(p.z / voxelSize) & 0x1FFFFF;
        return x | (y << 21) | (z << 42);
    }

    LineRenderer CreatePath()
    {
        var line = new GameObject("Camera Path").AddComponent<LineRenderer>();
        line.material = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { color = Color.yellow };
        line.widthMultiplier = 0.02f;
        line.positionCount = 0;
        return line;
    }

    void AddToPath(Vector3 position)
    {
        int n = path.positionCount;
        if (n > 0 && (path.GetPosition(n - 1) - position).sqrMagnitude < 0.0025f) return;
        path.positionCount = n + 1;
        path.SetPosition(n, position);
    }

    void OnGUI()
    {
        string state = error ?? (Time.unscaledTime - lastPacketTime < 1.5f ? "RECEIVING" : $"Waiting for data on UDP {port}");
        GUI.Box(new Rect(10, 10, 420, 112),
            $"TerrainX viewer: {state}\n" +
            $"Map points: {count:N0}{(count >= capacity ? " (full)" : "")}\n" +
            $"Packets: {packets:N0}  ({packetRate}/s)   rejected: {rejected}\n" +
            "Right mouse: look   WASD/QE: move   Shift: faster\n" +
            "C: clear map   - / =: point size   F: reset view");
    }
}
