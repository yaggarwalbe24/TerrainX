// Command relay receives TerrainX packets from a capture device and forwards them to viewers.
package main

import (
	"flag"
	"log"
	"net"
	"strings"
	"time"

	"terrainx/relay/protocol"
)

func main() {
	listen := flag.String("listen", "0.0.0.0:5000", "address that capture devices send to")
	viewerList := flag.String("viewers", "127.0.0.1:5001", "comma-separated viewer addresses")
	flag.Parse()

	var viewers []*net.UDPAddr
	for _, text := range strings.Split(*viewerList, ",") {
		address, err := net.ResolveUDPAddr("udp4", strings.TrimSpace(text))
		if err != nil {
			log.Fatal(err)
		}
		viewers = append(viewers, address)
	}
	local, err := net.ResolveUDPAddr("udp4", *listen)
	if err != nil {
		log.Fatal(err)
	}
	conn, err := net.ListenUDP("udp4", local)
	if err != nil {
		log.Fatal(err)
	}
	defer conn.Close()
	if err := conn.SetReadBuffer(8 << 20); err != nil {
		log.Print(err)
	}

	log.Printf("relay listening on UDP %s, forwarding to %s", local, *viewerList)
	printAddresses(local.Port)

	buffer := make([]byte, 2048)
	var points []protocol.Point
	var packets, rejected, bytes, failed int
	frames := map[uint32]bool{}
	source := ""
	report := time.Now()
	for {
		if err := conn.SetReadDeadline(report.Add(2 * time.Second)); err != nil {
			log.Fatal(err)
		}
		n, from, err := conn.ReadFromUDP(buffer)
		if err == nil {
			var header protocol.Header
			header, points, err = protocol.Decode(buffer[:n], points)
			if err != nil {
				rejected++
			} else {
				if from.String() != source {
					source = from.String()
					log.Printf("receiving from %s (session %08x)", source, header.Session)
				}
				packets++
				bytes += n
				frames[header.Frame] = true
				for _, viewer := range viewers {
					if _, err := conn.WriteToUDP(buffer[:n], viewer); err != nil {
						failed++
					}
				}
			}
		} else if timeout, ok := err.(net.Error); !ok || !timeout.Timeout() {
			// Windows reports an unreachable viewer as a read error; keep running.
			time.Sleep(time.Millisecond)
		}

		if elapsed := time.Since(report); elapsed >= 2*time.Second {
			if packets+rejected > 0 {
				log.Printf("%.0f frames/s  %.0f packets/s  %.1f Mbit/s  rejected %d  send errors %d",
					float64(len(frames))/elapsed.Seconds(), float64(packets)/elapsed.Seconds(),
					float64(bytes)*8/elapsed.Seconds()/1e6, rejected, failed)
			}
			packets, rejected, bytes, failed = 0, 0, 0, 0
			clear(frames)
			report = time.Now()
		}
	}
}

// printAddresses lists the addresses a phone on the same network could use.
func printAddresses(port int) {
	interfaces, err := net.Interfaces()
	if err != nil {
		return
	}
	for _, i := range interfaces {
		if i.Flags&net.FlagUp == 0 || i.Flags&net.FlagLoopback != 0 {
			continue
		}
		addresses, err := i.Addrs()
		if err != nil {
			continue
		}
		for _, a := range addresses {
			if ip, ok := a.(*net.IPNet); ok && ip.IP.To4() != nil && !ip.IP.IsLinkLocalUnicast() {
				log.Printf("  phone address option: %s  (%s), port %d", ip.IP, i.Name, port)
			}
		}
	}
}
