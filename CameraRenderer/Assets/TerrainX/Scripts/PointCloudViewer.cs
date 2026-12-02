using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using TerrainX.Protocol;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Receives point packets over UDP, filters and merges them into a voxel map and draws the map.</summary>
public class PointCloudViewer : MonoBehaviour
{
    public int port = 5001;
    [Tooltip("Only one point is shown per cube of this size.")]
    public float voxelSize = 0.02f;
    public float pointSize = 0.03f;
    public int capacity = 1_500_000;
    public Shader shader;
    public Shader splatShader;
    [Tooltip("Assigned in the scene so that player builds include it.")]
    public Shader pathShader;
    [Tooltip("Draw soft splats instead of hard points (G switches).")]
    public bool splats = true;

    [Header("Filters (V turns them all off for comparison)")]
    public bool filtering = true;
    [Tooltip("Points below this depth confidence (0-255) are ignored.")]
    public int minConfidence = 100;
    [Tooltip("A cube is shown once this many depth frames have seen it.")]
    public int minSightings = 2;
    [Tooltip("Points farther than this from the camera are ignored, in metres.")]
    public float maxRange = 3f;

    const int AveragedSamples = 16; // later samples no longer move a point
    const int ChunkSize = 4096;     // GPU upload granularity
    const int HistoryLimit = 200_000; // packets kept so that filter changes can rebuild the map

    struct MapPoint { public Vector3 Position; public uint Colour; }

    struct Cell
    {
        public Vector3 Position, Colour; // running means
        public int Samples, Sightings, Index; // Index into the drawn map, or -1 while hidden
        public float Distance;                // closest the camera has been when measuring it, metres
        public uint LastFrame;
    }

    readonly ConcurrentQueue<byte[]> inbox = new ConcurrentQueue<byte[]>();
    readonly Dictionary<long, int> voxels = new Dictionary<long, int>();
    readonly Queue<byte[]> history = new Queue<byte[]>();
    readonly PacketPoint[] decoded = new PacketPoint[PointPacket.MaxPoints];

