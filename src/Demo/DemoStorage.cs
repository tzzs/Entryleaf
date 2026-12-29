using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Entryleaf;

// Only fixed, public demo identifiers cross the process boundary. No file
// arguments, user-entered keys, CSV contents or generic KDBX reader.
internal sealed class DemoStorage
{
    const string Origin = "https://garden.example";
    static readonly Account[] BaseSamples = [
        new(Origin,"demo-jade","SYNTHETIC-garden"),
        new(Origin,"demo-iris","SYNTHETIC-ONE"),
        new(Origin,"demo-fern","SYNTHETIC-TWO"),
        new(Origin,"demo-chrome","SYNTHETIC-CHROME"),
        new(Origin,"demo-edge","SYNTHETIC-EDGE"),
        // Keep these indices stable across the CSV allowlist and the pinned fixture helper.
        new(Origin,"demo-luna","SYNTHETIC-GARDEN-LUNA"),
        new(Origin,"demo-milo","SYNTHETIC-GARDEN-MILO"),
        new(Origin,"demo-sage","SYNTHETIC-GARDEN-SAGE"),
        new("https://atlas.example","demo-luna","SYNTHETIC-ATLAS-LUNA"),
        new("https://atlas.example","demo-noah","SYNTHETIC-ATLAS-NOAH"),
        new("https://atlas.example","demo-iris","SYNTHETIC-ATLAS-IRIS"),
        new("https://studio.example","demo-lyra","SYNTHETIC-STUDIO-LYRA"),
        new("https://studio.example","demo-echo","SYNTHETIC-STUDIO-ECHO"),
        new("https://studio.example","demo-luna","SYNTHETIC-STUDIO-LUNA"),
        new(Origin,"demo-luna","SYNTHETIC-GARDEN-LUNA-EDGE")
    ];
    // The first 15 IDs stay unchanged. The next three blocks add the
    // password variant, the username variant, then both respectively.
    static readonly Account[] Catalog = Enumerable.Range(0, 4)
        .SelectMany(variant => BaseSamples.Select(sample => sample with {
            Password = (variant & 1) != 0 ? sample.Password + "-V2" : sample.Password,
            Username = (variant & 2) != 0 ? sample.Username + "-02" : sample.Username
        })).ToArray();

    static readonly Dictionary<Account, int> Indices = Catalog.Select((entry, i) => (entry, i))
        .ToDictionary(pair => pair.entry, pair => pair.i);

    internal static Account Sample(int index) => Catalog[index];
    internal static int IndexOf(Account account) => Indices.GetValueOrDefault(account, -1);

    static bool ValidMask(long bits)
    {
        if (bits < 0 || bits >= (1L << Catalog.Length)) return false;
        var identities = new HashSet<(string Origin, string Username)>();
        for (int i = 0; i < Catalog.Length; i++)
        {
            if ((bits & (1L << i)) == 0) continue;
            var entry = Catalog[i];
            if (!identities.Add((entry.Origin, entry.Username))) return false;
        }
        return true;
    }

    static bool ValidRevision(string? revision) =>
        revision != null && Regex.IsMatch(revision, @"\A[0-9a-fA-F]{64}\z");

    readonly string? directory;
    internal string DataDirectory => directory ?? throw new IOException("Demo storage unavailable");
    readonly string helper = Path.Combine(AppContext.BaseDirectory,"Entryleaf.Vault.exe");

    internal sealed record State(long Mask,string Revision,long Pins=0)
    {
        public Account[] Rows() => Catalog.Where((_,i)=>(Mask & (1L<<i))!=0).ToArray();
    }
    internal static long Encode(IEnumerable<Account> entries)
    {
        long result=0;
        foreach(var e in entries)
        {
            int index=IndexOf(e);
            if (index<0 || (result & (1L<<index))!=0) throw new InvalidDataException();
            result |= 1L<<index;
        }
        if (!ValidMask(result)) throw new InvalidDataException();
        return result;
    }
    internal DemoStorage(Guid? testId=null)
    {
        if (testId is Guid id)
        {
            directory = Path.Combine(AppContext.BaseDirectory, $"flow-{id:N}");
            return;
        }
        directory = UserDirectory(AppContext.BaseDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }

    internal static string? UserDirectory(string application, string local, string profile)
    {
        if (!Path.IsPathFullyQualified(local)) return null;
        // Preserve an existing per-user installation. Never adopt shared state
        // from Program Files or require write access to the installation.
        if (Path.IsPathFullyQualified(profile) && Path.GetFullPath(application).StartsWith(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(profile)) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase))
        {
            string legacy = Path.Combine(application, "demo-data");
            if (Directory.Exists(legacy)) return legacy;
        }
        return Path.Combine(local, "Entryleaf-Demo");
    }

    internal void PrepareDirectory()
    {
        LocalPath.Check(Path.GetDirectoryName(DataDirectory)!);
        Directory.CreateDirectory(DataDirectory);
        LocalPath.Check(DataDirectory);
    }

