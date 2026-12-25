using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Entryleaf;

internal static partial class Import
{
    private const string Header = "name,url,username,password";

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

        var demo = new MemoryVault();
        var input = existing.ToArray();
        demo.Start(input);
        var snapshot = demo.Entries;
        input[0] = DemoStorage.Sample(0);
        demo.Append(input);
        Check(snapshot.SequenceEqual(existing) && demo.Entries.Length == 2 && demo.Entries[0] == existing[0]);
        demo.Lock();
        Check(demo.Locked && demo.Entries.IsEmpty);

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
        Reject(new byte[Csv.MaxBytes + 1], "INPUT_SIZE");
        Reject(Bytes(start + row + "\n" + row.Replace("SYNTHETIC", "REJECT")), "FIXTURE_ONLY");
        Reject(Bytes(start + row.Replace(".example", ".invalid")), "FIXTURE_ONLY");
        Reject(Bytes(start + row.Replace("demo-", "")), "FIXTURE_ONLY");
        Reject(Bytes(start + row + ",x"), "COLUMN_COUNT");
        Reject(Bytes(start + row + "\0"), "NUL_CHARACTER");
        Reject(Bytes(start + "\"unfinished"), "CSV_SYNTAX");
        Reject(Bytes(start + "\"x\"x"), "CSV_SYNTAX");
        Reject(Bytes(start + row + "\r"), "CSV_SYNTAX");
        Reject(Bytes(start + new string('x', Csv.MaxField + 1)), "FIELD_SIZE");
        Reject(Bytes(start + string.Concat(Enumerable.Repeat(row + "\n", Csv.MaxRows + 1))), "ROW_LIMIT");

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
