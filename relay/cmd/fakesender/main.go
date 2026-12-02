// Command fakesender streams a synthetic room as TerrainX points packets.
package main

import (
	"flag"
	"log"
	"math/rand/v2"
	"net"
	"os"
	"os/signal"
	"time"

	"terrainx/relay/fakeroom"
	"terrainx/relay/protocol"
)

func main() {
	address := flag.String("addr", "127.0.0.1:5001", "destination (viewer 5001, relay 5000)")
	fps := flag.Float64("fps", 10, "depth frames per second")
	duration := flag.Duration("duration", 0, "stop after this long (0 = until Ctrl+C)")
	loss := flag.Float64("loss", 0, "fraction of packets to drop on purpose, 0 to 1")
	flag.Parse()
	if !(*fps > 0 && *fps <= 60) || !(*loss >= 0 && *loss <= 1) {
		log.Fatal("fps must be in (0, 60] and loss in [0, 1]")
	}

	// An unconnected socket keeps sending even while nothing is listening yet.
	destination, err := net.ResolveUDPAddr("udp", *address)
	if err != nil {
		log.Fatal(err)
	}
	conn, err := net.ListenUDP("udp", nil)
	if err != nil {
		log.Fatal(err)
	}
	defer conn.Close()

	interrupted := make(chan os.Signal, 1)
	signal.Notify(interrupted, os.Interrupt)

	interval := time.Duration(float64(time.Second) / *fps)
	session := rand.Uint32()
	var points []protocol.Point
	packet := make([]byte, 0, protocol.MaxPacketSize)
	start := time.Now()
	log.Printf("session %08x: streaming %dx%d at %g fps to %s", session, fakeroom.Width, fakeroom.Height, *fps, destination)

	var sent, dropped int
	for frame := uint32(0); ; frame++ {
		frameStart := start.Add(time.Duration(frame) * interval)
		time.Sleep(time.Until(frameStart))
		elapsed := time.Since(start)
		if (*duration > 0 && time.Duration(frame)*interval >= *duration) || len(interrupted) > 0 {
			log.Printf("done: %d frames, %d packets sent, %d dropped on purpose", frame, sent, dropped)
			return
		}

		position, rotation := fakeroom.Pose(elapsed.Seconds())
		points = fakeroom.Render(position, rotation, points)
		chunks := (len(points) + protocol.MaxPoints - 1) / protocol.MaxPoints
		sendStart := time.Now()
		for chunk := 0; chunk < chunks; chunk++ {
			// Spread the packets over most of the frame instead of sending one burst.
			if chunk%8 == 0 {
				time.Sleep(time.Until(sendStart.Add(interval * 7 / 10 * time.Duration(chunk) / time.Duration(chunks))))
			}
			if rand.Float64() < *loss {
				dropped++
				continue
			}
			part := points[chunk*protocol.MaxPoints : min((chunk+1)*protocol.MaxPoints, len(points))]
			packet, err = protocol.Append(packet[:0], protocol.Header{
				Session: session, Frame: frame, Chunk: uint16(chunk), ChunkCount: uint16(chunks),
				Timestamp: uint64(elapsed.Microseconds()), Position: position, Rotation: rotation,
			}, part)
			if err != nil {
				log.Fatal(err)
			}
			if _, err := conn.WriteToUDP(packet, destination); err != nil {
				log.Fatal(err)
			}
			sent++
		}
	}
}
