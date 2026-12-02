// Command replay streams a saved scan (.txrec) to the relay or a viewer at its recorded pace.
package main

import (
	"encoding/binary"
	"flag"
	"log"
	"math/rand/v2"
	"net"
	"os"
	"time"

	"terrainx/relay/protocol"
	"terrainx/relay/recording"
)

func main() {
	path := flag.String("file", "", "scan.txrec to replay")
	address := flag.String("addr", "127.0.0.1:5000", "destination (relay 5000, viewer 5001)")
	speed := flag.Float64("speed", 1, "playback speed")
	flag.Parse()
	if *path == "" || !(*speed > 0) {
		log.Fatal("usage: replay -file scan.txrec [-addr host:port] [-speed 2]")
	}

	file, err := os.Open(*path)
	if err != nil {
		log.Fatal(err)
	}
	defer file.Close()
	destination, err := net.ResolveUDPAddr("udp4", *address)
	if err != nil {
		log.Fatal(err)
	}
	conn, err := net.ListenUDP("udp4", nil)
	if err != nil {
		log.Fatal(err)
	}
	defer conn.Close()

	session := rand.Uint32() // a new session makes the viewer start a new map
	var previous uint64
	var due time.Time
	sent := 0
	err = recording.Each(file, func(packet []byte, header protocol.Header) error {
		if sent == 0 {
			due = time.Now()
		} else if header.Timestamp > previous {
			gap := time.Duration(header.Timestamp-previous) * time.Microsecond
			due = due.Add(time.Duration(float64(min(gap, time.Second)) / *speed))
		}
		previous = header.Timestamp
		time.Sleep(time.Until(due))

		binary.LittleEndian.PutUint32(packet[4:], session)
		if _, err := conn.WriteToUDP(packet, destination); err != nil {
			return err
		}
		if sent++; sent%8 == 0 {
			time.Sleep(2 * time.Millisecond)
		}
		return nil
	})
	if err != nil {
		log.Fatal(err)
	}
	log.Printf("replayed %d packets to %s", sent, destination)
}
