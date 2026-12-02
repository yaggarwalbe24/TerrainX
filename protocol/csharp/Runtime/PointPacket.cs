using System;
using System.Buffers.Binary;
using UnityEngine;

namespace TerrainX.Protocol
{
    /// <summary>Describes one packet and the camera pose its points are relative to.</summary>
    public struct PacketHeader
    {
        public uint Session;
        public uint Frame;
        public ushort Chunk;
        public ushort ChunkCount;
        public ulong Timestamp;      // microseconds, sender's clock
        public Vector3 Position;     // metres
        public Quaternion Rotation;
    }

    /// <summary>A camera-relative point in millimetres.</summary>
    public struct PacketPoint
    {
        public short X, Y, Z;
        public byte R, G, B, Confidence;
    }

    /// <summary>The TerrainX points packet. See protocol/README.md.</summary>
    public static class PointPacket
    {
        public const byte Version = 1;
        public const byte TypePoints = 1;
        public const int HeaderSize = 56;
        public const int PointSize = 10;
        public const int MaxPoints = 114;
        public const int MaxPacketSize = HeaderSize + MaxPoints * PointSize;

        /// <summary>Writes a packet into buffer and returns its length.</summary>
        public static int Encode(in PacketHeader header, ReadOnlySpan<PacketPoint> points, Span<byte> buffer)
        {
            if (points.Length > MaxPoints) throw new ArgumentException($"{points.Length} points", nameof(points));
            string problem = Validate(header);
            if (problem != null) throw new ArgumentException(problem, nameof(header));
            int length = HeaderSize + points.Length * PointSize;
            if (buffer.Length < length) throw new ArgumentException("buffer too small", nameof(buffer));

            buffer[0] = (byte)'T';
            buffer[1] = (byte)'X';
            buffer[2] = Version;
            buffer[3] = TypePoints;
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(4), header.Session);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(8), header.Frame);
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.Slice(12), header.Chunk);
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.Slice(14), header.ChunkCount);
            BinaryPrimitives.WriteUInt64LittleEndian(buffer.Slice(16), header.Timestamp);
            WriteFloat(buffer, 24, header.Position.x);
            WriteFloat(buffer, 28, header.Position.y);
            WriteFloat(buffer, 32, header.Position.z);
            WriteFloat(buffer, 36, header.Rotation.x);
            WriteFloat(buffer, 40, header.Rotation.y);
            WriteFloat(buffer, 44, header.Rotation.z);
            WriteFloat(buffer, 48, header.Rotation.w);
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.Slice(52), (ushort)points.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.Slice(54), 0);

            for (int i = 0; i < points.Length; i++)
            {
                Span<byte> b = buffer.Slice(HeaderSize + i * PointSize, PointSize);
                BinaryPrimitives.WriteInt16LittleEndian(b, points[i].X);
                BinaryPrimitives.WriteInt16LittleEndian(b.Slice(2), points[i].Y);
                BinaryPrimitives.WriteInt16LittleEndian(b.Slice(4), points[i].Z);
                b[6] = points[i].R;
                b[7] = points[i].G;
                b[8] = points[i].B;
                b[9] = points[i].Confidence;
            }
            return length;
        }

        /// <summary>
        /// Parses a packet. points must hold at least MaxPoints entries. Returns false for a packet
        /// that must be rejected; it never throws on bad input data.
        /// </summary>
        public static bool TryDecode(ReadOnlySpan<byte> data, out PacketHeader header, PacketPoint[] points, out int count)
        {
            if (points == null || points.Length < MaxPoints) throw new ArgumentException("points array too small", nameof(points));
            header = default;
            count = 0;
            if (data.Length < HeaderSize || data[0] != 'T' || data[1] != 'X' || data[2] != Version || data[3] != TypePoints)
                return false;

            header.Session = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4));
            header.Frame = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(8));
            header.Chunk = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(12));
            header.ChunkCount = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(14));
            header.Timestamp = BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(16));
            header.Position = new Vector3(ReadFloat(data, 24), ReadFloat(data, 28), ReadFloat(data, 32));
            header.Rotation = new Quaternion(ReadFloat(data, 36), ReadFloat(data, 40), ReadFloat(data, 44), ReadFloat(data, 48));

            int n = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(52));
            if (n > MaxPoints || data.Length != HeaderSize + n * PointSize || Validate(header) != null)
                return false;

            for (int i = 0; i < n; i++)
            {
                ReadOnlySpan<byte> b = data.Slice(HeaderSize + i * PointSize, PointSize);
                points[i] = new PacketPoint
                {
                    X = BinaryPrimitives.ReadInt16LittleEndian(b),
                    Y = BinaryPrimitives.ReadInt16LittleEndian(b.Slice(2)),
                    Z = BinaryPrimitives.ReadInt16LittleEndian(b.Slice(4)),
                    R = b[6], G = b[7], B = b[8], Confidence = b[9]
                };
            }
            count = n;
            return true;
        }

        static string Validate(in PacketHeader h)
        {
            if (h.ChunkCount == 0 || h.Chunk >= h.ChunkCount) return "bad chunk numbers";
            Vector3 p = h.Position;
            Quaternion r = h.Rotation;
            if (!IsFinite(p.x) || !IsFinite(p.y) || !IsFinite(p.z)) return "position is not finite";
            if (!IsFinite(r.x) || !IsFinite(r.y) || !IsFinite(r.z) || !IsFinite(r.w)) return "rotation is not finite";
            double norm = (double)r.x * r.x + (double)r.y * r.y + (double)r.z * r.z + (double)r.w * r.w;
            return norm < 0.98 || norm > 1.02 ? "rotation is not a unit quaternion" : null;
        }

        static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        static void WriteFloat(Span<byte> buffer, int offset, float value) =>
            BinaryPrimitives.WriteInt32LittleEndian(buffer.Slice(offset), BitConverter.SingleToInt32Bits(value));

        static float ReadFloat(ReadOnlySpan<byte> data, int offset) =>
            BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset)));
    }
}
