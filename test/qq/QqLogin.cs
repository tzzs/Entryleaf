using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Windows;
using System.Windows.Automation;
using Microsoft.Win32.SafeHandles;

namespace Entryleaf;

// Narrow compatibility check for one verified local installation. No general target selector.
internal sealed class QqLogin : IDisposable
{
    const string Version = "9.9.36.53722";
    const string Digest = "0072632062C2D01EB83820D9AB9227AAB5D140C93300E421314753F93221A90E";
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr process, uint access, out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll")] static extern bool GetTokenInformation(SafeAccessTokenHandle token,
        int infoClass, out int elevated, int size, out int bytes);

    readonly Process process;
    internal readonly IntPtr Handle;
    readonly AutomationElement root;
    internal string State { get; private set; } = "waiting";

    static bool OrdinaryUser(Process candidate)
    {
        if (!OpenProcessToken(candidate.Handle, 8, out var token)) return false; // TOKEN_QUERY
        using (token)
        using (var identity = new WindowsIdentity(token.DangerousGetHandle()))
        using (var current = WindowsIdentity.GetCurrent())
            return current.User != null && identity.User != null && current.User.Equals(identity.User) &&
                GetTokenInformation(token, 20, out int elevated, 4, out var bytes) && bytes == 4 && elevated == 0;
    }

    internal QqLogin()
    {
        using var self = Process.GetCurrentProcess();
        if (!OrdinaryUser(self) || !Session.Unlocked()) throw new InvalidOperationException("session");
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Tencent\QQNT\QQ.exe");
        var processes = Process.GetProcessesByName("QQ");
        try
        {
            var visible = processes.Where(p => p.SessionId == self.SessionId && p.MainWindowHandle != 0).ToArray();
            if (visible.Length != 1) throw new InvalidOperationException("window-count");
            process = visible[0];
            Handle = process.MainWindowHandle;
            if (!string.Equals(process.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase) ||
                !OrdinaryUser(process) || FileVersionInfo.GetVersionInfo(path).FileVersion != Version)
                throw new InvalidOperationException("identity");
            using var file = File.OpenRead(path);
            if (Convert.ToHexString(SHA256.HashData(file)) != Digest)
                throw new InvalidOperationException("build");
            root = AutomationElement.FromHandle(Handle);
        }
        finally { foreach (var p in processes) if (p != process) p.Dispose(); }
    }

    Process? renderer;
    bool Belongs(AutomationElement item)
    {
        var node = item.Cached;
        if (node.ProcessId == process.Id) return true;
        // QQ places a single passive Direct3D surface in a separate signed QQ process.
        if (node.ControlType != ControlType.Pane || node.IsKeyboardFocusable ||
            item.Current.ClassName != "Intermediate D3D Window" || node.ProcessId <= 0) return false;
        if (renderer == null)
        {
            renderer = Process.GetProcessById(node.ProcessId);
            if (renderer.SessionId != process.SessionId || !OrdinaryUser(renderer) ||
                !string.Equals(renderer.MainModule?.FileName, process.MainModule?.FileName, StringComparison.OrdinalIgnoreCase))
            {
                renderer.Dispose();
                renderer = null;
                return false;
            }
        }
        return !renderer.HasExited && renderer.Id == node.ProcessId;
    }

    internal bool Active() => !process.HasExited && Handle == GetForegroundWindow() &&
        GetWindowThreadProcessId(Handle, out var pid) != 0 && pid == process.Id &&
        IsWindowVisible(Handle) && !IsIconic(Handle) && IsWindowEnabled(Handle) && Session.Unlocked();

    internal sealed record Form(AutomationElement Account, AutomationElement ProtectedGroup, Rect Bounds,
        Rect Field, Rect PasswordArea, bool Focused, string Key);

    static bool Is(AutomationElement a, AutomationProperty property, object value) =>
        a.FindFirst(TreeScope.Element, new PropertyCondition(property, value)) != null;

    // Check equality locally through UIA. No Value getter, range text, password query or form serialization.
    internal Form? Read() => ReadForm();
#if QQ_ONE_SHOT && QQ_PROOF
    internal Form? ReadFixture(bool afterTyping = false) => ReadForm(true, afterTyping);
