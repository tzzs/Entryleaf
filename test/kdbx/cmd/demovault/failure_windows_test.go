package main

import (
	"bytes"
	"os"
	"testing"

	"golang.org/x/sys/windows"
)

// Check the actual files independently of the vault reader. A failed command
// must leave even a damaged input intact and no lock or staged copy behind.
func assertVaultFiles(t *testing.T, current, saved []byte) {
	t.Helper()
	want := map[string][]byte{primary: current, backup: saved}
	entries, err := os.ReadDir(".")
	if err != nil {
		t.Fatal("cannot inspect fixture directory")
	}
	for _, entry := range entries {
		name := entry.Name()
		expected := want[name]
		if expected == nil {
			t.Fatal("unexpected file after transaction")
		}
		got, err := os.ReadFile(name)
		if err != nil || !bytes.Equal(got, expected) {
			t.Fatalf("%s changed unexpectedly", name)
		}
		delete(want, name)
	}
	for name, expected := range want {
		if expected != nil {
			t.Fatalf("%s missing after transaction", name)
		}
	}
}

func TestBackupFailureIsolation(t *testing.T) {
	const master = "PUBLIC-Entryleaf-demo-A"
	current, saved := encode(master, 3), encode(master, 1)
	broken := bytes.Clone(current)
	broken[len(broken)/2] ^= 1
	other := encode("PUBLIC-Entryleaf-demo-B", 1)
	for _, tc := range []struct {
		name           string
		current, saved []byte
		mask, rev, err string
	}{
		// Supply the damaged file's *own* revision so a stale-version
		// check alone cannot make the corrupt-primary test pass.
		{"DamagedPrimary", broken, saved, "3", revision(broken), "ERR REJECTED"},
		{"DamagedBackup", current, broken, "3", revision(current), "ERR REJECTED"},
		{"OtherBackupKey", current, other, "3", revision(current), "ERR REJECTED"},
		{"OldRevision", current, saved, "3", revision(saved), "ERR STALE"},
		{"WrongSnapshot", current, saved, "1", revision(current), "ERR STALE"},
	} {
		t.Run(tc.name, func(t *testing.T) {
			t.Chdir(t.TempDir())
			if os.WriteFile(primary, tc.current, 0600) != nil || os.WriteFile(backup, tc.saved, 0600) != nil {
				t.Fatal("fixture")
			}
			for _, op := range []string{"backup", "restore"} {
				if got := run([]string{op, "A", tc.mask, tc.rev}); got != tc.err {
					t.Fatalf("%s expected %s, got %s", op, tc.err, got)
				}
				assertVaultFiles(t, tc.current, tc.saved)
			}
		})
	}
	t.Run("NoPrimaryDamagedBackup", func(t *testing.T) {
		t.Chdir(t.TempDir())
		if os.WriteFile(backup, broken, 0600) != nil {
			t.Fatal("fixture")
		}
		if run([]string{"restore", "A", "0", "-"}) != "ERR REJECTED" {
			t.Fatal("recovered damaged backup")
		}
		assertVaultFiles(t, nil, broken)
	})
}

func TestReplaceDeniedThenRetry(t *testing.T) {
	const master = "PUBLIC-Entryleaf-demo-A"
	current, saved := encode(master, 3), encode(master, 1)
	for _, tc := range []struct {
		op, destination, response string
		after                     []byte
	}{
		{"backup", backup, "OK 3 " + revision(current), current},
		{"restore", primary, "OK 1 " + revision(saved), saved},
	} {
		t.Run(tc.op, func(t *testing.T) {
			t.Chdir(t.TempDir())
			if os.WriteFile(primary, current, 0600) != nil || os.WriteFile(backup, saved, 0600) != nil {
				t.Fatal("fixture")
			}
			args := []string{tc.op, "A", "3", revision(current)}
			// Permit all reads, including verification, but deny the final rename.
			h, err := windows.CreateFile(windows.StringToUTF16Ptr(tc.destination), windows.GENERIC_READ,
				windows.FILE_SHARE_READ, nil, windows.OPEN_EXISTING, windows.FILE_FLAG_OPEN_REPARSE_POINT, 0)
			if err != nil {
				t.Fatal("cannot hold fixture destination")
			}
			got := run(args)
			if windows.CloseHandle(h) != nil || got != "ERR IO" {
				t.Fatalf("expected replacement failure, got %s", got)
			}
			assertVaultFiles(t, current, saved)
			if got := run(args); got != tc.response {
				t.Fatal("retry after releasing destination failed")
			}
			assertVaultFiles(t, tc.after, tc.after)
		})
	}
}

func TestBackupRequiresRecoveryBeforeCreate(t *testing.T) {
	t.Chdir(t.TempDir())
	saved := encode("PUBLIC-Entryleaf-demo-A", 1)
	if os.WriteFile(backup, saved, 0600) != nil {
		t.Fatal("fixture")
	}
	// Losing the primary must not turn either test key into an
	// alternative to verifying and recovering the only surviving copy.
	for _, label := range []string{"A", "B"} {
		if got := run([]string{"create", label}); got != "ERR RECOVERY" {
			t.Fatalf("expected recovery required, got %s", got)
		}
		assertVaultFiles(t, nil, saved)
	}
	if run([]string{"restore", "A", "0", "-"}) != "OK 1 "+revision(saved) {
		t.Fatal("recovery after rejected creation failed")
	}
	assertVaultFiles(t, saved, saved)
}

func TestBackupReviewRevision(t *testing.T) {
	t.Chdir(t.TempDir())
	const master = "PUBLIC-Entryleaf-demo-A"
	current := encodeTagged(master, 3, 2)
	if os.WriteFile(primary, current, 0600) != nil {
		t.Fatal("fixture")
	}
	check := func(op, expected string, args ...string) {
		t.Helper()
		cmd := []string{op, "A", "3", revision(current)}
		if run(append(cmd, args...)) != expected {
			t.Fatalf("unexpected %s result", op)
		}
	}
	check("inspect", "ERR MISSING")
	assertVaultFiles(t, current, nil)

	// A fresh backup that appeared after an empty preview needs its own consent.
	first := encode(master, 1)
	if os.WriteFile(backup, first, 0600) != nil {
		t.Fatal("first fixture")
	}
	check("backup", "ERR STALE", "-")
	check("inspect", "OK 1 "+revision(first))
	assertVaultFiles(t, current, first)

	// A second writer saved the same account with a different favorite tag.
	// Compare the exact revision, even if the account count and mask match.
	second := encodeTagged(master, 1, 1)
	if os.WriteFile(backup, second, 0600) != nil {
		t.Fatal("second fixture")
	}
	for _, op := range []string{"backup", "restore"} {
		check(op, "ERR STALE", revision(first))
		assertVaultFiles(t, current, second)
	}
	expected := "OK 1 " + revision(second) + " 1"
	check("inspect", expected)
	assertVaultFiles(t, current, second)
	check("restore", expected, revision(second))
	assertVaultFiles(t, second, second)
	if run([]string{"open", "A"}) != expected {
		t.Fatal("restored favorite did not survive reopen")
	}
}
