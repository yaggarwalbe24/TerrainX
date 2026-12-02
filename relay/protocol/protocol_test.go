package protocol

import (
	"bytes"
	"errors"
	"flag"
	"math"
	"os"
	"slices"
	"testing"
)

var update = flag.Bool("update", false, "rewrite the shared sample packet")

const samplePath = "../../protocol/testdata/points_v1.bin"

// The same values appear in protocol/csharp/Tests/PointPacketTests.cs.
func sample() (Header, []Point) {
	return Header{
		Session: 0x01020304, Frame: 42, Chunk: 1, ChunkCount: 3,
		Timestamp: 1234567890123,
		Position:  [3]float32{1.5, 1.25, -2},
		Rotation:  [4]float32{0, 0.70710677, 0, 0.70710677},
	}, []Point{
		{X: 0, Y: 0, Z: 1000, R: 255, G: 0, B: 0, Confidence: 255},
		{X: -1234, Y: 567, Z: 2500, R: 1, G: 2, B: 3, Confidence: 128},
		{X: math.MaxInt16, Y: math.MinInt16, Z: -1, R: 10, G: 200, B: 30, Confidence: 0},
	}
}

func TestSharedSample(t *testing.T) {
	h, points := sample()
	encoded, err := Append(nil, h, points)
	if err != nil {
		t.Fatal(err)
	}
	if *update {
		if err := os.MkdirAll("../../protocol/testdata", 0o755); err != nil {
			t.Fatal(err)
		}
		if err := os.WriteFile(samplePath, encoded, 0o644); err != nil {
			t.Fatal(err)
		}
	}
	file, err := os.ReadFile(samplePath)
	if err != nil {
		t.Fatal(err)
	}
	if !bytes.Equal(encoded, file) {
		t.Fatalf("encoding differs from the sample:\n got %x\nwant %x", encoded, file)
	}
	got, gotPoints, err := Decode(file, nil)
	if err != nil {
		t.Fatal(err)
	}
	if got != h || !slices.Equal(gotPoints, points) {
		t.Fatalf("decoded %+v %+v", got, gotPoints)
	}
}

func TestFullPacketSize(t *testing.T) {
	h, _ := sample()
	data, err := Append(nil, h, make([]Point, MaxPoints))
	if err != nil || len(data) != 1196 || MaxPacketSize != 1196 {
		t.Fatalf("len %d, err %v", len(data), err)
	}
	if _, err := Append(nil, h, make([]Point, MaxPoints+1)); !errors.Is(err, ErrInvalid) {
		t.Fatalf("too many points accepted: %v", err)
	}
}

func TestDecodeRejectsBadPackets(t *testing.T) {
	h, points := sample()
	good, _ := Append(nil, h, points)
	cases := map[string]func([]byte) []byte{
		"short":           func(b []byte) []byte { return b[:HeaderSize-1] },
		"truncated":       func(b []byte) []byte { return b[:len(b)-1] },
		"extra byte":      func(b []byte) []byte { return append(b, 0) },
		"magic":           func(b []byte) []byte { b[0] = 'Z'; return b },
		"version":         func(b []byte) []byte { b[2] = 9; return b },
		"type":            func(b []byte) []byte { b[3] = 9; return b },
		"zero chunks":     func(b []byte) []byte { b[14] = 0; return b },
		"chunk too high":  func(b []byte) []byte { b[12] = 3; return b },
		"point count":     func(b []byte) []byte { b[52] = 200; return b },
		"NaN position":    func(b []byte) []byte { copy(b[24:], []byte{0, 0, 0xC0, 0x7F}); return b },
		"zero quaternion": func(b []byte) []byte { clear(b[36:52]); return b },
	}
	for name, damage := range cases {
		if _, _, err := Decode(damage(bytes.Clone(good)), nil); !errors.Is(err, ErrInvalid) {
			t.Errorf("%s: accepted (err %v)", name, err)
		}
	}
}
