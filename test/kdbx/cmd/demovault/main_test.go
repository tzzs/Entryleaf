package main

import (
	"bytes"
	"os"
	"strconv"
	"strings"
	"testing"

	kp "github.com/tobischo/gokeepasslib/v3"
	"golang.org/x/sys/windows"
)

func TestTransactions(t *testing.T) {
	t.Chdir(t.TempDir())
	check := func(command, prefix string) string {
		t.Helper()
		response := run(strings.Fields(command))
		if !strings.HasPrefix(response, prefix) {
			t.Fatalf("expected %s, got %s", prefix, response)
		}
		return strings.Fields(response)[len(strings.Fields(response))-1]
	}
	check("open A", "ERR MISSING")
	initial := check("create A", "OK 0 ")
	check("create B", "ERR EXISTS")
	check("open B", "ERR REJECTED")
	first := check("save A 3 "+initial, "OK 3 ")
	check("save A 7 "+initial, "ERR STALE")
	check("save A 2 "+first, "ERR STALE")
	for _, invalid := range []string{"-1", "03", strconv.Itoa(1 << 60), "9223372036854775808"} {
		check("save A "+invalid+" "+first, "ERR ARGS")
	}
	check("backup A 3 "+first, "OK 3 ")
	check("backup A 3 "+first, "OK 3 ")
	next := check("save A 31 "+first, "OK 31 ")
	check("open A", "OK 31 "+next)
	check("restore A 31 "+next, "OK 3 "+first)
	check("backup A 3 "+first, "OK 3 ")
	check("save A 31 "+first, "OK 31 ")
	after := check("open A", "OK 31 ")
	check("backup A 31 "+after, "OK 31 ")
	if err := os.Remove(primary); err != nil {
		t.Fatal("missing simulation")
	}
	check("restore B 0 -", "ERR REJECTED")
	check("restore A 0 -", "OK 31 "+after)
	good := read(primary)
	damaged := bytes.Clone(good)
	damaged[len(damaged)/2] ^= 1
	for _, bad := range [][]byte{damaged, good[:len(good)/2], append(bytes.Clone(good), 0), make([]byte, limit+1)} {
		if os.WriteFile(backup, bad, 0600) != nil {
			t.Fatal("fixture")
		}
		check("restore A 31 "+after, "ERR REJECTED")
		if !bytes.Equal(read(primary), good) {
			t.Fatal("changed original")
		}
	}
	lock := acquire()
	check("open A", "ERR BUSY")
	windows.CloseHandle(lock)
	if os.Link(primary, "other.kdbx") != nil {
		t.Fatal("link")
	}
	check("open A", "ERR PATH")
}

func TestOtherLabel(t *testing.T) {
	t.Chdir(t.TempDir())
	if !strings.HasPrefix(run([]string{"create", "B"}), "OK 0 ") || run([]string{"open", "A"}) != "ERR REJECTED" {
		t.Fatal("label isolation")
	}
}

func TestPinnedEncoder(t *testing.T) {
	// Encode directly with the dependency. No postprocessing or file conversion.
	db := fixture("public", 1)
	var b bytes.Buffer
	if db.LockProtectedEntries() != nil || kp.NewEncoder(&b).Encode(db) != nil {
		t.Fatal("encoder")
	}
	data := b.Bytes()
	if len(data) < 36 || !bytes.Equal(data[len(data)-36:], make([]byte, 36)) || decode("public", data) != 1 {
		t.Fatal("encoder boundary")
	}
}

func TestForeignDatabase(t *testing.T) {
	t.Chdir(t.TempDir())
	for _, change := range []func(*kp.Database){
		func(db *kp.Database) { db.Content.Meta.DatabaseDescription = "other" },
		func(db *kp.Database) { db.Content.Root.Groups[0].Entries[0].Tags = "Favorite;Other" },
		func(db *kp.Database) {
			db.Content.Root.Groups[0].Entries[0].Values[3].Value.Content = "SYNTHETIC-OTHER"
		},
		func(db *kp.Database) { db.Header.FileHeaders.CompressionFlags = kp.GzipCompressionFlag },
	} {
		db := fixture("PUBLIC-Entryleaf-demo-A", 1)
		change(db)
		var b bytes.Buffer
		if db.LockProtectedEntries() != nil || kp.NewEncoder(&b).Encode(db) != nil || os.WriteFile(primary, b.Bytes(), 0600) != nil {
			t.Fatal("foreign fixture")
		}
		if run([]string{"open", "A"}) != "ERR REJECTED" {
			t.Fatal("accepted foreign database")
		}
	}
}

