using System;
using System.IO;
using System.Security.Cryptography;
using Product = Entryleaf.WindowsBrowserSources.Product;

namespace Entryleaf;

// An export destination for one visible import session. No directory enumeration,
// profile access or monitoring of the user's Downloads folder.
internal sealed class BrowserTransfer : IDisposable
{
    readonly string directory;
    readonly long deadline;
    (long Length, DateTime Modified)? previous;
    long unchangedSince;
    bool closed;
    internal string Destination { get; }
    internal bool CleanupFailed { get; private set; }
    internal bool Expired(long now) => now >= deadline;

    internal BrowserTransfer(string vaultDirectory, Product source, long now)
    {
        if (!Enum.IsDefined(source)) throw new ArgumentOutOfRangeException(nameof(source));
        DemoStorage.CheckLocal(vaultDirectory);
        directory = Path.Combine(vaultDirectory, "transfer-" + Guid.NewGuid().ToString("N"));
        if (Path.Exists(directory)) throw new IOException();
        Directory.CreateDirectory(directory);
        DemoStorage.CheckLocal(directory);
        ProcessHardening.HardenDirectory(directory);
        Destination = Path.Combine(directory, source + ".csv");
        deadline = now + 300_000;
    }

    // Poll only this exact path. Wait for a stable size and timestamp and then require
    // exclusive access, so a writer can finish even if the browser creates the file early.
    internal byte[]? TryReceive(long now)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        if (Expired(now)) { Dispose(); throw new TimeoutException(); }
        DemoStorage.CheckLocal(directory);
        FileStream stream;
        try
        {
            // A browser may replace its placeholder while we are checking the path.
            var info = new FileInfo(Destination);
            if (!info.Exists) { previous = null; return null; }
            DemoStorage.CheckLocal(Destination);
            if (info.Length == 0) { previous = null; return null; }
            var current = (info.Length, info.LastWriteTimeUtc);
            if (previous != current)
            {
                previous = current;
                unchangedSince = now;
                return null;
            }
            if (now - unchangedSince < 600) return null;
            stream = new FileStream(Destination, FileMode.Open, FileAccess.Read,
                FileShare.None, 4096, FileOptions.DeleteOnClose);
        }
        catch (FileNotFoundException) { previous = null; return null; }
        catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33) { return null; }
        // Only consume the request once this process actually owns the file.
        try { using (stream) return Read(stream); }
        finally { Dispose(); }
    }

    // A file from the foreground picker remains entirely under the user's control.
    internal static byte[] ReadSelected(string path)
    {
        ValidateSelectedPath(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Read(stream);
    }

    // Only invoked when the user explicitly clicks the post-import cleanup button.
    internal static bool TryDeleteSelected(string path)
    {
        try
        {
            ValidateSelectedPath(path);
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return !File.Exists(path);
        }
        catch (Exception) { return false; }
    }

    static void ValidateSelectedPath(string path)
    {
        if (string.IsNullOrEmpty(path) || !path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || path.Length < 7 ||
            !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' || path.AsSpan(3).Contains(':') ||
            Path.GetFullPath(path) != path) throw new InvalidDataException("LOCAL_CSV_ONLY");
        DemoStorage.CheckLocal(path);
    }

    static byte[] Read(FileStream stream)
    {
        if (stream.Length > Import.MaxBytes) throw new InvalidDataException("INPUT_SIZE");
        var bytes = new byte[stream.Length];
        try
        {
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new InvalidDataException("INPUT_SIZE");
            return bytes;
        }
        catch { CryptographicOperations.ZeroMemory(bytes); throw; }
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        try
        {
            DemoStorage.CheckLocal(directory);
            if (File.Exists(Destination))
            {
                DemoStorage.CheckLocal(Destination);
                File.Delete(Destination);
            }
            Directory.Delete(directory, recursive: false);
        }
        catch (Exception) { CleanupFailed = true; }
    }
}
