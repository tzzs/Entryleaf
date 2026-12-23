// One-shot Windows fixture helper. No secret arguments, arbitrary paths or output.
package main

import (
	"bytes"
	"crypto/sha256"
	"encoding/hex"
	"errors"
	"fmt"
	"io"
	"math/bits"
	"os"
	"path/filepath"
	"strconv"

	"golang.org/x/sys/windows"
)

const primary = "demo.kdbx"
const backup = "backup.kdbx"

type failure string

// Unwind the transaction on any failed precondition. Only package-defined
// status codes can cross the process boundary, including on decoder panic.
func require(ok bool, code failure) {
	if !ok {
		panic(code)
	}
}

func localDir() {
	p, err := os.Getwd()
	require(err == nil && len(p) >= 3 && p[1:3] == ":\\" && windows.GetDriveType(windows.StringToUTF16Ptr(p[:3])) == windows.DRIVE_FIXED, "PATH")
	var dirs []string
	for ; len(p) > 3; p = filepath.Dir(p) {
		dirs = append(dirs, p)
	}
	for i := len(dirs) - 1; i >= 0; i-- {
		a, err := windows.GetFileAttributes(windows.StringToUTF16Ptr(dirs[i]))
		require(err == nil && a&windows.FILE_ATTRIBUTE_REPARSE_POINT == 0, "PATH")
	}
}

// A fresh, exclusive, delete-on-close lock serializes all helper instances
// in this working directory. A pre-existing name is never followed.
func acquire() windows.Handle {
	h, err := windows.CreateFile(windows.StringToUTF16Ptr(".entryleaf-lock"), windows.GENERIC_WRITE|windows.DELETE, 0, nil, windows.CREATE_NEW, windows.FILE_FLAG_DELETE_ON_CLOSE, 0)
	require(err == nil, "BUSY")
	return h
}

func read(name string) []byte {
	h, err := windows.CreateFile(windows.StringToUTF16Ptr(name), windows.GENERIC_READ, windows.FILE_SHARE_READ, nil, windows.OPEN_EXISTING, windows.FILE_FLAG_OPEN_REPARSE_POINT, 0)
	if errors.Is(err, windows.ERROR_FILE_NOT_FOUND) {
		return nil
	}
	require(err == nil, "IO")
	f := os.NewFile(uintptr(h), name)
	defer f.Close()
	var info windows.ByHandleFileInformation
	require(windows.GetFileInformationByHandle(h, &info) == nil && info.NumberOfLinks == 1 &&
		info.FileAttributes&(windows.FILE_ATTRIBUTE_REPARSE_POINT|windows.FILE_ATTRIBUTE_DIRECTORY|windows.FILE_ATTRIBUTE_OFFLINE) == 0, "PATH")
	data, err := io.ReadAll(io.LimitReader(f, limit+1))
	require(err == nil && len(data) > 0 && len(data) <= limit, "REJECTED")
	return data
}

func replace(name string, before, after []byte, master string, mask, pins int) {
	f, err := os.CreateTemp(".", ".entryleaf-*.tmp")
	require(err == nil, "IO")
	tmp := f.Name()
	moved := false
	defer func() {
		if !moved {
			_ = os.Remove(tmp)
		}
	}()
	defer f.Close()
	_, err = f.Write(after)
	require(err == nil && f.Sync() == nil && f.Close() == nil, "IO")
	staged := read(tmp)
	actual, marked := decodeTagged(master, staged)
	require(bytes.Equal(staged, after) && actual == mask && marked == pins, "REJECTED")
	require(bytes.Equal(read(name), before), "STALE")
	flags := uint32(windows.MOVEFILE_WRITE_THROUGH)
	if before != nil {
		flags |= windows.MOVEFILE_REPLACE_EXISTING
	}
	require(windows.MoveFileEx(windows.StringToUTF16Ptr(tmp), windows.StringToUTF16Ptr(name), flags) == nil, "IO")
	moved = true
}

func revision(data []byte) string {
	sum := sha256.Sum256(data)
	return hex.EncodeToString(sum[:])
}