#endif
    Form? ReadForm(bool fixture = false, bool afterTyping = false)
    {
        State = "inactive";
        if (!Active()) return null;
        State = "window";
        var win = root.Current;
        if (win.ProcessId != process.Id || win.NativeWindowHandle != Handle.ToInt32() ||
            win.ClassName != "Chrome_WidgetWin_1" || win.IsOffscreen || win.Name != "QQ") return null;
        Rect bounds = win.BoundingRectangle;
        if (bounds.Width < 315 || bounds.Width > 980 || Math.Abs(bounds.Height / bounds.Width - 460.0/320) > .02)
            return null;
        State = "form";
        var request = new CacheRequest { TreeScope = TreeScope.Element };
        foreach (var property in new[] { AutomationElement.ControlTypeProperty, AutomationElement.ProcessIdProperty,
            AutomationElement.IsKeyboardFocusableProperty, AutomationElement.IsPasswordProperty })
            request.Add(property);
        AutomationElement[] items;
        using (request.Activate())
            items = root.FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition).Cast<AutomationElement>().ToArray();
        if (items.Length < 22 || items.Length > 45 || items.Any(x => !Belongs(x) || x.Cached.IsPassword))
            return null;
        AutomationElement[] Of(ControlType type) => items.Where(x => x.Cached.ControlType == type).ToArray();
        bool Named(AutomationElement item, string name) => Is(item, AutomationElement.NameProperty, name);
        var buttons = Of(ControlType.Button);
        var checks = Of(ControlType.CheckBox);
        if (!buttons.Any(x => Named(x, "扫码登录")) || !buttons.Any(x => Named(x, "登录") && (!x.Current.IsEnabled || (fixture && afterTyping))) ||
            checks.Length != 3 || !checks.Any(x => Named(x, "记住密码")) || !checks.Any(x => Named(x, "自动登录")) ||
            checks.Any(x => !Is(x, TogglePattern.ToggleStateProperty, ToggleState.Off))) return null;
        State = "account";
        var edits = Of(ControlType.Edit);
        if (edits.Length != 1) return null;
        var edit = edits[0];
        if (!Named(edit, "输入QQ号") || !edit.Cached.IsKeyboardFocusable || !edit.Current.IsEnabled ||
            edit.Current.IsOffscreen || !Is(edit, AutomationElement.IsValuePatternAvailableProperty, true) ||
            !Is(edit, ValuePattern.ValueProperty, fixture ? "00000000" : "")) return null;
        State = "protected-group";
        var groups = Of(ControlType.Group).Where(x => x.Cached.IsKeyboardFocusable).ToArray();
        if (groups.Length != 1) return null;
        var group = groups[0];
        if (!group.Current.IsEnabled || group.Current.IsOffscreen ||
            !Is(group, AutomationElement.IsValuePatternAvailableProperty, false)) return null;
        var parent = TreeWalker.ControlViewWalker.GetParent(edit);
        if (parent == null || !Automation.Compare(parent, TreeWalker.ControlViewWalker.GetParent(group))) return null;
        var account = edit.Current.BoundingRectangle;
        var password = group.Current.BoundingRectangle;
        double scale = bounds.Width / 320;
        if (account.IsEmpty || password.IsEmpty || !bounds.Contains(account) || !bounds.Contains(password) ||
            Math.Abs(account.Width / scale - 256) > 3 || Math.Abs(account.Height / scale - 40) > 3 ||
            Math.Abs((account.Y - bounds.Y) / scale - 152) > 3 || Math.Abs(password.X - account.X) > 2 ||
            Math.Abs(password.Width - account.Width) > 2 || Math.Abs((password.Top - account.Bottom)/scale - 12) > 3 ||
            Math.Abs(password.Height/scale - 42) > 3 || !Active()) return null;
        State = "recognized";
        var key = string.Join(".", edit.GetRuntimeId()) + "/" + string.Join(".", group.GetRuntimeId());
        return new Form(edit, group, bounds, account, password, edit.Current.HasKeyboardFocus, key);
    }

    public void Dispose() { renderer?.Dispose(); process.Dispose(); }
}
