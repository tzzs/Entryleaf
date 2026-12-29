using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Product = Entryleaf.WindowsBrowserSources.Product;

namespace Entryleaf;

internal static class BrowserImportChecks
{
    private const string Header = "url,username,password\n";
    private static byte[] Bytes(string csv) => Encoding.UTF8.GetBytes(csv);

    private static void Check(bool ok)
    {
        if (!ok) throw new InvalidOperationException("BROWSER_IMPORT_TEST_FAILED");
    }

    private static void Reject(string code, Action action)
    {
        try { action(); }
        catch (InvalidDataException ex) when (ex.Message == code) { return; }
        throw new InvalidOperationException("BROWSER_IMPORT_EXPECTED_" + code);
    }

    internal static void Run()
    {
        FieldsAndUrls();
        ConflictsAndSelection();
        AmbiguousGroups();
        SyntaxAndLimits();
    }

    private static void FieldsAndUrls()
    {
        using var buffers = new CredentialBuffers();
        var chrome = BrowserImport.Preview(Bytes("\uFEFF\"name\",url,username,password,note\r\n"
            + "\"站点,一\",https://garden.example/a,\" 访客,甲 \",\" a,\"\"b\"\"\nc \",\" 行一\r\n行二 \"\r\n"
            + ",http://garden.example/@ok,,  ,"), Product.Chrome, [], buffers);
        var first = new BrowserCredential("站点,一", "https://garden.example/a", " 访客,甲 ", " a,\"b\"\nc ",
            " 行一\r\n行二 ", Product.Chrome);
        var emptyUser = new BrowserCredential("", "http://garden.example/@ok", "", "  ", "", Product.Chrome);
        Check(chrome.Added.SequenceEqual([first, emptyUser]) && chrome.Skipped == 0);
        Check(BrowserCredential.ValidatedOrigin(emptyUser) == "http://garden.example");
        Check(BrowserCredential.ValidatedOrigin(first with { Note = "a\0b" }) == null);
        Check(BrowserCredential.ValidatedOrigin(first with { Username = new string('x', 16_385) }) == null);
        Check(BrowserCredential.ValidatedOrigin(first with { Source = (Product)99 }) == null);

        var standard = BrowserImport.Preview(Bytes("name,url,username,password\r\n"
            + "Garden,https://garden.example/,user,pass\r\n"), Product.Edge, [], buffers);
        Check(standard.Added.Single() == new BrowserCredential("Garden", "https://garden.example/", "user", "pass", "", Product.Edge));

        var edge = BrowserImport.Preview(Bytes("Password,Username,URL\n"
            + "a,b,https://guest@garden.example/\na,b,https://@garden.example/\n"
            + "a,b,file:///local\na,b,android://app\na,b,/relative\na,b,https://bad host/\n"
            + ",b,https://garden.example/\npass,user,https://[::1]:8443/?q=@"), Product.Edge, [], buffers);
        Check(edge.Skipped == 7 && edge.Ambiguous == 0 && edge.Duplicates == 0);
        Check(edge.Added.Single() == new BrowserCredential("", "https://[::1]:8443/?q=@", "user", "pass", "", Product.Edge));
        Check(edge.Added.Single().Origin == "https://[::1]:8443");
        var row = chrome.Added[0];
        Check(row.Password.ToString() == "[redacted]" && row.Username.Valid);
        buffers.Dispose();
        Check(!row.Username.Span.ContainsAnyExcept('\0') && !row.Password.Span.ContainsAnyExcept('\0') &&
            !row.Note.Span.ContainsAnyExcept('\0') && !row.Password.Valid);
        Check(BrowserCredential.ValidatedOrigin(first with { Username = default }) == null);
        Check(BrowserCredential.ValidatedOrigin(first with { Note = default }) == null);
        using var reader = Csv.Cells(Bytes(Header + "https://a.example,u,\"a\"\"b\"")).GetEnumerator();
        Check(reader.MoveNext() && reader.MoveNext());
        var field = reader.Current.Fields[2];
        Check(field.Span.SequenceEqual("a\"b"));
        reader.Dispose();
        Check(!field.Span.ContainsAnyExcept('\0'));
    }

    private static void ConflictsAndSelection()
    {
        using var buffers = new CredentialBuffers();
        var a = new BrowserCredential("A", "https://bücher.example:443/old", "Alex", "old-a", "keep", Product.Chrome);
        var b = new BrowserCredential("B", "https://studio.example", "Ben", "old-b", "", Product.Chrome);
        var c = new BrowserCredential("C", "https://other.example", "Cat", "same", "kept", Product.Chrome);
        BrowserCredential[] original = [a, b, c];
        var plan = BrowserImport.Preview(Bytes(Header
            + "https://studio.example/new,Ben,new-b\nHTTPS://XN--BCHER-KVA.EXAMPLE/,Alex,new-a\n"
            + "https://bücher.example/other,Alex,new-a\nhttps://other.example/,Cat,same\n"
            + "https://studio.example,ben,p\nhttp://studio.example,Ben,p\nhttps://studio.example:8443,Ben,p\n"
            + "https://studio.example/again,ben,p"), Product.Edge, original, buffers);
        var newB = new BrowserCredential("", "https://studio.example/new", "Ben", "new-b", "", Product.Edge);
        var newA = new BrowserCredential("", "HTTPS://XN--BCHER-KVA.EXAMPLE/", "Alex", "new-a", "", Product.Edge);
        var lower = new BrowserCredential("", "https://studio.example", "ben", "p", "", Product.Edge);
        var http = lower with { Url = "http://studio.example", Username = "Ben" };
        var port = http with { Url = "https://studio.example:8443" };
        Check(plan.Added.SequenceEqual([lower, http, port]) && plan.Conflicts.SequenceEqual([newB, newA]));
        Check(plan.Duplicates == 3 && plan.Skipped == 0 && plan.Ambiguous == 0);
        Check(plan.Merge(new HashSet<int> { 1 }).SequenceEqual([newA, b, c, lower, http, port]));
        Check(original.SequenceEqual([a, b, c]));
        Reject("REPLACEMENT_INDEX", () => plan.Merge(new HashSet<int> { -1 }));
        Reject("REPLACEMENT_INDEX", () => plan.Merge(new HashSet<int> { 0, 2 }));
        original[0] = b;
        plan.Conflicts[0] = c;
        plan.Added[0] = c;
        Check(plan.Merge(new HashSet<int>()).SequenceEqual([a, b, c, lower, http, port]));
        Check(plan.Merge(new HashSet<int> { 0 }).SequenceEqual([a, newB, c, lower, http, port]));
        Reject("VAULT_INVALID", () => BrowserImport.Preview(Bytes(Header), Product.Edge, [a, newA], buffers));
    }