    UdpClient socket;
    Thread thread;
    volatile bool running;
    MapPoint[] map;
    Cell[] cells;
    bool[] dirty;
    int cellCount;
    GraphicsBuffer buffer;
    Material material, splatMaterial;
    SplatSorter sorter;
    Func<int, Vector3> positionOf;
    LineRenderer path;
    int count;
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
        cells = new Cell[1 << 16];
        dirty = new bool[(capacity + ChunkSize - 1) / ChunkSize];
        buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, 16);
        material = new Material(shader != null ? shader : Shader.Find("TerrainX/PointCloud"));
        splatMaterial = new Material(splatShader != null ? splatShader : Shader.Find("TerrainX/SoftSplat"));
        sorter = new SplatSorter(capacity);
        positionOf = i => map[i].Position;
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
        sorter?.Dispose();
        sorter = null;
        if (material != null) Destroy(material);
        if (splatMaterial != null) Destroy(splatMaterial);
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
        history.Clear();
        ResetMap();
        if (path != null) path.positionCount = 0;
    }

    /// <summary>Builds the map again from the stored packets, using the current filters.</summary>
    public void Rebuild()
    {
        ResetMap();
        foreach (byte[] data in history)
            if (PointPacket.TryDecode(data, out PacketHeader header, decoded, out int n)) Merge(header, n);
    }

    void ResetMap()
    {
        voxels.Clear();
        count = cellCount = 0;
        sorter?.Reset();
        if (dirty != null) Array.Clear(dirty, 0, dirty.Length);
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
            if (keys.gKey.wasPressedThisFrame) splats = !splats;
            if (keys.equalsKey.wasPressedThisFrame) pointSize *= 1.25f;
            if (keys.minusKey.wasPressedThisFrame) pointSize /= 1.25f;
            FilterKeys(keys);
        }

        Upload();
        if (count == 0) return;

        Camera view = Camera.main;
        if (splats && view != null)
        {
            sorter.Update(count, positionOf, view.transform.forward);
            if (sorter.Count == 0) return;
            splatMaterial.SetBuffer("_Order", sorter.Buffer);
            Render(splatMaterial, sorter.Count);
        }
        else Render(material, count);
    }

    void Render(Material with, int points)
    {
        with.SetBuffer("_Points", buffer);
        with.SetFloat("_PointSize", pointSize);
        var parameters = new RenderParams(with) { worldBounds = new Bounds(Vector3.zero, Vector3.one * 1000f) };
        Graphics.RenderPrimitives(parameters, MeshTopology.Triangles, points * 6);
    }

    void FilterKeys(Keyboard keys)
    {
        bool changed = true;
        if (keys.vKey.wasPressedThisFrame) filtering = !filtering;
        else if (keys.leftBracketKey.wasPressedThisFrame) minConfidence = Mathf.Max(minConfidence - 20, 0);
        else if (keys.rightBracketKey.wasPressedThisFrame) minConfidence = Mathf.Min(minConfidence + 20, 240);
        else if (keys.commaKey.wasPressedThisFrame) maxRange = Mathf.Max(maxRange - 0.5f, 1f);
        else if (keys.periodKey.wasPressedThisFrame) maxRange = Mathf.Min(maxRange + 0.5f, 8f);
        else if (keys.digit1Key.wasPressedThisFrame) minSightings = 1;
        else if (keys.digit2Key.wasPressedThisFrame) minSightings = 2;
        else if (keys.digit3Key.wasPressedThisFrame) minSightings = 3;
        else changed = false;
        if (changed) Rebuild();
    }

    void Upload()
    {
        for (int chunk = 0; chunk < dirty.Length; chunk++)
        {
            if (!dirty[chunk]) continue;
            dirty[chunk] = false;
            int first = chunk * ChunkSize;
            int length = Math.Min(ChunkSize, count - first);
            if (length > 0) buffer.SetData(map, first, first, length);
        }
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

        history.Enqueue(data);
        if (history.Count > HistoryLimit) history.Dequeue();
        Merge(header, n);
    }

    // Merges the first n decoded points into the map.
    void Merge(in PacketHeader header, int n)
    {
        int confidence = filtering ? minConfidence : 0;
        int needed = filtering ? minSightings : 1;
        float range = filtering ? maxRange * 1000f : float.MaxValue;

        for (int i = 0; i < n; i++)
        {
            PacketPoint p = decoded[i];
            if (p.Confidence < confidence || p.Z > range) continue;
            Vector3 world = header.Position + header.Rotation * (new Vector3(p.X, p.Y, p.Z) * 0.001f);
            var colour = new Vector3(p.R, p.G, p.B);
            float distance = p.Z * 0.001f;

            long key = Key(world);
            if (!voxels.TryGetValue(key, out int c))
            {
                if (cellCount >= capacity * 2) continue;
                if (cellCount == cells.Length) Array.Resize(ref cells, cells.Length * 2);
                c = cellCount++;
                voxels.Add(key, c);
                cells[c] = new Cell { Position = world, Colour = colour, Samples = 1, Sightings = 1, Index = -1, Distance = distance, LastFrame = header.Frame };
            }
            else
            {
                ref Cell cell = ref cells[c];
                if (cell.LastFrame != header.Frame)
                {
                    cell.LastFrame = header.Frame;
                    cell.Sightings++;
                }
                if (distance < cell.Distance)
                {
                    cell.Distance = distance;
                    if (cell.Index >= 0) Draw(cell);
                }
                // Averaging repeated measurements reduces jitter.
                if (filtering && cell.Samples < AveragedSamples)
                {
                    cell.Samples++;
                    cell.Position += (world - cell.Position) / cell.Samples;
                    cell.Colour += (colour - cell.Colour) / cell.Samples;
                    if (cell.Index >= 0) Draw(cell);
                }
            }

            if (cells[c].Index < 0 && cells[c].Sightings >= needed && count < capacity)
            {
                cells[c].Index = count++;
                Draw(cells[c]);
            }
        }
    }

    void Draw(in Cell cell)
    {
        map[cell.Index] = new MapPoint
        {
            Position = cell.Position,
            // The top byte carries the distance, in 1/32 m, for the splat size.
            Colour = (uint)((int)cell.Colour.x | ((int)cell.Colour.y << 8) | ((int)cell.Colour.z << 16))
                | ((uint)Mathf.Clamp((int)(cell.Distance * 32f), 0, 255) << 24)
        };
        dirty[cell.Index / ChunkSize] = true;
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
        line.material = new Material(pathShader != null ? pathShader : Shader.Find("Universal Render Pipeline/Unlit")) { color = Color.yellow };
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
        string filters = filtering
            ? $"confidence {minConfidence}+, seen {minSightings}x, within {maxRange:0.#} m"
            : "OFF (raw points)";
        GUI.Box(new Rect(10, 10, 440, 166),
            $"TerrainX viewer: {state}\n" +
            $"Map points: {count:N0}{(count >= capacity ? " (full)" : "")}\n" +
            $"Packets: {packets:N0}  ({packetRate}/s)   rejected: {rejected}\n" +
            "Right mouse: look   WASD/QE: move   Shift: faster\n" +
            "C: clear map   - / =: point size   F: reset view\n" +
            $"G: points / soft splats (now {(splats ? "splats" : "points")})\n" +
            $"Filters: {filters}\n" +
            "V: filters on/off   [ ]: confidence   , .: range   1 2 3: seen");
    }
}
