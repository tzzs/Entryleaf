using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Entryleaf;

public partial class Shell
{
    static int RunManagementChecks(Guid id,string phase,bool dataOnly)
    {
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        var shell=new Shell(false,id);
        async void Begin(object? sender,EventArgs args)
        {
            shell.ContentRendered-=Begin;
            app.Shutdown(dataOnly ? await shell.CheckManagementData(phase) : await shell.CheckManagerWindow(phase));
        }
        if (dataOnly) app.Startup+=(_,_)=>Begin(null,EventArgs.Empty);
        else shell.ContentRendered+=Begin;
        return dataOnly ? app.Run() : app.Run(shell);
    }

    async Task<int> CheckManagerWindow(string phase)
    {
        var dir=Directory.CreateDirectory(Path.GetFullPath("preview/compact-management"));
        string log=Path.Combine(dir.FullName,phase+".txt");
        File.WriteAllText(log,"");
        string chrome=Path.GetFullPath("samples/batch/chrome.batch.csv");
        string edge=Path.GetFullPath("samples/batch/edge.batch.csv");
        int[] first=[5,6,8,9,11,12];
        int[] changed=[5,6,9,11,12,23];
        int[] merged=[6,7,9,10,11,12,13,14,23];
        int[] edited=[6,7,9,10,12,13,14,23,56];
        int[] eight=[6,7,9,10,12,14,23,56];
        int[] final=[6,7,8,9,10,11,12,13,14];
        string step="startup";
        void Check(string label,bool ok)
        {
            step=label;
            if (!ok) throw new InvalidOperationException();
            File.AppendAllText(log,label+" PASS\n");
        }
        bool Exact(params int[] ids) => disk!=null && storage.Current(disk) &&
            accounts.SequenceEqual(ids.Select(DemoStorage.Sample));
        async Task Press(Button button)
        {
            step=$"before {button.Name} visible={button.IsVisible} enabled={button.IsEnabled} foreground={Session.Foreground(this)} ready={Ready}";
            if (!button.IsVisible || !button.IsEnabled || !Session.Foreground(this) || !Ready)
                throw new InvalidOperationException();
            var peer=new ButtonAutomationPeer(button);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
            await Task.Delay(115);
            for(int i=0;i<180 && busy;i++) await Task.Delay(100);
            step=$"after {button.Name} busy={busy} foreground={Session.Foreground(this)}";
            if (busy || !Session.Foreground(this)) throw new InvalidOperationException();
            UpdateLayout();
        }
        Button Tool(string id) => VisualButtons(ToolPanel).Single(b=>AutomationProperties.GetAutomationId(b)==id);
        Button Row(string action,int index)
        {
            ResultRows.SelectedItem=ResultRows.Items.Cast<DirectoryRow>().Single(row=>row.Sample==index);
            OpenInspection();
            UpdateLayout();
            return InspectActions.Children.OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)==action+index);
        }
        Button Conflict(string action,int index) => BatchRows.Children.Cast<Border>()
            .SelectMany(line=>((Grid)line.Child).Children.OfType<UniformGrid>())
            .SelectMany(group=>group.Children.OfType<Button>())
            .Single(b=>AutomationProperties.GetAutomationId(b)==action+index);
        async Task Query(string text)
        {
            step="search";
            Search.Focus();
            var peer=new TextBoxAutomationPeer(Search);
            ((IValueProvider)peer.GetPattern(PatternInterface.Value)!).SetValue(text);
            await Task.Delay(110);
            UpdateLayout();
            if (Search.Text!=text || ResultRows.Items.Count!=filtered.Length)
                throw new InvalidOperationException();
        }
        async Task Shot(string name)
        {
            step="capture "+name;
            var tag=await CaptureBatch(name,true);
            Check("capture "+name+" "+tag,File.Exists(Path.Combine(dir.FullName,name+".png")) &&
                (Viewport.ViewportWidth<780 || Viewport.ViewportHeight<560 || Viewport.ScrollableHeight<1));
        }
        async Task Match(string prefix,int expected)
        {
            Login.Focus();
            Login.Text=prefix;
            await Task.Delay(100);
            if (expected<0) { Check("deleted username has no suggestion",Cards.Children.Count==0); return; }
            var wanted=DemoStorage.Sample(expected);
            Check("unique matching suggestion "+site,Cards.Children.Count==1 && wanted.Origin==target.Origin);
            await Press((Button)Cards.Children[0]);
            Check("stored pair "+site,Login.Text==wanted.Username && Secret.Password==wanted.Password &&
                Feedback.Text.Contains("未提交"));
        }
        try
        {
            Activate();
            await Task.Delay(420);
            for(int i=0;i<40 && !Session.Foreground(this);i++) await Task.Delay(100);
            if (!Session.Foreground(this))
            {
                File.AppendAllText(log,"SKIP foreground unavailable\n");
                return 3;
            }
            Check("local locked start",locked && Ready && Gate.IsVisible && !Manager.IsVisible && accounts.Length==0);
            Theme.SelectedIndex=1;
            await Task.Delay(180);
            UpdateLayout();
            if (phase=="create")
            {
                Check("isolated test directory",!storage.Exists && !storage.HasBackup);
                await Press(Access);
                await Press(Manage);
                await Press(NewEntry);
                await Shot("add-sample");
                await Press(Tool("AddSample0"));
                Check("adding sample opens review without writing",pending.Length==1 && Exact() && !ToolsOpen);
                await Press(Cancel);
                Check("cancel add returns to directory",managing && !HasReview);
                await Press(ImportTools);
                await Shot("import-sources");
                step="Chrome picker";
                var source=Tool("PickChrome");
                Check("import page has explicit CSV actions",source.IsVisible && source.IsEnabled && Tool("PickEdge").IsVisible);
                await ExercisePicker(chrome,trigger:source);
                if (pending.Length!=6 || !Exact())
                    File.AppendAllText(log,$"picker returned rows={pending.Length} empty={Exact()} foreground={Session.Foreground(this)} ready={Ready} locked={locked} invalid={Status.Text.StartsWith("导入失败")}\n");
                Check("Chrome preview six before write",pending.Length==6 && Exact());
                await Press(Confirm);
                Check("six saved",Exact(first));
                Check("search view empty query",managing && ResultRows.Items.Count==6 && !Login.IsVisible);
                await Query("ATLAS.EXAMPLE");
                Check("case insensitive domain search",filtered.Length==2 && filtered.All(x=>x.Origin==DemoSites.Origin(DemoSite.Atlas)));
                await Press(Row("Edit",8));
                Check("no change cannot save",!SaveDetail.IsEnabled);
                await Press(PasswordAlt);
                await Press(SaveDetail);
                Check("second conflict prepared with test password",Exact(changed) && managing && detail==null);
                await Press(Manage);
                step="Edge picker first";
                await ExercisePicker(edge,trigger:Edge);
                Check("three new one identical two conflicts",batchReview is {Changed:2,Skipped:3} &&
                    pending.Length==3 && Replacements==0 && Exact(changed));
                string before=disk!.Revision;
                await Press(Conflict("UseNew",14));
                await Press(Conflict("UseNew",8));
                Check("both selected independently",Replacements==2);
                await Press(Conflict("KeepOld",8));
                Check("one kept one replaced no early write",Replacements==1 &&
                    batchReview!.Items.Single(x=>x.UseIncoming).Item==DemoStorage.Sample(14) && disk.Revision==before && Exact(changed));
                await Shot("conflicts");
                await Press(Cancel);
                Check("cancel preserves stored passwords",Exact(changed) && disk.Revision==before && Replacements==0);
                step="Edge picker again";
                await ExercisePicker(edge,trigger:Edge);
                Check("choices reset to keep on new preview",Replacements==0 && batchReview?.Changed==2);
                await Press(Conflict("UseNew",14));
                await Press(Confirm);
                Check("merge replaces one and preserves one",Exact(merged) && batchReview==null);
                await Press(Manage);
                await Press(BackupTools);
                await Shot("backup-tools");
                await Press(Tool("CreateBackup"));
                Check("backup merged snapshot",storage.HasBackup && Exact(merged) && managing);
                await Query("none-fixture");
                Check("zero results clear the list",filtered.Length==0 && SearchEmpty.IsVisible);
                await Query("lun");
                Check("shared name found on three sites",filtered.Length==3 && filtered.Select(x=>x.Origin).Distinct().Count()==3);
                await Shot("search");
                var stale=Row("Delete",14);
                await Query("studio");
                stale.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check("stale result ignored after query change",detail==null && filtered.Length==3);
                await Press(Row("Edit",11));
                await Press(NameAlt);
                await Press(PasswordAlt);
                Check("new name and test password staged",EditCandidate()==DemoStorage.Sample(56) && SaveDetail.IsEnabled && Exact(merged));
                await Shot("edit");
                before=disk.Revision;
                await Press(CancelDetail);
                Check("cancel edit no write",disk.Revision==before && Exact(merged));
                await Press(Row("Edit",11));
                await Press(NameAlt);
                await Press(PasswordAlt);
                await Press(SaveDetail);
                Check("editor changes one row only",Exact(edited) && detail==null);
                await Query("-02");
                Check("search finds new username",filtered.SequenceEqual(new[]{DemoStorage.Sample(56)}));
                await Query("lun");
                before=disk.Revision;
                await Press(Row("Delete",13));
                Check("inline delete requires confirmation",detail is {Deleting:true} && Exact(edited));
                await Shot("delete");
                await Press(CancelDetail);
                Check("cancel delete no write",disk.Revision==before && Exact(edited));
                await Press(Row("Delete",13));
                await Press(SaveDetail);
                Check("delete only selected site",Exact(eight) && filtered.Length==2 &&
                    filtered.All(a=>a.Origin!=DemoSites.Origin(DemoSite.Studio)));
                await Shot("after-delete");
                await Press(Row("Edit",14));
                await Press(PasswordAlt);
                await Press(Lock);
                Check("lock discards draft and query",locked && detail==null && Search.Text=="" && filtered.Length==0 &&
                    ResultRows.Items.Count==0 && accounts.Length==0);
            }
            else
            {
                await Press(Access);
                if (phase=="reopen")
                {
                    Check("eight persisted including rename and delete",Exact(eight));
                    await Match("demo-lu",14);
                    await Press(AtlasPage);
                    await Match("demo-lu",23);
                    await Press(StudioPage);
                    await Match("demo-lu",-1);
                    await Match("demo-ly",56);
                    await Press(Manage);
                    Theme.SelectedIndex=2;
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
                    UpdateLayout();
                    await Query("studio");
                    Check("two remaining on edited site",filtered.Length==2 && filtered.Contains(DemoStorage.Sample(56)));
                    await Shot("reopened");
                    await Press(BackupTools);
                    Theme.SelectedIndex=1;
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
                    UpdateLayout();
                    await Press(Tool("ReviewRestore"));
                    await Press(Tool("CommitBackup"));
                    Check("restore recovers deleted row and original name",Exact(merged) && managing);
                    await Press(Manage);
                    step="repeat Edge after restore";
                    await ExercisePicker(edge,trigger:Edge);
                    Check("only a conflict with no additions",pending.Length==0 && batchReview?.Changed==1 &&
                        !Confirm.IsEnabled && Cancel.IsVisible);
                    await Press(Conflict("UseNew",8));
                    Check("conflict only can be applied",Confirm.IsEnabled && Replacements==1);
                    await Press(Confirm);
                    Check("conflict only changed exactly one",Exact(final));
                    await ExercisePicker(edge,trigger:Edge);
                    Check("identical import no pending changes",!HasReview && !Confirm.IsEnabled && Exact(final));
                }
                else
                {
                    Check("final selection survives second restart",Exact(final));
                    await Press(AtlasPage);
                    await Match("demo-lu",8);
                    await Press(Manage);
                    await Query("lun");
                    Check("restored entry searchable across all sites",filtered.Length==3);
                    await Press(ClearSearch);
                    Check("clear search restores nine rows",filtered.Length==9 && Search.Text=="");
                    await Press(Lock);
                    Check("lock closes management",locked && !Manager.IsVisible && !Manage.IsVisible);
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
