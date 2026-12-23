using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Media;
using System.Windows.Interop;
using System.Threading.Tasks;
using System.IO;

namespace Entryleaf;
public partial class Shell
{
    async void CheckOnce(object? sender, EventArgs args)
    {
        ContentRendered -= CheckOnce;
        string step = "startup";
        string dir = LoginPreviewDirectory();
        string captures = LoginPreviewDirectory("live");
        string output = Path.Combine(dir,"last-attempt.txt");
        File.WriteAllText(output,"");
        void Check(bool ok)
        {
            if (!ok) throw new InvalidOperationException();
            File.AppendAllText(output,step+" PASS\n");
        }
        async Task Click(Button b)
        {
            var peer = new ButtonAutomationPeer(b);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
            await Task.Delay(120);
        }
        void Capture(string path,int count,double? renderDpi=null)
        {
            int epoch=sessionEpoch;
            var dpi=VisualTreeHelper.GetDpi(LayoutRoot);
            var size=LayoutRoot.RenderSize;
            void Validate()
            {
                using var password=Secret.SecurePassword;
                if (!legacyCheck || !Ready || locked || disk!=null || busy || managing || sessionEpoch!=epoch ||
                    !Session.Foreground(this) || !IsActive || !IsLoaded || !IsVisible ||
                    WindowState==WindowState.Minimized || Content!=LayoutRoot || !LayoutRoot.IsVisible || !Viewport.IsVisible ||
                    PresentationSource.FromVisual(LayoutRoot) is not HwndSource source || source.Handle!=hwnd ||
                    !Login.IsVisible || !Secret.IsVisible || !DemoSubmit.IsVisible ||
                    !dpi.Equals(VisualTreeHelper.GetDpi(LayoutRoot)) || size!=LayoutRoot.RenderSize ||
                    Login.Text.Length!=0 || password.Length!=0 || Search.Text.Length!=0 ||
                    Cards.Children.Count!=count || SuggestionSurface.IsVisible!=(count>0) ||
                    (count>0 && !target.IsCurrent()))
                    throw new InvalidOperationException("Capture");
            }
            SaveLoginPreview(LayoutRoot,renderDpi ?? dpi.PixelsPerInchX,path,Validate);
        }

        async Task FocusAfterThemeChange(int theme,int count=1,string? pair=null)
        {
            // Reapplying the Fluent template can revoke an existing suggestion.
            // Simulate returning to the field, never re-use or force an old suggestion.
            Theme.Focus();
            Theme.SelectedIndex=theme;
            await Task.Delay(180);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
            step="inactive cards after theme change "+theme;
            UpdateLayout();
            Check(Cards.Children.Count==0 && !SuggestionSurface.IsVisible && Session.Foreground(this));
            var before=LoginGeometry();
            if (pair!=null)
            {
                step=pair+" before";
                Capture(Path.Combine(dir,pair+"-before.png"),0);
            }
            Login.Focus();
            await Task.Delay(160);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
            UpdateLayout();
            step="renewed suggestion after theme change "+theme;
            Check(Login.IsKeyboardFocused && target.IsCurrent() && Cards.Children.Count==count);
            step=(pair ?? "theme-"+theme)+" anchored overlay; stable fields and button; hit test";
            Check(CheckOverlay(before,output,step,true));
            if (pair!=null)
            {
                step=pair+" after";
                Capture(Path.Combine(dir,pair+"-after.png"),count);
                Check(LoginGeometry()==before);
            }
        }
        Button First() => (Button)Cards.Children[0];
        try
        {
            Activate();
            await Task.Delay(350);
            step = $"session standard={standard} registered={registered} active={IsActive} unlocked={Session.Unlocked()} dpi={VisualTreeHelper.GetDpi(this).PixelsPerInchX}";
            Check(!locked && Ready);
            step="native foreground before interaction";
            for(int i=0;i<30 && !Session.Foreground(this);i++) await Task.Delay(100);
            if (!Session.Foreground(this))
            {
                step="background target rejected";
                Check(!target.IsCurrent() && Cards.Children.Count==0 && Login.Text.Length==0 && Secret.Password.Length==0);
                File.AppendAllText(output,"SKIP interactive tests: Windows foreground not available\n");
                Application.Current.Shutdown(3);
                return;
            }
            Check(Session.Foreground(this) && IsActive);
            step="theme selector UIA expand and collapse";
            var themeControl=new ComboBoxAutomationPeer(Theme);
            var dropdown=(IExpandCollapseProvider)themeControl.GetPattern(PatternInterface.ExpandCollapse)!;
            dropdown.Expand();
            await Task.Delay(160);
            Check(Theme.IsDropDownOpen && Theme.Items.Count==4);
            dropdown.Collapse();
            await Task.Delay(140);
            Check(!Theme.IsDropDownOpen);
            step="foreground after closing theme menu";
            Check(Session.Foreground(this));
            step="responsive window compact and wide";
            double wide=Width;
            Width=392;
            await Task.Delay(160);
            Check(compact && RailColumn.ActualWidth==0 && !Summary.IsVisible && Lock.IsVisible &&
                Actions.TranslatePoint(new Point(),Rail).X>=138 &&
                Choose.ActualWidth>85 && Login.ActualWidth>270 && Workspace.TranslatePoint(new Point(),Rail).Y>=Rail.ActualHeight);
            Width=wide;
            await Task.Delay(160);
            Check(!compact && !CompactSummary.IsVisible && Login.ActualWidth>360);
            step="native foreground after resize";
            Check(Session.Foreground(this));
            step="focus and accessible names";
            Login.Focus();
            await Task.Delay(160);
            File.AppendAllText(output,$"focused={Login.IsKeyboardFocused} count={Cards.Children.Count} target={target.IsCurrent()} ready={Ready} foreground={Session.Foreground(this)} visible={Secret.IsVisible} width={Login.ActualWidth} height={Login.ActualHeight} active={IsActive}\n");
            Check(Cards.Children.Count == 1 && Login.Text == "" && Secret.Password.Length == 0 &&
                AutomationProperties.GetName(First()).Contains(DemoSites.Mask(accounts[0])) && AutomationProperties.GetName(Login).Length > 0);
            for(int t=1;t<=3;t++)
            {
                await FocusAfterThemeChange(t);
                foreach(int dpi in new[]{96,144,192})
                {
                    step=$"render-{t}-{dpi}";
                    Capture(Path.Combine(captures,step+".png"),1,dpi);
                    Check(Login.IsKeyboardFocused && Session.Foreground(this) && SuggestionSurface.IsVisible);
                }
            }
            foreach (int dpi in new[]{96,144,192})
            {
                step=$"narrow-layout-{dpi}";
                Check(CheckLayout(dpi,captures,output));
            }
            await FocusAfterThemeChange(1);
            step="UIA role name password help and invoke";
            var suggestion = new ButtonAutomationPeer(First());
            var account = new TextBoxAutomationPeer(Login);
            var password = new PasswordBoxAutomationPeer(Secret);
            Check(suggestion.GetAutomationControlType()==AutomationControlType.Button &&
                suggestion.GetPattern(PatternInterface.Invoke) is IInvokeProvider &&
                suggestion.GetName().Contains("填入 Garden Demo") && !suggestion.GetName().Contains(accounts[0].Username) &&
                !suggestion.GetName().Contains(accounts[0].Password) && suggestion.GetHelpText().Contains("不提交") &&
                account.GetName().Contains("账号") && account.GetHelpText().Contains("Enter") &&
                password.IsPassword() && password.GetName().Contains("密码"));
            step="single UI Automation invoke";
            await Click(First());
            Check(Login.Text == accounts[0].Username && Secret.Password == accounts[0].Password && Cards.Children.Count == 0 && !SuggestionSurface.IsVisible);
            step="focus loss";
            Login.Clear();
            var stale=First();
            Secret.Focus();
            Check(Cards.Children.Count==0 && !SuggestionSurface.IsVisible);
            await Click(stale);
            Check(Secret.Password.Length==0 && Login.Text.Length==0);
            
            step="invalidated field";
            Login.Focus();
            stale=First();
            Secret.IsEnabled=false;
            Check(Cards.Children.Count==0 && !SuggestionSurface.IsVisible);
            await Click(stale);
            Check(Secret.Password.Length==0);
            Secret.IsEnabled=true;
            ShowCards();
            step="replacement";
            Login.Focus();
            stale=First();
            target=new Garden(this,Login,Secret);
            await Click(stale);
            Check(Secret.Password.Length==0 && Cards.Children.Count==0);
            step="same-title window";
            ShowCards();
            stale=First();
            var fake=new Window {Title=Title, Width=260,Height=120,Content=new TextBox()};
            fake.Show(); fake.Activate();
            await Task.Delay(180);
            Check(fake.IsActive && Cards.Children.Count==0);
            await Click(stale);
            Check(Secret.Password.Length==0 && ((TextBox)fake.Content).Text=="");
            fake.Close();
            Activate();
            await Task.Delay(150);
            step="lock notification handler";
            Login.Focus(); ShowCards();
            stale=First();
            bool handled=false;
            Message(hwnd,0x02B1,7,0,ref handled);
            await Click(stale);
            Check(locked && accounts.Length==0 && Secret.Password.Length==0 && Cards.Children.Count==0);
            await Click(Temporary);
            string path=Path.GetFullPath("garden.synthetic.csv");
            step="system picker cancel";
            await ExercisePicker(null);
            Check(!Confirm.IsEnabled && pending.Length==0 && accounts.Length==1);
            step="system picker focus loss and cancel";
            await ExercisePicker(null,true);
            Check(!Confirm.IsEnabled && pending.Length==0 && accounts.Length==1);
            step="system picker invalid CSV after valid row";
            await ExercisePicker(Path.GetFullPath("invalid.synthetic.csv"));
            Check(Status.Text.StartsWith("导入失败") && !Confirm.IsEnabled && pending.Length==0 && accounts.Length==1);
            step="system picker selection";
            await ExercisePicker(path);
            Check(pending.Length==2 && accounts.Length==1 && Review.IsVisible && !Choose.IsVisible && Confirm.IsEnabled);
            await Click(Cancel);
            Check(pending.Length==0 && accounts.Length==1 && !Review.IsVisible && Choose.IsVisible);

            step="failure discards preview";
            Stage(path);
            try { Stage(Path.ChangeExtension(path,"txt")); throw new InvalidOperationException(); }
            catch (InvalidDataException) { }
            Check(pending.Length==0 && !Confirm.IsEnabled && accounts.Length==1);
            step="confirm and repeat";
            Stage(path);
            await Click(Confirm);
            Stage(path);
            Check(accounts.Length==3 && pending.Length==0);
            await FocusAfterThemeChange(1,3,"light");
            await FocusAfterThemeChange(2,3,"dark");
            
            void KeyRoute(Key key)
            {
                var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(Login),Environment.TickCount,key)
                    { RoutedEvent=Keyboard.PreviewKeyDownEvent };
                Login.RaiseEvent(e);
                Check(e.Handled && Login.IsKeyboardFocused);
            }
            step="keyboard routed events";
            Login.Focus();
            ShowCards();
            KeyRoute(Key.Down);
            Check(selected==0 && AutomationProperties.GetSizeOfSet(First())==3 && AutomationProperties.GetPositionInSet(First())==1);
            KeyRoute(Key.Up);
            Check(selected==2 && Secret.Password.Length==0);
            KeyRoute(Key.Escape);
            Check(Cards.Children.Count==0 && !SuggestionSurface.IsVisible && Login.Text=="");
            KeyRoute(Key.Down);
            KeyRoute(Key.Enter);
            Check(Secret.Password==accounts[0].Password && Login.Text==accounts[0].Username);
            Login.Clear();
            step="imported account click";
            Login.Focus();
            await Click((Button)Cards.Children[1]);
            Check(Login.Text==accounts[1].Username && Secret.Password==accounts[1].Password);
            step="no match";
            Login.Focus(); Login.Text="none";
            Check(Cards.Children.Count==0 && !SuggestionSurface.IsVisible);
            
            step="manual lock";
            await Click(Lock);
            Check(locked && accounts.Length==0 && Login.Text=="" && Secret.Password=="");
            step="locked append rejected";
            try { vault.Append([]); throw new InvalidOperationException("unexpected"); }
            catch (InvalidOperationException ex) when (ex.Message=="LOCKED") { Check(accounts.Length==0); }
            File.Copy(output,Path.Combine(dir,"checks.txt"),true);
            Application.Current.Shutdown(0);
        }
        catch(Exception e)
        {
            File.AppendAllText(output,step+" FAIL "+e.GetType().Name+(e is InvalidOperationException && e.Message is "Capture" or "Ownership" or "Expired" or "Button" or "Focus" or "Inactive" or "Missing suggestions" or "Control 1148" or "Control 1" or "Control 2" ? " "+e.Message : "")+"\n");
            Application.Current.Shutdown(1);
        }
    }
}
