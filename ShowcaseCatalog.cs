using System.Collections.Generic;

namespace Entryleaf;

// Display-only fixtures, never linked to a login target or a vault. Domains are plain labels.
internal sealed record ShowcaseEntry(string Site, string Domain, string Alias, string Masked,
    string Group, bool Favorite);

internal static class ShowcaseCatalog
{
    internal static ShowcaseEntry[] Create()
    {
        var entries = new List<ShowcaseEntry>(128);
        void Add(string site, string domain, string name, int suffix, bool favorite = false)
        {
            string number = suffix.ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
            string host = domain.Split('.')[0];
            entries.Add(new(site, domain, $"demo-{name}-{host}-{number}", $"{name[..2]}••{number}", "", favorite));
        }

        // Match the first 16 visible rows of the approved design, including two logins at one site.
        Add("GitHub", "github.com", "mira", 7, true);
        Add("GitHub", "github.com", "robin", 41);
        Add("Google", "accounts.google.com", "luna", 24);
        Add("Figma", "figma.com", "june", 38);
        Add("Notion", "notion.so", "alex", 86);
        Add("Microsoft", "login.live.com", "sora", 12);
        Add("哔哩哔哩", "bilibili.com", "yuki", 33);
        Add("淘宝", "taobao.com", "hana", 59);
        Add("Linear", "linear.app", "lian", 52);
        Add("Slack", "slack.com", "qing", 63);
        Add("Vercel", "vercel.com", "tess", 23);
        Add("Dropbox", "dropbox.com", "anna", 17);
        Add("GitLab", "gitlab.com", "hugo", 96);
        Add("Discord", "discord.com", "kemi", 32);
        Add("Spotify", "spotify.com", "zoe", 48);
        Add("Zoom", "zoom.us", "fern", 91);

        (string Name, int Suffix)[] garden =
        [
            ("mira", 7), ("robin", 41), ("luna", 24), ("june", 38), ("alex", 86), ("sora", 12),
            ("yuki", 33), ("hana", 59), ("lian", 52), ("qing", 63), ("theo", 56), ("nora", 69),
            ("evan", 15), ("cora", 82), ("vera", 18), ("leo", 45), ("iris", 74), ("otto", 27)
        ];
        foreach (var (name, suffix) in garden)
            Add("Garden", "garden.example", name, suffix, name == "mira");

        // A mix of five- and six-account sites keeps the directory at 32 sites and 128 records.
        string[] sites =
        [
            "Atlas", "Studio", "Northstar", "Paperlane", "Cobalt", "Meadow", "Inkstone", "Amberly",
            "Bayleaf", "Cloudmill", "Driftwood", "Emberly", "Fieldnote", "Grove", "Harbor", "Zephyr"
        ];
        for (int i = 0; i < sites.Length; ++i)
        {
            string site = sites[i];
            int count = i < 2 ? 5 : 6;
            for (int j = 0; j < count; ++j)
            {
                var (name, suffix) = garden[j];
                Add(site, site.ToLowerInvariant() + ".example", name, (suffix + i + 1) % 100, i < 6 && j == 0);
            }
        }
        return entries.ToArray();
    }
}
