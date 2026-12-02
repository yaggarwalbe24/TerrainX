package fakeroom

import (
	"math"
	"testing"
)

// Every point, moved into the world with the packet's rule, must lie on a room or furniture face.
func TestPointsLieOnSurfaces(t *testing.T) {
	boxes := append([]box{room}, furniture...)
	for _, when := range []float64{0, 4.2, 11, 23.7} {
		position, rotation := Pose(when)
		points := Render(position, rotation, nil)
		if len(points) != Width*Height {
			t.Fatalf("%d points", len(points))
		}
		for _, p := range points {
			w := Rotate(rotation, [3]float64{float64(p.X) / 1000, float64(p.Y) / 1000, float64(p.Z) / 1000})
			for i := range w {
				w[i] += float64(position[i])
			}
			if !onAnySurface(boxes, w) {
				t.Fatalf("t=%v: point %v is not on a surface", when, w)
			}
		}
	}
}

func onAnySurface(boxes []box, p vec) bool {
	const tolerance = 0.003
	for _, b := range boxes {
		inside, onFace := true, false
		for i := 0; i < 3; i++ {
			if p[i] < b.min[i]-tolerance || p[i] > b.max[i]+tolerance {
				inside = false
			}
			if math.Abs(p[i]-b.min[i]) < tolerance || math.Abs(p[i]-b.max[i]) < tolerance {
				onFace = true
			}
		}
		if inside && onFace {
			return true
		}
	}
	return false
}
