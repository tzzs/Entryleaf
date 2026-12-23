#if KEEPASS_INTEROP
// Built separately against the verified KeePass 2.62 .NET Framework assembly.
// Only the generated fixture bytes from this run enter the reader. No file name,
// personal key or exported content is accepted, and no field is returned to the caller.
using System;
using System.IO;
using KeePassLib;
using KeePassLib.Keys;
using KeePassLib.Resources;
using KeePassLib.Serialization;

internal static class TestReader
{
    static int Main(string[] args)
    {
        if (args.Length != 0) return 2;
        string stage = "assembly";
        try
        {
            if (typeof(PwDatabase).Assembly.GetName().Version.ToString() != "2.62.0.0") return 3;
            KeePassLib.Native.NativeLib.AllowNative = false;
            stage = "test input";
            using (var input = new BinaryReader(Console.OpenStandardInput()))
            {
                byte check = input.ReadByte();
                int n = input.ReadInt32();
                if (check > 3 || n < 512 || n > 65536) return 4;
                byte[] bytes = input.ReadBytes(n);
                if (bytes.Length != n || input.BaseStream.ReadByte() >= 0) return 4;
                stage = "read";
                if (check == 2) bytes[n-132] ^= 1;
                if (check == 3) Array.Resize(ref bytes, n-150);
                var db = new PwDatabase();
                try
                {
                    var key = new CompositeKey();
                    key.AddUserKey(new KcpPassword(check == 1 ? "PUBLIC-Entryleaf-demo-B" : "PUBLIC-Entryleaf-demo-A"));
                    db.MasterKey = key;
                    try
                    {
                        using (var data = new MemoryStream(bytes, false))
                            new KdbxFile(db).Load(data, KdbxFormat.Default, null);
                    }
                    catch (InvalidCompositeKeyException) { return check == 1 ? 0 : 11; }
                    catch (InvalidDataException error) { return (check == 2 || check == 3) && error.Message == KLRes.FileCorrupted ? 0 : 12; }
                    catch (EndOfStreamException error) { return check == 3 && error.Message == KLRes.FileCorrupted + " " + KLRes.FileIncompleteExpc ? 0 : 13; }
                    catch (IOException error)
                    {
                        // Match the official provider's integrity diagnostic, never arbitrary I/O.
                        if ((check == 2 || check == 3) && error.TargetSite != null &&
                            error.TargetSite.DeclaringType.FullName == "KeePassLib.Serialization.BinaryReaderEx" &&
                            error.TargetSite.Name == "ReadBytes" &&
                            error.Message == KLRes.FileCorrupted + " " + KLRes.FileIncompleteExpc)
                            return 0;
                        Console.Error.WriteLine("unexpected IO | source " +
                            (error.TargetSite == null ? "unknown" : error.TargetSite.DeclaringType.Name + "." + error.TargetSite.Name) +
                            " | exact corruption=" + (error.Message == KeePassLib.Resources.KLRes.FileCorrupted));
                        return 14;
                    }
                    if (check != 0) return 15;
                    stage = "metadata";
                    if (db.Name != "Entryleaf Synthetic / demo v1" || db.RootGroup.Name != "Garden") return 16;
                    stage = "fields";
                    int visited=0;
                    foreach(var e in db.RootGroup.GetEntries(true))
                    {
                        int bit;
                        string title, account, expected;
                        switch (e.Strings.ReadSafe("URL"))
                        {
                            case "https://garden.example":
                                bit=1; title="Garden Demo"; account="demo-jade"; expected="SYNTHETIC-garden"; break;
                            case "https://atlas.example":
                                bit=2; title="Atlas Demo"; account="demo-luna"; expected="SYNTHETIC-ATLAS-LUNA"; break;
                            case "https://studio.example":
                                bit=4; title="Studio Demo"; account="demo-lyra"; expected="SYNTHETIC-STUDIO-LYRA"; break;
                            default: return 17;
                        }
                        if ((visited & bit)!=0 || e.Strings.ReadSafe("Title") != title ||
                            e.Strings.ReadSafe("UserName") != account || e.Strings.ReadSafe("Password") != expected ||
                            !e.Strings.Get("Password").IsProtected || e.Tags.Contains("Favorite") != (bit==2)) return 18;
                        visited |= bit;
                    }
                    return visited == 7 ? 0 : 19;
                }
                finally { db.Close(); }
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("reader | " + stage + " | " + error.GetBaseException().GetType().FullName);
            return 20;
        }
    }
}
#endif
