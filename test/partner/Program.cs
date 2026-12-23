using System;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Entryleaf;

namespace GardenDesk;

// Independent application fixture. It never loads Entryleaf.dll or opens a password store.
internal sealed class Desk : Window
{
    readonly TextBox login=new() { Height=40, MaxLength=20, IsUndoEnabled=false, VerticalContentAlignment=VerticalAlignment.Center };
    readonly PasswordBox password=new() { Height=40, MaxLength=40, VerticalContentAlignment=VerticalAlignment.Center };
    readonly Button submit=new() { Content="登录", Height=38, IsEnabled=false };
    readonly Button clear=new() { Content="清空", MinWidth=62 };
    readonly Button stop=new() { Content="锁定演示", MinWidth=86 };
    readonly StackPanel rows=new();
    readonly Grid form=new();
    readonly Border overlay=new();
    readonly TextBlock hint=new() { TextWrapping=TextWrapping.Wrap, MinHeight=44 };
    readonly DispatcherTimer expiry=new() { Interval=TimeSpan.FromMilliseconds(225) };
    readonly SemaphoreSlim serial=new(1);
    readonly bool testing;
    IntPtr handle;
    int generation;
    bool ready,locked,registered,applying;
    long started;
    const string Caption="Garden Desk";
    static readonly string[] tests=["data","ui","demo"];

    static bool Standard()
    {
        using var user=WindowsIdentity.GetCurrent();
        return !new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
    }