    internal bool Exists => directory != null && File.Exists(Path.Combine(directory,"demo.kdbx"));
    internal bool HasBackup => directory != null && File.Exists(Path.Combine(directory,"backup.kdbx"));

    public bool Current(State snapshot, bool backup=false)
    {
        try
        {
            var path=Path.Combine(DataDirectory,backup ? "backup.kdbx" : "demo.kdbx");
            LocalPath.Check(path);
            using var f=File.OpenRead(path);
            return f.Length is >0 and <= 65536 && Convert.ToHexString(SHA256.HashData(f))
                .Equals(snapshot.Revision,StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception) { return false; }
    }

    internal async Task<State> Run(string command, int keyIndex, State? prior=null, long? mask=null, State? expectedBackup=null)
    {
        bool update = command is "save" or "merge" or "edit" or "delete" or "pin";
        if (expectedBackup != null && (command is not ("backup" or "restore") ||
            !ValidMask(expectedBackup.Mask) || (expectedBackup.Pins & ~expectedBackup.Mask)!=0 ||
            !ValidRevision(expectedBackup.Revision))) throw new InvalidDataException();
        if (keyIndex is <0 or >1 || (!update && command is not ("create" or "open" or "backup" or "restore" or "inspect")))
            throw new InvalidOperationException();
        if (prior != null && (!ValidMask(prior.Mask) || (prior.Pins & ~prior.Mask)!=0 || !ValidRevision(prior.Revision)))
            throw new InvalidDataException();
        if (update)
        {
            if (prior == null || !mask.HasValue || !ValidMask(mask.Value) ||
                (command=="pin" && (mask.Value==0 || (mask.Value & (mask.Value-1))!=0 || (mask.Value & ~prior.Mask)!=0)))
                throw new InvalidDataException();
        }
        else if (command is "backup" or "restore" or "inspect")
        {
            // Only recovery of a missing primary may use the sentinel 0 -.
            if ((prior == null && command != "restore") || (mask.HasValue && mask.Value != (prior?.Mask ?? 0)))
                throw new InvalidDataException();
        }
        else if (mask.HasValue || prior != null) throw new InvalidDataException();
        LocalPath.Check(helper);
        using var executable=File.OpenRead(helper);
        if (Convert.ToHexString(SHA256.HashData(executable))!=BuiltVault.SHA256) throw new IOException();
        PrepareDirectory();
        var start=new ProcessStartInfo(helper) {
            WorkingDirectory=DataDirectory, UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardOutput=true, RedirectStandardError=true
        };
        start.Environment.Remove("GODEBUG");
        start.Environment["GOTRACEBACK"]="none";
        start.ArgumentList.Add(command);
        start.ArgumentList.Add(keyIndex==0 ? "A" : "B");
        if (update || command is "backup" or "restore" or "inspect")
        {
            start.ArgumentList.Add((mask ?? prior?.Mask ?? 0).ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add(prior?.Revision ?? "-");
            if (expectedBackup != null) start.ArgumentList.Add(expectedBackup.Revision);
            else if (command=="backup") start.ArgumentList.Add("-");
        }
        using var child=Process.Start(start) ?? throw new IOException();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var output=child.StandardOutput.ReadToEndAsync(timeout.Token);
        var errors=child.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await child.WaitForExitAsync(timeout.Token);
            var line=(await output).TrimEnd('\r','\n');
            // Fixed response, optionally followed by the subset of entries tagged Favorite.
            if (child.ExitCode!=0 || (await errors).Length>0 || line.Length>107) throw new InvalidDataException();
            var fields=line.Split(' ');
            long pins = 0;
            if (fields.Length is not (3 or 4) || fields[0]!="OK" ||
                (fields.Length==4 && (!long.TryParse(fields[3],NumberStyles.None,CultureInfo.InvariantCulture,out pins) ||
                    pins<=0 || pins.ToString(CultureInfo.InvariantCulture)!=fields[3])) ||
                !long.TryParse(fields[1],NumberStyles.None,CultureInfo.InvariantCulture,out long bits) ||
                bits.ToString(CultureInfo.InvariantCulture)!=fields[1] ||
                !ValidMask(bits) || !ValidRevision(fields[2])) throw new InvalidDataException();
            var state=new State(bits,fields[2],pins);
            if ((pins & ~bits)!=0 || (command=="create" && bits!=0) ||
                (command=="pin" && (bits!=prior!.Mask || pins!=(prior.Pins ^ mask!.Value))) ||
                (update && command!="pin" && bits!=mask) ||
                (command=="backup" && (state!=prior || !Current(state,true))) ||
                (command=="restore" && expectedBackup!=null && state!=expectedBackup) ||
                (command=="inspect" && !Current(prior!)) || !Current(state,command=="inspect"))
                throw new InvalidDataException();
            return state;
        }
        catch (OperationCanceledException)
        {
            if (!child.HasExited) child.Kill();
            throw;
        }
    }
}
