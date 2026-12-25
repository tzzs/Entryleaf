using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Entryleaf;

public partial class Shell
{
    // Each phase runs in a separate process with the same isolated helper directory.
    async Task<int> CheckManagementData(string phase)
    {
        if (phase is not ("create" or "reopen" or "verify")) return 2;
        var dir = Directory.CreateDirectory(Path.GetFullPath("preview/compact-management"));
        string log = Path.Combine(dir.FullName, "data-" + phase + ".txt");
        File.WriteAllText(log, "");
        string chrome = Path.GetFullPath("samples/batch/chrome.batch.csv");
        string edge = Path.GetFullPath("samples/batch/edge.batch.csv");
        string step = "startup";

        void Check(string label, bool ok)
        {
            step = label;
            if (!ok) throw new InvalidOperationException();
            File.AppendAllText(log, label + " PASS\n");
        }

        // Derive expected masks independently of Encode, including high bits.
        static long Bits(params int[] ids) => ids.Aggregate(0L, (mask, id) => mask | (1L << id));
        static long Swap(long mask, int oldId, int newId) => (mask & ~Bits(oldId)) | Bits(newId);
        void Exact(string label, DemoStorage.State state, long expected)
        {
            step = label;
            var rows = state.Rows();
            var expectedRows = Enumerable.Range(0, 60).Where(i => (expected & Bits(i)) != 0)
                .Select(DemoStorage.Sample).ToArray();
            Check(label, storage.Current(state) && state.Mask == expected &&
                DemoStorage.Encode(rows) == expected && rows.Length == expectedRows.Length &&
                expectedRows.All(row => rows.Contains(row)));
        }
        async Task Refuse(string label, string operation, DemoStorage.State current, long next,
            DemoStorage.State? prior = null)
        {
            step = label;
            try { await storage.Run(operation, 0, prior ?? current, next); }
            catch (InvalidDataException)
            {
                Check(label, storage.Current(current));
                return;
            }
            throw new InvalidOperationException();
        }
        static bool Conflicting(int a, int b)
        {
            try { DemoStorage.Encode([DemoStorage.Sample(a), DemoStorage.Sample(b)]); }
            catch (InvalidDataException) { return true; }
            return false;
        }

        long edgeOnly = Bits(7, 8, 10, 12, 13, 14);
        long kept = edgeOnly | Bits(6, 9, 11);
        long original = Swap(kept, 14, 5);
        long deleted = (original | Bits(53)) & ~Bits(13);
        try
        {
            Check("detached shell starts locked", !IsVisible && locked && accounts.Length == 0);
            if (phase == "create")
            {
                Check("isolated empty store", !storage.Exists && !storage.HasBackup);
                step = "variant catalog";
                for (int id = 0; id < 60; id++)
                {
                    var basis = DemoStorage.Sample(id % 15);
                    var expected = new Account(basis.Origin, basis.Username + (id >= 30 ? "-02" : ""),
                        basis.Password + (id % 30 >= 15 ? "-V2" : ""));
                    if (DemoStorage.Sample(id) != expected || DemoStorage.IndexOf(expected) != id ||
                        DemoStorage.Encode([expected]) != Bits(id)) throw new InvalidOperationException();
                }
                Check("all sixty variants round trip", true);
                Check("duplicate keys rejected across variants", Conflicting(5, 14) &&
                    Conflicting(8, 23) && Conflicting(35, 59) && Conflicting(38, 53));
                step = "create helper database";
                var empty = await storage.Run("create", 0);
                Exact("initial database empty", empty, 0);
                step = "Edge preview";
                var first = Import.BrowserPreview(edge, empty.Rows(), "Edge");
                Check("Edge first six accepted", first.Added.Length == 6 && first.Conflicts == 0 &&
                    first.Changed == 0 && DemoStorage.Encode(first.Added) == edgeOnly);
                step = "Edge save";
                var saved = await storage.Run("save", 0, empty, DemoStorage.Encode(first.Added));
                Exact("Edge six persisted", saved, edgeOnly);

                step = "Chrome preview";
                var changed = new List<Account>();
                var second = Import.BrowserPreview(chrome, saved.Rows(), "Chrome",
                    (item, skip, different) => { if (skip && different) changed.Add(item); });
                Check("Chrome adds three and flags one changed key", second.Conflicts == 3 &&
                    second.Changed == 1 && changed.SequenceEqual(new[] { DemoStorage.Sample(5) }) &&
                    DemoStorage.Encode(second.Added) == Bits(6, 9, 11) && storage.Current(saved));
                step = "Chrome append";
                var preserved = await storage.Run("save", 0, saved, DemoStorage.Encode([.. saved.Rows(), .. second.Added]));
                Exact("append keeps first version across three sites", preserved, kept);
                await Refuse("append cannot replace", "save", preserved, original);
                await Refuse("edit cannot switch base", "edit", preserved, original);
                await Refuse("edit cannot switch site", "edit", preserved, Swap(kept, 14, 38));
                await Refuse("merge cannot remove unrelated key", "merge", preserved, original & ~Bits(7));
                await Refuse("merge cannot add edited variant", "merge", preserved, kept | Bits(53));
                await Refuse("stale revision cannot merge", "merge", preserved, original,
                    preserved with { Revision = saved.Revision });
                step = "Chrome merge";
                var merged = await storage.Run("merge", 0, preserved, original);
                Exact("merge replaces only matching origin and name", merged, original);
                step = "baseline backup";
                Check("verified baseline backup", await storage.Run("backup", 0, merged) == merged && storage.HasBackup);
                await Refuse("two edits refused", "edit", merged, Swap(Swap(original, 5, 20), 8, 53));
                await Refuse("merge refuses edited replacement", "merge", merged, Swap(original, 5, 20));
                step = "edit one value";
                var edited = await storage.Run("edit", 0, merged, Swap(original, 5, 20));
                Exact("edit leaves namesakes on other sites intact", edited, Swap(original, 5, 20));
                await Refuse("stale revision cannot edit", "edit", edited, Swap(edited.Mask, 8, 53),
                    edited with { Revision = merged.Revision });
                step = "rename and edit";
                var renamed = await storage.Run("edit", 0, edited, Swap(edited.Mask, 8, 53));
                Exact("rename and value edit persist together", renamed, Swap(Swap(original, 5, 20), 8, 53));

                step = "reimport after rename";
                changed.Clear();
                var again = Import.BrowserPreview(chrome, renamed.Rows(), "Chrome",
                    (item, skip, different) => { if (skip && different) changed.Add(item); });
                Check("original name available and separate conflict detected",
                    again.Added.SequenceEqual(new[] { DemoStorage.Sample(8) }) && again.Conflicts == 5 &&
                    again.Changed == 1 && changed.SequenceEqual(new[] { DemoStorage.Sample(5) }));
                var next = renamed.Rows().Where(a => !changed.Any(c => c.Origin == a.Origin &&
                    c.Username == a.Username)).Concat(changed).Concat(again.Added).ToArray();
                step = "combined merge";
                var imported = await storage.Run("merge", 0, renamed, DemoStorage.Encode(next));
                Exact("combined merge restores original and keeps renamed copy", imported, original | Bits(53));
                await Refuse("rename into existing key refused", "edit", imported, Swap(imported.Mask, 53, 23));
                await Refuse("delete cannot remove two rows", "delete", imported, deleted & ~Bits(53));
                await Refuse("delete cannot replace a row", "delete", imported, Swap(deleted, 5, 20));
                await Refuse("stale revision cannot delete", "delete", imported, deleted,
                    imported with { Revision = renamed.Revision });
                step = "delete one row";
                Exact("single deletion leaves other sites intact",
                    await storage.Run("delete", 0, imported, deleted), deleted);
            }
            else
            {
                step = "reopen helper database";
                var opened = await storage.Run("open", 0);
                if (phase == "reopen")
                {
                    Exact("restart preserves renamed copy and deletion", opened, deleted);
                    var preview = Import.BrowserPreview(edge, opened.Rows(), "Edge");
                    Check("only deleted key available to import again", preview.Changed == 1 &&
                        preview.Conflicts == 5 && preview.Added.SequenceEqual(new[] { DemoStorage.Sample(13) }));
                    step = "restore backup";
                    Exact("restore removes rename and reverses deletion",
                        await storage.Run("restore", 0, opened), original);
                }
                else
                {
                    Exact("second restart preserves restored baseline", opened, original);
                    var preview = Import.BrowserPreview(chrome, opened.Rows(), "Chrome");
                    Check("restored Chrome preview fully identical", preview.Conflicts == 6 &&
                        preview.Added.Length == 0 && preview.Changed == 0 && storage.Current(opened));
                }
            }
            Check("detached shell stayed locked", locked && accounts.Length == 0 && !IsVisible);
            return 0;
        }
        catch (Exception)
        {
            File.AppendAllText(log, step + " FAIL\n");
            return 1;
        }
    }
}
