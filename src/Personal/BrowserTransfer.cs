using System;
using System.IO;
using Product = Entryleaf.WindowsBrowserSources.Product;

namespace Entryleaf;

// An export destination for one visible import session.
internal sealed partial class BrowserTransfer : IDisposable
{
    readonly string directory;
    readonly long deadline;
    (long Length, DateTime Modified)? previous;
    long unchangedSince;
    bool closed;
    internal string Destination { get; }
    internal bool CleanupFailed { get; private set; }

    internal BrowserTransfer(string vaultDirectory, Product source, long now)
    {
        if (!Enum.IsDefined(source)) throw new ArgumentOutOfRangeException(nameof(source));
        LocalPath.Check(vaultDirectory);
        if (!ProcessHardening.IsDirectoryHardened(vaultDirectory)) throw new IOException();
        directory = Path.Combine(vaultDirectory, "transfer-" + Guid.NewGuid().ToString("N"));
        if (Path.Exists(directory)) throw new IOException();
        ProcessHardening.CreateHardenedDirectory(directory);
        try
        {
            LocalPath.Check(directory);
            // Apply EFS to the empty, private folder BEFORE the browser can create a file.
            // Encrypting or deleting a completed CSV can leave its earlier blocks readable.
            File.Encrypt(directory);
            LocalPath.Check(directory);
            if (!File.GetAttributes(directory).HasFlag(FileAttributes.Encrypted) ||
                !ProcessHardening.IsDirectoryHardened(directory)) throw new IOException();
            Destination = Path.Combine(directory, source + ".csv");
            lease = CreateReceipt(directory, Destination);
        }
        catch
        {
            try { Directory.Delete(directory, recursive: false); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
        deadline = now + 300_000;
    }

    // Poll only this exact path. Wait for a stable size and timestamp and then require
    // exclusive access, so a writer can finish even if the browser creates the file early.
    internal byte[]? TryReceive(long now)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        if (now >= deadline) { Dispose(); throw new TimeoutException(); }
        LocalPath.Check(directory);
        FileStream stream;
        try
        {
            // A browser may replace its placeholder while we are checking the path.
            var info = new FileInfo(Destination);
            if (!info.Exists) { previous = null; return null; }
            LocalPath.Check(Destination);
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
                FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (FileNotFoundException) { previous = null; return null; }
        catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33) { return null; }
        // Only consume the request once this process actually owns the file.
        try
        {
            using (stream)
            {
                // A file renamed into the folder may not have inherited its encryption.
                // Check the exclusive handle used to read it, not an earlier path observation.
                var flags = File.GetAttributes(stream.SafeFileHandle);
                if ((flags & (FileAttributes.Encrypted | FileAttributes.Offline | FileAttributes.ReparsePoint))
                    != FileAttributes.Encrypted) throw new InvalidDataException("TRANSFER_UNPROTECTED");
                return Csv.Read(stream);
            }
        }
        finally { Dispose(); }
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        try
        {
            using (lease) RemoveExport(Destination);
            Finish(directory);
        }
        catch (Exception) { CleanupFailed = true; }
    }
}
