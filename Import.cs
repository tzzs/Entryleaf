using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Entryleaf;

internal sealed record Account(string Origin, string Username, string Password)
{
    public override string ToString() => "[synthetic account]";
}

internal static class Import
{
    internal const int MaxBytes = 2 * 1024 * 1024;
    internal const int MaxRows = 10_000;
    internal const int MaxField = 16_384;
    private const string Header = "name,url,username,password";

    // Call only with the result of the foreground file picker.
    public static (Account[] Added, int Conflicts, int Missing) Preview(string path, Account[] existing)
    {
        var preview = Read(path, existing, null);
        return (preview.Added, preview.Conflicts, preview.Missing);
    }

    public static (Account[] Added, int Conflicts, int Missing, int Changed) BrowserPreview(
        string path, Account[] existing, string source, Action<Account, bool, bool>? onRow = null)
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
        string path, Account[] existing, BrowserFixture? expected, Action<Account, bool, bool>? onRow = null)
    {
        try
        {
            if (!Regex.IsMatch(path, @"\A[A-Za-z]:\\[^:]+\.csv\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                || Path.GetFullPath(path) != path || new DriveInfo(path[..3]).DriveType != DriveType.Fixed)
                throw new InvalidDataException("LOCAL_CSV_ONLY");

            // Check parents first so ordinary junctions do not lead us off the local volume.
            var current = path[..3];
            foreach (var part in path[3..].Split('\\'))
            {
                current = Path.Combine(current, part);
                if ((File.GetAttributes(current) & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
                    throw new InvalidDataException("LOCAL_CSV_ONLY");
            }

            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length > MaxBytes) throw new InvalidDataException("INPUT_SIZE");
            var bytes = new byte[(int)file.Length];
            file.ReadExactly(bytes);
            if (file.ReadByte() != -1) throw new InvalidDataException("INPUT_SIZE");
            return Parse(bytes, existing, expected, onRow);
        }
        catch (InvalidDataException) { throw; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Security.SecurityException)
        {
            throw new InvalidDataException("READ_FAILED");
        }
    }

    // Row zero is the header. Each importer checks its own schema and account rules.
    internal static IEnumerable<(int Number, List<string> Fields)> CsvRows(byte[] bytes)
    {
        if (bytes.Length > MaxBytes) throw new InvalidDataException("INPUT_SIZE");
        string csv;
        try { csv = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { throw new InvalidDataException("INPUT_ENCODING"); }
        if (csv.Contains('\0')) throw new InvalidDataException("NUL_CHARACTER");

        int rows = 0, width = 0;
        int pos = csv.StartsWith('\uFEFF') ? 1 : 0;
        var field = new StringBuilder();

        string ReadField()
        {
            field.Clear();
            bool quoted = pos < csv.Length && csv[pos] == '"';
            if (quoted) pos++;
            while (pos < csv.Length)
            {
                char ch = csv[pos];
                if (!quoted && ch is ',' or '\n' or '\r') break;
                pos++;
                if (ch == '"')
                {
                    if (!quoted) throw new InvalidDataException("CSV_SYNTAX");
                    if (pos == csv.Length || csv[pos] != '"') return field.ToString();
                    pos++;
                }
                if (field.Length >= MaxField) throw new InvalidDataException("FIELD_SIZE");
                field.Append(ch);
            }
            if (quoted) throw new InvalidDataException("CSV_SYNTAX");
            return field.ToString();
        }

        while (pos < csv.Length)
        {
            var row = new List<string>(5);
            while (true)
            {
                if (row.Count == 5) throw new InvalidDataException("COLUMN_COUNT");
                row.Add(ReadField());
                if (pos == csv.Length) break;
                char delimiter = csv[pos++];
                if (delimiter == ',') continue;
                if (delimiter == '\n') break;
                if (delimiter != '\r' || pos == csv.Length || csv[pos++] != '\n')
                    throw new InvalidDataException("CSV_SYNTAX");
                break;
            }

            if (width == 0) width = row.Count;
            else
            {
                if (row.Count != width) throw new InvalidDataException("COLUMN_COUNT");
                if (++rows > MaxRows) throw new InvalidDataException("ROW_LIMIT");
            }
            yield return (rows, row);
        }
        if (width == 0) throw new InvalidDataException("HEADER");
    }

    private static (Account[] Added, int Conflicts, int Missing, int Changed) Parse(
        byte[] bytes, Account[] existing, BrowserFixture? expected = null, Action<Account, bool, bool>? onRow = null)
    {
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var account in existing) seen.TryAdd(account.Origin.TrimEnd('/') + "\0" + account.Username, account.Password);
        var added = new List<Account>();
        var outcomes = new List<(Account Account, bool Duplicate, bool Changed)>();
        int conflicts = 0, changed = 0, missing = 0, rows = 0;
        foreach (var (number, row) in CsvRows(bytes))
        {
            if (number == 0)
            {
                if (!row.SequenceEqual(Header.Split(',')) && !row.SequenceEqual((Header + ",note").Split(',')))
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
                if (onRow != null && expected != null) outcomes.Add((account, duplicate, different));
            }
        }
        if (expected != null && (rows == 0 || (expected.BatchWidth != 0 && rows != expected.Accounts.Length)))
            throw new InvalidDataException("BROWSER_SAMPLE_ONLY");
        // Do not expose a partial preview when a later record fails validation.
        if (onRow != null)
            foreach (var outcome in outcomes) onRow(outcome.Account, outcome.Duplicate, outcome.Changed);
        return (added.ToArray(), conflicts, missing, changed);
    }

    public static void Test()
    {
        const string row = "Garden,https://garden.example/,demo-iris,SYNTHETIC-ONE";
        const string start = Header + "\n";
        var existing = new[] { new Account("https://garden.example", "demo-fern", "SYNTHETIC-OLD") };
        static byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);
        static void Check(bool ok)
        {
            if (!ok) throw new InvalidOperationException("IMPORT_TEST_FAILED");
        }
        void Reject(byte[] bytes, string code, BrowserFixture? expected = null)
        {
            try { Parse(bytes, existing, expected); }
            catch (InvalidDataException e) when (e.Message == code) { return; }
            throw new InvalidOperationException("IMPORT_REJECTION_FAILED");
        }

        var preview = Parse(Bytes("\uFEFF" + Header + ",note\r\n" + row + ",\"a,\"\"b\"\"\r\nc\"\r\n"
            + row.Replace("iris", "IRIS") + ",\n" + row.Replace("iris", "fern") + ",\n"
            + row.Replace("demo-iris", "") + ","), existing);
        Check(preview.Added.Length == 1 && preview.Conflicts == 2 && preview.Missing == 1);
        Check(preview.Added[0] == new Account("https://garden.example", "demo-iris", "SYNTHETIC-ONE"));
        Check(!preview.Added[0].ToString().Contains("SYNTHETIC"));
        Check(Parse(Bytes(Header), existing).Added.Length == 0);
        Check(Parse(Bytes(start + row), existing).Added.Length == 1);
        Reject([], "HEADER");
        Reject(Bytes(row), "HEADER");
        Reject(Bytes(Header.Replace(',', ';')), "HEADER");
        Reject(Bytes(Header.Replace(',', '\t')), "HEADER");
        Reject(Bytes(Header + ",name"), "HEADER");
        Reject([0xff, 0xfe], "INPUT_ENCODING");
        Reject(new byte[MaxBytes + 1], "INPUT_SIZE");
        Reject(Bytes(start + row + "\n" + row.Replace("SYNTHETIC", "REJECT")), "FIXTURE_ONLY");
        Reject(Bytes(start + row.Replace(".example", ".invalid")), "FIXTURE_ONLY");
        Reject(Bytes(start + row.Replace("demo-", "")), "FIXTURE_ONLY");
        Reject(Bytes(start + row + ",x"), "COLUMN_COUNT");
        Reject(Bytes(start + row + "\0"), "NUL_CHARACTER");
        Reject(Bytes(start + "\"unfinished"), "CSV_SYNTAX");
        Reject(Bytes(start + "\"x\"x"), "CSV_SYNTAX");
        Reject(Bytes(start + row + "\r"), "CSV_SYNTAX");
        Reject(Bytes(start + new string('x', MaxField + 1)), "FIELD_SIZE");
        Reject(Bytes(start + string.Concat(Enumerable.Repeat(row + "\n", MaxRows + 1))), "ROW_LIMIT");

        const string chromeRow = "garden.example,https://garden.example/,demo-chrome,SYNTHETIC-CHROME";
        const string edgeRow = "Garden Demo,https://garden.example,demo-edge,SYNTHETIC-EDGE";
        var chrome = BrowserSample("chrome.demo.csv", "Chrome");
        var edge = BrowserSample("edge.demo.csv", "Edge");
        var first = Parse(Bytes("\uFEFF" + Header + ",note\r\n" + chromeRow + ",\r\n"
            + chromeRow + ",\r\n"), existing, chrome);
        Check(first.Added.Single() == chrome.Accounts.Single() && first.Conflicts == 1 && first.Missing == 0);
        Check(Parse(Bytes(start + chromeRow), first.Added, chrome).Conflicts == 1);
        Check(Parse(Bytes(start + edgeRow), existing, edge).Added.Single() == edge.Accounts.Single());
        Check(Parse(Bytes(start + edgeRow.Replace("Garden Demo", "")), existing, edge).Added.Single() == edge.Accounts.Single());
        const string blocked = "BROWSER_SAMPLE_ONLY";
        Reject(Bytes(Header), blocked, chrome);
        Reject(Bytes(start + chromeRow + "\n" + edgeRow), blocked, chrome);
        Reject(Bytes(start + chromeRow), blocked, edge);
        Reject(Bytes(start + chromeRow.Replace("https", "HTTPS")), blocked, chrome);
        Reject(Bytes(start + chromeRow.Replace("garden.example,", "Other,")), blocked, chrome);
        Reject(Bytes(start + chromeRow.Replace("demo-chrome", "")), blocked, chrome);
        Reject(Bytes(start + chromeRow + "\n" + chromeRow + "X"), blocked, chrome);
        Reject(Bytes(Header + ",note\n" + chromeRow + ",x"), blocked, chrome);
        foreach (var (path, source) in new[] { ("edge.demo.csv", "Chrome"), ("chrome.demo.csv", "chrome"),
            ("edge.batch.csv", "Chrome"), ("chrome.batch.csv", "Edge"), ("unexpected.csv", "Edge"), ("chrome.demo.csv", "Other") })
        {
            try { BrowserPreview(path, existing, source); }
            catch (InvalidDataException e) when (e.Message == blocked) { continue; }
            throw new InvalidOperationException("BROWSER_REJECTION_FAILED");
        }

        var chromeBatch = BrowserSample("chrome.batch.csv", "Chrome");
        var edgeBatch = BrowserSample("edge.batch.csv", "Edge");
        static string BatchCsv(bool note, params int[] indices)
        {
            string suffix = note ? "," : "";
            return Header + (note ? ",note" : "") + "\r\n" + string.Join("\r\n", indices.Select(index =>
            {
                var account = DemoStorage.Sample(index);
                return string.Join(",", account.Origin["https://".Length..], account.Origin,
                    account.Username, account.Password) + suffix;
            })) + "\r\n";
        }
        string chromeCsv = BatchCsv(true, 5, 6, 8, 9, 11, 12);
        string edgeCsv = BatchCsv(false, 14, 7, 8, 10, 12, 13);
        void TestOrder(BrowserFixture a, string csvA, BrowserFixture b, string csvB, int keptIndex)
        {
            var events = new List<(Account Account, bool Duplicate, bool Changed)>();
            void Collect(Account account, bool duplicate, bool changed) => events.Add((account, duplicate, changed));
            var initial = Parse(Bytes(csvA), [], a, Collect);
            Check(initial.Added.Length == 6 && initial.Conflicts == 0 && initial.Changed == 0 && initial.Missing == 0);
            Check(events.Count == 6 && events.All(e => !e.Duplicate && !e.Changed));
            events.Clear();
            var next = Parse(Bytes(csvB), initial.Added, b, Collect);
            Check(next.Added.Length == 3 && next.Conflicts == 3 && next.Changed == 1 && next.Missing == 0);
            Check(events.Select(e => e.Account).SequenceEqual(b.Accounts));
            Check(events.Count(e => e.Duplicate && !e.Changed) == 2 && events.Single(e => e.Changed).Duplicate);
            Check(events.Single(e => e.Changed).Account == b.Accounts[0]);
            var merged = initial.Added.Concat(next.Added).ToArray();
            Check(merged.Length == 9 && merged.GroupBy(x => x.Origin).Count(g => g.Count() == 3) == 3);
            Check(merged.Single(x => x.Origin == "https://garden.example" && x.Username == "demo-luna")
                == DemoStorage.Sample(keptIndex));
            var again = Parse(Bytes(csvB), merged, b);
            Check(again.Added.Length == 0 && again.Conflicts == 6 && again.Changed == 1);
        }
        TestOrder(chromeBatch, chromeCsv, edgeBatch, edgeCsv, 5);
        TestOrder(edgeBatch, edgeCsv, chromeBatch, chromeCsv, 14);
        Reject(Bytes(chromeCsv), blocked, edgeBatch);
        Reject(Bytes(edgeCsv), blocked, chromeBatch);
        Reject(Bytes(chromeCsv), blocked, chrome);
        Reject(Bytes(BatchCsv(false, 5, 6, 8, 9, 11, 12)), blocked, chromeBatch);
        Reject(Bytes(BatchCsv(true, 5, 6, 8, 9, 11)), blocked, chromeBatch);
        Reject(Bytes(BatchCsv(true, 5, 6, 8, 9, 11, 12, 12)), blocked, chromeBatch);
        Reject(Bytes(BatchCsv(false, 5, 7, 8, 10, 12, 13)), blocked, edgeBatch);
        Reject(Bytes(chromeCsv.Replace("studio.example,", "Other,")), blocked, chromeBatch);
        Reject(Bytes(chromeCsv.Replace("https://atlas.example", "https://atlas.example/")), blocked, chromeBatch);
        Reject(Bytes(chromeCsv.Replace(",\r\n", ",extra\r\n")), blocked, chromeBatch);
        int callbacks = 0;
        try
        {
            Parse(Bytes(edgeCsv.Replace("SYNTHETIC-STUDIO-LUNA", "SYNTHETIC-UNKNOWN")), [], edgeBatch,
                (_, _, _) => callbacks++);
            throw new InvalidOperationException("MIXED_BATCH_ACCEPTED");
        }
        catch (InvalidDataException e) when (e.Message == blocked) { Check(callbacks == 0); }
        Check(existing.Length == 1 && existing[0].Password == "SYNTHETIC-OLD");
    }
}
