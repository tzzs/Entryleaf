using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Entryleaf;

internal sealed partial class BrowserTransfer
{
    // Keep the receipt outside the folder until the empty-directory removal succeeds.
    static string Receipt(string folder) => folder + ".pending";
    readonly FileStream lease;

    // Persist before handing out the path. A crash releases the exclusive handle.
    static FileStream CreateReceipt(string folder, string destination)
    {
        var file = new FileStream(Receipt(folder), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            file.Write(ProtectedData.Protect(Encoding.UTF8.GetBytes(destination), null, DataProtectionScope.CurrentUser));
            file.Flush(true);
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    static void RemoveExport(string path)
    {
        try { LocalPath.Check(path); }
        catch (FileNotFoundException) { return; }
        File.Delete(path);
    }

    static void Finish(string folder)
    {
        LocalPath.Check(folder);
        Directory.Delete(folder, recursive: false);
        File.Delete(Receipt(folder));
    }

    static bool TransferFolder(string name) => name.Length == 41 &&
        name.StartsWith("transfer-", StringComparison.OrdinalIgnoreCase) && Guid.TryParseExact(name.AsSpan(9), "N", out _);

    internal static bool IsAutomaticPath(string root, string file)
    {
        var parent = Path.GetDirectoryName(file);
        return parent != null && TransferFolder(Path.GetFileName(parent)) &&
            string.Equals(Path.GetDirectoryName(parent), root, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool Recover(string root, Action<string>? clearDestination = null)
    {
        bool clean = true;
        try
        {
            try { LocalPath.Check(root); }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
            // A crash can occur between removing the empty folder and deleting its
            // receipt. Consider both names, but never infer ownership from a name.
            var folders = new HashSet<string>(StringComparer.Ordinal);
            foreach (string entry in Directory.EnumerateFileSystemEntries(root, "transfer-*"))
            {
                string folder = entry.EndsWith(".pending", StringComparison.OrdinalIgnoreCase)
                    ? entry[..^".pending".Length] : entry;
                if (!TransferFolder(Path.GetFileName(folder)) || !folders.Add(folder)) continue;
                try { RecoverOne(folder, clearDestination); }
                catch (Exception) { clean = false; }
            }
        }
        catch (Exception) { return false; }
        return clean;
    }

    static void RecoverOne(string folder, Action<string>? clearDestination)
    {
        bool exists = true;
        try { LocalPath.Check(folder); }
        catch (FileNotFoundException) { exists = false; }
        if (exists && !ProcessHardening.IsDirectoryHardened(folder)) throw new IOException();
        string receipt = Receipt(folder);
        LocalPath.Check(receipt);
        // A sharing violation may also be a scanner or another reader after a crash.
        // Leave both files alone and keep the warning until cleanup can be verified.
        using (var held = new FileStream(receipt, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            if (held.Length is < 1 or > 4096) throw new IOException();
            byte[] bytes = new byte[held.Length];
            held.ReadExactly(bytes);
            var bound = ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
            // Never use a path decoded from disk as a deletion target.
            string chrome = Path.Combine(folder, "Chrome.csv"), edge = Path.Combine(folder, "Edge.csv");
            string target;
            if (bound.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(chrome))) target = chrome;
            else if (bound.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(edge))) target = edge;
            else throw new IOException();
            try { if (exists) RemoveExport(target); }
            finally { clearDestination?.Invoke(target); }
        }
        if (exists) Finish(folder);
        else File.Delete(receipt);
    }
}
