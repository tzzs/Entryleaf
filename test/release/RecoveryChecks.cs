using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Entryleaf;

internal static partial class StorageChecks
{
    static readonly byte[] Rotated = "SYNTHETIC-rotated-after-recovery"u8.ToArray();
    const int AlreadyRestored = 25;
    static string Restored(string root) => Path.Combine(root, "restored");
    static string VaultFile(string directory) => Path.Combine(directory, "personal.vault");
    static string DrillRoot(string id) => Path.Combine(Path.GetTempPath(), "Entryleaf-recovery-" + id);

    static void CreateBackup(string root)
    {
        using var source = PersonalVault.Open(Primary(root), Master, false);
        Require(source.Rows.SequenceEqual(Rows), "source changed");
        source.Backup(Snapshot(root), Recovery, Master);
    }

    // Only the disposable runner exercises the real per-user location. The fixture survives
    // every installer step, including uninstall. Never open a pre-existing profile on creation.
    static void InstallerFixture(string scratch, string action, string id)
    {
        Require(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" &&
            Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted" &&
            Environment.GetEnvironmentVariable("RUNNER_OS") == "Windows" &&
            Guid.TryParseExact(id, "N", out _), "installer fixture requires a disposable Windows runner");
        string path = PersonalVault.DefaultDirectory;
        string backup = Path.Combine(path, $"installer-{id}.elbackup");
        if (action == "prepare")
        {
            Require(!Path.Exists(path), "installer profile is already in use");
            using var created = PersonalVault.Open(path, Master, true);
            created.Save(Rows);
            created.Backup(backup, Recovery, Master);
            return;
        }
        Require(action == "verify" && File.Exists(backup), "unknown installer fixture");
        LocalPath.Check(backup);
        using var opened = PersonalVault.Open(path, Master, false);
        using var restored = PersonalVault.Restore(Restored(scratch), backup, Recovery, Next);
        Require(opened.Rows.SequenceEqual(Rows) && restored.Rows.SequenceEqual(Rows), "installer changed a record");
        NoMarkers(scratch);
    }

