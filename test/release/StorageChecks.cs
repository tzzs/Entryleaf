using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Product = Entryleaf.WindowsBrowserSources.Product;

namespace Entryleaf;

// Only this test executable links the implementation of StorageCheckpoint.
internal sealed partial class PersonalVault
{
    internal static string? InterruptAt;
    internal static string? PowerMarker;
    internal const int Interrupted = 73;

    internal static void Interrupt()
    {
        if (PowerMarker != null)
        {
            using (var marker = new FileStream(PowerMarker, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                marker.Write("CHECKPOINT"u8);
                marker.Flush(true);
            }
            System.Threading.Thread.Sleep(TimeSpan.FromMinutes(4));
            using (var expired = new FileStream(PowerMarker + ".expired", FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                expired.Write("EXPIRED"u8);
                expired.Flush(true);
            }
            Environment.Exit(74); // No power interruption occurred. Never count this as a pass.
        }
        Environment.Exit(Interrupted);
    }

    static partial void StorageCheckpoint(string phase)
    {
        if (InterruptAt == phase) Interrupt();
        if (InterruptAt == "full-" + phase)
            throw new IOException("SIMULATED_DISK_FULL", unchecked((int)0x80070070));
    }
}

internal static partial class StorageChecks
{
    sealed class CheckFailed(string check) : Exception(check);
    static readonly byte[] Master = "SYNTHETIC-source-passphrase"u8.ToArray();
    static readonly byte[] Recovery = "SYNTHETIC-portable-passphrase"u8.ToArray();
    static readonly byte[] Next = "SYNTHETIC-destination-passphrase"u8.ToArray();
    static readonly BrowserCredential[] Rows = [
        new("Garden", "https://garden.example/sign-in", "synthetic-user", "SYNTHETIC-chrome-value",
            "第一行\r\n第二行🌱", Product.Chrome),
        new("", "https://atlas.example/", "", "SYNTHETIC-edge-value", "", Product.Edge)
    ];

    static void Require(bool condition, string check)
    {
        if (!condition) throw new CheckFailed(check);
    }

    static void MustReject(Action test)
    {
        try { test(); }
        catch (IOException) { return; }
        throw new CheckFailed("unexpected success");
    }

    static void NoMarkers(string directory)
    {
        foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            LocalPath.Check(file);
            var bytes = File.ReadAllBytes(file);
            foreach (var text in new[] { "SYNTHETIC-", "synthetic-user", "garden.example", "第二行" })
                Require(bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) < 0 &&
                    bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(text)) < 0, "plaintext marker");
        }
    }

    static string Primary(string root) => Path.Combine(root, "store");
    static string Snapshot(string root) => Path.Combine(root, "synthetic.elbackup");

    static void Seed(string root)
    {
        using var vault = PersonalVault.Open(Primary(root), Master, true);
        vault.Save(Rows);
    }

    // Each operation is a separate process. Exit before finally blocks can remove staging files.
    static int Child(string phase, string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) return 2;
        string root = Path.Combine(Path.GetTempPath(), "Entryleaf-power-" + id);
        LocalPath.Check(root);
        using var vault = PersonalVault.Open(Primary(root), Master, false);
        Require(vault.Rows.SequenceEqual(Rows), "seed mismatch");
        if (phase.StartsWith("restore-", StringComparison.Ordinal))
        {
            PersonalVault.InterruptAt = "vault-" + phase["restore-".Length..];
            PersonalVault.Restore(Restored(root), Snapshot(root), Recovery, Next).Dispose();
            return 3;
        }
        PersonalVault.InterruptAt = phase.Replace("rotate-", "vault-", StringComparison.Ordinal);
        switch (phase)
        {
            case "rotate-write" or "rotate-flushed" or "rotate-replaced":
                vault.ChangeMaster(Master, Next);
                break;
            case "vault-write" or "vault-flushed" or "vault-replaced":
                vault.Save([Rows[1]]);
                break;
            case "backup-write" or "backup-flushed" or "backup-stored":
                vault.Backup(Snapshot(root), Recovery, Master);
                break;
            case "transfer":
                using (var request = new BrowserTransfer(Primary(root), Product.Chrome, 0))
                {
                    File.WriteAllText(request.Destination, "SYNTHETIC-interrupted");
                    PersonalVault.Interrupt();
                }
                break;
            default: return 2;
        }
        return 3;
    }

    static Process StartWorker(string mode, string phase, string id)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(StorageChecks).Assembly.Location);
        start.ArgumentList.Add(mode);
        start.ArgumentList.Add(phase);
        start.ArgumentList.Add(id);
        return Process.Start(start) ?? throw new IOException();
    }

    static int FinishWorker(Process child)
    {
        if (!child.WaitForExit(60_000)) { child.Kill(); child.WaitForExit(); throw new TimeoutException(); }
        return child.ExitCode;
    }

    static void Crash(string phase)
    {
        string id = Guid.NewGuid().ToString("N");
        string root = Path.Combine(Path.GetTempPath(), "Entryleaf-power-" + id);
        if (Path.Exists(root)) throw new IOException();
        var owned = Directory.CreateDirectory(root);
        LocalPath.Check(root);
        try
        {
            Seed(root);
            bool recovering = phase.StartsWith("restore-", StringComparison.Ordinal);
            if (recovering) CreateBackup(root);
            var source = recovering ? File.ReadAllBytes(VaultFile(Primary(root))) : null;
            var backup = recovering ? File.ReadAllBytes(Snapshot(root)) : null;
            using var child = StartWorker("interrupt", phase, id);
            Require(FinishWorker(child) == PersonalVault.Interrupted, "checkpoint not reached");
            if (recovering)
            {
                CheckRestoreInterrupted(root, phase);
                Require(source!.SequenceEqual(File.ReadAllBytes(VaultFile(Primary(root)))) &&
                    backup!.SequenceEqual(File.ReadAllBytes(Snapshot(root))), "interruption changed source or backup");
            }
            else CheckInterrupted(root, phase);
            Console.WriteLine($"PASS | process interrupted at {phase}");
        }
        finally { owned.Delete(true); }
    }

    static void CheckInterrupted(string root, string phase)
    {
        if (phase == "transfer")
        {
            Require(Directory.EnumerateFiles(root, "*.csv", SearchOption.AllDirectories).Count() == 1, "no pending export");
            Require(BrowserTransfer.Recover(Primary(root)), "recovery incomplete");
            Require(!Directory.EnumerateFiles(root, "*.csv", SearchOption.AllDirectories).Any(), "stale export");
        }
        bool rotated = phase == "rotate-replaced";
        if (phase.StartsWith("rotate-", StringComparison.Ordinal))
            MustReject(() => PersonalVault.Open(Primary(root), rotated ? Master : Next, false).Dispose());
        using var reopened = PersonalVault.Open(Primary(root), rotated ? Next : Master, false);
        Require(reopened.Rows.SequenceEqual(phase == "vault-replaced" ? [Rows[1]] : Rows), "wrong version after exit");
        Require(File.Exists(Snapshot(root)) == (phase == "backup-stored"), "partial backup promoted");
        if (phase == "backup-stored")
        {
            using var restored = PersonalVault.Restore(Path.Combine(root, "restored"), Snapshot(root), Recovery, Next);
            Require(restored.Rows.SequenceEqual(Rows), "backup after exit");
        }
        NoMarkers(root);
    }

    // Only the isolated guest can hold a test process for an externally controlled power cut.
    // This test has no shutdown or reboot capability. The coordinator checks the boot identity.
    static int PowerTest(string mode, string phase, string id)
    {
        var media = new DriveInfo(Path.GetPathRoot(typeof(StorageChecks).Assembly.Location)!);
        Require(Environment.MachineName == "ENTRYLEAF-QA" && media.DriveType == DriveType.CDRom &&
            media.VolumeLabel == "ENTRYLEAF_QA" && Guid.TryParseExact(id, "N", out _) &&
            Phases.Contains(phase), "requires isolated guest and test media");
        var root = Path.Combine(Path.GetTempPath(), "Entryleaf-power-" + id);
        if (mode == "hold")
        {
            Require(!Path.Exists(root), "test directory collision");
            Directory.CreateDirectory(root);
            LocalPath.Check(root);
            Seed(root);
            if (phase.StartsWith("restore-", StringComparison.Ordinal)) CreateBackup(root);
            PersonalVault.PowerMarker = Path.Combine(root, "ready");
            return Child(phase, id);
        }
        if (mode != "verify") return 2;
        LocalPath.Check(root);
        string marker = Path.Combine(root, "ready");
        Require(File.ReadAllText(marker) == "CHECKPOINT" && !Path.Exists(marker + ".expired"), "missing or expired checkpoint");
        if (phase.StartsWith("restore-", StringComparison.Ordinal)) CheckRestoreInterrupted(root, phase);
        else CheckInterrupted(root, phase);
        Console.WriteLine($"PASS | power interrupted at {phase}");
        return 0;
    }

    static readonly string[] Phases = ["restore-directory", "restore-write", "restore-flushed", "restore-replaced",
        "vault-write", "vault-flushed", "vault-replaced",
        "rotate-write", "rotate-flushed", "rotate-replaced",
        "backup-write", "backup-flushed", "backup-stored", "transfer"];

    static void FailedWrites(string root)
    {
        Seed(root);
        var path = Path.Combine(Primary(root), "personal.vault");
        byte[] before = File.ReadAllBytes(path);
        using var vault = PersonalVault.Open(Primary(root), Master, false);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try { MustReject(() => vault.Save([])); }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
        Require(File.ReadAllBytes(path).SequenceEqual(before), "read-only file changed");
        try
        {
            PersonalVault.InterruptAt = "full-vault-write";
            MustReject(() => vault.Save([]));
            MustReject(() => vault.ChangeMaster(Master, Next));
            PersonalVault.InterruptAt = "full-backup-write";
            MustReject(() => vault.Backup(Snapshot(root), Recovery, Master));
        }
        finally { PersonalVault.InterruptAt = null; }
        using var reopened = PersonalVault.Open(Primary(root), Master, false);
        Require(vault.Rows.SequenceEqual(Rows) && reopened.Rows.SequenceEqual(Rows) &&
            File.ReadAllBytes(path).SequenceEqual(before) && !File.Exists(Snapshot(root)) &&
            !Directory.EnumerateFiles(root, "*.tmp", SearchOption.AllDirectories).Any(), "failed write changed data");
        NoMarkers(root);
        Console.WriteLine("PASS | read-only file and simulated storage exhaustion");
    }

    static void ChangedPermissions(string root)
    {
        var directory = new DirectoryInfo(Primary(root));
        string path = Path.Combine(directory.FullName, "personal.vault");
        byte[] before = File.ReadAllBytes(path);
        using var vault = PersonalVault.Open(directory.FullName, Master, false);
        var permissions = directory.GetAccessControl();
        permissions.SetAccessRuleProtection(isProtected: false, preserveInheritance: true);
        directory.SetAccessControl(permissions);
        Require(!ProcessHardening.IsDirectoryHardened(directory.FullName), "permission setup");
        MustReject(() => vault.Save([]));
        MustReject(() => vault.Backup(Snapshot(root), Recovery, Master));
        MustReject(() => PersonalVault.Open(directory.FullName, Master, false).Dispose());
        MustReject(() => new BrowserTransfer(directory.FullName, Product.Edge, 0).Dispose());
        Require(before.SequenceEqual(File.ReadAllBytes(path)) && !File.Exists(Snapshot(root)) &&
            !Directory.EnumerateDirectories(directory.FullName, "transfer-*").Any(), "changed ACL allowed writes");
        ProcessHardening.HardenDirectory(directory.FullName);
        using var reopened = PersonalVault.Open(directory.FullName, Master, false);
        Require(reopened.Rows.SequenceEqual(Rows), "permission recovery");
        Console.WriteLine("PASS | changed permissions prevent unlock, save, export and handoff");
    }

    static int Main(string[] args)
    {
        try
        {
            if (args is ["interrupt", var phase, var id]) return Child(phase, id);
            if (args is ["recovery", var recoveryStep, var token]) return RecoveryWorker(recoveryStep, token);
            if (args is ["power", var mode, var stepName, var runId]) return PowerTest(mode, stepName, runId);
            if (args is ["capacity", var drive]) { CheckCapacity(drive); return 0; }
            var owned = Directory.CreateTempSubdirectory("Entryleaf-release-");
            LocalPath.Check(owned.FullName);
            try
            {
                switch (args)
                {
                    case ["drill"]:
                        RecoveryDrill();
                        break;
                    case ["faults"]:
                        FailedWrites(owned.FullName);
                        ChangedPermissions(owned.FullName);
                        foreach (var step in Phases) Crash(step);
                        break;
                    case ["installer-fixture", var action, var fixture]:
                        InstallerFixture(owned.FullName, action, fixture);
                        break;
                    case ["create", var output]: Export(owned.FullName, output); break;
                    case ["read-local", var input]: Restore(owned.FullName, input, false); break;
                    case ["read-foreign", var other]: Restore(owned.FullName, other, true); break;
                    default: return 2;
                }
                return 0;
            }
            finally { owned.Delete(true); }
        }
        catch (CheckFailed failure)
        {
            Console.Error.WriteLine($"FAIL | {failure.Message}");
            return 1;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"FAIL | {e.GetType().Name} | {e.TargetSite?.Name} | {e.HResult:X8}");
            return 1;
        }
    }
}
