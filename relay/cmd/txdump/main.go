// Command txdump listens for TerrainX packets and prints what arrives.
package main

import (
	"errors"
	"flag"
	"log"
	"net"
	"os"
	"time"

	"terrainx/relay/protocol"
)

func main() {
	address := flag.String("addr", "127.0.0.1:5001", "address to listen on")
	duration := flag.Duration("duration", 10*time.Second, "how long to listen")
	flag.Parse()

	local, err := net.ResolveUDPAddr("udp", *address)
	if err != nil {
		log.Fatal(err)
	}
	conn, err := net.ListenUDP("udp", local)
	if err != nil {
		log.Fatal(err)
	}
	defer conn.Close()
	if err := conn.SetReadBuffer(4 << 20); err != nil {
		log.Print(err)
	}
	if err := conn.SetReadDeadline(time.Now().Add(*duration)); err != nil {
		log.Fatal(err)
	}
	log.Printf("listening on %s for %s", local, *duration)

	type frameKey struct{ session, frame uint32 }
	expected := map[frameKey]int{}
	received := map[frameKey]map[uint16]bool{}
	var packets, rejected, bytes, points int
	var first, last time.Time

	buffer := make([]byte, 2048)
	var decoded []protocol.Point
	for {
		n, _, err := conn.ReadFromUDP(buffer)
		if errors.Is(err, os.ErrDeadlineExceeded) {
			break
		}
		if err != nil {
			log.Fatal(err)
		}
		var header protocol.Header
		header, decoded, err = protocol.Decode(buffer[:n], decoded)
		if err != nil {
			rejected++
			continue
		}
		if packets == 0 {
			first = time.Now()
		}
		last = time.Now()
		packets++
		bytes += n
		points += len(decoded)
		key := frameKey{header.Session, header.Frame}
		if received[key] == nil {
			received[key] = map[uint16]bool{}
			expected[key] = int(header.ChunkCount)
		}
		received[key][header.Chunk] = true
	}

	var complete, wanted, got int
	for key, chunks := range received {
		wanted += expected[key]
		got += len(chunks)
		if len(chunks) == expected[key] {
			complete++
		}
	}
	if packets < 2 {
		log.Fatalf("received %d packets, %d rejected", packets, rejected)
	}
	seconds := last.Sub(first).Seconds()
	log.Printf("%d packets, %d rejected, %d points", packets, rejected, points)
	log.Printf("%d frames seen, %d complete, %.2f%% of their packets missing",
		len(received), complete, 100*float64(wanted-got)/float64(wanted))
	log.Printf("%.1f frames/s, %.2f Mbit/s of UDP payload", float64(len(received))/seconds, float64(bytes)*8/seconds/1e6)
}
