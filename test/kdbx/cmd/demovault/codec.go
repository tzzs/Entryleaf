package main

import (
	"bytes"
	"encoding/binary"
	"encoding/xml"
	"io"
	"slices"

	kp "github.com/tobischo/gokeepasslib/v3"
	"github.com/tobischo/gokeepasslib/v3/wrappers"
)

// Public fixtures only. Positions 0..14 and the original root group are part
// of the v1 disk contract. A username alone never identifies an account.
type sample struct{ title, origin, user, password string }

const gardenURL = "https://garden.example"
const atlasURL = "https://atlas.example"
const studioURL = "https://studio.example"

var catalog = [...]sample{
	{"Garden Demo", gardenURL, "demo-jade", "SYNTHETIC-garden"},
	{"Garden Demo", gardenURL, "demo-iris", "SYNTHETIC-ONE"},
	{"Garden Demo", gardenURL, "demo-fern", "SYNTHETIC-TWO"},
	{"Garden Demo", gardenURL, "demo-chrome", "SYNTHETIC-CHROME"},
	{"Garden Demo", gardenURL, "demo-edge", "SYNTHETIC-EDGE"},
	{"Garden Demo", gardenURL, "demo-luna", "SYNTHETIC-GARDEN-LUNA"},
	{"Garden Demo", gardenURL, "demo-milo", "SYNTHETIC-GARDEN-MILO"},
	{"Garden Demo", gardenURL, "demo-sage", "SYNTHETIC-GARDEN-SAGE"},
	{"Atlas Demo", atlasURL, "demo-luna", "SYNTHETIC-ATLAS-LUNA"},
	{"Atlas Demo", atlasURL, "demo-noah", "SYNTHETIC-ATLAS-NOAH"},
	{"Atlas Demo", atlasURL, "demo-iris", "SYNTHETIC-ATLAS-IRIS"},
	{"Studio Demo", studioURL, "demo-lyra", "SYNTHETIC-STUDIO-LYRA"},
	{"Studio Demo", studioURL, "demo-echo", "SYNTHETIC-STUDIO-ECHO"},
	{"Studio Demo", studioURL, "demo-luna", "SYNTHETIC-STUDIO-LUNA"},
	{"Garden Demo", gardenURL, "demo-luna", "SYNTHETIC-GARDEN-LUNA-EDGE"},
}

const databaseName = "Entryleaf Synthetic / demo v1"
const limit = 64 << 10

// The first 15 records are unchanged. An edit selects one of four fixed
// versions of the same base. No strings enter the helper from the UI.
var samples = func() [4 * len(catalog)]sample {
	var out [4 * len(catalog)]sample
	for id := range out {
		s := catalog[id%len(catalog)]
		variant := id / len(catalog)
		if variant&1 != 0 {
			s.password += "-V2"
		}
		if variant&2 != 0 {
			s.user += "-02"
		}
		out[id] = s
	}
	return out
}()

type identity struct{ origin, user string }

func (s sample) key() identity { return identity{s.origin, s.user} }

func validMask(mask int) bool {
	if mask < 0 || mask >= 1<<len(samples) {
		return false
	}
	seen := make(map[identity]bool)
	for id, s := range samples {
		if mask&(1<<id) == 0 {
			continue
		}
		if seen[s.key()] {
			return false
		}
		seen[s.key()] = true
	}
	return true
}

const favoriteTag = "Favorite"

func fixture(master string, mask int) *kp.Database {
	return taggedFixture(master, mask, 0)
}

func taggedFixture(master string, mask, pins int) *kp.Database {
	db := kp.NewDatabase(kp.WithDatabaseKDBXVersion41())
	h := db.Header.FileHeaders
	h.CompressionFlags = kp.NoCompressionFlag // Never decompress user-controlled data.
	k := h.KdfParameters
	k.UUID, k.Memory, k.Iterations, k.Parallelism = kp.KdfArgon2id, 64<<20, 3, 4
	db.Credentials = kp.NewPasswordCredentials(master)
	db.Content.Meta.DatabaseName = databaseName
	g := kp.NewGroup()
	g.Name = "Garden"
	for i, s := range samples {
		if mask&(1<<i) == 0 {
			continue
		}
		e := kp.NewEntry()
		if pins&(1<<i) != 0 {
			e.Tags = favoriteTag
		}
		e.Values = []kp.ValueData{
			{Key: "Title", Value: kp.V{Content: s.title}},
			{Key: "URL", Value: kp.V{Content: s.origin}},
			{Key: "UserName", Value: kp.V{Content: s.user}},
			{Key: "Password", Value: kp.V{Content: s.password, Protected: wrappers.NewBoolWrapper(true)}},
		}
		g.Entries = append(g.Entries, e)
	}
	db.Content.Root.Groups = []kp.Group{g}
	return db
}

func encode(master string, mask int) []byte {
	return encodeTagged(master, mask, 0)
}

func encodeTagged(master string, mask, pins int) []byte {
	require(validMask(mask) && pins&^mask == 0, "REJECTED")
	db := taggedFixture(master, mask, pins)
	var out bytes.Buffer
	require(db.LockProtectedEntries() == nil && kp.NewEncoder(&out).Encode(db) == nil && out.Len() <= limit, "IO")
	return out.Bytes()
}

