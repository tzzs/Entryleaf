using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace Entryleaf;

// Check the signer selected by Windows for the open file. No UI or online retrieval.
// If trust cannot be established, the user can still open the browser manually.
internal static class BrowserPublisher
{
    [StructLayout(LayoutKind.Sequential)]
    struct FileInfo
    {
        public uint Size;
        public IntPtr Path, File, KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TrustData
    {
        public uint Size;
        public IntPtr Policy, Client;
        public uint Ui, Revocation, Choice;
        public IntPtr File;
        public uint Action;
        public IntPtr State, Url;
        public uint Flags, Context;
        public IntPtr Settings;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProviderCertificate
    {
        public uint Size;
        public IntPtr Context;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref TrustData data);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr data, uint index, int counterSigner, uint counterIndex);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer, uint index);

    internal static bool Verify(FileStream file, string expected)
    {
        const uint noUi = 2, wholeChain = 1, fileChoice = 1, verify = 1, close = 2;
        const uint excludeRoot = 0x80, cacheOnly = 0x1000, disableMd2Md4 = 0x2000;
        var policy = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        var input = new FileInfo { Size = (uint)Marshal.SizeOf<FileInfo>(), File = file.SafeFileHandle.DangerousGetHandle() };
        var data = new TrustData {
            Size = (uint)Marshal.SizeOf<TrustData>(), Ui = noUi, Revocation = wholeChain, Choice = fileChoice,
            Action = verify, Flags = cacheOnly | excludeRoot | disableMd2Md4
        };
        try
        {
            input.Path = Marshal.StringToCoTaskMemUni(file.Name);
            data.File = Marshal.AllocHGlobal((int)input.Size);
            Marshal.StructureToPtr(input, data.File, false);
            if (WinVerifyTrust(new IntPtr(-1), ref policy, ref data) != 0 || data.State == IntPtr.Zero) return false;
            var provider = WTHelperProvDataFromStateData(data.State);
            if (provider == IntPtr.Zero) return false;
            var signer = WTHelperGetProvSignerFromChain(provider, 0, 0, 0);
            if (signer == IntPtr.Zero) return false;
            var entry = WTHelperGetProvCertFromChain(signer, 0);
            if (entry == IntPtr.Zero) return false;
            var cert = Marshal.PtrToStructure<ProviderCertificate>(entry);
            if (cert.Size < Marshal.SizeOf<ProviderCertificate>() || cert.Context == IntPtr.Zero) return false;
            using var leaf = new X509Certificate2(cert.Context);
            bool name = false, organization = false;
            foreach (var part in leaf.SubjectName.EnumerateRelativeDistinguishedNames())
            {
                if (part.HasMultipleElements) return false;
                switch (part.GetSingleElementType().Value)
                {
                    case "2.5.4.3":
                        if (name || part.GetSingleElementValue() != expected) return false;
                        name = true;
                        break;
                    case "2.5.4.10":
                        if (organization || part.GetSingleElementValue() != expected) return false;
                        organization = true;
                        break;
                }
            }
            return name && organization;
        }
        catch (Exception) { return false; }
        finally
        {
            if (data.State != IntPtr.Zero)
            {
                data.Action = close;
                WinVerifyTrust(new IntPtr(-1), ref policy, ref data);
            }
            Marshal.FreeHGlobal(data.File);
            Marshal.FreeCoTaskMem(input.Path);
            GC.KeepAlive(file);
        }
    }
}
