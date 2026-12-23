using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using System.Windows;
using System.Windows.Automation;

namespace Entryleaf;

internal sealed class DesktopTarget : IDisposable
{
    internal enum App { Weixin, Music, Video }
    internal sealed record Definition(string ProcessName, string Path, string Caption, string WindowClass, string Hash);
    internal static readonly Definition[] Targets =
    [
        new("Weixin", @"C:\Program Files\Tencent\Weixin\Weixin.exe", "微信", "mmui::LoginWindow",
            "5C2ED2F6894F0477D4E5EB887773F16F524507CF3DFF2275B2C57AB5A9867CAD"),
        new("cloudmusic", @"D:\apps\Netease\CloudMusic\cloudmusic.exe", "网易云音乐", "OrpheusBrowserHost",
            "9BC367409CD571DE11FF814636CE665EAC762452E7E0763A1DEBC39792344F0A"),
        new("QyClient", @"C:\Program Files\IQIYI Video\LStyle\14.9.5.10283\QyClient.exe", "爱奇艺",
            "E7C66FDE-F032-4741-A357-0FE17B1F8A37", "2C9324A8A5BCF55549EB8DEEBE81AD3F76A809807CF2A3A5B830E3D715427B7A")
    ];
    const string RenderPath = @"C:\Program Files (x86)\Microsoft\EdgeWebView\Application\159.0.4402.78\msedgewebview2.exe";
    const string RenderHash = "480DB2225ED98D5969E3A26F90DFB06C5954BFBDA980FE789BBDB4B99B428EE5";

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr process, uint access, out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll")] static extern bool GetTokenInformation(SafeAccessTokenHandle token,
        int infoClass, out int elevated, int size, out int bytes);

    static bool Local(Process p)
    {
        if (!OpenProcessToken(p.Handle, 8, out var token)) return false;
        using (token)
        using (var identity = new WindowsIdentity(token.DangerousGetHandle()))
        using (var current = WindowsIdentity.GetCurrent())
            return current.User != null && identity.User != null && current.User.Equals(identity.User) &&
                GetTokenInformation(token, 20, out int elevated, 4, out var bytes) && bytes == 4 && elevated == 0;
    }
    static bool Pinned(Process p, string path, string hash)
    {
        if (!string.Equals(p.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase) || !Local(p)) return false;
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file)) == hash;
    }

    internal readonly App Kind;
    internal readonly IntPtr Handle;
    internal readonly Process Host;
    internal readonly AutomationElement Root;
    Process? renderer;

    internal DesktopTarget(App kind)
    {
        using var self = Process.GetCurrentProcess();
        if (!Local(self) || !Session.Unlocked()) throw new InvalidOperationException();
        Kind = kind;
        var spec = Targets[(int)kind];
        var all = Process.GetProcessesByName(spec.ProcessName);
        try
        {
            Host = all.Single(p => p.SessionId == self.SessionId && p.MainWindowHandle != IntPtr.Zero);
            if (!Pinned(Host, spec.Path, spec.Hash)) throw new InvalidOperationException();
            if (kind == App.Music)
            {
                // The shell can pick a notification as MainWindowHandle. Only the actual client
                // is eligible. Count a sibling separately without treating it as a login.
                var roots = MusicWindows();
                Root = roots.Single(x => x.Current.ClassName == spec.WindowClass &&
                    Is(x, AutomationElement.NameProperty, spec.Caption));
                Handle = Root.Current.NativeWindowHandle;
            }
            else
            {
                Handle = Host.MainWindowHandle;
                Root = AutomationElement.FromHandle(Handle);
            }
            if (!Available()) throw new InvalidOperationException();
        }
        catch { Host?.Dispose(); throw; }
        finally { foreach(var p in all) if (p != Host) p.Dispose(); }
    }

    static bool Is(AutomationElement element, AutomationProperty property, object expected) =>
        element.FindFirst(TreeScope.Element, new PropertyCondition(property, expected)) != null;
    internal bool Available()
    {
        var spec = Targets[(int)Kind];
        return Session.Unlocked() && !Host.HasExited && IsWindowVisible(Handle) && IsWindowEnabled(Handle) &&
            !IsIconic(Handle) && GetWindowThreadProcessId(Handle, out var id) != 0 && id == Host.Id &&
            Root.Current.ProcessId == Host.Id && Root.Current.NativeWindowHandle == Handle.ToInt32() &&
            Root.Current.ClassName == spec.WindowClass && Is(Root, AutomationElement.NameProperty, spec.Caption) &&
            !Root.Current.IsOffscreen;
    }
    internal bool Foreground() => GetForegroundWindow() == Handle && Available() && GetForegroundWindow() == Handle;

    AutomationElement[] Of(ControlType type) => Root.FindAll(TreeScope.Descendants,
        new PropertyCondition(AutomationElement.ControlTypeProperty, type)).Cast<AutomationElement>()
        .Where(e => !e.Current.IsOffscreen).ToArray();

    AutomationElement[] Named(string name) => Root.FindAll(TreeScope.Descendants,
        new PropertyCondition(AutomationElement.NameProperty, name)).Cast<AutomationElement>()
        .Where(e => !e.Current.IsOffscreen).ToArray();

    AutomationElement[] MusicWindows() => AutomationElement.RootElement.FindAll(TreeScope.Children,
        new PropertyCondition(AutomationElement.ProcessIdProperty, Host.Id)).Cast<AutomationElement>()
        .Where(x => !x.Current.IsOffscreen && x.Current.NativeWindowHandle != 0).ToArray();

    [DllImport("user32.dll")] static extern bool IsChild(IntPtr parent, IntPtr child);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder text, int size);

    // Only the unique visible render surface of the already verified music window.
    // Never search for browser processes or read the contents of the document.
    internal IntPtr MusicSurface()
    {
        if (Kind != App.Music || !Available()) return IntPtr.Zero;
        const string surface = "Chrome_RenderWidgetHostHWND";
        var widgets = Root.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ClassNameProperty, surface))
            .Cast<AutomationElement>().Where(e => !e.Current.IsOffscreen &&
                e.Current.ProcessId == Host.Id && e.Current.NativeWindowHandle != 0).ToArray();
        if (widgets.Length != 1) return IntPtr.Zero;
        var handle = new IntPtr(widgets[0].Current.NativeWindowHandle);
        var name = new System.Text.StringBuilder(128);
        return IsChild(Handle, handle) && IsWindowVisible(handle) && IsWindowEnabled(handle) &&
            GetWindowThreadProcessId(handle, out var id) != 0 && id == Host.Id &&
            GetClassName(handle, name, name.Capacity) == surface.Length && name.ToString() == surface &&
            Available() ? handle : IntPtr.Zero;
    }

    internal string Summary()
    {
        if (!Available()) return "窗口不可用";
        if (Kind == App.Video)
            return VideoForm() == null ? "未确认账号为空的密码表单" : "识别到登录表单，仅可用固定测试账号";
        if (Kind == App.Weixin && Named("进入微信").Any(x => x.Current.ControlType == ControlType.Button) &&
            Named("切换账号").Any(x => x.Current.ControlType == ControlType.Button) && Of(ControlType.Edit).Length == 0)
            return "当前为账号选择页，无可填字段";
        if (Kind == App.Music && Of(ControlType.Edit).Length == 0)
            return MusicAccessibility.Inspect(this)?.Status ?? "当前主窗未暴露可识别的编辑框";
        return "没有已验证的账号和密码字段组合";
    }

    internal void Report(Action<string> log)
    {
        var edits = Of(ControlType.Edit);
        log($"{Kind} | visible edits={edits.Length} | protected edits={edits.Count(e=>e.Current.IsPassword)}");
        switch (Kind)
        {
            case App.Weixin:
                bool known = Named("进入微信").Any(x=>x.Current.ControlType == ControlType.Button) &&
                    Named("切换账号").Any(x=>x.Current.ControlType == ControlType.Button);
                log(known ? "recognized saved-account chooser | do not switch" : "other login state");
                log("no suggestion | no action");
                break;
            case App.Music:
                int total = Root.FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition).Count;
                int panes = Of(ControlType.Pane).Length;
                log($"main window | nodes={total} | visible panes={panes} | documents={Of(ControlType.Document).Length}");
                foreach (var win in MusicWindows().Where(x => x.Current.NativeWindowHandle != Handle))
                {
                    int count = win.FindAll(TreeScope.Descendants, new PropertyCondition(
                        AutomationElement.ControlTypeProperty, ControlType.Edit)).Count;
                    log($"sibling | edits={count} | no verified login role");
                }
                var fallback = MusicAccessibility.Inspect(this);
                log(fallback == null ? "MSAA unavailable" :
                    $"MSAA | nodes={fallback.Nodes} | editable={fallback.Edits} | protected={fallback.Protected} | complete={fallback.Complete}");
                var inner = MusicAccessibility.Inspect(this, surface: true);
                log(inner == null ? "MSAA surface unavailable" :
                    $"MSAA surface | nodes={inner.Nodes} | editable={inner.Edits} | protected={inner.Protected} | complete={inner.Complete}");
                log("no verified field pair | no suggestion | no action");
                break;
            case App.Video:
                var form = VideoForm();
                log(form != null ? "password tab | account and protected edit both advertise writable ValuePattern | empty account" :
                    "unconfirmed or non-empty form | no action");
                break;
        }
    }

    internal sealed record Pair(AutomationElement User, AutomationElement Secret, Rect Account, Rect Password,
        Rect Window, string Key, int Renderer)
    {
        internal bool Same(Pair? other) => other != null && Key == other.Key && Renderer == other.Renderer &&
            Window == other.Window && Account == other.Account && Password == other.Password &&
            Automation.Compare(User, other.User) && Automation.Compare(Secret, other.Secret);
    }

    internal Pair? VideoForm(bool fixture = false)
    {
        if (Kind != App.Video || !Available()) return null;
        var edits = Of(ControlType.Edit);
        var users = edits.Where(e => !e.Current.IsPassword &&
            Is(e, AutomationElement.NameProperty, "请输入手机号/邮箱")).ToArray();
        var passwords = edits.Where(e => e.Current.IsPassword).ToArray();
        if (users.Length != 1 || passwords.Length != 1) return null;
        var user = users[0];
        var secret = passwords[0];
        var id = user.Current.ProcessId;
        if (id != secret.Current.ProcessId || !user.Current.IsKeyboardFocusable || !secret.Current.IsKeyboardFocusable ||
            !user.Current.IsEnabled || !secret.Current.IsEnabled) return null;
        if (renderer == null)
        {
            var child = Process.GetProcessById(id);
            if (child.SessionId != Host.SessionId || !Pinned(child, RenderPath, RenderHash))
            { child.Dispose(); return null; }
            renderer = child;
        }
        if (renderer.HasExited || renderer.Id != id) return null;
        Rect a = user.Current.BoundingRectangle, b = secret.Current.BoundingRectangle;
        var bounds = Root.Current.BoundingRectangle;
        if (a.IsEmpty || b.IsEmpty || !bounds.Contains(a) || !bounds.Contains(b) ||
            a.Width < 240 || a.Width > 800 || Math.Abs(a.Width-b.Width)>2 || Math.Abs(a.X-b.X)>2 ||
            Math.Abs(a.Height-b.Height)>2 || b.Top <= a.Bottom || b.Top - a.Bottom > a.Height) return null;
        foreach (var label in new[]{"扫码登录","短信登录","密码登录"})
            if (!Named(label).Any(e => e.Current.ProcessId == id && e.Current.ControlType == ControlType.Text &&
                e.Current.BoundingRectangle.Bottom < a.Top && e.Current.BoundingRectangle.Bottom > a.Top-a.Height*2)) return null;
        if (!Named("登录").Any(e=>e.Current.ProcessId == id && e.Current.BoundingRectangle.Top > b.Bottom &&
            e.Current.BoundingRectangle.Top < b.Bottom + b.Height*2 && e.Current.BoundingRectangle.Left > a.Left &&
            e.Current.BoundingRectangle.Right < a.Right)) return null;
        if (!Is(user, ValuePattern.ValueProperty, fixture ? VideoSuggestionSession.Address : "")) return null;
        foreach (var e in new[] {user, secret})
            if (!e.TryGetCurrentPattern(ValuePattern.Pattern, out var p) || p is not ValuePattern v ||
                v.Current.IsReadOnly) return null;
        if (!Available()) return null;
        return new Pair(user,secret,a,b,bounds,string.Join(".",user.GetRuntimeId()) + "/" +
            string.Join(".",secret.GetRuntimeId()),id);
    }

    public void Dispose() { renderer?.Dispose(); Host.Dispose(); }
}
