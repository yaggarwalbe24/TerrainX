// Package recording reads scans saved by the capture app (.txrec).
// Each record is a 2-byte little-endian length followed by one packet.
package recording

import (
	"bufio"
	"encoding/binary"
	"errors"
	"fmt"
	"io"

	"terrainx/relay/protocol"
)

// Each calls fn for every packet in the file. A record cut off at the end, for example because
// the app was closed while writing, is ignored. The packet slice is reused between calls.
func Each(r io.Reader, fn func(packet []byte, header protocol.Header) error) error {
	in := bufio.NewReader(r)
	packet := make([]byte, protocol.MaxPacketSize)
	var points []protocol.Point
	for index := 0; ; index++ {
		var length uint16
		if err := binary.Read(in, binary.LittleEndian, &length); err != nil {
			return endOfFile(err)
		}
		if int(length) > protocol.MaxPacketSize {
			return fmt.Errorf("record %d: length %d is too large", index, length)
		}
		if _, err := io.ReadFull(in, packet[:length]); err != nil {
			return endOfFile(err)
		}
		header, decoded, err := protocol.Decode(packet[:length], points)
		if err != nil {
			return fmt.Errorf("record %d: %w", index, err)
		}
		points = decoded
		if err := fn(packet[:length], header); err != nil {
			return err
		}
	}
}

func endOfFile(err error) error {
	if errors.Is(err, io.EOF) || errors.Is(err, io.ErrUnexpectedEOF) {
		return nil
	}
	return err
}
