using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Product = Entryleaf.WindowsBrowserSources.Product;

namespace Entryleaf;

internal sealed partial class PersonalVault
{
    internal BrowserCredential[] ReadForTest(CredentialBuffers buffers)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            return ReadRows(sealedRows, buffers);
        }
    }
}

internal static class PersonalVaultChecks
{
    // The storage suite needs a Windows user profile for DPAPI, but no WPF desktop.
    internal static int RunIsolated()
    {
        try
        {
            var root = Directory.CreateTempSubdirectory("Entryleaf-check-");
            LocalPath.Check(root.FullName);
            try
            {
                Run(root.FullName);
                CheckDemoIsolation(root.FullName);
            }
            finally { root.Delete(recursive: true); }
            Console.WriteLine("PASS | Personal vault storage, ACLs, tamper rejection, concurrent saves, encrypted recovery and transfer cleanup");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"FAIL | Personal vault | {error.GetType().Name} | {error.Message}");
            return 1;
        }
    }

    static void Check(bool ok, string step)
    {
        if (!ok) throw new InvalidOperationException(step);
    }

    static void CheckDemoIsolation(string root)
    {
        string profile = Path.Combine(root, "user");
        string local = Path.Combine(profile, "local");
        string current = Path.Combine(local, "Entryleaf-Demo");
        string anotherUser = Path.Combine(root, "user2", "app");
        string shared = Path.Combine(root, "Program Files", "Entryleaf");
        string install = Path.Combine(local, "Programs", "Entryleaf");
        Directory.CreateDirectory(Path.Combine(shared, "demo-data"));
        Directory.CreateDirectory(Path.Combine(anotherUser, "demo-data"));
        Check(DemoStorage.UserDirectory(shared, local, profile) == current, "shared app must use per-user demo data");
        Check(DemoStorage.UserDirectory(anotherUser, local, profile) == current, "profile prefix is not the same user");
        Check(DemoStorage.UserDirectory(install, local, profile) == current, "new user install");
        Check(DemoStorage.UserDirectory(shared, "", profile) == null, "missing user data must not use working directory");
        string legacy = Directory.CreateDirectory(Path.Combine(install, "demo-data")).FullName;
        Check(DemoStorage.UserDirectory(install, local, profile) == legacy, "preserve pre-existing user demo");
        Check(!Directory.Exists(Path.Combine(local, "Entryleaf")), "demo paths must not create a personal store");
        var flow = Guid.NewGuid();
        Check(new DemoStorage(flow).DataDirectory == Path.Combine(AppContext.BaseDirectory, $"flow-{flow:N}"),
            "test flow must stay separate");
    }

    static T Reject<T>(Action operation, string step) where T : Exception
    {
        try { operation(); }
        catch (T error) { return error; }
        throw new InvalidOperationException(step);
    }

    internal static void Run(string emptyTestDirectory)
    {
        using var snapshotBuffers = new CredentialBuffers();
        Check(!PersonalVault.Exists(emptyTestDirectory) && (!Directory.Exists(emptyTestDirectory) ||
            !Directory.EnumerateFileSystemEntries(emptyTestDirectory).Any()), "isolated test directory");
        string directory = Path.Combine(emptyTestDirectory, "store");
        string path = Path.Combine(directory, "personal.vault");
        const string phrase = "SYNTHETIC-测试口令-🔑";
        PersonalVault Open(bool create = false, string key = phrase)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(key);
            try { return PersonalVault.Open(directory, bytes, create); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }

        Check(!PersonalVault.Exists(directory) && !Directory.Exists(directory), "probe has no side effects");
        Reject<IOException>(() => PersonalVault.Exists(directory + ":stream"), "alternate data stream");
        Reject<IOException>(() => Open(true, new string('a', 11)).Dispose(), "short passphrase");
        Reject<IOException>(() => Open(true, new string('b', 1025)).Dispose(), "long passphrase");
        Reject<IOException>(() => Open().Dispose(), "missing vault");
        string inherited = Directory.CreateDirectory(Path.Combine(emptyTestDirectory, "inherited")).FullName;
        Reject<IOException>(() => PersonalVault.Open(inherited, Encoding.UTF8.GetBytes(phrase), true).Dispose(),
            "existing unprotected directory rejected");
        Reject<IOException>(() => new BrowserTransfer(inherited, Product.Edge, 0).Dispose(),
            "no export into unprotected directory");
        Check(!Directory.EnumerateFileSystemEntries(inherited).Any() &&
            !ProcessHardening.IsDirectoryHardened(inherited), "no files or permission changes on refusal");
        using var first = Open(create: true);
        CheckReview(emptyTestDirectory);
        CheckTransferRecovery(emptyTestDirectory);
        Check(first.ReadForTest(snapshotBuffers).Length == 0 && PersonalVault.Exists(directory), "create empty vault");
        Check(ProcessHardening.IsDirectoryHardened(directory), "vault directory NTFS ACL restricted");
        using (var empty = Open()) Check(empty.ReadForTest(snapshotBuffers).Length == 0, "reopen empty vault");

        BrowserCredential chrome = new("花园🌱", "https://garden.example/login", "测试者甲", "SYNTHETIC-密碼-🍃",
            "一行,\"引号\"\r\n二行", Product.Chrome);
        BrowserCredential edge = new("", "https://garden.example/", "", "SYNTHETIC-EDGE-VALUE", "", Product.Edge);
        BrowserCredential[] expected = [chrome, edge];
        var input = expected.ToArray();
        first.Save(input);
        input[0] = edge;
        first.ReadForTest(snapshotBuffers)[1] = chrome;
        Check(first.ReadForTest(snapshotBuffers).SequenceEqual(expected), "snapshot isolation");
        Check(first.Count == 2 && first.Listings.Length == 2 && first.Search("测试者甲").Single().Index == 0,
            "metadata listings and sealed username search");
        first.Listings[0] = first.Listings[1];
        Check(first.Search("").SequenceEqual(first.Listings) && first.Listings[0].Index == 0 &&
            first.Search("GARDEN").Select(x => x.Index).SequenceEqual([0, 1]) &&
            first.Search("花园🌱").Single().Index == 0, "independent snapshots and original search indices");
        Check(first.Search("login").Length == 0 && first.Search("SYNTHETIC").Length == 0 &&
            first.Search("备注").Length == 0, "search excludes URL paths, passwords and notes");
        using (var revealed = first.Reveal(0))
        using (var secondDisplay = first.Reveal(1))
        {
            var backing = revealed.Buffer;
            Check(revealed.Span.SequenceEqual($"用户名    {chrome.Username.Span}\n密码    {chrome.Password.Span}\n备注    {chrome.Note.Span}") &&
                secondDisplay.Span.SequenceEqual($"用户名    {edge.Username.Span}\n密码    {edge.Password.Span}"),
                "locked display including Unicode and empty notes");
            revealed.Dispose();
            Check(!backing.AsSpan().ContainsAnyExcept('\0') && secondDisplay.Span.Contains(edge.Password.Span, StringComparison.Ordinal),
                "wipe only the hidden display");
            Reject<ObjectDisposedException>(() => _ = revealed.Buffer, "cannot reuse concealed text");
        }
        byte[] original = File.ReadAllBytes(path);
        CheckBackups(emptyTestDirectory, first, expected, Encoding.UTF8.GetBytes(phrase));
        CheckChangeMaster(emptyTestDirectory, expected);
        foreach (string text in new[] { phrase, chrome.Url, chrome.Username.Span.ToString(), chrome.Password.Span.ToString(),
            chrome.Note.Span.ToString(), edge.Password.Span.ToString() })
            Check(original.AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) < 0 &&
                original.AsSpan().IndexOf(Encoding.Unicode.GetBytes(text)) < 0, "no plaintext fields");
        Reject<IOException>(() => Open(create: true).Dispose(), "create refuses overwrite");
        Reject<IOException>(() => Open(false, phrase + "x").Dispose(), "wrong passphrase");
        Reject<IOException>(() => first.Save([edge, chrome with { Password = "" }]), "invalid batch");
        Reject<IOException>(() => first.Save([chrome, chrome with { Url = edge.Url }]), "duplicate identity");
        Reject<IOException>(() => first.Save(Enumerable.Range(0, 10_001)
            .Select(i => edge with { Username = i.ToString() }).ToArray()), "row limit");
        string note = new('x', 16_384);
        Reject<IOException>(() => first.Save(Enumerable.Range(0, 513)
            .Select(i => edge with { Username = i.ToString(), Note = note }).ToArray()), "byte limit");
        using (var reader = File.OpenRead(path))
        {
            var blocked = Reject<IOException>(() => first.Save([]), "replacement blocked by another reader");
            Check(blocked.InnerException == null && !blocked.Message.Contains(directory), "no path in storage errors");
        }
        Check(first.ReadForTest(snapshotBuffers).SequenceEqual(expected) && File.ReadAllBytes(path).SequenceEqual(original),
            "rejected operations preserve previous data");

        using var second = Open();
        Check(second.ReadForTest(snapshotBuffers).SequenceEqual(expected), "unicode round trip");
        static bool TrySave(PersonalVault vault, BrowserCredential entry)
        {
            try { vault.Save([entry]); return true; }
            catch (PersonalVaultChangedException) { return false; }
        }
        var won = Task.WhenAll(Task.Run(() => TrySave(first, chrome)), Task.Run(() => TrySave(second, edge)))
            .GetAwaiter().GetResult();
        Check(won[0] != won[1], "one writer commits per version");
        var winner = won[0] ? first : second;
        var stale = won[0] ? second : first;
        var persisted = won[0] ? chrome : edge;
        Reject<PersonalVaultChangedException>(() => stale.Save([]), "stale writer cannot retry blindly");
        Reject<PersonalVaultChangedException>(() => stale.Backup(Path.Combine(directory, "old.elbackup"),
            "SYNTHETIC-recovery-1"u8.ToArray(), Encoding.UTF8.GetBytes(phrase)), "stale snapshot cannot be backed up");
        Check(winner.ReadForTest(snapshotBuffers).Single() == persisted && stale.ReadForTest(snapshotBuffers).SequenceEqual(expected), "independent sessions");
        winner.Dispose();
        Reject<ObjectDisposedException>(() => _ = winner.ReadForTest(snapshotBuffers), "closed session cannot read");
        Reject<ObjectDisposedException>(() => _ = winner.Listings, "closed session cannot list");
        Reject<ObjectDisposedException>(() => winner.Search("garden"), "closed session cannot search");
        Reject<ObjectDisposedException>(() => _ = winner.Reveal(0), "closed session cannot reveal");
        Reject<ObjectDisposedException>(() => winner.Save([]), "closed session cannot write");
        Reject<ObjectDisposedException>(() => winner.Backup("", [], []), "closed session cannot export");

        using var observer = Open();
        Check(observer.ReadForTest(snapshotBuffers).Single() == persisted, "winning version survives reopen");
        byte[] valid = File.ReadAllBytes(path);
        byte[] altered = valid.ToArray();
        altered[^1] ^= 1;
        File.WriteAllBytes(path, altered);
        Reject<IOException>(() => Open().Dispose(), "modified ciphertext");
        Reject<IOException>(() => Open(create: true).Dispose(), "damaged vault cannot be recreated");
        Reject<PersonalVaultChangedException>(() => observer.Save([]), "modified vault cannot be overwritten");
        Check(File.ReadAllBytes(path).SequenceEqual(altered) && observer.ReadForTest(snapshotBuffers).Single() == persisted,
            "modified file and open snapshot preserved");
        File.WriteAllBytes(path, valid[..^1]);
        Reject<IOException>(() => Open().Dispose(), "truncated vault");
        File.WriteAllBytes(path, valid);
        using var restored = Open();
        Check(restored.ReadForTest(snapshotBuffers).Single() == persisted, "unaltered ciphertext still opens");
        for (int i = 0; i < 12; i++)
        {
            var next = new[] { chrome with { Note = "synthetic revision " + i } };
            restored.Save(next);
            Check(restored.ReadForTest(snapshotBuffers).SequenceEqual(next), "successive revisions committed");
        }
        using (var last = Open()) Check(last.ReadForTest(snapshotBuffers).SequenceEqual(restored.ReadForTest(snapshotBuffers)), "latest revision survives rapid saves");
        var longest = edge with { Username = new string('界', Csv.MaxField - 3) + "🌱A" };
        restored.Save([longest, chrome, edge]);
        Check(restored.Search("界🌱a").Single().Index == 0 && restored.Search("测试者甲").Single().Index == 1 &&
            restored.ReadForTest(snapshotBuffers).SequenceEqual([longest, chrome, edge]), "mixed field sizes reuse only the decoded portion");
        restored.Save([]);
        using var cleared = Open();
        Check(cleared.ReadForTest(snapshotBuffers).Length == 0 && cleared.Search("garden").Length == 0 &&
            !Directory.EnumerateFiles(directory, "*.tmp").Any(), "clear and clean up");
    }

    static void CheckReview(string root)
    {
        using var snapshotBuffers = new CredentialBuffers();
        using (var keys = new SessionKeys())
        {
            Span<byte> session = keys.MemoryKey, derived = keys.Entropy;
            session.Fill(1);
            derived.Fill(2);
            Check(session.Length == 32 && derived.Length == 32 && session[0] == 1, "independent key slots");
            keys.Dispose();
            Check(!session.ContainsAnyExcept((byte)0) && !derived.ContainsAnyExcept((byte)0), "wipe before unlock");
            Reject<ObjectDisposedException>(() => _ = keys.MemoryKey.Length, "closed key page");
        }

        string folder = Path.Combine(root, "review");
        using var vault = PersonalVault.Open(folder, "SYNTHETIC-review-session"u8.ToArray(), true);
        vault.Save([new("", "https://one.example/", "alias", "old", "", Product.Edge)]);
        const string rows = "url,username,password,note\r\n" +
            "https://one.example/,alias,new,changed\r\n" +
            "https://two.example/,second,\"quoted\"\"value\",note\r\n";
        byte[] bad = "url,username,password\r\nx,y,\"incomplete"u8.ToArray();
        Reject<InvalidDataException>(() => vault.PreviewImport(bad, Product.Chrome), "malformed preview");
        Check(!bad.AsSpan().ContainsAnyExcept((byte)0), "malformed input cleared");
        var input = Encoding.UTF8.GetBytes(rows);
        var plan = vault.PreviewImport(input, Product.Chrome);
        using var username = plan.ConflictUsername(0);
        Check(!input.AsSpan().ContainsAnyExcept((byte)0) && plan.Added.Length == 1 && plan.Conflicts.Length == 1 &&
            username.Span.SequenceEqual("冲突 1 的用户名    alias") && plan.Added[0].Origin == "https://two.example",
            "cleared input and redacted review with on-demand conflict verification");
        username.Dispose();
        plan.Added[0] = plan.Conflicts[0];
        Reject<InvalidDataException>(() => plan.Commit(new HashSet<int> { 1 }),
            "invalid replacement cannot affect the vault");
        Check(vault.Count == 1 && vault.ReadForTest(snapshotBuffers)[0].Password == "old", "rejection leaves original unchanged");
        plan.Commit(new HashSet<int> { 0 });
        Check(vault.ReadForTest(snapshotBuffers).Select(r => r.Password).SequenceEqual(["new", "quoted\"value"]),
            "sealed preview preserves decisions and escaped quotes");
        Reject<PersonalVaultChangedException>(() => plan.ConflictUsername(0), "stale conflict hidden");
        Reject<PersonalVaultChangedException>(() => plan.Commit(new HashSet<int>()),
            "no reuse after commit");
        var pending = vault.PreviewImport(Encoding.UTF8.GetBytes(rows.Replace(",new,", ",next,")), Product.Edge);
        vault.Dispose();
        Reject<ObjectDisposedException>(() => pending.ConflictUsername(0), "locked review cannot disclose");
        Reject<ObjectDisposedException>(() => pending.Commit(new HashSet<int>()),
            "locked review cannot commit");
    }

    static void CheckChangeMaster(string root, BrowserCredential[] rows)
    {
        using var snapshotBuffers = new CredentialBuffers();
        byte[] password = "SYNTHETIC-old-master"u8.ToArray(), next = "SYNTHETIC-new-master"u8.ToArray();
        string folder = Path.Combine(root, "change"), file = Path.Combine(folder, "personal.vault");
        using var active = PersonalVault.Open(folder, password, true);
        active.Save(rows);
        using var stale = PersonalVault.Open(folder, password, false);
        var before = File.ReadAllBytes(file);
        Reject<IOException>(() => active.ChangeMaster(next, password), "master authorization");
        Reject<IOException>(() => active.ChangeMaster(password, password), "unchanged key");
        Reject<IOException>(() => active.ChangeMaster(password, "过短口令"u8.ToArray()), "short key in characters");
        Check(before.SequenceEqual(File.ReadAllBytes(file)), "refused changes leave original intact");
        active.ChangeMaster(password, next);
        Reject<ObjectDisposedException>(() => _ = active.ReadForTest(snapshotBuffers), "master change closes session");
        Reject<PersonalVaultChangedException>(() => stale.ChangeMaster(password, next), "stale master change");
        Reject<PersonalVaultChangedException>(() => stale.Save([]), "old session cannot replace new vault");
        Reject<IOException>(() => PersonalVault.Open(folder, password, false).Dispose(), "old master no longer unlocks");
        using var opened = PersonalVault.Open(folder, next, false);
        var after = File.ReadAllBytes(file);
        Check(opened.ReadForTest(snapshotBuffers).SequenceEqual(rows) && !before.AsSpan(8, 32).SequenceEqual(after.AsSpan(8, 32)),
            "all rows under fresh salt");
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern bool CreateHardLinkW(string link, string original, IntPtr attributes);

    static void CheckManualCleanup(string root)
    {
        string selected = Path.Combine(root, "manual.csv"), link = Path.Combine(root, "other.csv");
        const string sample = "url,username,password\r\nhttps://manual.example/,qa,SYNTHETIC\r\n";
        File.WriteAllText(selected, sample);
        var data = SelectedExport.Read(selected, out var original);
        CryptographicOperations.ZeroMemory(data);
        Check(original.CanDelete && CreateHardLinkW(link, selected, IntPtr.Zero), "create second test link");
        Check(!original.TryDelete(out bool overwritten) && !overwritten && File.ReadAllText(link) == sample &&
            File.ReadAllText(selected) == sample, "later hard link prevents both overwrite and delete");
        data = SelectedExport.Read(selected, out var ambiguous);
        CryptographicOperations.ZeroMemory(data);
        File.Delete(link);
        Check(!ambiguous.CanDelete && !ambiguous.TryDelete(out _) && File.ReadAllText(selected) == sample,
            "ambiguous selection never acquires delete permission");
        File.SetAttributes(selected, FileAttributes.ReadOnly);
        try
        {
            Check(!original.TryDelete(out overwritten) && !overwritten && File.ReadAllText(selected) == sample,
                "read-only selection left intact");
        }
        finally { File.SetAttributes(selected, FileAttributes.Normal); }
        Check(original.TryDelete(out overwritten) && overwritten && !File.Exists(selected),
            "explicit cleanup flushes and deletes the same file");
    }

    static void CheckTransferRecovery(string root)
    {
        ProcessHardening.HardenDirectory(root);
        CheckManualCleanup(root);
        using (var protectedTransfer = new BrowserTransfer(root, Product.Chrome, 0))
        {
            string path = protectedTransfer.Destination;
            Check(File.GetAttributes(Path.GetDirectoryName(path)!).HasFlag(FileAttributes.Encrypted),
                "EFS enabled before publishing destination");
            File.WriteAllText(path, "SYNTHETIC-EXPORT");
            Check(File.GetAttributes(path).HasFlag(FileAttributes.Encrypted), "new export inherits EFS");
            // Model a writer that explicitly chose an unencrypted output.
            File.Decrypt(path);
            Check(protectedTransfer.TryReceive(0) == null, "stability check also applies to unexpected files");
            Check(Reject<InvalidDataException>(() => protectedTransfer.TryReceive(800), "unencrypted handoff rejected")
                .Message == "TRANSFER_UNPROTECTED" && !File.Exists(path), "no silent downgrade on receipt");
        }
        string selected = Path.Combine(root, "selected.csv");
        File.WriteAllText(selected, "SYNTHETIC-ORIGINAL");
        using var live = new BrowserTransfer(root, Product.Edge, 0);
        File.WriteAllText(live.Destination, "SYNTHETIC-LIVE");
        Check(!BrowserTransfer.Recover(root) && File.Exists(live.Destination), "active receipt stays pending and untouched");
        using var interrupted = new BrowserTransfer(root, Product.Chrome, 0);
        using (var writer = File.Open(interrupted.Destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            writer.Write("SYNTHETIC-PENDING"u8);
            interrupted.Dispose();
            Check(interrupted.CleanupFailed && !BrowserTransfer.Recover(root), "busy CSV stays pending");
        }
        string interruptedReceipt = Path.GetDirectoryName(interrupted.Destination) + ".pending";
        live.Dispose();
        using (File.Open(interruptedReceipt, FileMode.Open, FileAccess.Read, FileShare.None))
            Check(!BrowserTransfer.Recover(root) && File.Exists(interrupted.Destination),
                "occupied receipt cannot certify cleanup");
        Check(BrowserTransfer.Recover(root) && !File.Exists(interrupted.Destination) &&
            !File.Exists(interruptedReceipt) && File.ReadAllText(selected) == "SYNTHETIC-ORIGINAL",
            "abandoned CSV removed after receipt released");
        using var current = new BrowserTransfer(root, Product.Edge, 0);
        File.WriteAllText(current.Destination, "SYNTHETIC-LIVE");
        using var abandoned = new BrowserTransfer(root, Product.Chrome, 0);
        using (File.Open(abandoned.Destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            abandoned.Dispose();
        Check(!BrowserTransfer.Recover(root) && !File.Exists(abandoned.Destination) &&
            File.Exists(current.Destination) && File.ReadAllText(selected) == "SYNTHETIC-ORIGINAL",
            "only abandoned CSV removed once writer closes");
        current.Dispose();
        using var orphan = new BrowserTransfer(root, Product.Edge, 0);
        using (File.Open(orphan.Destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            orphan.Dispose();
        string empty = Path.GetDirectoryName(orphan.Destination)!;
        File.Delete(orphan.Destination);
        Directory.Delete(empty);
        Check(File.Exists(empty + ".pending") && BrowserTransfer.Recover(root) && !File.Exists(empty + ".pending"),
            "crash after empty directory removal leaves a verifiable orphan receipt");
        string unknown = Path.Combine(root, $"transfer-{Guid.NewGuid():N}.pending");
        File.WriteAllText(unknown, "SYNTHETIC-UNRELATED");
        Check(!BrowserTransfer.Recover(root) && File.ReadAllText(unknown) == "SYNTHETIC-UNRELATED",
            "unverifiable orphan remains untouched");
        File.Delete(unknown);
        using var delayed = new BrowserTransfer(root, Product.Edge, 0);
        string partial = delayed.Destination + ".partial";
        File.WriteAllText(partial, "SYNTHETIC-LATE");
        delayed.Dispose();
        Check(!BrowserTransfer.Recover(root) && File.Exists(partial), "do not touch browser staging files");
        File.Move(partial, delayed.Destination);
        Check(BrowserTransfer.Recover(root) && !File.Exists(delayed.Destination), "late rename cleaned on retry");
        string other = Directory.CreateDirectory(Path.Combine(root, $"transfer-{Guid.NewGuid():N}")).FullName;
        ProcessHardening.HardenDirectory(other);
        string legacy = Path.Combine(other, "Edge.csv");
        File.WriteAllText(legacy, "SYNTHETIC-NOT-OURS");
        Check(!BrowserTransfer.Recover(root) && File.Exists(legacy), "unmarked original retained with warning");
        File.WriteAllText(other + ".pending", "invalid");
        Check(!BrowserTransfer.Recover(root) && File.Exists(legacy), "invalid receipt never authorizes deletion");
        using var original = new BrowserTransfer(root, Product.Edge, 0);
        File.WriteAllText(original.Destination + ".partial", "SYNTHETIC-PENDING");
        original.Dispose();
        File.Copy(Path.GetDirectoryName(original.Destination) + ".pending", other + ".pending", overwrite: true);
        Check(!BrowserTransfer.Recover(root) && File.Exists(legacy), "valid receipt for another directory rejected");
    }

    static void CheckBackups(string root, PersonalVault vault, BrowserCredential[] rows, byte[] master)
    {
        using var snapshotBuffers = new CredentialBuffers();
        string backup = Path.Combine(root, "snapshot.elbackup"), damaged = Path.Combine(root, "damaged.elbackup");
        string target = Path.Combine(root, "restored");
        byte[] password = "SYNTHETIC-恢复密钥-🔑-2026"u8.ToArray();
        byte[] next = "SYNTHETIC-new-master"u8.ToArray();
        Reject<IOException>(() => vault.Backup(backup, master, master), "backup rejects master password reuse");
        Reject<IOException>(() => vault.Backup(backup, password, []), "backup requires current master");
        Reject<IOException>(() => vault.Backup(backup, password, next), "backup refuses wrong current master");
        Check(!File.Exists(backup), "unauthorized backup creates nothing");
        Reject<IOException>(() => vault.Backup(backup, "短口令短口令"u8.ToArray(), master), "backup rejects short unicode key");
        Reject<IOException>(() => vault.Backup(backup + ":stream.elbackup", password, master), "backup rejects ADS");
        Reject<IOException>(() => vault.Backup(backup + ".csv", password, master), "backup rejects CSV");
        vault.Backup(backup, password, master);
        var image = File.ReadAllBytes(backup);
        foreach (var text in new[] { rows[0].Url, rows[0].Username.Span.ToString(), rows[0].Password.Span.ToString(),
            rows[0].Note.Span.ToString(), rows[1].Password.Span.ToString() })
            Check(image.AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) < 0, "no plaintext backup fields");
        Check(image.AsSpan().IndexOf(password) < 0, "backup key not persisted");
        Reject<IOException>(() => vault.Backup(backup, password, master), "backup refuses overwrite");
        vault.Backup(damaged, password, master);
        Check(!File.ReadAllBytes(damaged).SequenceEqual(image), "independent snapshots");
        Reject<IOException>(() => PersonalVault.Restore(target, backup, master, next).Dispose(), "wrong recovery key");
        Reject<IOException>(() => PersonalVault.Restore(target, backup, password, password).Dispose(), "separate new master");
        foreach (int index in new[] { 0, 8, 42, 52, image.Length - 1 })
        {
            var copy = image.ToArray();
            copy[index] ^= 1;
            File.WriteAllBytes(damaged, copy);
            Reject<IOException>(() => PersonalVault.Restore(target, damaged, password, next).Dispose(), "altered backup");
        }
        foreach (var copy in new[] { image[..^1], image.Concat(new byte[] { 1 }).ToArray(), new byte[1] })
        {
            File.WriteAllBytes(damaged, copy);
            Reject<IOException>(() => PersonalVault.Restore(target, damaged, password, next).Dispose(), "invalid length");
        }
        Check(!Directory.Exists(target), "failed restore creates nothing");
        using (var restored = PersonalVault.Restore(target, backup, password, next))
            Check(restored.ReadForTest(snapshotBuffers).SequenceEqual(rows) && ProcessHardening.IsDirectoryHardened(target), "portable restore");
        string file = Path.Combine(target, "personal.vault");
        var before = File.ReadAllBytes(file);
        Reject<IOException>(() => PersonalVault.Restore(target, backup, password, master).Dispose(), "no restore over existing vault");
        Reject<IOException>(() => PersonalVault.Open(target, master, false).Dispose(), "old master cannot unlock restored vault");
        using var reopened = PersonalVault.Open(target, next, false);
        Check(reopened.ReadForTest(snapshotBuffers).SequenceEqual(rows) && File.ReadAllBytes(file).SequenceEqual(before) &&
            File.ReadAllBytes(backup).SequenceEqual(image), "restored vault survives reopen, original backup intact");

        // Fixed v1 fixture written independently with Node's crypto.pbkdf2Sync/createCipheriv.
        // This exercises the format without the current writer or the original DPAPI profile.
        File.WriteAllBytes(damaged, Convert.FromBase64String(
            "RU5UUllCSzFL7ofDh0CmfPUguDiSXbfX7TcVNz1xwMcXA3HRGoTKx/GX+eskzCN9zYqpN9x1iBxwIMH9+t4buqISsMxvwF/VySeFkUgRMDbfQxP6FKJMCvcsIAhNQxA0xzdKbo/6RlymPFh4uu/dDzj8AsTrqKerIKic8v18VhBjC6BNmJBGUIYnukU8KRIJg/xR6yeDBTmS4N+W/Cvv"));
        using var imported = PersonalVault.Restore(Path.Combine(root, "interop"), damaged,
            "SYNTHETIC-interop-key"u8.ToArray(), next);
        Check(imported.ReadForTest(snapshotBuffers).Single() == new BrowserCredential("Garden", "https://garden.example/",
            "测试者", "SYNTHETIC-interop", "note🌱", Product.Edge), "independent v1 backup fixture");
    }
}
