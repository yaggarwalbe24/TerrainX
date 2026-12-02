// Package fakeroom ray-casts a synthetic room, standing in for the phone's depth camera.
package fakeroom

import (
	"math"

	"terrainx/relay/protocol"
)

const (
	Width  = 160
	Height = 90
	// horizontal field of view of the pretend camera
	fovDegrees = 65.0
)

type vec [3]float64

type box struct {
	min, max vec
	colour   vec
}

// The room is 6 m wide (x), 3 m high (y) and 5 m deep (z), with the floor at y = 0.
var room = box{min: vec{-3, 0, -2.5}, max: vec{3, 3, 2.5}}

var furniture = []box{
	{vec{-2.6, 0, 1.4}, vec{-1.4, 0.8, 2.3}, vec{230, 120, 40}}, // table
	{vec{1.8, 0, -2.3}, vec{2.8, 2.0, -1.8}, vec{150, 70, 200}}, // shelf
	{vec{2.0, 0, 0.9}, vec{2.6, 0.6, 1.5}, vec{240, 220, 50}},   // crate
	{vec{-2.9, 0, -1.2}, vec{-2.4, 1.4, -0.2}, vec{40, 190, 180}},
}

// One colour per room face: -x, +x, floor, ceiling, -z, +z.
var faceColours = [6]vec{{200, 70, 70}, {70, 160, 80}, {130, 120, 110}, {225, 225, 225}, {70, 100, 200}, {200, 180, 140}}

// Pose returns the camera pose at time t seconds: walking a circle, looking outward and nodding.
func Pose(t float64) (position [3]float32, rotation [4]float32) {
	angle := 2 * math.Pi * t / 30
	pitch := 0.15 + 0.35*math.Sin(2*math.Pi*t/7) // positive looks down
	position = [3]float32{float32(0.8 * math.Sin(angle)), 1.5, float32(0.8 * math.Cos(angle))}
	sy, cy := math.Sincos(angle / 2)
	sp, cp := math.Sincos(pitch / 2)
	// yaw about y, then pitch about x
	rotation = [4]float32{float32(cy * sp), float32(sy * cp), float32(-sy * sp), float32(cy * cp)}
	return position, rotation
}

// Rotate applies quaternion q (x, y, z, w) to v.
func Rotate(q [4]float32, v [3]float64) [3]float64 {
	u := vec{float64(q[0]), float64(q[1]), float64(q[2])}
	w := float64(q[3])
	t := cross(u, v)
	t = vec{2 * t[0], 2 * t[1], 2 * t[2]}
	c := cross(u, t)
	return vec{v[0] + w*t[0] + c[0], v[1] + w*t[1] + c[1], v[2] + w*t[2] + c[2]}
}

func cross(a, b vec) vec {
	return vec{a[1]*b[2] - a[2]*b[1], a[2]*b[0] - a[0]*b[2], a[0]*b[1] - a[1]*b[0]}
}

// slab returns where the ray enters and leaves a box, and the face index of each crossing.
func slab(b box, origin, dir vec) (near, far float64, nearFace, farFace int) {
	near, far = math.Inf(-1), math.Inf(1)
	for axis := 0; axis < 3; axis++ {
		if dir[axis] == 0 {
			if origin[axis] < b.min[axis] || origin[axis] > b.max[axis] {
				return 1, -1, 0, 0
			}
			continue
		}
		t0 := (b.min[axis] - origin[axis]) / dir[axis]
		t1 := (b.max[axis] - origin[axis]) / dir[axis]
		f0, f1 := 2*axis, 2*axis+1
		if t0 > t1 {
			t0, t1, f0, f1 = t1, t0, f1, f0
		}
		if t0 > near {
			near, nearFace = t0, f0
		}
		if t1 < far {
			far, farFace = t1, f1
		}
	}
	return near, far, nearFace, farFace
}

func trace(origin, dir vec) (t float64, colour vec) {
	_, t, _, face := slab(room, origin, dir)
	colour = faceColours[face]
	for _, b := range furniture {
		near, far, nearFace, _ := slab(b, origin, dir)
		if near > 0 && near <= far && near < t {
			t, face = near, nearFace
			shade := 1 - 0.08*float64(nearFace)
			colour = vec{b.colour[0] * shade, b.colour[1] * shade, b.colour[2] * shade}
		}
	}
	// 0.5 m checker pattern so that motion and scale are visible
	sum := 0
	for axis := 0; axis < 3; axis++ {
		if axis != face/2 {
			sum += int(math.Floor((origin[axis] + t*dir[axis]) / 0.5))
		}
	}
	if sum&1 != 0 {
		colour = vec{colour[0] * 0.7, colour[1] * 0.7, colour[2] * 0.7}
	}
	return t, colour
}

// Render returns one depth frame as camera-relative points, appended to points[:0].
func Render(position [3]float32, rotation [4]float32, points []protocol.Point) []protocol.Point {
	points = points[:0]
	focal := Width / 2 / math.Tan(fovDegrees*math.Pi/360)
	origin := vec{float64(position[0]), float64(position[1]), float64(position[2])}
	for v := 0; v < Height; v++ {
		for u := 0; u < Width; u++ {
			// z = 1, so the ray parameter equals depth along the camera's forward axis
			local := vec{(float64(u) + 0.5 - Width/2) / focal, -(float64(v) + 0.5 - Height/2) / focal, 1}
			depth, colour := trace(origin, Rotate(rotation, local))
			points = append(points, protocol.Point{
				X: millimetres(local[0] * depth), Y: millimetres(local[1] * depth), Z: millimetres(depth),
				R: uint8(colour[0]), G: uint8(colour[1]), B: uint8(colour[2]), Confidence: 255,
			})
		}
	}
	return points
}

func millimetres(metres float64) int16 { return int16(math.Round(metres * 1000)) }
