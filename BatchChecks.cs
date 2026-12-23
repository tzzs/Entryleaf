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

namespace Entryleaf;

public partial class Shell
{
    static int RunBatchChecks(Guid id,string phase,bool dataOnly)
    {
        var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var shell=new Shell(false,id);
        async void Begin(object? sender,EventArgs args)
        {
            shell.ContentRendered-=Begin;
            app.Shutdown(await shell.CheckBatch(phase,dataOnly));
        }
        if (dataOnly) app.Startup+=(_,_)=>Begin(null,EventArgs.Empty);
        else shell.ContentRendered+=Begin;
        return dataOnly ? app.Run() : app.Run(shell);
    }

    async Task<int> CheckBatch(string phase,bool dataOnly)
    {
        var dir=Directory.CreateDirectory(Path.GetFullPath("preview/compact-batch"));
        string log=Path.Combine(dir.FullName,(dataOnly ? "data-" : "")+phase+".txt");
        File.WriteAllText(log,"");
        string chrome=Path.GetFullPath("samples/batch/chrome.batch.csv");
        string edge=Path.GetFullPath("samples/batch/edge.batch.csv");
        int[] first=dataOnly ? [7,8,10,12,13,14] : [5,6,8,9,11,12];
        int[] both=dataOnly ? [6,7,8,9,10,11,12,13,14] : [5,6,7,8,9,10,11,12,13];
        string step="startup";
        bool Exact(int[] ids) => accounts.SequenceEqual(ids.Select(DemoStorage.Sample)) &&
            disk!=null && storage.Current(disk) && disk.Mask==DemoStorage.Encode(accounts);
        void Check(string label,bool ok)
        {
            step=label;
            if (!ok) throw new InvalidOperationException();
            File.AppendAllText(log,label+" PASS\n");
        }
        async Task Press(Button button)
        {
            if (!button.IsVisible || !button.IsEnabled || !Session.Foreground(this) || !Ready)
                throw new InvalidOperationException();
            var peer=new ButtonAutomationPeer(button);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
            await Task.Delay(130);
            for(int i=0;i<180 && busy;i++) await Task.Delay(100);
            if (busy || !Session.Foreground(this)) throw new InvalidOperationException();
            UpdateLayout();
        }
        async Task Shot(string name)
        {
            step="capture "+name;
            string kind=await CaptureBatch(name);
            if (Frame.ActualWidth>=780 && Viewport.ViewportHeight>=560)
                Check(name+" fits viewport",Viewport.ScrollableHeight<1);
            Check("capture "+name+" "+kind,File.Exists(Path.Combine(dir.FullName,name+".png")));
        }
        async Task FocusSite(DemoSite expected,params int[] indices)
        {
            // Let a theme change finish replacing Fluent templates before focusing the login form.
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
            UpdateLayout();
            step="focus "+expected;
            Secret.Focus();
            Login.Focus();
            await Task.Delay(130);
            UpdateLayout();
            File.AppendAllText(log,$"site={site} focus={Login.IsKeyboardFocused} current={target.IsCurrent()} rows={Cards.Children.Count} surface={SuggestionSurface.IsVisible}\n");
            Check(step+" exact site and suggestions",SuggestionSurface.IsVisible && site==expected && target.IsCurrent() &&
                Login.IsKeyboardFocused && Heading.Text==DemoSites.Title(expected) &&
                Domain.Text==DemoSites.Origin(expected)[8..] && Cards.Children.Count==indices.Length &&
                AutomationProperties.GetName(Login)==Heading.Text+" 账号" &&
                AutomationProperties.GetName(Secret)==Heading.Text+" 密码");
            var cards=Cards.Children.Cast<Button>().ToArray();
            Check(expected+" matching masked names only",cards.Select((card,i)=>{
                var item=DemoStorage.Sample(indices[i]);
                return item.Origin==target.Origin && AutomationProperties.GetName(card)==
                    "填入 "+Heading.Text+"  "+DemoSites.Mask(item) &&
                    card.ActualWidth>0 && SuggestionSurface.IsVisible &&
                    Math.Abs(SuggestionSurface.ActualWidth-Login.ActualWidth)<1 &&
                    card.TranslatePoint(new Point(),Login).Y>=Login.ActualHeight-1;
            }).All(b=>b));
        }
        async Task ChooseRow(int position,int index)
        {
            var expected=DemoStorage.Sample(index);
            step=site+" single click";
            await Press((Button)Cards.Children[position]);
            Check(step+" uses exact stored pair",Login.Text==expected.Username &&
                expected.Origin==target.Origin && Secret.Password==expected.Password &&
                Cards.Children.Count==0 && Feedback.Text.Contains("未提交"));
        }
        try
        {
            Theme.SelectedIndex=1;
            if (dataOnly)
            {
                ClearVault("已锁定");
                Check("offline session starts locked",locked && accounts.Length==0);
                if (phase=="create")
                {
                    Check("new isolated reverse-order store",!storage.Exists && !storage.HasBackup);
                    bool refused=false;
                    try { _=DemoStorage.Encode([DemoStorage.Sample(5),DemoStorage.Sample(14)]); }
                    catch(InvalidDataException) { refused=true; }
                    Check("reject simultaneous conflicting versions",refused);
                    var empty=await storage.Run("create",0);
                    ApplySnapshot(empty,"create",0);
                    Stage(edge,"Edge");
                    Check("Edge first adds 6 with zero skips",pending.Length==6 &&
                        batchReview is {Skipped:0, Changed:0} && storage.Current(empty));
                    bool bad=false;
                    try { Stage(chrome,"Edge"); } catch (InvalidDataException) { bad=true; }
                    Check("wrong source clears preview without writes",bad && batchReview==null &&
                        pending.Length==0 && !Confirm.IsEnabled && storage.Current(empty));
                    Stage(edge,"Edge");
                    var saved=await storage.Run("save",0,empty,DemoStorage.Encode(pending));
                    ApplySnapshot(saved,"save",0);
                    Check("Edge first exact six persisted",Exact(first));
                    Check("backup before reverse merge",await storage.Run("backup",0,saved)==saved);
                    Stage(chrome,"Chrome");
                    Check("Chrome second adds 3 skips 2 identical and 1 changed",pending.Length==3 &&
                        batchReview is {Skipped:3,Changed:1} && Exact(first));
                    var merged=await storage.Run("save",0,saved,DemoStorage.Encode([..accounts,..pending]));
                    ApplySnapshot(merged,"save",0);
                    Check("reverse order keeps Edge version and 9 distinct keys",Exact(both));
                    Stage(chrome,"Chrome");
                    Check("reverse duplicate no write",pending.Length==0 && !Confirm.IsEnabled && Exact(both));
                }
                else
                {
                    var opened=await storage.Run("open",0);
                    ApplySnapshot(opened,"open",0);
                    if (phase=="reopen")
                    {
                        Check("reverse restart exact nine with Edge version",Exact(both));
                        Check("three origins each with three usernames",accounts.GroupBy(a=>a.Origin).Count(g=>g.Count()==3)==3);
                        Check("shared username has three separate values",accounts.Where(a=>a.Username==DemoStorage.Sample(8).Username)
                            .Select(a=>a.Password).Distinct().Count()==3);
                        var restored=await storage.Run("restore",0,opened);
                        ApplySnapshot(restored,"restore",0);
                        Check("reverse restore six",Exact(first));
                    }
                    else Check("reverse restored six persisted",Exact(first));
                }
                ClearVault("已锁定");
                Check("reverse lock clears entries and preview",locked && accounts.Length==0 && batchReview==null);
                return 0;
            }

            Activate();
            await Task.Delay(420);
            for(int i=0;i<40 && !Session.Foreground(this);i++) await Task.Delay(100);
            if (!Session.Foreground(this))
            {
                File.AppendAllText(log,"SKIP foreground unavailable\n");
                return 3;
            }
            Check("local foreground locked start",locked && Ready && accounts.Length==0 && Gate.IsVisible);
            if (phase=="create")
            {
                Check("new isolated store",!storage.Exists && !storage.HasBackup);
                await Press(Access);
                Check("empty database",Exact([]));
                step="Chrome picker";
                await ExercisePicker(chrome,trigger:Chrome);
                Check("Chrome preview 6 new 0 skips no writes",Exact([]) && BatchPanel.IsVisible &&
                    batchReview is {Skipped:0,Changed:0} && BatchRows.Children.Count==6 && pending.Length==6);
                await Shot("chrome-preview");
                await Press(Cancel);
                Check("cancel preview unchanged empty store",Exact([]) && batchReview==null && Form.IsVisible);
                step="Chrome picker again";
                await ExercisePicker(chrome,trigger:Chrome);
                await Press(Confirm);
                Check("Chrome first 6 entries 3 sites",Exact(first) && SiteNav.IsVisible &&
                    accounts.Select(a=>a.Origin).Distinct().Count()==3);
                await Press(Backup);
                Check("verified backup of six",storage.HasBackup && Exact(first));
                string before=disk!.Revision;
                step="Edge picker";
                await ExercisePicker(edge,trigger:Edge);
                Check("Edge preview 3 new 2 equal 1 different",BatchPanel.IsVisible && pending.Length==3 &&
                    batchReview is {Skipped:3,Changed:1} && BatchRows.Children.Count==6 &&
                    batchReview.Items.Count(x=>x.Skip && !x.Changed)==2 &&
                    batchReview.Items.Single(x=>x.Changed).Item==DemoStorage.Sample(14) &&
                    BatchSummary.Text.Contains("密码冲突 1") && !Form.IsVisible && Exact(first));
                await Shot("edge-conflicts");
                await Press(Cancel);
                Check("cancel conflict no revision change",Exact(first) && disk.Revision==before && batchReview==null);
                step="Edge picker again";
                await ExercisePicker(edge,trigger:Edge);
                await Press(Confirm);
                Check("merged exact nine keeps Chrome version",Exact(both) && pending.Length==0 && batchReview==null);
                before=disk!.Revision;
                foreach(var (file,button) in new[] {(chrome,Chrome),(edge,Edge)})
                {
                    step=button.Name+" repeated picker";
                    await ExercisePicker(file,trigger:button);
                    Check(button.Name+" six skipped no rewrite",Exact(both) && disk.Revision==before &&
                        !Confirm.IsEnabled && pending.Length==0 && Status.Text.Contains("跳过重复 6"));
                }
                await Press(Lock);
                Check("lock clears pages fields and entries",locked && !SiteNav.IsVisible && accounts.Length==0 &&
                    Cards.Children.Count==0 && Secret.Password=="" && Login.Text=="");
                KeyChoice.SelectedIndex=1;
                await Press(Access);
                Check("wrong key stays locked",locked && accounts.Length==0 && GateMessage.Text.StartsWith("解锁失败"));
                KeyChoice.SelectedIndex=0;
                await Press(Access);
                Check("unlock correct key",Exact(both));
            }
            else
            {
                await Press(Access);
                if (phase=="reopen")
                {
                    Check("restart exact nine and three sites",Exact(both) && SiteNav.IsVisible);
                    await FocusSite(DemoSite.Garden,5,6,7);
                    await Shot("garden");
                    var old=(Button)Cards.Children[0];
                    await Press(AtlasPage);
                    await FocusSite(DemoSite.Atlas,8,9,10);
                    old.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check("stale Garden card refused after switching site",Login.Text=="" && Secret.Password=="");
                    await FocusSite(DemoSite.Atlas,8,9,10);
                    await Shot("atlas");
                    Login.Text="demo-mi";
                    Check("foreign Garden prefix never suggested in Atlas",Cards.Children.Count==0);
                    Login.Text="demo-l";
                    Check("same-site prefix exactly one",Cards.Children.Count==1);
                    await ChooseRow(0,8);
                    await Press(StudioPage);
                    Check("navigation clears both fields",Login.Text=="" && Secret.Password=="");
                    Theme.SelectedIndex=2;
                    await FocusSite(DemoSite.Studio,11,12,13);
                    await Shot("studio-dark");
                    await ChooseRow(2,13);
                    await Press(GardenPage);
                    Theme.SelectedIndex=1;
                    await FocusSite(DemoSite.Garden,5,6,7);
                    await ChooseRow(0,5);
                    Check("first password retained after restart",Secret.Password!=DemoStorage.Sample(14).Password);
                    await Press(Restore);
                    await Press(DismissChange);
                    Check("cancel restore keeps 9",Exact(both));
                    await Press(Restore);
                    await Press(ApplyChange);
                    Check("restore exact Chrome six",Exact(first) && Login.Text=="" && Secret.Password=="");
                }
                else
                {
                    Check("second restart preserved restored Chrome six",Exact(first));
                    await FocusSite(DemoSite.Garden,5,6);
                    await Press(AtlasPage);
                    await FocusSite(DemoSite.Atlas,8,9);
                    await Press(StudioPage);
                    await FocusSite(DemoSite.Studio,11,12);
                    await Press(Lock);
                    Check("lock clears all visible state",locked && Cards.Children.Count==0 &&
                        !SiteNav.IsVisible && BatchRows.Children.Count==0 && accounts.Length==0);
                }
            }
            return 0;
        }
        catch(Exception ex)
        {
            File.AppendAllText(log,step+" FAIL "+ex.GetType().Name+"\n");
            return 1;
        }
    }
}
