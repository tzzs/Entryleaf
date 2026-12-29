using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Step = Entryleaf.VideoSuggestionSession.Step;
using Result = Entryleaf.VideoSuggestionSession.Result;
using Product = Entryleaf.WindowsBrowserSources.Product;

namespace Entryleaf;

public partial class Shell
{
    // These checks never construct a DesktopTarget, start a browser, open a vault, or call a writer.
    static int CheckDesktopWorkflow()
    {
        string root = Path.GetFullPath(@"..\..\..\..", AppContext.BaseDirectory);
        if (!File.Exists(Path.Combine(root,"Entryleaf.csproj"))) return 2;
        foreach (string part in new[]{"preview","desktop","ui-"+Guid.NewGuid().ToString("N")})
        {
            root = Path.Combine(root, part);
            if (Directory.CreateDirectory(root).Attributes.HasFlag(FileAttributes.ReparsePoint)) return 2;
        }
        Console.WriteLine(root);
        using var output = new StreamWriter(File.Open(Path.Combine(root,"checks.txt"),FileMode.CreateNew,FileAccess.Write));
        int checks=0;
        void Require(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            checks++;
        }
        void Note(string line) { output.WriteLine(line); Console.WriteLine(line); }
        try
        {
            foreach (var step in Enum.GetValues<Step>())
            {
                var attempt = new VideoSuggestionSession.Attempt();
                for (int i=1; i <= (int)step; i++)
                    Require(attempt.Advance((Step)i), "step order");
                Require(!attempt.Advance(step) && !attempt.Advance((Step)((int)step+2)), "duplicate or skipped step");
                var expected = step switch {
                    Step.SendingAccount or Step.SendingSample or Step.Returned => Result.Unconfirmed,
                    Step.AccountConfirmed => Result.AccountOnly, _ => Result.Cancelled };
                Require(attempt.End(Result.Cancelled)==expected, "interrupt classification");
                Require(!attempt.Advance((Step)((int)step+1)) && attempt.End(Result.Cancelled) == null, "no resume");
            }
            var full = new VideoSuggestionSession.Attempt();
            foreach (var step in Enum.GetValues<Step>().Skip(1)) Require(full.Advance(step),"transition");
            Require(full.End(Result.RequestsReturned) == Result.RequestsReturned,"provider return");
            Require(new VideoSuggestionSession.Attempt().End(Result.RequestsReturned) == Result.Unconfirmed, "early return");
            Require(VideoSuggestionSession.TimeValid(29999,-1) && !VideoSuggestionSession.TimeValid(30000,-1) &&
                !VideoSuggestionSession.TimeValid(30000,29000), "session deadline");
            Require(VideoSuggestionSession.TimeValid(7099,100) && !VideoSuggestionSession.TimeValid(7100,100) &&
                !VideoSuggestionSession.TimeValid(100,101) && !VideoSuggestionSession.TimeValid(-1,-1),"card deadline");
            Require(VideoSuggestionSession.FocusMatches(true,false), "account anchor");
            Require(!VideoSuggestionSession.FocusMatches(false,false), "lost focus");
            Require(!VideoSuggestionSession.FocusMatches(false,true), "changed field");
            Require(!VideoSuggestionSession.FocusMatches(true,true), "ambiguous focus");
            foreach (var phase in Enum.GetValues<Step>())
            {
                Require(VideoSuggestionSession.FocusMatches(false,true,phase) == (phase==Step.Returned), "post-request field change only");
                Require(!VideoSuggestionSession.FocusMatches(false,false,phase) &&
                    !VideoSuggestionSession.FocusMatches(true,true,phase), "invalid focus rejected at every step");
            }
            Require(!full.Advance(Step.SendingSample) && !full.Advance(Step.Selected),"receipt cannot write");
            Note("PASS | ordered, non-repeating requests | all interruption states | 30s/7s limits | fixed focus");
            Require(WindowsBrowserSources.Parse(Product.Chrome,"Google LLC","159.0.8154.113") != null &&
                WindowsBrowserSources.Parse(Product.Edge,"Microsoft Corporation","159.0.4402.78") != null, "versions");
            foreach(var value in new object?[]{ null,14,"","1.2","0.1.1.1","1.2.3.4\n","1.2.3.4x","%VAR%","1.1.1.8888888888888" })
                Require(WindowsBrowserSources.Parse(Product.Chrome,"Google LLC",value)==null, "malformed version");
            Require(WindowsBrowserSources.Parse(Product.Edge,"Google LLC","159.0.8154.113")==null,"publisher");
            using (var unsigned = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Entryleaf.deps.json")))
                Require(!BrowserPublisher.Verify(unsigned, "Microsoft Corporation"), "unsigned browser refused");
            foreach(var browser in Enum.GetValues<Product>())
            {
                var status=WindowsBrowserSources.Inspect(browser);
                System.Diagnostics.ProcessStartInfo? settings=null;
                bool verified=WindowsBrowserSources.WithSettingsPage(browser, info => settings=info);
                Require(verified == (settings != null), "only signed browsers reach the launch callback");
                Require(!verified || status.State != WindowsBrowserSources.Discovery.NotFound,
                    "verified browser cannot be reported missing when the named uninstall key is absent");
                if (status.State == WindowsBrowserSources.Discovery.VerifiedFile)
                {
                    Require(settings != null && status.Version != null &&
                        status.Version.ToString() == System.Diagnostics.FileVersionInfo.GetVersionInfo(settings.FileName).FileVersion,
                        "installed version comes from the publisher-verified launch target");
                }
                string target=browser==Product.Chrome ? "chrome://password-manager/settings" : "edge://settings/autofill/passwords";
                Require(settings==null || (!settings.UseShellExecute && Path.IsPathFullyQualified(settings.FileName) &&
                    settings.ArgumentList.SequenceEqual([target])),"only a fixed browser settings page can open");
                if (settings != null)
                {
                    using var executable = File.OpenRead(settings.FileName);
                    string other = browser == Product.Chrome ? "Microsoft Corporation" : "Google LLC";
                    Require(!BrowserPublisher.Verify(executable, other), "wrong browser publisher refused");
                }
                Note($"{browser} | {status.State} | {status.Version} | verified launcher={verified}");
            }
            foreach (int theme in new[]{1,2,3})
            {
                var view = new Shell(false,Guid.NewGuid());
                try
                {
                    view.Theme.SelectedIndex = theme;
                    void Guard()
                    {
                        if (view.IsLoaded || view.IsActive || view.IsVisible || view.hwnd != IntPtr.Zero ||
                            view.disk != null || !view.locked || view.desktopTest != null ||
                            view.allowWindowsPrompt || view.prefs != null || view.accounts.Length != 0)
                            throw new InvalidOperationException("detached checks only");
                    }
                    Guard();
                    foreach(int dpi in new[]{96,144,192})
                    {
                        int chosen=0, dismissed=0;
                        var border = TrialNotice.Surface(()=>dismissed++,()=>chosen++,true,view.Resources,out var action);
                        TextElement.SetFontFamily(border,new FontFamily("Segoe UI, Microsoft YaHei UI"));
                        border.UseLayoutRounding=true;
                        double scale=dpi/96d;
                        var size=new Size(Math.Round(245.5*scale)/scale,Math.Round(46*scale)/scale);
                        void Layout()
                        {
                            border.Measure(size);
                            border.Arrange(new Rect(size));
                            border.UpdateLayout();
                        }
                        Layout();
                        VisualTreeHelper.SetRootDpi(border,new DpiScale(scale,scale));
                        border.InvalidateMeasure();
                        Layout();
                        var choose=action ?? throw new InvalidOperationException("missing action");
                        var close=Elements<Button>(border).Single(b=>AutomationProperties.GetAutomationId(b)=="DismissNotice");
                        var lines=Elements<TextBlock>(border).Where(line=>line.Text.Contains("爱奇艺") || line.Text.Contains("example.invalid")).ToArray();
                        Require(lines.Length==2 && lines[1].Text.Contains("•••") &&
                            !lines.Any(line=>line.Text.Contains(VideoSuggestionSession.Address)), "masked label");
                        Require(AutomationProperties.GetName(choose).Contains("不提交") && !choose.Focusable &&
                            !close.Focusable && chosen==0 && dismissed==0, "semantics");
                        Require(VisualTreeHelper.GetDpi(choose).PixelsPerInchX==dpi && border.Background==view.Resources["Panel"] &&
                            lines[0].Foreground==view.Resources["Ink"], "theme and dpi");
                        Rect Bounds(FrameworkElement item)=>new(item.TranslatePoint(new Point(),border),item.RenderSize);
                        var a=Bounds(choose);
                        var b=Bounds(close);
                        Require(a.Width>120 && a.Height>=32 && b.Width>=22 && a.Right<=b.Left+0.5,"distinct actions");
                        foreach(var label in lines)
                        {
                            var line=Bounds(label);
                            Require(line.Left>=a.Left && line.Right<=a.Right+2 && line.Top>=a.Top-1 && line.Bottom<=a.Bottom+1,"label bounds");
                            Require(label.DesiredSize.Width<=line.Width+1 && label.DesiredSize.Height<=line.Height+1,"label fit");
                            var hit=VisualTreeHelper.HitTest(border,new Point(line.Left+5,line.Top+line.Height/2))?.VisualHit;
                            Require(hit!=null && (hit==choose || choose.IsAncestorOf(hit)),"label hit area");
                        }
                        SaveLoginPreview(border,dpi,Path.Combine(root,$"notice-{theme}-{dpi}.png"),Guard);
                        Note($"PASS | notice theme={theme} dpi={dpi} | masked + action + dismiss");
                    }
                    var surface=view.LayoutRoot;
                    view.Content=null;
                    surface.Resources.MergedDictionaries.Add(view.Resources);
                    TextElement.SetFontFamily(surface,view.FontFamily);
                    TextElement.SetFontSize(surface,view.FontSize);
                    TextElement.SetForeground(surface,(Brush)view.Resources["Ink"]);
                    surface.UseLayoutRounding = true;
                    foreach (var panel in new[]{"sources","desktop"})
                    {
                        if (panel=="sources") view.MountTools("导入账号",view.ShowSources);
                        else view.OpenTools("settings");
                        foreach (int width in new[]{760,388})
                        {
                            var size=new Size(width,width==760?1110:1520);
                            surface.Measure(size);
                            surface.Arrange(new Rect(size));
                            surface.UpdateLayout();
                            Require(view.ToolsOpen && view.Viewport.Visibility!=Visibility.Visible &&
                                !Elements<ScrollViewer>(view.ToolPanel).Any(s=>s.ScrollableWidth>0), "page scroll");
                            if (panel=="sources")
                            {
                                foreach(var id in new[]{"TransferChrome","TransferEdge"})
                                {
                                    var item=Elements<Button>(view.ToolPanel).Single(t=>AutomationProperties.GetAutomationId(t)==id);
                                    Require(item.ActualWidth>48 && item.ActualHeight>=30 && item.Focusable,
                                        "keyboard-accessible import action");
                                    Require(AutomationProperties.GetName(item).Contains(id[8..]) &&
                                        AutomationProperties.GetHelpText(item).Contains("导出"), "source-specific export guidance");
                                }
                            }
                            else
                            {
                                foreach(var id in new[]{"StartVideo","InspectDesktop"})
                                {
                                    var item=Elements<Button>(view.ToolPanel).Single(t=>AutomationProperties.GetAutomationId(t)==id);
                                    Require(item.ActualWidth>48 && item.ActualHeight>=30 && AutomationProperties.GetName(item)!="","desktop actions");
                                }
                            }
                            SaveLoginPreview(surface,96,Path.Combine(root,$"{panel}-{theme}-{width}.png"),Guard);
                            Note($"PASS | {panel} theme={theme} width={width} | detached WPF layout");
                        }
                        view.CloseTools();
                        Require(!view.ToolsOpen && view.desktopTest==null,"close tools");
                    }
                }
                finally { view.Close(); }
            }
            Note($"PASS | {checks} assertions | no external UI interaction");
            return 0;
        }
        catch(Exception error)
        {
            Note("FAIL | " + error.GetType().Name + " | " +
                (error is InvalidOperationException ? error.Message : "check stopped"));
            return 1;
        }
    }
}
