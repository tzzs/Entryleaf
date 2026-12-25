#if PARTNER_CHECK
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Entryleaf;

// Isolated test fixture only. The transport supplies current from trusted window/session checks.
// Only public catalog numbers may be returned. The partner applies its own fixed test data.
internal sealed class PartnerSession
{
    readonly object gate = new();
    readonly DemoStorage storage;
    DemoStorage.State? snapshot;
    int[] choices;
    int sequence;
    long? offeredAt;

    PartnerSession(DemoStorage store, DemoStorage.State opened)
    {
        storage = store;
        snapshot = opened;
        choices = opened.Rows().Where(item => item.Origin == DemoSites.Origin(DemoSite.Garden))
            .Select(DemoStorage.IndexOf)
            .OrderByDescending(id => (opened.Pins & (1L << id)) != 0)
            .ToArray();
        if (choices is not [6, 5]) throw new InvalidDataException();
    }

    internal static async Task<PartnerSession> Create()
    {
        var store = new DemoStorage(Guid.NewGuid());
        const long seeded = (1L << 5) | (1L << 6) | (1L << 8);
        var empty = await store.Run("create", 0);
        var saved = await store.Run("save", 0, empty, seeded);
        var pinned = await store.Run("pin", 0, saved, 1L << 6);
        var opened = await store.Run("open", 0);
        if (opened != pinned || opened.Mask != seeded || opened.Pins != (1L << 6) || !store.Current(opened))
            throw new InvalidDataException();
        return new PartnerSession(store, opened);
    }

    internal void Lock()
    {
        lock (gate)
        {
            offeredAt = null;
            snapshot = null;
            choices = [];
        }
    }

    internal string Reply(string request, bool current, long nowMs)
    {
        lock (gate)
        {
            // Every request consumes the previous offer, including a malformed selection.
            long? start = offeredAt;
            offeredAt = null;
            if (request == "LOCK") { Lock(); return "LOCKED"; }
            if (request == "CANCEL") return "CLOSED";
            if (!current || nowMs < 0 || snapshot == null || request is null or { Length: > 32 })
                return "DENY";
            if (!storage.Current(snapshot)) { Lock(); return "DENY"; }

            if (request == "LIST Garden")
            {
                if (sequence == int.MaxValue) { Lock(); return "DENY"; }
                offeredAt = nowMs;
                string next = (++sequence).ToString(CultureInfo.InvariantCulture);
                return $"OFFER {next} {choices[0]} {choices[1]}";
            }

            if (start is not long issued || nowMs < issued || nowMs - issued >= 15000)
                return "DENY";
            string turn = sequence.ToString(CultureInfo.InvariantCulture);
            foreach (int id in choices)
                if (request == $"PICK {turn} {id}") return $"ALLOW {id}";
            return "DENY";
        }
    }

    internal static async Task<int> CheckPolicy()
    {
        var session = await Create();
        int count = 0;
        void Check(string request, string expected, long now, bool current = true)
        {
            if (session.Reply(request, current, now) != expected)
                throw new InvalidOperationException($"Partner check {count + 1} failed");
            ++count;
        }

        Check("PICK 1 6", "DENY", 0);
        Check("LIST Atlas", "DENY", 1);
        Check("LIST garden", "DENY", 2);
        Check("LIST Garden", "DENY", 3, false);
        Check("LIST Garden", "OFFER 1 6 5", 4);
        Check("PICK 1 8", "DENY", 5);
        Check("PICK 1 5", "DENY", 6);
        Check("LIST Garden", "OFFER 2 6 5", 7);
        Check("PICK 2 6", "ALLOW 6", 8);
        Check("PICK 2 6", "DENY", 9);
        Check("LIST Garden", "OFFER 3 6 5", 10);
        Check("PICK 3 5", "ALLOW 5", 15009);
        Check("LIST Garden", "OFFER 4 6 5", 15010);
        Check("PICK 4 5", "DENY", 30010);
        Check("LIST Garden", "OFFER 5 6 5", 30011);
        Check("PICK 5 6", "DENY", 30010);
        Check("LIST Garden", "OFFER 6 6 5", 30012);
        Check("LIST Garden", "OFFER 7 6 5", 30013);
        Check("PICK 6 6", "DENY", 30014);
        Check("PICK 7 6", "DENY", 30015);
        Check("LIST Garden", "OFFER 8 6 5", 30016);
        Check("PICK 8 6", "DENY", 30017, false);
        Check("PICK 8 6", "DENY", 30018);
        Check("LIST Garden", "OFFER 9 6 5", 30019);
        Check("CANCEL", "CLOSED", 30020, false);
        Check("PICK 9 5", "DENY", 30021);
        Check("LIST Garden", "OFFER 10 6 5", 30022);
        Check("PICK 010 5", "DENY", 30023);
        Check("PICK 10 5", "DENY", 30024);
        Check("LIST Garden", "OFFER 11 6 5", 30025);
        Check("LOCK", "LOCKED", 30026, false);
        Check("PICK 11 6", "DENY", 30027);
        Check("LIST Garden", "DENY", 30028);

        // A legitimate concurrent write, even a star change, makes the in-flight revision stale.
        session = await Create();
        Check("LIST Garden", "OFFER 1 6 5", 0);
        await session.storage.Run("pin", 0, session.snapshot!, 1L << 5);
        Check("PICK 1 6", "DENY", 1);
        Check("LIST Garden", "DENY", 2);
        return count;
    }
}
#endif