// Accept only the fixed, uncompressed single-block layout emitted by the
// pinned library. Let the library parse its header with no hashes available,
// so it cannot derive a key before the resource limits are checked.
func preflight(data []byte) {
	require(len(data) >= 12 && len(data) <= limit, "REJECTED")
	le := binary.LittleEndian
	var sig kp.Signature
	require(binary.Read(bytes.NewReader(data), le, &sig) == nil && sig == kp.DefaultKDBX41Sig, "REJECTED")
	pos := 12
	for _, id := range []byte{2, 3, 4, 7, 11, 0} {
		require(pos+5 <= len(data) && data[pos] == id, "REJECTED")
		n := int(le.Uint32(data[pos+1:]))
		require(n > 0 && n <= 256 && n <= len(data)-pos-5, "REJECTED")
		pos += 5 + n
	}
	// Header hashes, one data block, then a zero-length terminal block.
	// v3.7.2 blocks.go/composeContentBlocks4 writes another 36 zero
	// bytes after the authenticated terminal block. This is a pinned-encoder
	// boundary check, NOT a general KDBX rule. Keep the encoder output intact.
	// Other producers or changed versions must undergo separate validation.
	require(len(data) > pos+64+108 && int(le.Uint32(data[pos+96:])) == len(data)-pos-64-108 &&
		bytes.Equal(data[len(data)-40:], make([]byte, 40)), "REJECTED")
	probe := kp.NewDatabase()
	err := kp.NewDecoder(bytes.NewReader(data[:pos])).Decode(probe)
	require(err == io.EOF && probe.Hashes != nil && probe.Header.IsKdbx41(), "REJECTED")
	h := probe.Header.FileHeaders
	k := h.KdfParameters
	require(h.CompressionFlags == kp.NoCompressionFlag && bytes.Equal(h.CipherID, kp.CipherChaCha20) &&
		len(h.MasterSeed) == 32 && len(h.EncryptionIV) == 12 && k != nil && bytes.Equal(k.UUID, kp.KdfArgon2id) &&
		k.Memory == 64<<20 && k.Iterations == 3 && k.Parallelism == 4 && k.Version == kp.NewKDBX4FileHeaders().KdfParameters.Version &&
		len(k.RawData.Items) == 6 && len(k.SecretKey) == 0 && len(k.AssocData) == 0, "REJECTED")
}

func decode(master string, data []byte) int {
	mask, _ := decodeTagged(master, data)
	return mask
}

func decodeTagged(master string, data []byte) (int, int) {
	preflight(data)
	db := kp.NewDatabase()
	db.Options.ValidateHashes = true
	db.Credentials = kp.NewPasswordCredentials(master)
	require(kp.NewDecoder(bytes.NewReader(data)).Decode(db) == nil, "REJECTED")
	c := db.Content
	require(c != nil && c.Meta != nil && c.Meta.DatabaseName == databaseName && c.Root != nil && len(c.Root.Groups) == 1 &&
		len(c.Root.DeletedObjects) == 0 && c.InnerHeader != nil && len(c.InnerHeader.Binaries) == 0, "REJECTED")
	// Reject unrecognized XML that would silently disappear on rewriting.
	body, err := xml.MarshalIndent(c, "", "\t")
	raw := c.RawData
	if n := int(raw[len(raw)-1]); n >= 1 && n <= 16 && bytes.HasSuffix(raw, bytes.Repeat([]byte{byte(n)}, n)) {
		raw = raw[:len(raw)-n]
	}
	require(err == nil && bytes.HasSuffix(raw, body), "REJECTED")
	g := &c.Root.Groups[0]
	require(g.Name == "Garden" && len(g.Groups) == 0 && len(g.Entries) <= len(samples), "REJECTED")
	for _, e := range g.Entries {
		require(len(e.Values) == 4 && e.Values[3].Key == "Password" && e.Values[3].Value.Protected.Bool &&
			len(e.Histories) == 0 && len(e.Binaries) == 0 && len(e.CustomData) == 0 && e.OverrideURL == "" && (e.Tags == "" || e.Tags == favoriteTag), "REJECTED")
	}
	require(db.UnlockProtectedEntries() == nil, "REJECTED")
	mask, pins := 0, 0
	for _, e := range g.Entries {
		i := slices.IndexFunc(samples[:], func(s sample) bool {
			return s.title == e.GetTitle() && s.origin == e.GetContent("URL") &&
				s.user == e.GetContent("UserName") && s.password == e.GetPassword()
		})
		require(i >= 0 && mask < (1<<i), "REJECTED")
		mask |= 1 << i
		if e.Tags == favoriteTag {
			pins |= 1 << i
		}
	}
	require(validMask(mask), "REJECTED")
	// Compare every serialized field with a clean fixture, except generated
	// identifiers and timestamps. In particular, don't drop arbitrary metadata.
	expected := taggedFixture(master, mask, pins).Content
	expected.Meta.SettingsChanged = c.Meta.SettingsChanged
	expected.Meta.MasterKeyChanged = c.Meta.MasterKeyChanged
	eg := &expected.Root.Groups[0]
	eg.UUID, eg.Times = g.UUID, g.Times
	for i, e := range g.Entries {
		eg.Entries[i].UUID, eg.Entries[i].Times = e.UUID, e.Times
	}
	actualXML, err := xml.Marshal(c)
	require(err == nil, "REJECTED")
	expectedXML, err := xml.Marshal(expected)
	require(err == nil && bytes.Equal(actualXML, expectedXML), "REJECTED")
	return mask, pins
}
