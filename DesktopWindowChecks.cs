using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Entryleaf;

public partial class Shell
{
    // Exercise real WPF navigation, bindings and UI Automation on an isolated non-activated HWND.
    // Populate the display via a fresh, independently read-back public demo vault.
    static int CheckDesktopWindow()
    {
        var run = Guid.NewGuid();
        var root=Path.GetFullPath(@"..\..\..\..", AppContext.BaseDirectory);
        if (!File.Exists(Path.Combine(root,"Entryleaf.csproj"))) return 2;
        foreach (var part in new[]{"preview","desktop","window-"+run.ToString("N")})
        {
            root=Path.Combine(root,part);
            if (Directory.CreateDirectory(root).Attributes.HasFlag(FileAttributes.ReparsePoint)) return 2;
        }
        using var report=new StreamWriter(File.Open(Path.Combine(root,"checks.txt"),FileMode.CreateNew,FileAccess.Write,FileShare.Read)) {AutoFlush=true};
        var app=new Application();
        var w=new Shell(false,run) {
            Width=850,Height=914,ShowInTaskbar=false,ShowActivated=false,
            WindowStartupLocation=WindowStartupLocation.Manual,
            Left=SystemParameters.VirtualScreenLeft-1600,Top=SystemParameters.VirtualScreenTop
        };
        void Require(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label);
            report.WriteLine("PASS | "+label);
        }
        void Isolated()
        {
            using var secret=w.Secret.SecurePassword;
            if (w.IsActive || Session.Foreground(w) || !w.Ready || !w.IsVisible || w.allowWindowsPrompt ||
                w.desktopTest!=null || w.prefs!=null || w.Login.Text.Length!=0 || secret.Length!=0 ||
                w.Search.Text.Length!=0 || w.HasReview || w.busy || w.hwnd==IntPtr.Zero)
                throw new InvalidOperationException("window guard");
        }
        async Task Settle()
        {
            await Task.Delay(150);
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ContextIdle);
            w.UpdateLayout();
            Isolated();
        }
        Button Control(string id)=>Elements<Button>(w.ToolPanel).Single(b=>AutomationProperties.GetAutomationId(b)==id);
        async Task Invoke(Button item)
        {
            Isolated();
            if (!item.IsEnabled || !item.IsVisible ||
                new ButtonAutomationPeer(item).GetPattern(PatternInterface.Invoke) is not IInvokeProvider invoke)
                throw new InvalidOperationException("unavailable action");
            invoke.Invoke();
            await Settle();
        }
        void Save(string name)
        {
            Isolated();
            var dpi=VisualTreeHelper.GetDpi(w.LayoutRoot).PixelsPerInchX;
            if (!w.ToolsOpen || w.Viewport.IsVisible || w.locked || w.disk==null || w.accounts.Length!=3 ||
                !w.storage.Current(w.disk) || Elements<ScrollViewer>(w.ToolPanel).Any(s=>s.ScrollableWidth>0))
                throw new InvalidOperationException("page guard");
            SaveLoginPreview(w.LayoutRoot,dpi,Path.Combine(root,name+".png"),Isolated);
            report.WriteLine($"PASS | {name} | WPF client only | dpi={dpi} | {w.LayoutRoot.ActualWidth}x{w.LayoutRoot.ActualHeight} DIP");
        }
        async void Check(object? sender, EventArgs args)
        {
            w.ContentRendered-=Check;
            try
            {
                await Settle();
                Require(w.locked && !w.storage.Exists && !w.storage.HasBackup,"new locked window");
                var first=await w.storage.Run("create",0);
                var stored=await w.storage.Run("save",0,first,2305);
                var snapshot=await w.storage.Run("open",0);
                Require(stored==snapshot && snapshot.Rows().Length==3 && w.storage.Current(snapshot),"fresh test vault, independent reopen");
                Isolated();
                w.ApplySnapshot(snapshot,"open",0);
                w.managing=true;
                w.SyncControls();
                w.Theme.SelectedIndex=2;
                await Settle();
                Require(w.ResultRows.Items.Count==3 && w.SettingsButton.IsVisible && w.ImportTools.IsVisible,"account list and sidebar");
                await Invoke(w.SettingsButton);
                Require(w.ToolsOpen && Control("InspectDesktop").IsVisible && Control("StartVideo").IsVisible,"settings from sidebar");
                var toggle=Control("StartVideo");
                Require(AutomationProperties.GetName(toggle).Contains("为空"),"test has explicit empty-form name");
                Save("settings");
                // The entry point must reject calls while this window is not foreground.
                await Invoke(toggle);
                Require(w.desktopTest==null && (string)toggle.Content=="空表单测试","non-foreground test rejected before target discovery");
                await Invoke(Control("CloseTools"));
                Require(!w.ToolsOpen && w.ResultRows.Items.Count==3,"back returns to same list");
                w.Theme.SelectedIndex=1;
                await Invoke(w.ImportTools);
                var status=Elements<TextBlock>(w.ToolPanel).Where(t=>AutomationProperties.GetAutomationId(t) is "TransferChrome" or "TransferEdge").ToArray();
                Require(status.Length==2 && status.All(t=>t.Text=="未接通直导"),"browser status separated from sample actions");
                Save("sources");
                w.Width=430;
                await Settle();
                var boundary=Elements<TextBlock>(w.ToolPanel).Single(t=>
                    AutomationProperties.GetAutomationId(t)=="BrowserTransferBoundary");
                Require(boundary.IsVisible && boundary.ActualHeight>0 && boundary.Text.Contains("不会请求 PIN") &&
                    status.All(t=>!t.Focusable && boundary.Text.StartsWith(AutomationProperties.GetHelpText(t),StringComparison.Ordinal)
                        && AutomationProperties.GetHelpText(t).Contains("Windows Hello")) &&
                    !w.allowWindowsPrompt && w.storage.Current(snapshot),"non-interactive browser rows, Windows verification scope and no vault change");
                Save("sources-narrow");
                w.ClearVault("测试结束");
                await Settle();
                Require(w.locked && !w.ToolsOpen && w.accounts.Length==0 && w.desktopTest==null && w.storage.Current(snapshot),
                    "lock clears tools and keeps the same encrypted revision");
                report.WriteLine("PASS | non-activated WPF | no external windows or Windows authentication");
                app.Shutdown(0);
            }
            catch (Exception ex)
            {
                report.WriteLine("FAIL | "+ex.GetType().Name+(ex is InvalidOperationException ? " | "+ex.Message : ""));
                app.Shutdown(1);
            }
        }
        w.ContentRendered+=Check;
        return app.Run(w);
    }
}
