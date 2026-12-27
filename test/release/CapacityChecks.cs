using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Entryleaf;

internal static partial class StorageChecks
{
    const int MiB = 1024 * 1024;

    static void ExpectDiskFull(Action write)
    {
        try { write(); }
        catch (IOException e) when ((e.HResult & 0xffff) is 39 or 112) { return; }
        throw new CheckFailed("Windows did not report disk full");
    }

    // The driver creates an empty, bounded file-backed volume on a disposable Windows guest.
    // Do not accept arbitrary paths or use the system volume, even when testing the guard itself.
    static void CheckCapacity(string drive)
    {
        var media = new DriveInfo(Path.GetPathRoot(typeof(StorageChecks).Assembly.Location)!);
        bool offlineGuest = Environment.MachineName == "ENTRYLEAF-QA" &&
            media.DriveType == DriveType.CDRom && media.VolumeLabel == "ENTRYLEAF_QA";
        bool hosted = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" &&
            Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted";
        Require((hosted || offlineGuest) &&
            drive.Length == 3 && char.IsAsciiLetter(drive[0]) && drive[1..] == ":\\" &&
            !drive.Equals(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase),
            "requires disposable test volume");
        var volume = new DriveInfo(drive);
        Require(volume.DriveType == DriveType.Fixed && volume.DriveFormat == "NTFS" &&
            volume.VolumeLabel == "EntryleafQA" && volume.TotalSize is > 32 * MiB and <= 96 * MiB &&
            volume.AvailableFreeSpace > 16 * MiB, "unexpected test drive");
        string root = Path.Combine(drive, "entryleaf-" + Guid.NewGuid().ToString("N"));
        Require(!Path.Exists(root), "directory collision");
        var owned = Directory.CreateDirectory(root);
        LocalPath.Check(root);
        try
        {
            using var store = PersonalVault.Open(Primary(root), Master, true);
            var note = new string('a', 16_000);
            var entries = Enumerable.Range(0, 240)
                .Select(i => Rows[0] with { Username = "synthetic-user-" + i, Note = note }).ToArray();
            var updated = entries.Reverse().ToArray();
            store.Save(entries);
            string original = Path.Combine(Primary(root), "personal.vault");
            byte[] before = File.ReadAllBytes(original);
            Require(before.Length > 3 * MiB, "sample is too small");
            string snapshot = Path.Combine(root, "restore-source.elbackup");
            string target = Path.Combine(root, "full-restore");
            store.Backup(snapshot, Recovery, Master);
            byte[] backup = File.ReadAllBytes(snapshot);
            using (var filler = new FileStream(Path.Combine(root, "filler.tmp"), FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose))
            {
                byte[] block = RandomNumberGenerator.GetBytes(64 * 1024);
                while (volume.AvailableFreeSpace > 2 * MiB && filler.Length < 96 * MiB)
                    filler.Write(block);
                filler.Flush(true);
                Require(volume.AvailableFreeSpace is > 0 and <= 2 * MiB, "capacity not reached");
                ExpectDiskFull(() => store.Save(updated));
                ExpectDiskFull(() => store.ChangeMaster(Master, Next));
                ExpectDiskFull(() => store.Backup(Snapshot(root), Recovery, Master));
                ExpectDiskFull(() => PersonalVault.Restore(target, snapshot, Recovery, Next).Dispose());
                Require(!PersonalVault.Exists(target) && File.ReadAllBytes(snapshot).SequenceEqual(backup) &&
                    (!Directory.Exists(target) || !Directory.EnumerateFiles(target, "*.tmp").Any()),
                    "partial recovery on full disk");
                Require(store.Rows.SequenceEqual(entries) && File.ReadAllBytes(original).SequenceEqual(before) &&
                    !File.Exists(Snapshot(root)) && !Directory.EnumerateFiles(Primary(root), "*.tmp").Any() &&
                    !Directory.EnumerateFiles(root, "*.elbackup.tmp").Any(), "partial write on full disk");
            }
            using (var recovered = PersonalVault.Restore(target, snapshot, Recovery, Next))
                Require(recovered.Rows.SequenceEqual(entries), "restore retry after full disk");
            Console.WriteLine("PASS | actual disk full during restore, snapshot unchanged, retry verified");
            using var retry = PersonalVault.Open(Primary(root), Master, false);
            Require(retry.Rows.SequenceEqual(entries), "old data unavailable");
            retry.Save(updated);
            retry.Backup(Snapshot(root), Recovery, Master);
            using var restored = PersonalVault.Restore(Path.Combine(root, "restored"), Snapshot(root), Recovery, Next);
            Require(restored.Rows.SequenceEqual(updated), "recovery after space released");
            NoMarkers(root);
            Console.WriteLine("PASS | real Windows disk-full errors, old version intact and new save restored");
        }
        finally { owned.Delete(true); }
    }
}
