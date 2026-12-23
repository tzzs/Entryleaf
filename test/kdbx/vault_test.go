// Only linked into go test. There is no UI, CLI input path, or persistent key.
package synthetic

import (
	"bytes"
	"crypto/rand"
	"errors"
	"io"
	"os"
	"testing"

	kp "github.com/tobischo/gokeepasslib/v3"
	"github.com/tobischo/gokeepasslib/v3/wrappers"
)

var (
	locked   = errors.New("LOCKED")
	rejected = errors.New("REJECTED")
)

const limit = 2 << 20

type vault struct {
	root *os.Root
	db   *kp.Database
}

func (v *vault) lock() { v.db = nil }

func (v *vault) matches(password string) (bool, error) {
	if v.db == nil {
		return false, locked
	}
	e := &v.db.Content.Root.Groups[0].Entries[0]
	return e.GetTitle() == "Garden Demo" && e.GetContent("URL") == "https://garden.example" &&
		e.GetContent("UserName") == "demo-jade" && e.GetPassword() == password, nil
}

// Only create one synthetic entry. No importer or general database rewriting.
func fixture(master, password string) ([]byte, error) {
	db := kp.NewDatabase(kp.WithDatabaseKDBXVersion41())
	// KDBX uses bytes for memory. Keep the library-generated salt and version.
	kdf := db.Header.FileHeaders.KdfParameters
	kdf.UUID, kdf.Memory, kdf.Iterations, kdf.Parallelism = kp.KdfArgon2id, 64<<20, 3, 4
	db.Credentials = kp.NewPasswordCredentials(master)
	db.Content.Meta.DatabaseName = "Entryleaf Synthetic"
	g := kp.NewGroup()
	g.Name = "演示"
	e := kp.NewEntry()
	e.Values = []kp.ValueData{
		{Key: "Title", Value: kp.V{Content: "Garden Demo"}},
		{Key: "URL", Value: kp.V{Content: "https://garden.example"}},
		{Key: "UserName", Value: kp.V{Content: "demo-jade"}},
		{Key: "Password", Value: kp.V{Content: password, Protected: wrappers.NewBoolWrapper(true)}},
	}
	g.Entries = []kp.Entry{e}
	db.Content.Root.Groups = []kp.Group{g}
	var out bytes.Buffer
	if err := db.LockProtectedEntries(); err != nil {
		return nil, rejected
	}
	if err := kp.NewEncoder(&out).Encode(db); err != nil {
		return nil, rejected
	}
	return out.Bytes(), nil
}

func read(root *os.Root, name string) ([]byte, error) {
	f, err := root.Open(name)
	if err != nil {
		return nil, rejected
	}
	defer f.Close()
	b, err := io.ReadAll(io.LimitReader(f, limit+1))
	if err != nil || len(b) == 0 || len(b) > limit {
		return nil, rejected
	}
	return b, nil
}

// Never truncate an existing file. A failed write only removes our own new file.
func create(root *os.Root, name string, data []byte) error {
	f, err := root.OpenFile(name, os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0600)
	if err != nil {
		return rejected
	}
	_, err = f.Write(data)
	if err == nil {
		err = f.Sync()
	}
	closeErr := f.Close()
	if err != nil || closeErr != nil {
		_ = root.Remove(name)
		return rejected
	}
	return nil
}

func decode(data []byte, master string) (*kp.Database, error) {
	db := kp.NewDatabase()
	db.Options.ValidateHashes = true
	db.Credentials = kp.NewPasswordCredentials(master)
	if err := kp.NewDecoder(bytes.NewReader(data)).Decode(db); err != nil {
		return nil, rejected
	}
	if !db.Header.IsKdbx41() || db.Content == nil || db.Content.Root == nil ||
		len(db.Content.Root.Groups) != 1 || db.Content.Root.Groups[0].Name != "演示" ||
		len(db.Content.Root.Groups[0].Entries) != 1 {
		return nil, rejected
	}
	kdf := db.Header.FileHeaders.KdfParameters
	if kdf == nil || !bytes.Equal(kdf.UUID, kp.KdfArgon2id) || kdf.Memory != 64<<20 || kdf.Iterations != 3 || kdf.Parallelism != 4 {
		return nil, rejected
	}
	if err := db.UnlockProtectedEntries(); err != nil {
		return nil, rejected
	}
	db.Credentials = nil
	return db, nil
}

func (v *vault) unlock(name, master string) error {
	v.lock()
	data, err := read(v.root, name)
	if err != nil {
		return rejected
	}
	candidate, err := decode(data, master)
	if err != nil {
		return rejected
	}
	v.db = candidate
	return nil
}

// Recovery is always to a separate new file. Verify before writing and after reopening.
func verifiedCopy(root *os.Root, src, dst, master string) error {
	b, err := read(root, src)
	if err != nil {
		return rejected
	}
	if _, err = decode(b, master); err != nil {
		return rejected
	}
	if err = create(root, dst, b); err != nil {
		return rejected
	}
	copyBytes, err := read(root, dst)
	if err == nil && bytes.Equal(b, copyBytes) {
		if _, err = decode(copyBytes, master); err == nil {
			return nil
		}
	}
	_ = root.Remove(dst)
	return rejected
}