    static string Exchange(string request)
    {
        Console.WriteLine(request);
        Console.Out.Flush();
        return Console.ReadLine() ?? throw new EndOfStreamException();
    }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length!=1 || !tests.Contains(args[0]) || !Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
        if (!Standard() || !Session.Unlocked()) return 3;
        try
        {
            int result;
            if (args[0]=="data")
            {
                if (Exchange($"HELLO {Environment.ProcessId} 0")!="READY" ||
                    Exchange("LIST Garden")!="DENY" || Exchange("PICK 1 6")!="DENY" ||
                    Exchange("LIST Atlas")!="DENY") return 4;
                // No window or focus is created by the layout probe.
                var layoutApp=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                var probe=new Desk(false);
                result=probe.CheckDetachedLayout();
                probe.Close();
                layoutApp.Shutdown(result);
            }
            else
            {
                var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
                result=app.Run(new Desk(args[0]=="ui"));
            }
            Console.WriteLine("DONE");
            return result;
        }
        catch(Exception){return 5;}
    }

    Desk(bool automated)
    {
        testing=automated;
        Title=Caption;
        Width=480; Height=565; MinHeight=530; MinWidth=390;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        FontFamily=new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI");
        FontSize=14;
        Background=SystemColors.WindowBrush;
        Foreground=SystemColors.WindowTextBrush;
        Content=form;
        form.Margin=new Thickness(38,24,38,18);
        var fields=new StackPanel();
        form.Children.Add(fields);
        TextBlock Label(string text,int size,int top)=>new() {
            Text=text, FontSize=size, Margin=new Thickness(0,top,0,7),
            FontWeight=size>18?FontWeights.SemiBold:FontWeights.Normal };
        fields.Children.Add(Label(Caption,24,0));
        fields.Children.Add(Label("garden.example    ·    独立测试应用    ·    仅限合成数据",13,0));
        fields.Children.Add(Label("账号",14,23));
        fields.Children.Add(login);
        fields.Children.Add(Label("密码",14,16));
        fields.Children.Add(password);
        submit.Margin=new Thickness(0,22,0,14);
        fields.Children.Add(submit);
        hint.Text="点击账号框查看建议。请勿输入私人信息。";
        fields.Children.Add(hint);
        var tools=new StackPanel{Orientation=Orientation.Horizontal};
        clear.Margin=new Thickness(0,0,10,0);
        tools.Children.Add(clear); tools.Children.Add(stop);
        fields.Children.Add(tools);
        AutomationProperties.SetName(login,"Garden Desk 账号");
        AutomationProperties.SetName(password,"Garden Desk 密码");
        AutomationProperties.SetLiveSetting(hint,AutomationLiveSetting.Polite);
        var layer=new Canvas { ClipToBounds=true };
        form.Children.Add(layer);
        overlay.Child=rows;
        overlay.Background=SystemColors.WindowBrush;
        overlay.BorderBrush=SystemColors.HighlightBrush;
        overlay.BorderThickness=new Thickness(1);
        overlay.CornerRadius=new CornerRadius(5);
        overlay.Padding=new Thickness(6);
        overlay.Visibility=Visibility.Collapsed;
        layer.Children.Add(overlay);
        clear.Click+=(_,_)=>{HideOffer();login.Clear();password.Clear();};
        stop.Click+=(_,_)=>Lock();
        login.GotKeyboardFocus+=async (_,_)=>await Request();
        login.PreviewMouseLeftButtonDown+=async (_,_)=>{if(login.IsKeyboardFocused && rows.Children.Count==0) await Request();};
        login.LostKeyboardFocus+=(_,_)=>HideOffer();
        login.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){HideOffer();e.Handled=true;}};
        login.TextChanged+=(_,_)=>{ if(!applying){HideOffer();password.Clear();} };
        password.PasswordChanged+=(_,_)=>{if(!applying)HideOffer();};
        password.IsEnabledChanged+=(_,_)=>HideOffer();
        login.IsEnabledChanged+=(_,_)=>HideOffer();
        SizeChanged+=(_,_)=>HideOffer();
        Deactivated+=(_,_)=>HideOffer();
        long lifetime=Environment.TickCount64;
        expiry.Tick+=(_,_)=>{
            if(!testing && Environment.TickCount64-lifetime>=150000){Lock();Close();return;}
            if(!Session.Unlocked()) Lock();
            else if(rows.Children.Count!=0 && (!Current() || Environment.TickCount64-started>=15000)) HideOffer();
        };
        SourceInitialized+=(_,_)=>{
            handle=new WindowInteropHelper(this).Handle;
            registered=Session.Register(handle);
            HwndSource.FromHwnd(handle).AddHook(OnMessage);
        };
        Closed+=(_,_)=>{ready=false; generation++;expiry.Stop();if(registered)Session.Release(handle);};
        ContentRendered+=Begin;
    }

    IntPtr OnMessage(IntPtr h,int message,IntPtr w,IntPtr l,ref bool handled)
    {
        if(message==0x02B1) Lock();
        return IntPtr.Zero;
    }

    bool Current()
    {
        using var secret=password.SecurePassword;
        return ready && registered && !locked && IsActive && IsLoaded && IsVisible &&
            Session.Foreground(this) && Session.Unlocked() && login.IsKeyboardFocused &&
            Window.GetWindow(login)==this && Window.GetWindow(password)==this && login.IsEnabled &&
            !login.IsReadOnly && password.IsEnabled && login.IsVisible && password.IsVisible &&
            login.Text.Length==0 && secret.Length==0;
    }

    async Task<string> Ask(string request)
    {
        await serial.WaitAsync();
        try { return await Task.Run(()=>Exchange(request)); }
        catch(Exception) { locked=true;ready=false;HideOffer();login.Clear();password.Clear();
            hint.Text="连接已关闭，已取消填充。";return "DENY"; }
        finally {serial.Release();}
    }

    void HideOffer()
    {
        ++generation;
        bool shown=rows.Children.Count!=0;
        overlay.Visibility=Visibility.Collapsed;
        rows.Children.Clear();
        if(shown && ready && !locked) _=Ask("CANCEL");
    }

    void Lock()
    {
        if(locked)return;
        locked=true;
        HideOffer();
        login.Clear();password.Clear();
        login.IsEnabled=password.IsEnabled=false;
        hint.Text="演示已锁定，建议和字段均已清空。";
        if(ready)_=Ask("LOCK");
    }

    async void Begin(object? sender,EventArgs e)
    {
        ContentRendered-=Begin;
        try
        {
            if(!registered || await Ask($"HELLO {Environment.ProcessId} {handle.ToInt64()}")!="READY")
            { Application.Current.Shutdown(6);return; }
            ready=true;
            expiry.Start();
            clear.Focus();
            if(testing) Application.Current.Shutdown(await Verify());
        }
        catch(Exception){Application.Current.Shutdown(7);}
    }

    async Task Request()
    {
        HideOffer();
        if(!Current())return;
        int token=generation;
        started=Environment.TickCount64;
        var offer=(await Ask("LIST Garden")).Split(' ');
        if(token!=generation || !Current() || Environment.TickCount64-started>=15000 ||
            offer is not ["OFFER",var turn,"6","5"] || !int.TryParse(turn,out var number) || number<=0)return;
                Present(turn,token,true);
    }

    void Present(string turn,int token,bool interactive)
    {
        var anchor=login.TranslatePoint(new Point(0,login.ActualHeight),form);
        overlay.Width=login.ActualWidth;
        Canvas.SetLeft(overlay,anchor.X); Canvas.SetTop(overlay,anchor.Y+4);
        rows.Children.Add(new TextBlock {Text="Entryleaf     ·     garden.example",FontSize=13,Margin=new Thickness(8,3,0,6)});
        foreach(int id in new[]{6,5})
        {
            string masked=id==6 ? "demo-•••lo   ★" : "demo-•••na";
            var button=new Button {Content=masked,HorizontalContentAlignment=HorizontalAlignment.Left,
                Height=34, Padding=new Thickness(8,0,8,0),Focusable=false,IsTabStop=false};
            AutomationProperties.SetName(button,"填入 Garden Desk "+masked);
            if(interactive) button.Click+=async (_,_)=>await Select(button,token,turn,id);
            rows.Children.Add(button);
        }
        overlay.Visibility=Visibility.Visible;
        hint.Text="选择一个账号填入，不会自动提交。Esc 收起。";
    }

    async Task Select(Button button,int token,string turn,int id)
    {
        if(token!=generation || !button.IsVisible || !button.IsEnabled || !Current() ||
            !rows.Children.Contains(button) || Environment.TickCount64-started>=15000)return;
        int awaiting=++generation;
        rows.Children.Clear();overlay.Visibility=Visibility.Collapsed;
        string reply=await Ask($"PICK {turn} {id}");
        if(reply!=$"ALLOW {id}" || awaiting!=generation || !Current() || Environment.TickCount64-started>=15000)return;
        // Only these two public fixtures exist here. No username, password or keystroke crosses the pipe.
        applying=true;
        try
        {
            login.Text=id==6?"demo-milo":"demo-luna";
            if(awaiting!=generation || !Session.Foreground(this) || !Session.Unlocked() || !login.IsKeyboardFocused ||
                !password.IsVisible || !password.IsEnabled || locked || !ready)
            { login.Clear();return; }
            password.Password=id==6?"SYNTHETIC-GARDEN-MILO":"SYNTHETIC-GARDEN-LUNA";
            hint.Text="已填入演示账号和密码，未提交。";
        }
        finally{applying=false;}
    }

    int CheckDetachedLayout()
    {
        Content=null;
        form.IsHitTestVisible=false;
        form.Margin=new Thickness(0);
        void Layout(int width)
        {
            var size=new Size(width,478);
            form.Measure(size);
            form.Arrange(new Rect(size));
            form.UpdateLayout();
        }
        foreach(var width in new[]{300,390})
        {
            Layout(width);
            var before=(password.TranslatePoint(new Point(),form),submit.TranslatePoint(new Point(),form));
            Present("",0,false);
            Layout(width);
            var after=(password.TranslatePoint(new Point(),form),submit.TranslatePoint(new Point(),form));
            var origin=overlay.TranslatePoint(new Point(),form);
            var bottom=login.TranslatePoint(new Point(0,login.ActualHeight),form);
            if(before!=after || Math.Abs(origin.X-bottom.X)>1 || Math.Abs(origin.Y-bottom.Y-4)>1 ||
                Math.Abs(overlay.ActualWidth-login.ActualWidth)>1 || origin.Y+overlay.ActualHeight<=after.Item1.Y ||
                rows.Children.Count!=3 || submit.IsEnabled || ready || handle!=IntPtr.Zero ||
                IsVisible || login.Text.Length!=0 || password.Password.Length!=0)return 21;
            HideOffer();
            Layout(width);
            if(rows.Children.Count!=0 || overlay.Visibility!=Visibility.Collapsed)return 22;
        }
        return 0;
    }

    async Task<int> Verify()
    {
        bool Foreground()=>IsActive && Session.Foreground(this) && Session.Unlocked();
        async Task<bool> Wait(Func<bool> check,int rounds=70)
        {
            for(int i=0;i<rounds && !check();i++)await Task.Delay(35);
            UpdateLayout();
            return check();
        }
        async Task<bool> Open()
        {
            login.Focus();
            return await Wait(()=>rows.Children.Count==3 && overlay.IsVisible && Current());
        }
        bool Blank()=>login.Text.Length==0 && password.Password.Length==0;
        Button First()=>(Button)rows.Children[1];
        hint.Text="正在等待此测试窗口成为前台。无需输入任何信息。";
        if(!await Wait(Foreground,350))
        {
            if(!Session.Foreground(this) && Session.Unlocked())
            {
                if(await Ask("LIST Garden")!="DENY" || !Blank() || overlay.IsVisible)return 23;
                return 31;
            }
            return 3;
        }
        hint.Text="自动检查中，仅使用本机合成样本。";
        clear.Focus();
        UpdateLayout();
        var before=(password.TranslatePoint(new Point(),form),submit.TranslatePoint(new Point(),form));
        if(!await Open())return 10;
        var after=(password.TranslatePoint(new Point(),form),submit.TranslatePoint(new Point(),form));
        var corner=overlay.TranslatePoint(new Point(),form);
        var anchor=login.TranslatePoint(new Point(0,login.ActualHeight),form);
        var first=First();
        if(!Blank() || before!=after || Math.Abs(corner.X-anchor.X)>1 || Math.Abs(corner.Y-anchor.Y-4)>1 ||
            Math.Abs(overlay.ActualWidth-login.ActualWidth)>1 || corner.Y+overlay.ActualHeight<=after.Item1.Y ||
            !AutomationProperties.GetName(first).Contains("•••lo"))return 11;
        var center=first.TranslatePoint(new Point(first.ActualWidth/2,first.ActualHeight/2),form);
        if(form.InputHitTest(center) is not Visual hit || !(hit==first || first.IsAncestorOf(hit)))return 12;
        password.Focus();
        first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(!Blank() || overlay.IsVisible)return 13;
        if(!await Open())return 14;
        var obsolete=First();
        var otherLogin=new TextBox();
        var otherSecret=new PasswordBox();
        var box=new StackPanel();
        box.Children.Add(otherLogin);box.Children.Add(otherSecret);
        var other=new Window {Title=Title,Width=340,Height=170,Owner=this,Content=box,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        other.Show();
        otherLogin.Focus();
        try
        {
            if(!await Wait(()=>Session.Foreground(other) && otherLogin.IsKeyboardFocused))return 3;
            obsolete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(overlay.IsVisible || !Blank() || otherLogin.Text.Length!=0 || otherSecret.Password.Length!=0 ||
                await Ask("LIST Garden")!="DENY")return 15;
        }
        finally {other.Close();}
        if(!await Wait(Foreground))return 3;
        clear.Focus();
        if(!await Open())return 16;
        var button=First();
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        if(!await Wait(()=>login.Text=="demo-milo" && password.Password=="SYNTHETIC-GARDEN-MILO"))return 17;
        if(overlay.IsVisible || submit.IsEnabled || !Foreground())return 18;
        clear.Focus();login.Clear();
        if(!await Open())return 19;
        var last=First();
        Lock();
        last.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(!Blank() || overlay.IsVisible || await Ask("LIST Garden")!="DENY")return 20;
        return 0;
    }
}
