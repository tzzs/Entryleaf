using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Entryleaf;

// Process-level, window-level, UIA-level, clipboard-level and NTFS ACL defenses
// against same-user malware, screen capture, UIA scraping, crash dumps and DLL injection.
internal static class ProcessHardening
{
    const uint WerFlagNoHeap = 0x00000001;
    const int ProcessExtensionPointDisablePolicy = 6;
    const int ProcessImageLoadPolicy = 10;
    const uint ImageLoadFlags = 0x00000001u | 0x00000002u | 0x00000004u; // NoRemote | NoLowMandatoryLabel | PreferSystem32
    const uint WdaMonitor = 0x00000001;
    const uint WdaExcludeFromCapture = 0x00000011;
    const uint ProcessVmRead = 0x0010;
    const int ErrorAccessDenied = 5;
    const int SeKernelObject = 6;
    const uint DaclSecurityInformation = 0x00000004;
    const uint ProtectedDaclSecurityInformation = 0x80000000;

    // Strip PROCESS_VM_READ/WRITE/OPERATION, PROCESS_CREATE_THREAD, PROCESS_DUP_HANDLE, WRITE_DAC/OWNER
    // from same-user non-elevated processes while preserving wait/query-limited/terminate.
    const int UserProcessAccess = 0x00101001; // SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_TERMINATE
    const int SystemProcessAccess = 0x001FFFFF; // PROCESS_ALL_ACCESS