    private static void AmbiguousGroups()
    {
        using var buffers = new CredentialBuffers();
        var saved = new BrowserCredential("A", "https://a.example", "u", "old", "", Product.Edge);
        var plan = BrowserImport.Preview(Bytes(Header
            + "https://a.example,u,old\nhttps://b.example,,one\nhttps://a.example/path,u,new\n"
            + "https://b.example,,two\nhttps://a.example,u,old\nhttps://bad.example,u,\nhttps://c.example,,ok"),
            Product.Chrome, [saved], buffers);
        var good = new BrowserCredential("", "https://c.example", "", "ok", "", Product.Chrome);
        Check(plan.Ambiguous == 5 && plan.Skipped == 6 && plan.Duplicates == 0);
        Check(plan.Conflicts.Length == 0 && plan.Added.Single() == good);
        Check(plan.Merge(new HashSet<int>()).SequenceEqual([saved, good]));

        // A late disagreement must remove the entire group without shifting
        // the replacement indices of the remaining, interleaved identities.
        var second = saved with { Username = "v" };
        var mixed = BrowserImport.Preview(Bytes(Header +
            "https://a.example,u,first\nhttps://a.example,v,new\nhttps://a.example,u,first\n" +
            "https://a.example/second,v,new\nhttps://a.example,u,other"), Product.Chrome, [saved, second], buffers);
        Check(mixed.Ambiguous == 3 && mixed.Skipped == 3 && mixed.Duplicates == 1);
        Check(mixed.Conflicts.Single().Username == "v");
        Check(mixed.Merge(new HashSet<int> { 0 }).SequenceEqual([saved,
            new BrowserCredential("", "https://a.example", "v", "new", "", Product.Chrome)]));
    }

    private static void SyntaxAndLimits()
    {
        using var buffers = new CredentialBuffers();
        BrowserImport Preview(byte[] data) => BrowserImport.Preview(data, Product.Chrome, [], buffers);
        const string row = "https://a.example,u,p\n";
        Reject("HEADER", () => Preview([]));
        Reject("HEADER", () => Preview(Bytes("url,username,username,password")));
        Reject("HEADER", () => Preview(Bytes("name,url,password")));
        Reject("INPUT_ENCODING", () => Preview([.. Bytes(Header + row), 0xc0, 0xaf]));
        Reject("NUL_CHARACTER", () => Preview(Bytes(Header + row + "\0")));
        Reject("INPUT_SIZE", () => Preview(new byte[2 * 1024 * 1024 + 1]));
        Reject("CSV_SYNTAX", () => Preview(Bytes(Header + row + "\"unfinished")));
        Reject("COLUMN_COUNT", () => Preview(Bytes(Header + row + "a,b")));
        Reject("BROWSER_SOURCE", () => BrowserImport.Preview(Bytes(Header), (Product)99, [], buffers));
        var longRow = Header + "https://a.example,u," + new string('x', 16_384);
        Check(Preview(Bytes(longRow)).Added.Single().Password.Length == 16_384);
        Reject("FIELD_SIZE", () => Preview(Bytes(longRow + "x")));
        var quoted = Header + "https://a.example,u,\"" + new string('x', Csv.MaxField - 1);
        Check(Preview(Bytes(quoted + "\"\"\"")).Added.Single().Password == new string('x', Csv.MaxField - 1) + "\"");
        Reject("FIELD_SIZE", () => Preview(Bytes(quoted + "x\"\"\"")));
        Reject("FIELD_SIZE", () => Preview(Bytes(quoted + "\"\"y\"")));
        Reject("CSV_SYNTAX", () => Preview(Bytes(Header + "https://a.example,u,un\"quoted")));
        Reject("CSV_SYNTAX", () => Preview(Bytes(Header + "https://a.example,u,\"end\"tail")));
        var full = Header + string.Concat(Enumerable.Range(0, 10_000).Select(i => $"https://a.example,u{i},p\n"));
        var saved = Preview(Bytes(full)).Merge(new HashSet<int>());
        Check(saved.Length == 10_000);
        Reject("ROW_LIMIT", () => Preview(Bytes(full + row)));
        var extra = BrowserImport.Preview(Bytes(Header + row), Product.Edge, saved, buffers);
        Reject("VAULT_CAPACITY", () => extra.Merge(new HashSet<int>()));
        var update = BrowserImport.Preview(Bytes(Header + "https://a.example,u0,new"), Product.Edge, saved, buffers);
        var replaced = update.Merge(new HashSet<int> { 0 });
        Check(replaced.Length == 10_000 && replaced[0].Password == "new" && saved[0].Password == "p");
    }
}
