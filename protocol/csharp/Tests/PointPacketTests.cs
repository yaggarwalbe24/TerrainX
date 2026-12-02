using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace TerrainX.Protocol.Tests
{
    public class PointPacketTests
    {
        static byte[] SharedSample()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(PointPacket).Assembly);
            return File.ReadAllBytes(Path.Combine(package.resolvedPath, "..", "testdata", "points_v1.bin"));
        }

        // The same values appear in relay/protocol/protocol_test.go.
        static PacketHeader Header() => new PacketHeader
        {
            Session = 0x01020304, Frame = 42, Chunk = 1, ChunkCount = 3,
            Timestamp = 1234567890123,
            Position = new Vector3(1.5f, 1.25f, -2f),
            Rotation = new Quaternion(0f, 0.70710677f, 0f, 0.70710677f)
        };

        static PacketPoint[] Points() => new[]
        {
            new PacketPoint { X = 0, Y = 0, Z = 1000, R = 255, G = 0, B = 0, Confidence = 255 },
            new PacketPoint { X = -1234, Y = 567, Z = 2500, R = 1, G = 2, B = 3, Confidence = 128 },
            new PacketPoint { X = short.MaxValue, Y = short.MinValue, Z = -1, R = 10, G = 200, B = 30, Confidence = 0 }
        };

        [Test]
        public void EncodingMatchesSharedSample()
        {
            var buffer = new byte[PointPacket.MaxPacketSize];
            int length = PointPacket.Encode(Header(), Points(), buffer);
            CollectionAssert.AreEqual(SharedSample(), new System.ArraySegment<byte>(buffer, 0, length));
        }

        [Test]
        public void DecodingSharedSampleGivesExpectedValues()
        {
            var points = new PacketPoint[PointPacket.MaxPoints];
            Assert.IsTrue(PointPacket.TryDecode(SharedSample(), out var header, points, out int count));
            Assert.AreEqual(Header(), header);
            Assert.AreEqual(3, count);
            for (int i = 0; i < count; i++) Assert.AreEqual(Points()[i], points[i]);
        }

        [TestCase(0, (byte)'Z', TestName = "RejectsMagic")]
        [TestCase(2, (byte)9, TestName = "RejectsVersion")]
        [TestCase(3, (byte)9, TestName = "RejectsType")]
        [TestCase(14, (byte)0, TestName = "RejectsZeroChunks")]
        [TestCase(12, (byte)3, TestName = "RejectsChunkTooHigh")]
        [TestCase(52, (byte)200, TestName = "RejectsPointCount")]
        public void RejectsDamagedByte(int offset, byte value)
        {
            byte[] data = SharedSample();
            data[offset] = value;
            Assert.IsFalse(PointPacket.TryDecode(data, out _, new PacketPoint[PointPacket.MaxPoints], out _));
        }

        [Test]
        public void RejectsWrongLength()
        {
            byte[] data = SharedSample();
            var points = new PacketPoint[PointPacket.MaxPoints];
            foreach (int length in new[] { 0, PointPacket.HeaderSize - 1, data.Length - 1 })
                Assert.IsFalse(PointPacket.TryDecode(new System.ReadOnlySpan<byte>(data, 0, length), out _, points, out _));
        }
    }
}