    [DllImport("kernel32.dll")] static extern uint WerSetFlags(uint dwFlags);
    [DllImport("kernel32.dll")] static extern uint WerGetFlags(IntPtr process, out uint flags);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessMitigationPolicy(int policy, ref uint flags, IntPtr length);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll", SetLastError = true)] static extern uint SetSecurityInfo(
        IntPtr handle, int objectType, uint securityInfo, IntPtr owner, IntPtr group, byte[] dacl, IntPtr sacl);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [DllImport("user32.dll", SetLastError = true)] static extern bool GetWindowDisplayAffinity(IntPtr hwnd, out uint affinity);

    internal static bool HeapDumpsDisabled { get; private set; }
    internal static bool ImageLoadHardened { get; private set; }
    internal static bool ExtensionPointsDisabled { get; private set; }
    internal static bool ProcessDaclRestricted { get; private set; }

    internal static void ApplyProcessHardening()
    {
        if (!OperatingSystem.IsWindows()) return;

        try
        {
            HeapDumpsDisabled = WerSetFlags(WerFlagNoHeap) == 0 &&
                WerGetFlags(GetCurrentProcess(), out var flags) == 0 && (flags & WerFlagNoHeap) != 0;
        }
        catch (Exception) { HeapDumpsDisabled = false; }

        try
        {
            uint imageFlags = ImageLoadFlags;
            ImageLoadHardened = SetProcessMitigationPolicy(ProcessImageLoadPolicy, ref imageFlags, (IntPtr)sizeof(uint));
        }
        catch (Exception) { ImageLoadHardened = false; }

        try
        {
            uint extFlags = 1;
            ExtensionPointsDisabled = SetProcessMitigationPolicy(ProcessExtensionPointDisablePolicy, ref extFlags, (IntPtr)sizeof(uint));
        }
        catch (Exception) { ExtensionPointsDisabled = false; }

        ProcessDaclRestricted = RestrictProcessDacl();
    }

    static bool RestrictProcessDacl()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var user = identity.User;
            if (user == null) return false;

            var dacl = new DiscretionaryAcl(isContainer: false, isDS: false, capacity: 3);
            dacl.AddAccess(AccessControlType.Allow, user, UserProcessAccess, InheritanceFlags.None, PropagationFlags.None);
            dacl.AddAccess(AccessControlType.Allow, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                SystemProcessAccess, InheritanceFlags.None, PropagationFlags.None);
            dacl.AddAccess(AccessControlType.Allow, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                UserProcessAccess, InheritanceFlags.None, PropagationFlags.None);

            byte[] binaryDacl = new byte[dacl.BinaryLength];
            dacl.GetBinaryForm(binaryDacl, 0);
            uint result = SetSecurityInfo(GetCurrentProcess(), SeKernelObject,
                DaclSecurityInformation | ProtectedDaclSecurityInformation,
                IntPtr.Zero, IntPtr.Zero, binaryDacl, IntPtr.Zero);
            return result == 0;
        }
        catch (Exception) { return false; }
    }

    // Opening our own PID goes through the kernel DACL check. Standard same-user callers
    // requesting PROCESS_VM_READ must receive ERROR_ACCESS_DENIED.
    internal static bool ExternalVmReadBlocked()
    {
        IntPtr handle = OpenProcess(ProcessVmRead, false, Environment.ProcessId);
        if (handle != IntPtr.Zero)
        {
            CloseHandle(handle);
            return false;
        }
        return Marshal.GetLastWin32Error() == ErrorAccessDenied;
    }

    internal static bool ProtectWindowFromCapture(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (SetWindowDisplayAffinity(hwnd, WdaExcludeFromCapture)) return true;
        return SetWindowDisplayAffinity(hwnd, WdaMonitor);
    }

    internal static bool IsWindowCaptureProtected(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !GetWindowDisplayAffinity(hwnd, out uint affinity)) return false;
        return affinity is WdaExcludeFromCapture or WdaMonitor;
    }

    // Supply the ACL in the directory creation call. DirectoryInfo.Create leaves an
    // already existing directory untouched, even when another process won a race.
    internal static void CreateHardenedDirectory(string path)
    {
        var security = new DirectorySecurity();
        SetDirectoryRules(security);
        new DirectoryInfo(path).Create(security);
        if (!IsDirectoryHardened(path)) throw new IOException("ACL_VERIFY_FAILED");
    }

    internal static void HardenDirectory(string path)
    {
        var info = new DirectoryInfo(path);
        var security = info.GetAccessControl();
        SetDirectoryRules(security);
        info.SetAccessControl(security);
        if (!IsDirectoryHardened(path)) throw new IOException("ACL_VERIFY_FAILED");
    }

    // Lock down a vault or transfer directory to the current Windows user, SYSTEM and Administrators.
    static void SetDirectoryRules(DirectorySecurity security)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("ACL_NO_USER");
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (FileSystemAccessRule existing in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            security.RemoveAccessRuleSpecific(existing);

        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
    }

    internal static bool IsDirectoryHardened(string path)
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var user = identity.User;
            if (user == null) return false;
            var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            var security = new DirectoryInfo(path).GetAccessControl();
            if (!security.AreAccessRulesProtected || security.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner ||
                (owner != user && owner != system && owner != admins)) return false;
            bool hasUser = false;
            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                if (rule.IdentityReference is not SecurityIdentifier sid || rule.IsInherited ||
                    rule.AccessControlType != AccessControlType.Allow) return false;
                if (sid == user)
                {
                    if (rule.InheritanceFlags == (InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit) &&
                        rule.PropagationFlags == PropagationFlags.None &&
                        rule.FileSystemRights.HasFlag(FileSystemRights.FullControl)) hasUser = true;
                }
                else if (sid != system && sid != admins) return false;
            }
            return hasUser;
        }
        catch (Exception) { return false; }
    }

    // Copy non-secret transfer paths while excluding them from Windows Clipboard History,
    // Cloud Clipboard sync and compliant clipboard monitors.
    internal const string TransferFormat = "Entryleaf.Transfer.v1";
    internal static byte[] TransferTag(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));

    internal static DataObject ProtectedText(string text)
    {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, text);
        data.SetData(TransferFormat, new MemoryStream(TransferTag(text)));
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream([1, 0, 0, 0]));
        data.SetData("CanIncludeInClipboardHistory", new MemoryStream([0, 0, 0, 0]));
        data.SetData("CanUploadToCloudClipboard", new MemoryStream([0, 0, 0, 0]));
        return data;
    }
}

// Renders sensitive text visually while hiding plaintext from Windows UI Automation clients.
internal sealed class ProtectedTextBlock : TextBlock
{
    protected override AutomationPeer OnCreateAutomationPeer() => new RedactedAutomationPeer(this);

    sealed class RedactedAutomationPeer(ProtectedTextBlock owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetNameCore() => "受保护的凭据内容";
        protected override string GetHelpTextCore() => "";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;
        protected override bool IsPasswordCore() => true;
        public override object? GetPattern(PatternInterface patternInterface) => null;
    }
}