func TestMultiSiteImportOrder(t *testing.T) {
	const chrome = 1<<5 | 1<<6 | 1<<8 | 1<<9 | 1<<11 | 1<<12
	const edge = 1<<14 | 1<<7 | 1<<8 | 1<<10 | 1<<12 | 1<<13
	const both = chrome | edge
	for _, trial := range []struct {
		name                   string
		first, merged, swapped int
	}{
		{"ChromeFirst", chrome, both &^ (1 << 14), both &^ (1 << 5)},
		{"EdgeFirst", edge, both &^ (1 << 5), both &^ (1 << 14)},
	} {
		t.Run(trial.name, func(t *testing.T) {
			t.Chdir(t.TempDir())
			const legacy = 31
			cmd := func(op string, mask int, prev string) string {
				t.Helper()
				args := []string{op, "A"}
				if prev != "" {
					args = append(args, strconv.Itoa(mask), prev)
				}
				response := run(args)
				if !strings.HasPrefix(response, "OK "+strconv.Itoa(mask)+" ") {
					t.Fatal("unexpected transaction result")
				}
				return strings.Fields(response)[2]
			}
			initial := cmd("create", 0, "")
			old := cmd("save", legacy, initial)
			first := cmd("save", legacy|trial.first, old)
			if run([]string{"save", "A", strconv.Itoa(legacy | both), first}) != "ERR ARGS" {
				t.Fatal("accepted conflicting Garden versions")
			}
			if run([]string{"save", "A", strconv.Itoa(legacy | trial.swapped), first}) != "ERR STALE" {
				t.Fatal("allowed replacing the existing version")
			}
			if cmd("open", legacy|trial.first, "") != first {
				t.Fatal("rejected import changed the vault")
			}
			merged := legacy | trial.merged
			rev := cmd("save", merged, first)
			if cmd("open", merged, "") != rev || cmd("save", merged, rev) != rev || cmd("backup", merged, rev) != rev {
				t.Fatal("reopening, repeat import or backup changed the vault")
			}
			if os.Remove(primary) != nil || run([]string{"restore", "A", "0", "-"}) != "OK "+strconv.Itoa(merged)+" "+rev {
				t.Fatal("recovery failed")
			}
		})
	}
}

func TestSiteAndVersionRejection(t *testing.T) {
	t.Chdir(t.TempDir())
	const master = "PUBLIC-Entryleaf-demo-A"
	for _, mask := range []int{1<<5 | 1<<14, 1<<5 | 1<<20, 1<<35 | 1<<59, 1 << 8, 1 << 13} {
		db := fixture(master, mask)
		switch mask {
		case 1 << 8:
			db.Content.Root.Groups[0].Entries[0].Values[1].Value.Content = gardenURL
		case 1 << 13:
			db.Content.Root.Groups[0].Entries[0].Values[0].Value.Content = "Atlas Demo"
		}
		var buf bytes.Buffer
		if db.LockProtectedEntries() != nil || kp.NewEncoder(&buf).Encode(db) != nil ||
			os.WriteFile(primary, buf.Bytes(), 0600) != nil {
			t.Fatal("fixture")
		}
		if run([]string{"open", "A"}) != "ERR REJECTED" {
			t.Fatal("accepted a conflicting identity or a mismatched site")
		}
	}
}

func TestCatalogVersions(t *testing.T) {
	if len(catalog) != 15 || len(samples) != 60 {
		t.Fatal("unexpected catalog size")
	}
	for base, original := range catalog {
		want := original
		if samples[base] != want {
			t.Fatal("legacy entry changed")
		}
		want.password += "-V2"
		if samples[base+15] != want {
			t.Fatal("password variant")
		}
		want.user += "-02"
		if samples[base+45] != want {
			t.Fatal("combined variant")
		}
		want.password = original.password
		if samples[base+30] != want {
			t.Fatal("username variant")
		}
	}
	for i, a := range samples {
		for j, b := range samples[:i] {
			distinct := a.origin != b.origin || a.user != b.user
			if validMask(1<<i|1<<j) != distinct {
				t.Fatalf("identity check for %d and %d", i, j)
			}
		}
	}
	// All 14 original identities and their renamed counterparts must
	// fit the existing single-block limit, including the highest bit.
	const legacy = (1<<15 - 1) &^ (1 << 5)
	const full = legacy | legacy<<45
	for _, mask := range []int{legacy, full} {
		if decode("public", encode("public", mask)) != mask {
			t.Fatal("unexpected catalog round trip")
		}
		got, pins := decodeTagged("public", encodeTagged("public", mask, mask))
		if got != mask || pins != mask {
			t.Fatal("full catalog favorite tags changed")
		}
	}
}

