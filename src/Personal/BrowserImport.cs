using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Product = Entryleaf.WindowsBrowserSources.Product;

namespace Entryleaf;

// Plans a user-supplied export. No browser, file or vault access.
internal sealed class BrowserImport
{
    private readonly BrowserCredential[] original;
    private readonly List<BrowserCredential> added = [];
    private readonly List<(int Target, BrowserCredential Incoming)> conflicts = [];

    // Keep the plan independent of callers mutating input or preview arrays.
    internal BrowserCredential[] Added => added.ToArray();
    internal BrowserCredential[] Conflicts => conflicts.Select(c => c.Incoming).ToArray();
    internal int[] ConflictTargets => conflicts.Select(c => c.Target).ToArray();
    internal int Duplicates { get; }
    internal int Skipped { get; }
    internal int Ambiguous { get; }

    private sealed class Group(int target)
    {
        internal int Target { get; } = target;
        internal BrowserCredential? First;
        internal int Count;
        internal bool Ambiguous;
    }

    private static string Header(ReadOnlySpan<char> text)
    {
        text = text.Trim();
        foreach (var name in new[] { "name", "url", "username", "password", "note" })
            if (text.Equals(name, StringComparison.OrdinalIgnoreCase)) return name;
        throw new InvalidDataException("HEADER");
    }

    private static IEnumerable<BrowserCredential> ReadExport(byte[] bytes, Product source, CredentialBuffers buffers)
    {
        int name = -1, url = -1, username = -1, password = -1, note = -1;
        foreach (var (number, row) in Csv.Cells(bytes))
        {
            if (number == 0)
            {
                var columns = new Dictionary<string, int>();
                for (int i = 0; i < row.Count; i++)
                {
                    if (!columns.TryAdd(Header(row[i].Span), i)) throw new InvalidDataException("HEADER");
                }
                if (!columns.TryGetValue("url", out url) || !columns.TryGetValue("username", out username)
                    || !columns.TryGetValue("password", out password)) throw new InvalidDataException("HEADER");
                name = columns.GetValueOrDefault("name", -1);
                note = columns.GetValueOrDefault("note", -1);
                continue;
            }
            yield return new BrowserCredential(name < 0 ? "" : row[name].ToString(), row[url].ToString(),
                buffers.Copy(row[username].Span), buffers.Copy(row[password].Span),
                buffers.Copy(note < 0 ? default : row[note].Span), source);
        }
    }

    internal static BrowserImport Preview(byte[] bytes, Product source, BrowserCredential[] existing,
        CredentialBuffers buffers) => new(bytes, source, existing, buffers);

    private BrowserImport(byte[] bytes, Product source, BrowserCredential[] existing, CredentialBuffers buffers)
    {
        if (source is not (Product.Chrome or Product.Edge)) throw new InvalidDataException("BROWSER_SOURCE");
        if (existing.Length > Csv.MaxRows) throw new InvalidDataException("VAULT_CAPACITY");
        original = [.. existing];
        var groups = new Dictionary<(string Origin, SecretField Username), Group>(original.Length);
        for (int i = 0; i < original.Length; i++)
        {
            var item = original[i];
            var origin = BrowserCredential.ValidatedOrigin(item);
            if (origin == null || !groups.TryAdd((origin, item.Username), new Group(i)))
                throw new InvalidDataException("VAULT_INVALID");
        }

        // Preserve first-seen order for replacement indices without retaining every duplicate.
        var incoming = new List<Group>();
        foreach (var item in ReadExport(bytes, source, buffers))
        {
            var origin = BrowserCredential.ValidatedOrigin(item);
            if (origin == null) { Skipped++; continue; }
            var key = (origin, item.Username);
            if (!groups.TryGetValue(key, out var group))
                groups.Add(key, group = new Group(-1));
            if (group.First == null)
            {
                group.First = item;
                incoming.Add(group);
            }
            else if (group.First.Password != item.Password) group.Ambiguous = true;
            group.Count++;
        }

        // Classify the whole group first, even if an early row matches the vault.
        foreach (var group in incoming)
        {
            if (group.Ambiguous)
            {
                Ambiguous += group.Count;
                Skipped += group.Count;
                continue;
            }
            var first = group.First!;
            Duplicates += group.Count - 1;
            if (group.Target < 0) added.Add(first);
            else if (first.Password == original[group.Target].Password) Duplicates++;
            else conflicts.Add((group.Target, first));
        }
    }

    internal BrowserCredential[] Merge(IReadOnlySet<int> replacements) =>
        Merge(original, added, Conflicts, ConflictTargets, replacements);

    // The interactive review merges sealed records. Keep its decisions and capacity checks
    // identical to the parser without retaining the plaintext parser while waiting for a click.
    internal static T[] Merge<T>(T[] existing, IReadOnlyList<T> additions, T[] incoming,
        int[] targets, IReadOnlySet<int> replacements)
    {
        if (existing.Length + additions.Count > Csv.MaxRows) throw new InvalidDataException("VAULT_CAPACITY");
        if (replacements == null) throw new InvalidDataException("REPLACEMENT_INDEX");
        T[] result = [.. existing, .. additions];
        foreach (int index in replacements)
        {
            if ((uint)index >= incoming.Length) throw new InvalidDataException("REPLACEMENT_INDEX");
            result[targets[index]] = incoming[index];
        }
        return result;
    }
}
