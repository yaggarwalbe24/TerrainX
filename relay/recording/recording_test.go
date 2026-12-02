package recording

import (
	"bytes"
	"encoding/binary"
	"os"
	"testing"

	"terrainx/relay/protocol"
)

func TestEachReadsRecordsAndIgnoresCutOffTail(t *testing.T) {
	sample, err := os.ReadFile("../../protocol/testdata/points_v1.bin")
	if err != nil {
		t.Fatal(err)
	}
	record := append(binary.LittleEndian.AppendUint16(nil, uint16(len(sample))), sample...)
	whole := bytes.Repeat(record, 3)

	for name, data := range map[string][]byte{
		"whole":           whole,
		"cut in a packet": append(bytes.Clone(whole), record[:20]...),
		"cut in a length": append(bytes.Clone(whole), record[:1]...),
	} {
		count := 0
		err := Each(bytes.NewReader(data), func(p []byte, h protocol.Header) error {
			if !bytes.Equal(p, sample) || h.Frame != 42 {
				t.Errorf("%s: wrong packet", name)
			}
			count++
			return nil
		})
		if err != nil || count != 3 {
			t.Errorf("%s: %d packets, err %v", name, count, err)
		}
	}
}

func TestEachRejectsDamagedFile(t *testing.T) {
	err := Each(bytes.NewReader([]byte{4, 0, 1, 2, 3, 4}), func([]byte, protocol.Header) error { return nil })
	if err == nil {
		t.Fatal("damaged record accepted")
	}
}
