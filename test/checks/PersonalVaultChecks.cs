using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Product = Entryleaf.WindowsBrowserSources.Product;

namespace Entryleaf;

internal static class PersonalVaultChecks
{
    static void Check(bool ok, string step)
    {
        if (!ok) throw new InvalidOperationException(step);
    }

    static T Reject<T>(Action operation, string step) where T : Exception
    {
        try { operation(); }
        catch (T error) { return error; }
        throw new InvalidOperationException(step);
    }

    internal static void Run(string emptyTestDirectory)
    {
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
        using var first = Open(create: true);
        Check(first.Rows.Length == 0 && PersonalVault.Exists(directory), "create empty vault");
        Check(ProcessHardening.IsDirectoryHardened(directory), "vault directory NTFS ACL restricted");
        using (var empty = Open()) Check(empty.Rows.Length == 0, "reopen empty vault");

        BrowserCredential chrome = new("花园🌱", "https://garden.example/login", "测试者甲", "SYNTHETIC-密碼-🍃",
            "一行,\"引号\"\r\n二行", Product.Chrome);
        BrowserCredential edge = new("", "https://garden.example/", "", "SYNTHETIC-EDGE-VALUE", "", Product.Edge);
        BrowserCredential[] expected = [chrome, edge];
        var input = expected.ToArray();
        first.Save(input);
        input[0] = edge;
        first.Rows[1] = chrome;
        Check(first.Rows.SequenceEqual(expected), "snapshot isolation");
        Check(first.Count == 2 && first.Listings.Length == 2 && first.Search("测试者甲").Single().Index == 0,
            "metadata listings and sealed username search");
        first.Listings[0] = first.Listings[1];
        Check(first.Search("").SequenceEqual(first.Listings) && first.Listings[0].Index == 0 &&
            first.Search("GARDEN").Select(x => x.Index).SequenceEqual([0, 1]) &&
            first.Search("花园🌱").Single().Index == 0, "independent snapshots and original search indices");
        Check(first.Search("login").Length == 0 && first.Search("SYNTHETIC").Length == 0 &&
            first.Search("备注").Length == 0, "search excludes URL paths, passwords and notes");
        var revealed = first.Reveal(0);
        Check(revealed.Username == chrome.Username && revealed.Password == chrome.Password && revealed.Note == chrome.Note,
            "on-demand single-entry memory decryption");
        byte[] original = File.ReadAllBytes(path);
        foreach (string text in new[] { phrase, chrome.Url, chrome.Username, chrome.Password, chrome.Note, edge.Password })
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
        Check(first.Rows.SequenceEqual(expected) && File.ReadAllBytes(path).SequenceEqual(original),
            "rejected operations preserve previous data");

        using var second = Open();
        Check(second.Rows.SequenceEqual(expected), "unicode round trip");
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
        Check(winner.Rows.Single() == persisted && stale.Rows.SequenceEqual(expected), "independent sessions");
        winner.Dispose();
        Reject<ObjectDisposedException>(() => _ = winner.Rows, "closed session cannot read");
        Reject<ObjectDisposedException>(() => _ = winner.Listings, "closed session cannot list");
        Reject<ObjectDisposedException>(() => winner.Search("garden"), "closed session cannot search");
        Reject<ObjectDisposedException>(() => _ = winner.Reveal(0), "closed session cannot reveal");
        Reject<ObjectDisposedException>(() => winner.Save([]), "closed session cannot write");

        using var observer = Open();
        Check(observer.Rows.Single() == persisted, "winning version survives reopen");
        byte[] valid = File.ReadAllBytes(path);
        byte[] altered = valid.ToArray();
        altered[^1] ^= 1;
        File.WriteAllBytes(path, altered);
        Reject<IOException>(() => Open().Dispose(), "modified ciphertext");
        Reject<IOException>(() => Open(create: true).Dispose(), "damaged vault cannot be recreated");
        Reject<PersonalVaultChangedException>(() => observer.Save([]), "modified vault cannot be overwritten");
        Check(File.ReadAllBytes(path).SequenceEqual(altered) && observer.Rows.Single() == persisted,
            "modified file and open snapshot preserved");
        File.WriteAllBytes(path, valid[..^1]);
        Reject<IOException>(() => Open().Dispose(), "truncated vault");
        File.WriteAllBytes(path, valid);
        using var restored = Open();
        Check(restored.Rows.Single() == persisted, "unaltered ciphertext still opens");
        for (int i = 0; i < 12; i++)
        {
            var next = new[] { chrome with { Note = "synthetic revision " + i } };
            restored.Save(next);
            Check(restored.Rows.SequenceEqual(next), "successive revisions committed");
        }
        using (var last = Open()) Check(last.Rows.SequenceEqual(restored.Rows), "latest revision survives rapid saves");
        var longest = edge with { Username = new string('界', Csv.MaxField - 3) + "🌱A" };
        restored.Save([longest, chrome, edge]);
        Check(restored.Search("界🌱a").Single().Index == 0 && restored.Search("测试者甲").Single().Index == 1 &&
            restored.Rows.SequenceEqual([longest, chrome, edge]), "mixed field sizes reuse only the decoded portion");
        restored.Save([]);
        using var cleared = Open();
        Check(cleared.Rows.Length == 0 && cleared.Search("garden").Length == 0 &&
            !Directory.EnumerateFiles(directory, "*.tmp").Any(), "clear and clean up");
    }
}
