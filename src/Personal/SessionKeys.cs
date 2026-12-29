using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;

namespace Entryleaf;

// A pinned array alone can still be paged out. Lock a complete interior page so unlocking
// one vault never unlocks a page shared with another vault or an unrelated allocation.
internal sealed class SessionKeys : IDisposable
{
    [DllImport("kernel32.dll", ExactSpelling = true)]
    static extern bool VirtualLock(nint address, nuint length);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    static extern bool VirtualUnlock(nint address, nuint length);

    readonly byte[] storage;
    readonly int offset;
    nint locked;

    internal SessionKeys()
    {
        int page = Environment.SystemPageSize;
        storage = GC.AllocateArray<byte>(checked(page * 2), pinned: true);
        nint first = Marshal.UnsafeAddrOfPinnedArrayElement(storage, 0);
        offset = (int)((page - first % page) % page);
        if (!VirtualLock(first + offset, (nuint)page))
            throw new CryptographicException("SESSION_LOCK_UNAVAILABLE");
        locked = first + offset;
    }

    Span<byte> Bytes
    {
        get
        {
            ObjectDisposedException.ThrowIf(locked == 0, this);
            return storage.AsSpan(offset, 64);
        }
    }

    internal Span<byte> MemoryKey => Bytes[..32];
    internal Span<byte> Entropy => Bytes[32..];

    void Clear()
    {
        nint address = Interlocked.Exchange(ref locked, 0);
        if (address == 0) return;
        CryptographicOperations.ZeroMemory(storage.AsSpan(offset, 64));
        VirtualUnlock(address, (nuint)Environment.SystemPageSize);
        GC.KeepAlive(storage);
    }

    ~SessionKeys() => Clear();

    public void Dispose()
    {
        Clear();
        GC.SuppressFinalize(this);
    }
}
