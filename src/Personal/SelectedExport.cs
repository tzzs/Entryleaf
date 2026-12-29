using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using FileTime = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace Entryleaf;

// A manual selection belongs to the user. Never delete solely by the path saved at preview time.
internal sealed class SelectedExport
{
    [StructLayout(LayoutKind.Sequential)]
    struct FileInformation
    {
        public FileAttributes Attributes;
        public FileTime Created, Accessed, Written;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint sharing, IntPtr security,
        uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll")]
    static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation info);
    [DllImport("kernel32.dll")]
    static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, ref byte delete, uint size);

    readonly record struct Identity(uint Volume, uint High, uint Low, int CreatedHigh, int CreatedLow);
    readonly string path;
    readonly Identity? identity;
    readonly byte[] digest;
    internal bool CanDelete => identity != null;

    SelectedExport(string path, Identity? identity, byte[] bytes)
    {
        this.path = path;
        this.identity = identity;
        digest = SHA256.HashData(bytes);
    }

    static Identity? Identify(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandle(handle, out var info) || info.Links != 1 ||
            (info.IndexHigh | info.IndexLow) == 0 ||
            (info.Attributes & (FileAttributes.Directory | FileAttributes.Offline | FileAttributes.ReparsePoint)) != 0)
            return null;
        return new Identity(info.Volume, info.IndexHigh, info.IndexLow,
            info.Created.dwHighDateTime, info.Created.dwLowDateTime);
    }

    internal static byte[] Read(string path, out SelectedExport selected)
    {
        Csv.ValidateSelectedPath(path);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
        var identity = Identify(file.SafeFileHandle);
        byte[] bytes = Csv.Read(file);
        try { selected = new SelectedExport(path, identity, bytes); return bytes; }
        catch { CryptographicOperations.ZeroMemory(bytes); throw; }
    }

    // Request delete access only after an explicit click. Verify and mark the same exclusive
    // handle for deletion, so an edited or replaced file is never removed by a later path lookup.
    internal bool TryDelete(out bool overwritten)
    {
        overwritten = false;
        if (identity == null) return false;
        bool marked = false;
        try
        {
            Csv.ValidateSelectedPath(path);
            const uint read = 0x80000000, write = 0x40000000, delete = 0x10000;
            const uint openExisting = 3, openReparsePoint = 0x00200000;
            using var handle = CreateFileW(path, read | write | delete, 0, IntPtr.Zero, openExisting, openReparsePoint, IntPtr.Zero);
            if (handle.IsInvalid || Identify(handle) != identity) return false;
            using var file = new FileStream(handle, FileAccess.ReadWrite, bufferSize: 1);
            byte[] bytes = Csv.Read(file);
            try
            {
                if (!CryptographicOperations.FixedTimeEquals(digest, SHA256.HashData(bytes))) return false;
                if (Identify(handle) != identity) return false;
                const int fileDispositionInfo = 4;
                byte remove = 1;
                if (!SetFileInformationByHandle(handle, fileDispositionInfo, ref remove, sizeof(byte))) return false;
                marked = true;
                // Never write unless deletion was already accepted for this same verified handle.
                // This only covers the current logical file, not old allocations or snapshots.
                CryptographicOperations.ZeroMemory(bytes);
                file.Position = 0;
                file.Write(bytes);
                file.Flush(flushToDisk: true);
                overwritten = true;
                return true;
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception) { return marked; }
    }
}