// Both masks have already passed the uniqueness and range checks.
func checkChange(op string, current, target int) {
	added, removed := target&^current, current&^target
	switch op {
	case "save":
		require(removed == 0, "STALE")
	case "merge":
		// Only original CSV records may enter. A replaced record must
		// retain its exact site and username, even for a multi-row merge.
		incoming := make(map[identity]bool)
		for id, s := range samples {
			if added&(1<<id) != 0 {
				require(id >= 3 && id < len(catalog), "REJECTED")
				incoming[s.key()] = true
			}
		}
		for id, s := range samples {
			if removed&(1<<id) != 0 {
				require(incoming[s.key()], "REJECTED")
			}
		}
	case "edit":
		require(bits.OnesCount(uint(added)) == 1 && bits.OnesCount(uint(removed)) == 1, "REJECTED")
		require(bits.TrailingZeros(uint(added))%len(catalog) == bits.TrailingZeros(uint(removed))%len(catalog), "REJECTED")
	case "delete":
		require(added == 0 && bits.OnesCount(uint(removed)) == 1, "REJECTED")
	default:
		panic(failure("ARGS"))
	}
}

// An edit can rename exactly one identity. Merges can only replace
// passwords for the same site and username. A deletion forgets the tag.
func carryPins(op string, current, target, pins int) int {
	next := pins & target
	if pins&^target == 0 {
		return next
	}
	if op == "edit" {
		return next | (target &^ current)
	}
	if op == "merge" {
		for id, s := range samples {
			if (pins&^target)&(1<<id) == 0 {
				continue
			}
			for j, candidate := range samples {
				if target&(1<<j) != 0 && candidate.key() == s.key() {
					next |= 1 << j
				}
			}
		}
	}
	return next
}

func run(args []string) (response string) {
	defer func() {
		if e := recover(); e != nil {
			response = "ERR REJECTED"
			if status, ok := e.(failure); ok {
				response = "ERR " + string(status)
			}
		}
	}()
	require(len(args) == 2 || len(args) == 4 || len(args) == 5, "ARGS")
	op, label := args[0], args[1]
	require(label == "A" || label == "B", "ARGS")
	master := "PUBLIC-Entryleaf-demo-" + label
	var target int
	switch op {
	case "create", "open":
		require(len(args) == 2, "ARGS")
	case "save", "merge", "edit", "delete", "pin", "inspect", "restore", "backup":
		require(len(args) == 4 || (len(args) == 5 && (op == "restore" || op == "backup")), "ARGS")
		n, err := strconv.Atoi(args[2])
		require(err == nil && validMask(n) && strconv.Itoa(n) == args[2], "ARGS")
		target = n
		require(len(args[3]) == 64 || (op == "restore" && target == 0 && args[3] == "-"), "ARGS")
	default:
		panic(failure("ARGS"))
	}
	localDir()
	lock := acquire()
	defer windows.CloseHandle(lock)
	data := read(primary)
	mask, pins := 0, 0
	if op == "create" {
		require(data == nil, "EXISTS")
		require(read(backup) == nil, "RECOVERY")
		data = encode(master, 0)
		replace(primary, nil, data, master, 0, 0)
	} else {
		if data == nil {
			require(op == "restore" && args[3] == "-", "MISSING")
		} else {
			if op != "open" {
				require(revision(data) == args[3], "STALE")
			}
			mask, pins = decodeTagged(master, data)
		}
		switch op {
		case "pin":
			require(bits.OnesCount(uint(target)) == 1 && target&mask == target, "REJECTED")
			pins ^= target
			next := encodeTagged(master, mask, pins)
			replace(primary, data, next, master, mask, pins)
			data = next
		case "save", "merge", "edit", "delete":
			checkChange(op, mask, target)
			if mask != target {
				pins = carryPins(op, mask, target, pins)
				next := encodeTagged(master, target, pins)
				replace(primary, data, next, master, target, pins)
				data, mask = next, target
			}
		case "backup", "restore", "inspect":
			require(target == mask, "STALE")
			b := read(backup)
			if len(args) == 5 {
				require((b == nil && args[4] == "-") || (b != nil && args[4] == revision(b)), "STALE")
			}
			backupMask, backupPins := 0, 0
			if b != nil {
				backupMask, backupPins = decodeTagged(master, b)
			}
			if op == "backup" {
				if !bytes.Equal(b, data) {
					replace(backup, b, data, master, mask, pins)
				}
			} else {
				require(b != nil, "MISSING")
				if op == "restore" && !bytes.Equal(b, data) {
					replace(primary, data, b, master, backupMask, backupPins)
				}
				data, mask, pins = b, backupMask, backupPins
			}
		}
	}
	if pins != 0 {
		return fmt.Sprintf("OK %d %s %d", mask, revision(data), pins)
	}
	return fmt.Sprintf("OK %d %s", mask, revision(data))
}

func main() {
	response := run(os.Args[1:])
	fmt.Println(response)
	if response[:2] != "OK" {
		os.Exit(1)
	}
}
