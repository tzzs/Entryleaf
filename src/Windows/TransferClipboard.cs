using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;

namespace Entryleaf;

// Only non-secret handoff paths and settings URLs. Never read or restore a user's clipboard text.
internal sealed class TransferClipboard
{
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll")] static extern nuint GlobalSize(IntPtr handle);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr handle);

    (uint Sequence, byte[] Tag)? owned;

    internal void Copy(string text)
    {
        var data = ProcessHardening.ProtectedText(text);
        // Render all exclusion formats immediately, even if the sender later crashes.
        Clipboard.SetDataObject(data, copy: true);
        owned = (GetClipboardSequenceNumber(), ProcessHardening.TransferTag(text));
    }

    internal void Clear()
    {
        if (owned is not { } data) return;
        owned = null;
        _ = ClearWhenAvailable(data.Sequence, data.Tag);
    }

    // A previous process cannot supply its sequence number. Only use an authenticated
    // receipt's exact random destination, never a clipboard string or a path prefix.
    internal static void Recover(string destination) =>
        _ = ClearWhenAvailable(GetClipboardSequenceNumber(), ProcessHardening.TransferTag(destination));

    static bool Matches(byte[] tag)
    {
        // Inspect only a fixed-size private format. Never deserialize clipboard objects.
        uint format = (uint)DataFormats.GetDataFormat(ProcessHardening.TransferFormat).Id;
        var handle = GetClipboardData(format);
        if (handle == IntPtr.Zero || GlobalSize(handle) != (nuint)tag.Length) return false;
        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero) return false;
        try
        {
            byte[] value = new byte[tag.Length];
            Marshal.Copy(pointer, value, 0, value.Length);
            return tag.AsSpan().SequenceEqual(value);
        }
        finally { GlobalUnlock(handle); }
    }

    static async Task ClearWhenAvailable(uint sequence, byte[] tag)
    {
        // The browser may still have the clipboard open. Keep cleanup bounded and on the
        // STA. Recheck the sequence under the clipboard lock before clearing anything.
        for (int attempt = 0; attempt < 5; attempt++)
        {
            if (attempt != 0) await Task.Delay(75);
            try
            {
                if (sequence == 0 || sequence != GetClipboardSequenceNumber()) return;
                if (!OpenClipboard(IntPtr.Zero)) continue;
                try
                {
                    if (sequence != GetClipboardSequenceNumber() || !Matches(tag)) return;
                    if (sequence == GetClipboardSequenceNumber() && EmptyClipboard()) return;
                }
                finally { CloseClipboard(); }
            }
            catch (ExternalException) { }
        }
    }
}
