using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Entryleaf;

internal sealed record Account(string Origin, string Username, string Password)
{
    public override string ToString() => "[synthetic account]";
}

internal static partial class Import
{

    // Call only with the result of the foreground file picker.
    public static (Account[] Added, int Conflicts, int Missing) Preview(string path, IEnumerable<Account> existing)
    {
        var preview = Read(path, existing, null);
        return (preview.Added, preview.Conflicts, preview.Missing);
    }

    public static (Account[] Added, int Conflicts, int Missing, int Changed) BrowserPreview(
        string path, IEnumerable<Account> existing, string source, Action<Account, bool, bool>? onRow = null)
        => Read(path, existing, BrowserSample(path, source), onRow);

    // Same six public fixture entries as the CSV allowlist. Never consult a browser or a file.
    internal static Account[] SyntheticSource(string name) => name switch
    {
        "Chrome" => BrowserSample("chrome.batch.csv", "Chrome").Accounts,
        "Edge" => BrowserSample("edge.batch.csv", "Edge").Accounts,
        _ => throw new InvalidDataException()
    };

    private sealed record BrowserFixture(Account[] Accounts, int BatchWidth = 0)
    {
        public bool Matches(List<string> fields, int index)
        {
            if (BatchWidth == 0)
            {
                var single = Accounts.Single();
                return fields[0] is ("garden.example" or "Garden Demo" or "")
                    && (fields[1] == single.Origin || fields[1] == single.Origin + "/")
                    && fields[2] == single.Username && fields[3] == single.Password
                    && (fields.Count == 4 || fields[4] == "");
            }

            // Batch files are exact ordered manifests, including source layout.
            if (fields.Count != BatchWidth || index >= Accounts.Length) return false;
            var account = Accounts[index];
            return fields[0] == account.Origin["https://".Length..] && fields[1] == account.Origin
                && fields[2] == account.Username && fields[3] == account.Password
                && (BatchWidth == 4 || fields[4] == "");
        }
    }

    private static BrowserFixture Batch(int width, params int[] indices)
        => new(indices.Select(index => DemoStorage.Sample(index)).ToArray(), width);

    // Check the exact picker result before issuing any file-system request.
    private static BrowserFixture BrowserSample(string path, string source)
        => (source, Path.GetFileName(path)) switch
        {
            ("Chrome", "chrome.demo.csv") => new([DemoStorage.Sample(3)]),
            ("Edge", "edge.demo.csv") => new([DemoStorage.Sample(4)]),
            ("Chrome", "chrome.batch.csv") => Batch(5, 5, 6, 8, 9, 11, 12),
            ("Edge", "edge.batch.csv") => Batch(4, 14, 7, 8, 10, 12, 13),
            _ => throw new InvalidDataException("BROWSER_SAMPLE_ONLY")
        };

    private static (Account[] Added, int Conflicts, int Missing, int Changed) Read(
        string path, IEnumerable<Account> existing, BrowserFixture? expected, Action<Account, bool, bool>? onRow = null)
    {
        try
        {
            var bytes = Csv.ReadSelected(path);
            try { return Parse(bytes, existing, expected, onRow); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (InvalidDataException) { throw; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Security.SecurityException)
        {
            throw new InvalidDataException("READ_FAILED");
        }
    }

    private static (Account[] Added, int Conflicts, int Missing, int Changed) Parse(
        byte[] bytes, IEnumerable<Account> existing, BrowserFixture? expected = null, Action<Account, bool, bool>? onRow = null)
    {
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var account in existing) seen.TryAdd(account.Origin.TrimEnd('/') + "\0" + account.Username, account.Password);
        var added = new List<Account>();
        List<(Account Account, bool Duplicate, bool Changed)>? outcomes = onRow == null ? null : [];
        int conflicts = 0, changed = 0, missing = 0, rows = 0;
        foreach (var (number, row) in Csv.Rows(bytes))
        {
            if (number == 0)
            {
                if (row is not (["name", "url", "username", "password"] or ["name", "url", "username", "password", "note"]))
                    throw new InvalidDataException("HEADER");
                continue;
            }
            rows = number;
            // Validate every original field before normalization or duplicate handling.
            if (expected != null && !expected.Matches(row, rows - 1))
                throw new InvalidDataException("BROWSER_SAMPLE_ONLY");

            string origin = row[1].ToLowerInvariant(), user = row[2], sample = row[3];
            if (!Regex.IsMatch(origin, @"\Ahttps://[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.example/?\z")
                || (user.Length > 0 && !Regex.IsMatch(user, @"\Ademo-[a-zA-Z0-9_-]{1,64}\z"))
                || !Regex.IsMatch(sample, @"\ASYNTHETIC-[a-zA-Z0-9_-]{1,128}\z"))
                throw new InvalidDataException("FIXTURE_ONLY");

            origin = origin.TrimEnd('/');
            if (user.Length == 0) missing++;
            else
            {
                string key = origin + "\0" + user;
                bool duplicate = !seen.TryAdd(key, sample);
                bool different = duplicate && seen[key] != sample;
                var account = expected == null ? new Account(origin, user, sample)
                    : expected.Accounts[expected.BatchWidth == 0 ? 0 : rows - 1];
                if (!duplicate) added.Add(account);
                else conflicts++;
                if (different) changed++;
                outcomes?.Add((account, duplicate, different));
            }
        }
        if (expected != null && (rows == 0 || (expected.BatchWidth != 0 && rows != expected.Accounts.Length)))
            throw new InvalidDataException("BROWSER_SAMPLE_ONLY");
        // Do not expose a partial preview when a later record fails validation.
        if (onRow != null && outcomes != null)
            foreach (var outcome in outcomes) onRow(outcome.Account, outcome.Duplicate, outcome.Changed);
        return (added.ToArray(), conflicts, missing, changed);
    }
}
