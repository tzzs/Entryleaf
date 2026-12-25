using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Entryleaf;

internal static class Session
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FLASHWINFO info);
    [StructLayout(LayoutKind.Sequential)]
    struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }
    [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr hwnd, int flags);
    [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(IntPtr hwnd);
    [DllImport("wtsapi32.dll")] static extern bool WTSQuerySessionInformationW(
        IntPtr server, int session, int info, out IntPtr buffer, out int bytes);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr buffer);

    public static bool Register(IntPtr hwnd) => WTSRegisterSessionNotification(hwnd, 0);
    public static void Release(IntPtr hwnd) => WTSUnRegisterSessionNotification(hwnd);
    public static bool Foreground(Window owner) =>
        new WindowInteropHelper(owner).Handle == GetForegroundWindow();

    // Gently flash the taskbar button without stealing focus from the browser.
    public static void FlashTaskbar(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        var info = new FLASHWINFO {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = hwnd,
            dwFlags = 0x00000002u | 0x0000000Cu, // FLASHW_TRAY | FLASHW_TIMERNOFG
            uCount = 3,
            dwTimeout = 0
        };
        FlashWindowEx(ref info);
    }

    public static bool Unlocked()
    {
        if (SystemParameters.IsRemoteSession || !OperatingSystem.IsWindowsVersionAtLeast(10)) return false;
        // WTSSessionInfoEx, level 1. The union is aligned to 8 on Windows.
        if (!WTSQuerySessionInformationW(IntPtr.Zero, -1, 25, out var data, out var size)) return false;
        try
        {
            return size >= 20 && Marshal.ReadInt32(data) == 1 &&
                Marshal.ReadInt32(data, 12) == 0 && Marshal.ReadInt32(data, 16) == 1;
        }
        finally { WTSFreeMemory(data); }
    }
}
