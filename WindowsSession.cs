using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Entryleaf;

internal static class Session
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr hwnd, int flags);
    [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(IntPtr hwnd);
    [DllImport("wtsapi32.dll")] static extern bool WTSQuerySessionInformationW(
        IntPtr server, int session, int info, out IntPtr buffer, out int bytes);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr buffer);

    public static bool Register(IntPtr hwnd) => WTSRegisterSessionNotification(hwnd, 0);
    public static void Release(IntPtr hwnd) => WTSUnRegisterSessionNotification(hwnd);
    public static bool Foreground(Window owner) =>
        new WindowInteropHelper(owner).Handle == GetForegroundWindow();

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
