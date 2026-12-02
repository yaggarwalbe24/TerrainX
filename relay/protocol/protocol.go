// Package protocol implements the TerrainX points packet. See protocol/README.md.
package protocol

import (
	"encoding/binary"
	"errors"
	"fmt"
	"math"
)

const (
	Version       = 1
	TypePoints    = 1
	HeaderSize    = 56
	PointSize     = 10
	MaxPoints     = 114
	MaxPacketSize = HeaderSize + MaxPoints*PointSize
)

// Header describes one packet and the camera pose its points are relative to.
type Header struct {
	Session    uint32
	Frame      uint32
	Chunk      uint16
	ChunkCount uint16
	Timestamp  uint64     // microseconds, sender's clock
	Position   [3]float32 // metres
	Rotation   [4]float32 // quaternion x, y, z, w
}

// Point is a camera-relative point in millimetres.
type Point struct {
	X, Y, Z             int16
	R, G, B, Confidence uint8
}

var ErrInvalid = errors.New("invalid packet")

func invalid(format string, args ...any) error {
	return fmt.Errorf("%w: "+format, append([]any{ErrInvalid}, args...)...)
}

func (h *Header) validate() error {
	if h.ChunkCount == 0 || h.Chunk >= h.ChunkCount {
		return invalid("chunk %d of %d", h.Chunk, h.ChunkCount)
	}
	for _, v := range h.Position {
		if !finite(v) {
			return invalid("position is not finite")
		}
	}
	var norm float64
	for _, v := range h.Rotation {
		if !finite(v) {
			return invalid("rotation is not finite")
		}
		norm += float64(v) * float64(v)
	}
	if norm < 0.98 || norm > 1.02 {
		return invalid("rotation is not a unit quaternion")
	}
	return nil
}

func finite(v float32) bool {
	f := float64(v)
	return !math.IsNaN(f) && !math.IsInf(f, 0)
}

// Append encodes a packet onto dst and returns the extended slice.
func Append(dst []byte, h Header, points []Point) ([]byte, error) {
	if len(points) > MaxPoints {
		return dst, invalid("%d points", len(points))
	}
	if err := h.validate(); err != nil {
		return dst, err
	}
	le := binary.LittleEndian
	dst = append(dst, 'T', 'X', Version, TypePoints)
	dst = le.AppendUint32(dst, h.Session)
	dst = le.AppendUint32(dst, h.Frame)
	dst = le.AppendUint16(dst, h.Chunk)
	dst = le.AppendUint16(dst, h.ChunkCount)
	dst = le.AppendUint64(dst, h.Timestamp)
	for _, v := range h.Position {
		dst = le.AppendUint32(dst, math.Float32bits(v))
	}
	for _, v := range h.Rotation {
		dst = le.AppendUint32(dst, math.Float32bits(v))
	}
	dst = le.AppendUint16(dst, uint16(len(points)))
	dst = le.AppendUint16(dst, 0)
	for _, p := range points {
		dst = le.AppendUint16(dst, uint16(p.X))
		dst = le.AppendUint16(dst, uint16(p.Y))
		dst = le.AppendUint16(dst, uint16(p.Z))
		dst = append(dst, p.R, p.G, p.B, p.Confidence)
	}
	return dst, nil
}

// Decode parses a packet. Points are appended to points[:0], so a caller can reuse the slice.
func Decode(data []byte, points []Point) (Header, []Point, error) {
	var h Header
	points = points[:0]
	if len(data) < HeaderSize {
		return h, points, invalid("%d bytes is shorter than the header", len(data))
	}
	if data[0] != 'T' || data[1] != 'X' || data[2] != Version || data[3] != TypePoints {
		return h, points, invalid("unknown magic, version or type")
	}
	le := binary.LittleEndian
	h.Session = le.Uint32(data[4:])
	h.Frame = le.Uint32(data[8:])
	h.Chunk = le.Uint16(data[12:])
	h.ChunkCount = le.Uint16(data[14:])
	h.Timestamp = le.Uint64(data[16:])
	for i := range h.Position {
		h.Position[i] = math.Float32frombits(le.Uint32(data[24+4*i:]))
	}
	for i := range h.Rotation {
		h.Rotation[i] = math.Float32frombits(le.Uint32(data[36+4*i:]))
	}
	count := int(le.Uint16(data[52:]))
	if count > MaxPoints || len(data) != HeaderSize+count*PointSize {
		return h, points, invalid("%d points in %d bytes", count, len(data))
	}
	if err := h.validate(); err != nil {
		return h, points, err
	}
	for i := 0; i < count; i++ {
		b := data[HeaderSize+i*PointSize:]
		points = append(points, Point{
			X: int16(le.Uint16(b)), Y: int16(le.Uint16(b[2:])), Z: int16(le.Uint16(b[4:])),
			R: b[6], G: b[7], B: b[8], Confidence: b[9],
		})
	}
	return h, points, nil
}