    // Every phase runs in a new process. No arbitrary directory, user secret or profile is accepted.
    static int RecoveryWorker(string step, string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) return 2;
        string root = DrillRoot(id);
        LocalPath.Check(root);
        Require(ProcessHardening.IsDirectoryHardened(root), "unprotected test root");
        string target = step == "race" ? Path.Combine(root, "simultaneous") : Restored(root);
        if (step == "race")
        {
            PersonalVault.BeforeDirectory = () =>
            {
                // Both processes must have observed the final directory as absent.
                string name = Path.Combine(root, $"ready-{Environment.ProcessId}.sync");
                using (File.Open(name, FileMode.CreateNew)) { }
                Require(System.Threading.SpinWait.SpinUntil(
                    () => Directory.EnumerateFiles(root, "ready-*.sync").Count() == 2, 20000),
                    "both restores must reach the directory creation barrier");
            };
        }
        switch (step)
        {
            case "create":
                Seed(root);
                CreateBackup(root);
                break;
            case "restore":
            case "race":
                try
                {
                    using var restored = PersonalVault.Restore(target, Snapshot(root), Recovery, Next);
                    Require(restored.Rows.SequenceEqual(Rows), "restore fields");
                }
                catch (IOException) when (PersonalVault.Exists(target)) { return AlreadyRestored; }
                break;
            case "reopen":
            case "rotate":
            case "verify":
                Require(ProcessHardening.IsDirectoryHardened(target), "destination permissions");
                MustReject(() => PersonalVault.Open(target, Master, false).Dispose());
                MustReject(() => PersonalVault.Open(target, Recovery, false).Dispose());
                if (step == "verify") MustReject(() => PersonalVault.Open(target, Next, false).Dispose());
                using (var active = PersonalVault.Open(target, step == "verify" ? Rotated : Next, false))
                {
                    Require(active.Rows.SequenceEqual(Rows), "reopened fields");
                    if (step == "rotate") active.ChangeMaster(Next, Rotated);
                }
                break;
            default: return 2;
        }
        if (step != "race") NoMarkers(root);
        return 0;
    }

    static void CheckConcurrentRestore(string root, string id)
    {
        string folder = Path.Combine(root, "existing");
        var existing = Directory.CreateDirectory(folder);
        var before = existing.GetAccessControl().GetSecurityDescriptorBinaryForm();
        MustReject(() => ProcessHardening.CreateHardenedDirectory(folder));
        Require(before.SequenceEqual(existing.GetAccessControl().GetSecurityDescriptorBinaryForm()),
            "existing directory permissions were rewritten");
        using var first = StartWorker("recovery", "race", id);
        using var second = StartWorker("recovery", "race", id);
        var codes = new[] { FinishWorker(first), FinishWorker(second) };
        Require(Directory.EnumerateFiles(root, "ready-*.sync").Count() == 2 &&
            codes.Order().SequenceEqual([0, AlreadyRestored]), "expected exactly one successful restore");
        using var winner = PersonalVault.Open(Path.Combine(root, "simultaneous"), Next, false);
        Require(winner.Rows.SequenceEqual(Rows), "concurrent restore lost records");
        Console.WriteLine("PASS | existing ACL unchanged, both workers reached creation, exactly one restore committed");
    }

    static byte[] RestoreInputHashes(string root) =>
        [.. SHA256.HashData(File.ReadAllBytes(VaultFile(Primary(root)))), .. SHA256.HashData(File.ReadAllBytes(Snapshot(root)))];

    static void PrepareRestoreInterruption(string root)
    {
        CreateBackup(root);
        using var evidence = new FileStream(Path.Combine(root, "inputs.sha256"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        evidence.Write(RestoreInputHashes(root));
        evidence.Flush(true);
    }

    static void CheckRestoreInterrupted(string root, string phase)
    {
        var expected = File.ReadAllBytes(Path.Combine(root, "inputs.sha256"));
        Require(expected.SequenceEqual(RestoreInputHashes(root)), "interruption changed source or backup");
        var target = Restored(root);
        bool committed = phase == "restore-replaced";
        Require(ProcessHardening.IsDirectoryHardened(target), "interrupted restore left an unusable directory");
        Require(PersonalVault.Exists(target) == committed, "unexpected target after interruption");
        if (!committed)
        {
            using var retry = PersonalVault.Restore(target, Snapshot(root), Recovery, Next);
            Require(retry.Rows.SequenceEqual(Rows), "restore retry failed");
        }
        using var check = PersonalVault.Open(target, Next, false);
        Require(check.Rows.SequenceEqual(Rows), "recovery interrupted with partial records");
        using var source = PersonalVault.Open(Primary(root), Master, false);
        Require(source.Rows.SequenceEqual(Rows), "source records changed");
        Require(expected.SequenceEqual(RestoreInputHashes(root)), "retry changed source or backup");
        NoMarkers(root);
    }

    static void CheckFailedPreparation(string root)
    {
        var source = Primary(root);
        string target = Path.Combine(root, "retry");
        using var vault = PersonalVault.Open(source, Master, false);
        byte[] before = File.ReadAllBytes(VaultFile(source));
        try
        {
            PersonalVault.InterruptAt = "full-vault-memory";
            MustReject(() => PersonalVault.Restore(target, Snapshot(root), Recovery, Next).Dispose());
            Require(!PersonalVault.Exists(target), "session failure reported after restore was committed");
            MustReject(() => vault.Save([Rows[1], Rows[0]]));
            Require(vault.Rows.SequenceEqual(Rows) && before.SequenceEqual(File.ReadAllBytes(VaultFile(source))),
                "failed preparation changed source or active session");
        }
        finally { PersonalVault.InterruptAt = null; }
        using var retry = PersonalVault.Restore(target, Snapshot(root), Recovery, Next);
        Require(retry.Rows.SequenceEqual(Rows), "retry after preparation failure");
        Console.WriteLine("PASS | session preparation failure leaves restore retryable and old version intact");
    }

    static void RecoveryDrill()
    {
        string id = Guid.NewGuid().ToString("N");
        string root = DrillRoot(id);
        if (Path.Exists(root)) throw new IOException();
        var owned = Directory.CreateDirectory(root);
        LocalPath.Check(root);
        ProcessHardening.HardenDirectory(root);
        void Run(string step)
        {
            using var worker = StartWorker("recovery", step, id);
            Require(FinishWorker(worker) == 0, "recovery phase " + step);
            Console.WriteLine("PASS | fresh process " + step);
        }
        try
        {
            Run("create");
            string backup = Snapshot(root), source = VaultFile(Primary(root)), target = VaultFile(Restored(root));
            var original = File.ReadAllBytes(source);
            var snapshot = File.ReadAllBytes(backup);
            Run("restore");
            var first = File.ReadAllBytes(target);
            Run("reopen");
            Require(first.SequenceEqual(File.ReadAllBytes(target)), "reopen modified restored vault");
            Run("rotate");
            Run("verify");
            var final = File.ReadAllBytes(target);
            using (var duplicate = StartWorker("recovery", "restore", id))
                Require(FinishWorker(duplicate) == AlreadyRestored, "existing target accepted");
            Require(!first.SequenceEqual(final) && final.SequenceEqual(File.ReadAllBytes(target)), "changed target");
            CheckConcurrentRestore(root, id);
            Require(original.SequenceEqual(File.ReadAllBytes(source)) && snapshot.SequenceEqual(File.ReadAllBytes(backup)),
                "source or backup modified");
            NoMarkers(root);
            Console.WriteLine("PASS | all six fields of two records matched, no plaintext marker, backup and source unchanged");
            CheckFailedPreparation(root);
        }
        finally { owned.Delete(true); }
    }
}
