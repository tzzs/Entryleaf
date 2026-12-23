using System;
using System.Collections.Generic;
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
using Windows.Security.Credentials.UI;

namespace Entryleaf;
public partial class Shell
{
    static int RunLifecycle(string phase,Guid id)
    {
        var app = new Application();
        var window = new Shell(false,id,true);
        async void Start(object? sender,EventArgs args)
        {
            window.ContentRendered -= Start;
            app.Shutdown(await window.Lifecycle(phase));
        }
        window.ContentRendered += Start;
        return app.Run(window);
    }

    static IEnumerable<T> Elements<T>(DependencyObject root) where T:DependencyObject
    {
        if (root is T element) yield return element;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var item in Elements<T>(VisualTreeHelper.GetChild(root,i))) yield return item;
    }

    async Task<int> Lifecycle(string phase)
    {
        string folder = LoginPreviewDirectory("sessions");
        string log = Path.Combine(folder,phase+".txt");
        File.WriteAllText(log,"");
        string step = "start";
        void Check(bool passed,string label)
        {
            step = label;
            if (!passed) throw new InvalidOperationException();
            File.AppendAllText(log,label+" PASS\n");
        }
        void Guard()
        {
            using var password = Secret.SecurePassword;
            if (!Ready || !IsLoaded || !IsVisible || !Session.Foreground(this) || !IsActive ||
                Login.Text.Length!=0 || password.Length!=0 || Search.Text.Length!=0 || allowWindowsPrompt)
            {
                File.AppendAllText(log,$"guard ready={Ready} loaded={IsLoaded} visible={IsVisible} foreground={Session.Foreground(this)} active={IsActive} blank={Login.Text.Length==0 && password.Length==0 && Search.Text.Length==0} prompt={allowWindowsPrompt} standard={standard} registered={registered}\n");
                throw new InvalidOperationException();
            }
        }
        async Task Settle()
        {
            await Task.Delay(165);
            for (int i=0;busy && i<180;i++) await Task.Delay(100);
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ContextIdle);
            UpdateLayout();
            Guard();
            if (busy) throw new TimeoutException();
        }
        T Control<T>(string id) where T:FrameworkElement
        {
            step = "locate "+id;
            return Elements<T>(LayoutRoot).Single(x=>x.IsVisible && AutomationProperties.GetAutomationId(x)==id);
        }
        async Task Click(Button b)
        {
            step = "invoke "+b.Name+AutomationProperties.GetAutomationId(b);
            Guard();
            if (!b.IsEnabled || !b.IsVisible) throw new InvalidOperationException();
            ((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)!).Invoke();
            await Settle();
        }
        Button RowButton(int index,string tag)
        {
            var row=ResultRows.Items.Cast<DirectoryRow>().Single(x=>x.Sample==index);
            ResultRows.ScrollIntoView(row);
            UpdateLayout();
            var item=(ListBoxItem)ResultRows.ItemContainerGenerator.ContainerFromItem(row);
            return VisualButtons(item).Single(b=>b.Tag as string==tag);
        }
        async Task Toggle(string id)
        {
            Guard();
            var box=Control<CheckBox>(id);
            ((IToggleProvider)new CheckBoxAutomationPeer(box).GetPattern(PatternInterface.Toggle)!).Toggle();
            await Settle();
        }
        void Shot(string name)
        {
            step = "capture "+name;
            SaveLoginPreview(LayoutRoot,VisualTreeHelper.GetDpi(LayoutRoot).PixelsPerInchX,
                Path.Combine(folder,name+".png"),Guard);
            Check(true,step);
        }
        try
        {
            // An active WPF window need not own the native foreground. Wait passively.
            await Task.Delay(400);
            for (int i=0;i<100 && IsLoaded && Ready && !Session.Foreground(this);i++) await Task.Delay(100);
            await Settle();
            Check(locked && Gate.IsVisible && !allowWindowsPrompt && prefs!=null && !preferenceError,"isolated locked start");
            if (phase=="create")
            {
                Check(!storage.Exists && settings == new Preferences(),"empty demo and default preferences");
                Shot("create");
                var availability = await CheckWindowsVerifier();
                File.AppendAllText(log,"Windows verification availability only: "+(availability?.ToString() ?? "Unavailable")+"\n");
                foreach (var result in Enum.GetValues<UserConsentVerificationResult>())
                    Check(AcceptConsent(result,5,5,true,true)==(result==UserConsentVerificationResult.Verified),
                        "decision "+result);
                Check(!AcceptConsent(UserConsentVerificationResult.Verified,5,6,true,true) &&
                    !AcceptConsent(UserConsentVerificationResult.Verified,5,5,true,false) &&
                    !AcceptConsent(UserConsentVerificationResult.Verified,5,5,false,true),"stale and inactive verification rejected");
                HelloChoice.IsChecked = true;
                await Click(Access);
                Check(locked && !storage.Exists && !busy,"test instance cannot prompt or silently create");
                HelloChoice.IsChecked = false;
                await Click(Access);
                Check(!locked && managing && EmptySources.IsVisible && accounts.Length==0,"new vault opens directory");
                Shot("empty");
                await Click(EmptySources);
                Control<ComboBox>("StartupReview").SelectedIndex = 3;
                await Settle();
                Check(settings.ReviewSource==3 && !preferenceError,"opt in to both sample sets");
                Shot("sources");
                await Click(Control<Button>("Source3"));
                Check(pending.Length==6 && batchReview is {ThenEdge:true} && accounts.Length==0,"fast preview without picker");
                string prior = disk!.Revision;
                await Click(Cancel);
                Check(!HasReview && managing && disk.Revision==prior && storage.Current(disk),"cancel chain preserves empty vault");
                await Click(SettingsButton);
                await Click(Control<Button>("Appearance2"));
                Control<ComboBox>("IdleMinutes").SelectedIndex=0;
                var minimize = Control<CheckBox>("MinimizeLock");
                ((IToggleProvider)new CheckBoxAutomationPeer(minimize).GetPattern(PatternInterface.Toggle)!).Toggle();
                await Settle();
                Check(settings is {Appearance:2,MinimizeLock:true,IdleMinutes:1} && !preferenceError,"save settings");
                Shot("settings-dark");
                await Click(Control<Button>("CloseTools"));
                WindowState = WindowState.Minimized;
                await Task.Delay(220);
                Check(locked && disk==null && !managing && accounts.Length==0,"minimizing this test window locks session");
            }
            else
            {
                Check(storage.Exists && settings is {Appearance:2,ReviewSource:3,MinimizeLock:true,IdleMinutes:1}
                    && Theme.SelectedIndex==2 && accounts.Length==0 && !HasReview,"restart preferences, no pre-unlock import");
                if (phase=="open")
                {
                    KeyChoice.SelectedIndex=1;
                    await Click(Access);
                    Check(locked && disk==null && accounts.Length==0 && !HasReview && GateMessage.Text.StartsWith("解锁失败"),
                        "wrong test key keeps user locked and skips startup review");
                    KeyChoice.SelectedIndex=0;
                }
                await Click(Access);
                Check(batchReview is { BuiltIn:true, ThenEdge:true } && disk!=null,"first unlock starts review");
                if (phase=="open")
                {
                    Check(accounts.Length==0 && pending.Length==6,"Chrome six staged, nothing written");
                    await Click(Confirm);
                    Check(accounts.Length==6 && batchReview is {Changed:1,Skipped:3,ThenEdge:false}
                        && pending.Length==3,"Edge adds three with one conflict after first commit");
                    await Click(Control<Button>("UseNew14"));
                    Shot("edge-review");
                    await Click(Confirm);
                    Check(managing && accounts.Length==9 && accounts.Contains(DemoStorage.Sample(14))
                        && !accounts.Contains(DemoStorage.Sample(5)) && storage.Current(disk!), "nine verified and new variant selected");
                    await Click(RowButton(14,"pin"));
                    Check(disk!.Pins==(1L<<14) && favorites.Count==1 && FavTabCount.Text=="1","star saved to KDBX");
                    await Click(FavTab);
                    Check(ResultRows.Items.Count==1 && AllTabCount.Text=="9","favorite filter retains total count");
                    await Click(AllTab);
                    Search.Focus();
                    await Settle();
                    Check(Search.IsKeyboardFocused && Search.Background==Resources["Panel"] &&
                        Search.Foreground==Resources["Ink"] && Search.BorderBrush==Resources["Accent"],
                        "dark focused search uses matching panel ink and focus ring");
                    await Click(RowButton(14,"details"));
                    Shot("nine");
                    await Click(Control<Button>("OpenDemo14"));
                    Check(site==DemoSite.Garden && Login.IsKeyboardFocused && Cards.Children.Count==3 &&
                        SuggestionSurface.IsVisible && selected<0,"open site demo with three suggestions and empty fields");
                    var first=(Button)Cards.Children[0];
                    var expected=DemoStorage.Sample(14);
                    Check(AutomationProperties.GetName(first).Contains(DemoSites.Mask(expected)) &&
                        !AutomationProperties.GetName(first).Contains(expected.Password),"star ranked first and masked");
                    var geometry=LoginGeometry();
                    Shot("suggestions");
                    Guard();
                    ((IInvokeProvider)new ButtonAutomationPeer(first).GetPattern(PatternInterface.Invoke)!).Invoke();
                    await Task.Delay(195);
                    Check(Session.Foreground(this) && Login.Text==expected.Username && Secret.Password==expected.Password &&
                        !SuggestionSurface.IsVisible && !DemoSubmit.IsEnabled && LoginGeometry()==geometry,
                        "single invoke fills only the selected demo and form stays fixed");
                    Login.Clear();
                    await Settle();
                    Check(Cards.Children.Count==3,"clearing synthetic fill allows reselection");
                    var old=(Button)Cards.Children[0];
                    Check(!CheckIdle(lastInteraction+59999),"idle boundary before timeout");
                    lastInteraction=Environment.TickCount64-60000;
                    old.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Guard();
                    Check(locked && !HasReview && accounts.Length==0 && Cards.Children.Count==0,"idle lock invalidates suggestion");
                    await Click(Access);
                    Check(managing && !HasReview && accounts.Length==9 && favorites.Count==1,"no repeated startup check after relock");
                    await Click(SettingsButton);
                    await Toggle("OpenDirectory");
                    await Toggle("ShowSuggestions");
                    await Click(Control<Button>("CloseTools"));
                    await Click(Manage);
                    Login.Focus();
                    await Settle();
                    Check(!settings.OpenDirectory && Cards.Children.Count==0 && Feedback.Text==SuggestionsOff &&
                        AutomationProperties.GetHelpText(Login)==SuggestionsOff,"disabled suggestion feedback and accessibility");
                    await Click(Manage);
                    await Click(SettingsButton);
                    await Toggle("ShowSuggestions");
                    await Click(Control<Button>("CloseTools"));
                }
                else
                {
                    string before=disk!.Revision;
                    Check(accounts.Length==9 && pending.Length==0 && Replacements==0 && Confirm.IsEnabled,
                        "conflict only, keep and continue available");
                    await Click(Confirm);
                    Check(!HasReview && !managing && Login.IsVisible && disk.Revision==before && storage.Current(disk),
                        "keep plus identical Edge honors login startup without rewriting");
                    Check(disk.Pins==(1L<<14) && favorites.Count==1,"star survives restart");
                    await Click(Manage);
                    await Click(ImportTools);
                    Control<ComboBox>("StartupReview").SelectedIndex=0;
                    await Settle();
                    Check(prefs!.Read().ReviewSource==0,"opt out persisted");
                    await Click(Control<Button>("Source2"));
                    Check(!HasReview && managing && disk.Revision==before,"direct identical source does not write");
                    await Click(BackupTools);
                    await Click(Control<Button>("CreateBackup"));
                    Check(storage.HasBackup && managing && disk.Revision==before,"backup stays in directory");
                    await Click(NewEntry);
                    await Click(Control<Button>("AddSample0"));
                    await Click(Cancel);
                    Check(managing && disk.Revision==before,"cancel new record returns to list");
                    await Click(NewEntry);
                    await Click(Control<Button>("AddSample0"));
                    await Click(Confirm);
                    Check(managing && accounts.Length==10,"confirmed new record returns to list");
                    await Click(RowButton(14,"details"));
                    await Click(Control<Button>("Edit14"));
                    await Click(NameAlt);
                    await Click(PasswordAlt);
                    await Click(SaveDetail);
                    Check(disk.Pins==(1L<<59) && favorites.Count==1 && accounts.Contains(DemoStorage.Sample(59)),
                        "rename retains the star");
                    if (inspecting) BackToList();
                    await Click(RowButton(8,"details"));
                    await Click(Control<Button>("Delete8"));
                    await Click(SaveDetail);
                    Check(accounts.Length==9 && !accounts.Contains(DemoStorage.Sample(8)),"deleted one site only");
                    string edited=disk.Revision;
                    await Click(BackupTools);
                    await Click(Control<Button>("ReviewRestore"));
                    Check(ToolsOpen && disk.Revision==edited && storage.Current(disk),"read-only restore comparison");
                    Shot("compare");
                    await Click(Control<Button>("CancelBackup"));
                    Check(!ToolsOpen && managing && disk.Revision==edited && storage.Current(disk),"restore cancellation preserves changes");
                    await Click(BackupTools);
                    await Click(Control<Button>("ReviewRestore"));
                    await Click(Control<Button>("CommitBackup"));
                    Check(!ToolsOpen && managing && disk.Revision==before && storage.Current(disk) &&
                        accounts.Length==9 && disk.Pins==(1L<<14) && recent.Count==0,"restore exact snapshot and clear recents");
                    await Click(Lock);
                    Check(locked && !managing && !ToolsOpen && !HasReview && favorites.Count==0,"manual lock");
                    await Click(Access);
                    Check(!locked && !managing && accounts.Length==9 && favorites.Count==1 && !HasReview &&
                        disk?.Revision==before,"reopen restored vault on login page");
                    await Click(Lock);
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
