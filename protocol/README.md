# TerrainX packet format, version 1

One UDP datagram carries one **points packet**. All numbers are little-endian. A packet is at most 1200 bytes and can be decoded without any other packet, so losing one only leaves a temporary gap.

## Header (56 bytes)

| Offset | Size | Type | Field | Notes |
|---|---|---|---|---|
| 0 | 2 | bytes | magic | `T` `X` (0x54 0x58) |
| 2 | 1 | u8 | version | 1 |
| 3 | 1 | u8 | type | 1 = points |
| 4 | 4 | u32 | session | Chosen by the sender, constant for one scan |
| 8 | 4 | u32 | frame | Increases by 1 per depth frame |
| 12 | 2 | u16 | chunk | Index of this packet within the frame, from 0 |
| 14 | 2 | u16 | chunk count | Packets in this frame, at least 1 |
| 16 | 8 | u64 | timestamp | Capture time in microseconds, on the sender's clock |
| 24 | 12 | 3 × f32 | position | Camera position in the world, metres: x, y, z |
| 36 | 16 | 4 × f32 | rotation | Camera rotation quaternion: x, y, z, w |
| 52 | 2 | u16 | point count | 0 to 114 |
| 54 | 2 | u16 | reserved | Send 0, ignore on receipt |

## Point (10 bytes each)

| Offset | Size | Type | Field |
|---|---|---|---|
| 0 | 2 | i16 | x, millimetres |
| 2 | 2 | i16 | y, millimetres |
| 4 | 2 | i16 | z, millimetres |
| 6 | 1 | u8 | red |
| 7 | 1 | u8 | green |
| 8 | 1 | u8 | blue |
| 9 | 1 | u8 | confidence, 0 (none) to 255 (full) |

A full packet is 56 + 114 × 10 = 1196 bytes.

## Coordinates

Unity's convention: left-handed, **x right, y up, z forward**.

Points are relative to the camera. To place one in the world:

```
world = position + rotation * (x, y, z) / 1000
```

The 16-bit range is about ±32.7 m. Senders drop points outside it.

## Receivers must reject a packet when

- it is shorter than 56 bytes,
- magic, version or type is unknown,
- chunk count is 0, or chunk is not less than chunk count,
- point count is above 114,
- its length is not exactly 56 + 10 × point count,
- position or rotation is not finite, or the rotation's squared length is outside 0.98 to 1.02.

## Saved scans (.txrec)

Cave mode stores the packets in a file: for each one, a 2-byte little-endian length followed by the packet. A record cut off at the end of the file is ignored. Replaying assigns a new session id so the viewer starts a new map.

## Ports (planned)

| Port | Use |
|---|---|
| UDP 5000 | Capture app or fake sender → relay |
| UDP 5001 | Points arriving at a viewer |

Session control and viewer registration are defined in Phase 3.

## Implementations and test sample

| Language | Code |
|---|---|
| Go | [`relay/protocol`](../relay/protocol) |
| C# (both Unity projects) | [`protocol/csharp`](csharp) |

[`testdata/points_v1.bin`](testdata) is a fixed sample packet. The tests on both sides must decode it to the same values and re-encode those values to the same bytes. If the format changes, raise the version and regenerate the sample:

```powershell
go test ./protocol -update
```

(run from the `relay` folder)