func (v *vault) backup(master string) error {
	if v.db == nil {
		return locked
	}
	return verifiedCopy(v.root, "original.kdbx", "backup.kdbx", master)
}

func TestSyntheticVault(t *testing.T) {
	root, err := os.OpenRoot(t.TempDir())
	if err != nil {
		t.Fatal("TEMP_ROOT")
	}
	defer root.Close()
	v := vault{root: root}
	master, wrong, password := rand.Text(), rand.Text(), "SYNTHETIC-"+rand.Text()
	original, err := fixture(master, password)
	if err != nil || create(root, "original.kdbx", original) != nil {
		t.Fatal("CREATE")
	}
	for _, marker := range []string{master, password, "demo-jade", "garden.example"} {
		if bytes.Contains(original, []byte(marker)) {
			t.Fatal("PLAINTEXT_MARKER")
		}
	}
	confirmLocked := func() {
		t.Helper()
		if ok, err := v.matches(password); ok || err != locked || v.backup(master) != locked {
			t.Fatal("LOCK_FAILED")
		}
	}
	confirmEntry := func(name string) {
		t.Helper()
		if v.unlock(name, master) != nil {
			t.Fatal("REOPEN")
		}
		if ok, err := v.matches(password); !ok || err != nil {
			t.Fatal("CONTENT_MISMATCH")
		}
	}
	// Keep format-level rejection separate from the adapter's fixture checks.
	requireDecoderRejection := func(data []byte, key string) {
		t.Helper()
		probe := kp.NewDatabase()
		probe.Options.ValidateHashes = true
		probe.Credentials = kp.NewPasswordCredentials(key)
		if kp.NewDecoder(bytes.NewReader(data)).Decode(probe) == nil {
			t.Fatal("DECODER_ACCEPTED_INVALID_INPUT")
		}
	}
	confirmLocked()
	confirmEntry("original.kdbx")
	t.Log("KDBX 4.1 Argon2id round trip and marker scan PASS")
	v.lock()
	confirmLocked()
	t.Log("session lock denies read and backup PASS")
	confirmEntry("original.kdbx")
	requireDecoderRejection(original, wrong)
	if v.unlock("original.kdbx", wrong) != rejected {
		t.Fatal("BAD_MASTER_ACCEPTED")
	}
	confirmLocked()
	t.Log("wrong master rejects and revokes previous session PASS")
	confirmEntry("original.kdbx")
	if v.backup(master) != nil || v.backup(master) != rejected {
		t.Fatal("BACKUP_OR_CLOBBER")
	}
	v.lock()
	backup, err := read(root, "backup.kdbx")
	if err != nil || !bytes.Equal(backup, original) {
		t.Fatal("BACKUP_MISMATCH")
	}
	t.Log("verified encrypted backup and overwrite refusal PASS")
	damaged := bytes.Clone(backup)
	damaged[len(damaged)*2/3] ^= 1
	requireDecoderRejection(damaged, master)
	requireDecoderRejection(backup[:len(backup)/2], master)
	t.Log("decoder rejected wrong master, modified payload and truncated file PASS")
	if create(root, "changed.kdbx", damaged) != nil || create(root, "short.kdbx", backup[:len(backup)/2]) != nil {
		t.Fatal("FIXTURES")
	}
	for _, src := range []string{"changed.kdbx", "short.kdbx"} {
		if v.unlock(src, master) != rejected {
			t.Fatal("DAMAGED_ACCEPTED")
		}
		confirmLocked()
		if verifiedCopy(root, src, "refused.kdbx", master) != rejected {
			t.Fatal("INVALID_RESTORE")
		}
		if _, err := root.Stat("refused.kdbx"); !errors.Is(err, os.ErrNotExist) {
			t.Fatal("PARTIAL_WRITE")
		}
	}
	t.Log("modified and truncated copies rejected without restore output PASS")
	if verifiedCopy(root, "backup.kdbx", "restored.kdbx", wrong) != rejected {
		t.Fatal("RESTORE_WITH_WRONG_MASTER")
	}
	if verifiedCopy(root, "backup.kdbx", "original.kdbx", master) != rejected {
		t.Fatal("OVERWRITE")
	}
	unchanged, err := read(root, "original.kdbx")
	if err != nil || !bytes.Equal(original, unchanged) {
		t.Fatal("ORIGINAL_CHANGED")
	}
	// The original is now unavailable. The recovery must use only the encrypted backup.
	if err = root.Remove("original.kdbx"); err != nil {
		t.Fatal("SIMULATE_LOSS")
	}
	if verifiedCopy(root, "backup.kdbx", "restored.kdbx", master) != nil {
		t.Fatal("RESTORE_FAILED")
	}
	v = vault{root: root}
	confirmEntry("restored.kdbx")
	v.lock()
	confirmLocked()
	t.Log("backup-only restore, fresh session content match and relock PASS")
}
