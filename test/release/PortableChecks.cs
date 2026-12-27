using System;
using System.IO;
using System.Linq;

namespace Entryleaf;

internal static partial class StorageChecks
{
    // Only generated, bounded synthetic fixtures can cross the runner boundary.
    static string TransferFile(string directory) => Path.Combine(directory, "synthetic.dpapi");

    static void Export(string root, string output)
    {
        output = Path.GetFullPath(output);
        if (Path.Exists(output)) throw new IOException();
        LocalPath.Check(Path.GetDirectoryName(output)!);
        Directory.CreateDirectory(output);
        LocalPath.Check(output);
        Seed(root);
        using var vault = PersonalVault.Open(Primary(root), Master, false);
        Require(vault.Rows.SequenceEqual(Rows), "source readback failed");
        vault.Backup(Snapshot(output), Recovery, Master);
        File.Copy(Path.Combine(Primary(root), "personal.vault"), TransferFile(output));
        NoMarkers(output);
        Console.WriteLine("PASS | generated synthetic DPAPI and portable samples");
    }

    static void Restore(string root, string input, bool foreign)
    {
        input = Path.GetFullPath(input);
        foreach (var path in new[] { Snapshot(input), TransferFile(input) })
        {
            LocalPath.Check(path);
            Require(new FileInfo(path).Length is > 32 and < 4096, "unexpected fixture size");
        }
        string copy = Path.Combine(root, "copied");
        Directory.CreateDirectory(copy);
        ProcessHardening.HardenDirectory(copy);
        string local = Path.Combine(copy, "personal.vault");
        // File.Copy also copies the read-only attribute of fixtures staged from optical media.
        // Create a private scratch file with normal attributes. Never change the source.
        using (var source = File.OpenRead(TransferFile(input)))
        using (var scratch = new FileStream(local, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            source.CopyTo(scratch);
        byte[] before = File.ReadAllBytes(local);
        if (foreign)
        {
            // A general DPAPI failure on the destination must not count as isolation.
            Seed(root);
            using var control = PersonalVault.Open(Primary(root), Master, false);
            Require(control.Rows.SequenceEqual(Rows), "destination DPAPI control");
            MustReject(() => PersonalVault.Open(copy, Master, false).Dispose());
            Console.WriteLine("PASS | source DPAPI file rejected on independent runner");
        }
        else
        {
            using var origin = PersonalVault.Open(copy, Master, false);
            Require(origin.Rows.SequenceEqual(Rows), "local DPAPI round trip");
            Console.WriteLine("PASS | local DPAPI positive control");
        }
        MustReject(() => PersonalVault.Restore(copy, Snapshot(input), Recovery, Next).Dispose());
        Require(before.SequenceEqual(File.ReadAllBytes(local)), "destination overwritten");
        string fresh = Path.Combine(root, "restored");
        MustReject(() => PersonalVault.Restore(fresh, Snapshot(input), Master, Next).Dispose());
        Require(!Directory.Exists(fresh), "wrong key left a directory");
        var damaged = File.ReadAllBytes(Snapshot(input));
        damaged[^1] ^= 1;
        string invalid = Path.Combine(root, "damaged.elbackup");
        File.WriteAllBytes(invalid, damaged);
        MustReject(() => PersonalVault.Restore(fresh, invalid, Recovery, Next).Dispose());
        Require(!Directory.Exists(fresh) && before.SequenceEqual(File.ReadAllBytes(local)),
            "damaged backup changed local state");
        Console.WriteLine("PASS | wrong key, damaged backup and existing destination rejected");
        using (var restored = PersonalVault.Restore(fresh, Snapshot(input), Recovery, Next))
            Require(restored.Rows.SequenceEqual(Rows) && ProcessHardening.IsDirectoryHardened(fresh), "restored fields");
        MustReject(() => PersonalVault.Open(fresh, Master, false).Dispose());
        using var check = PersonalVault.Open(fresh, Next, false);
        Require(check.Rows.SequenceEqual(Rows), "second open");
        NoMarkers(root);
        Console.WriteLine("PASS | encrypted recovery, new master, all fields and ACLs");
    }
}