func TestConflictDecisionsAndEdits(t *testing.T) {
	t.Chdir(t.TempDir())
	ok := func(op string, target int, rev string, want int) string {
		t.Helper()
		args := []string{op, "A"}
		if rev != "" {
			args = append(args, strconv.Itoa(target), rev)
		}
		got := run(args)
		if !strings.HasPrefix(got, "OK "+strconv.Itoa(want)+" ") {
			t.Fatalf("%s expected mask %d, got %s", op, want, got)
		}
		return strings.Fields(got)[2]
	}
	reject := func(op string, target int, rev, why string) {
		t.Helper()
		before := read(primary)
		got := run([]string{op, "A", strconv.Itoa(target), rev})
		if got != "ERR "+why || !bytes.Equal(before, read(primary)) {
			t.Fatalf("%s expected %s with unchanged vault, got %s", op, why, got)
		}
	}
	initial := ok("create", 0, "", 0)
	const old = 1<<5 | 1<<8
	legacy := ok("save", old, initial, old)
	if ok("open", 0, "", old) != legacy {
		t.Fatal("legacy reopen")
	}
	// Two sites have the same username. Change only the Atlas password.
	const conflicts = 1<<5 | 1<<23
	edited := ok("edit", conflicts, legacy, conflicts)
	if ok("open", 0, "", conflicts) != edited {
		t.Fatal("edited vault changed after reopen")
	}
	for _, op := range []string{"edit", "merge", "delete"} {
		reject(op, old, legacy, "STALE")
		reject(op, 1<<60, edited, "ARGS")
		reject(op, conflicts|1<<14, edited, "ARGS")
	}
	reject("merge", conflicts|1, edited, "REJECTED")
	reject("merge", conflicts|1<<30, edited, "REJECTED")
	reject("merge", 1<<14|1<<13, edited, "REJECTED")
	reject("merge", 1<<20|1<<23, edited, "REJECTED")
	reject("edit", conflicts, edited, "REJECTED")
	reject("edit", 1<<14|1<<23, edited, "REJECTED")
	reject("edit", 1<<20|1<<8, edited, "REJECTED")
	reject("delete", conflicts, edited, "REJECTED")
	reject("delete", 0, edited, "REJECTED")
	reject("delete", old, edited, "REJECTED")
	// Replace Garden, retain edited Atlas, and append one original CSV row.
	const partial = 1<<14 | 1<<23 | 1<<7
	one := ok("merge", partial, edited, partial)
	if ok("merge", partial, one, partial) != one {
		t.Fatal("repeat merge rewrote the vault")
	}
	// Select the other import for both identities together.
	const both = old | 1<<7
	two := ok("merge", both, one, both)
	const edge = 1<<14 | 1<<8 | 1<<7
	again := ok("merge", edge, two, edge)
	const renamed = 1<<59 | 1<<8 | 1<<7
	changed := ok("edit", renamed, again, renamed)
	if ok("open", 0, "", renamed) != changed {
		t.Fatal("renamed vault changed after reopen")
	}
	const reimport = renamed | 1<<5
	added := ok("merge", reimport, changed, reimport)
	reject("edit", edge|1<<5, added, "ARGS")
	if ok("backup", reimport, added, reimport) != added {
		t.Fatal("backup changed revision")
	}
	deleted := ok("delete", both, added, both)
	if ok("open", 0, "", both) != deleted {
		t.Fatal("deletion did not persist")
	}
	reject("restore", reimport, added, "STALE")
	if ok("restore", both, deleted, reimport) != added || ok("open", 0, "", reimport) != added {
		t.Fatal("restored edit changed after reopen")
	}
}
