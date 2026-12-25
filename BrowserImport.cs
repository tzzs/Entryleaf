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
    internal int Duplicates { get; }
    internal int Skipped { get; }
    internal int Ambiguous { get; }

    internal static bool Validate(BrowserCredential item)
    {
        static bool Field(string? text) => text is { Length: <= Import.MaxField } && !text.Contains('\0');
        if (item == null || item.Source is not (Product.Chrome or Product.Edge)
            || !Field(item.Name) || !Field(item.Url) || !Field(item.Username) || !Field(item.Password)
            || !Field(item.Note) || item.Password.Length == 0
            || item.Url.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))) return false;

        try
        {
            return Uri.TryCreate(item.Url, UriKind.Absolute, out var uri)
                && uri.Scheme is "http" or "https" && uri.IsWellFormedOriginalString()
                && uri.IdnHost.Length != 0
                // KeepDelimiter also detects the empty user information in https://@host/.
                && uri.GetComponents(UriComponents.UserInfo | UriComponents.KeepDelimiter, UriFormat.UriEscaped) == "";
        }
        catch (UriFormatException) { return false; }
    }

    private static IEnumerable<BrowserCredential> ReadExport(byte[] bytes, Product source)
    {
        var columns = new Dictionary<string, int>();
        foreach (var (number, row) in Import.CsvRows(bytes))
        {
            if (number == 0)
            {
                for (int i = 0; i < row.Count; i++)
                {
                    string column = row[i].Trim().ToLowerInvariant();
                    if (column is not ("name" or "url" or "username" or "password" or "note")
                        || !columns.TryAdd(column, i)) throw new InvalidDataException("HEADER");
                }
                if (!columns.ContainsKey("url") || !columns.ContainsKey("username") || !columns.ContainsKey("password"))
                    throw new InvalidDataException("HEADER");
                continue;
            }
            yield return new BrowserCredential(columns.TryGetValue("name", out int name) ? row[name] : "",
                row[columns["url"]], row[columns["username"]], row[columns["password"]],
                columns.TryGetValue("note", out int note) ? row[note] : "", source);
        }
    }

    internal static BrowserImport Preview(byte[] bytes, Product source, BrowserCredential[] existing)
        => new(bytes, source, existing);

    private BrowserImport(byte[] bytes, Product source, BrowserCredential[] existing)
    {
        if (source is not (Product.Chrome or Product.Edge)) throw new InvalidDataException("BROWSER_SOURCE");
        if (existing.Length > Import.MaxRows) throw new InvalidDataException("VAULT_CAPACITY");
        original = [.. existing];
        var positions = new Dictionary<(string Origin, string Username), int>();
        for (int i = 0; i < original.Length; i++)
        {
            var item = original[i];
            if (!Validate(item) || !positions.TryAdd((item.Origin, item.Username), i))
                throw new InvalidDataException("VAULT_INVALID");
        }

        var valid = new List<BrowserCredential>();
        foreach (var item in ReadExport(bytes, source))
        {
            if (Validate(item)) valid.Add(item);
            else Skipped++;
        }

        // Classify the whole group first, even if an early row matches the vault.
        foreach (var group in valid.GroupBy(item => (item.Origin, item.Username)))
        {
            var first = group.First();
            if (group.Any(item => item.Password != first.Password))
            {
                Ambiguous += group.Count();
                Skipped += group.Count();
                continue;
            }
            Duplicates += group.Count() - 1;
            if (!positions.TryGetValue(group.Key, out int target)) added.Add(first);
            else if (first.Password == original[target].Password) Duplicates++;
            else conflicts.Add((target, first));
        }
    }

    internal BrowserCredential[] Merge(IReadOnlySet<int> replacements)
    {
        if (original.Length + added.Count > Import.MaxRows) throw new InvalidDataException("VAULT_CAPACITY");
        if (replacements == null) throw new InvalidDataException("REPLACEMENT_INDEX");
        BrowserCredential[] result = [.. original, .. added];
        foreach (int index in replacements)
        {
            if (index < 0 || index >= conflicts.Count) throw new InvalidDataException("REPLACEMENT_INDEX");
            var (target, item) = conflicts[index];
            result[target] = item;
        }
        return result;
    }
}
