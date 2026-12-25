using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Entryleaf;

// A trusted in-process adapter owns the field references. No discovery by title.
internal interface ILoginIntegration
{
    string Origin { get; }
    bool IsCurrent();
    bool TryFill(Account account);
}

internal sealed class Garden(Window owner, TextBox login, PasswordBox password, DemoSite site=DemoSite.Garden) : ILoginIntegration
{
    public string Origin => DemoSites.Origin(site);
    public bool IsCurrent() =>
        owner.IsActive && owner.IsVisible && login.IsKeyboardFocused &&
        Window.GetWindow(login) == owner && Window.GetWindow(password) == owner &&
        login.IsVisible && login.IsEnabled && !login.IsReadOnly &&
        password.IsVisible && password.IsEnabled && Empty() &&
        Session.Foreground(owner) && Session.Unlocked();

    bool Empty()
    {
        using var value = password.SecurePassword;
        return value.Length == 0;
    }

    public bool TryFill(Account account)
    {
        if (Origin != account.Origin || !IsCurrent()) return false;
        login.Text = account.Username;
        if (!IsCurrent()) { login.Clear(); return false; }
        password.Password = account.Password;
        return true;
    }
}

public partial class Shell : Window
{
    const string SampleNotice="仅限合成数据，退出后清空。";
    const string InteractionHint="单击填入，或用方向键选择后按 Enter。按 Esc 收起。";
    readonly IDemoVault vault = new MemoryVault();
    readonly DemoStorage storage;
    readonly bool legacyCheck;
    readonly bool interactiveSession;
    DemoStorage.State? disk;
    bool busy;
    int sessionEpoch, keyIndex;
    string? confirmAction;
    Account[] accounts => vault.Snapshot();
    Account[] pending = [];
    ILoginIntegration target;
    // Only the fixed sample catalog may be synchronized with the demo file.
    bool locked => vault.Locked;
    bool registered, filling;
    int generation, selected;
    IntPtr hwnd;
    readonly bool standard;
    static readonly string[] Keys = ["Canvas","Panel","Ink","Muted","Accent","Edge","AccentText",
        "Rail","RailInk","RailMuted","Leaf","LeafInk","Soft","SoftEdge","Avatar",
        "Card","CardHover","AccentSoft","AccentBorder","DangerSoft","DangerBorder"];
    bool compact;
    bool contrastMode;
    bool suggestionsEnabled=true, prioritizeFavorites=true;
    void ArrangeShell(double width)
    {
        compact=width<748;
        singlePane=width<860;
        bool list=managing && detail==null;
        RailColumn.Width=new GridLength(compact ? 0 : 236);
        Grid.SetRow(Sheet,compact ? 1 : 0);
        Grid.SetRowSpan(Sheet,compact ? 1 : 2);
        Sheet.Margin=compact ? new Thickness(0) : new Thickness(0,10,10,10);
        Sheet.CornerRadius=new CornerRadius(compact ? 0 : 16);
        Sheet.BorderThickness=new Thickness(compact ? 0 : 1);
        Grid.SetColumn(Rail,compact ? 1 : 0);
        Grid.SetRowSpan(Rail,compact ? 1 : 2);
        Grid.SetRow(Workspace,compact ? 1 : 0);
        Grid.SetRowSpan(Workspace,compact ? 1 : 2);
        SiteArt();
        DirectoryHeader.Visibility=Show(list);
        DirectoryFoot.Visibility=Show(list && !browsing && !compact);
        Topline.Visibility=Footline.Visibility=Show(!list);
        Tools.Margin=compact ? new Thickness(14,12,14,6) : new Thickness(16,22,12,0);
        Summary.Visibility=Show(!compact && !list);
        CompactSummary.Visibility=Show(compact && locked && !browsing);
        TemporaryHint.Visibility=Show(locked && !browsing && !compact);
        RailMotif.Visibility=Show(locked && !browsing && !compact && !contrastMode && !managing);
        Manage.Margin=Restore.Margin=new Thickness(0,4,0,4);
        Commands.Margin=new Thickness(0,compact ? 6 : 10,0,0);
        Status.Margin=new Thickness(4,compact ? 6 : 12,4,0);
        Grid.SetRow(Actions,compact ? 0 : 3);
        Actions.VerticalAlignment=compact ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        Actions.HorizontalAlignment=compact ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        Actions.Width=compact ? (list ? 116 : 192) : double.NaN;
        Actions.Margin=compact ? new Thickness(0,8,12,0) : new Thickness(16,0,12,14);
        Workspace.MaxWidth=list ? double.PositiveInfinity : batchReview!=null ? 780 : 520;
        Workspace.Margin=list ? (compact ? new Thickness(14,10,14,0) : new Thickness(28,24,28,14)) :
            compact ? new Thickness(18,16,18,14) : new Thickness(38,32,38,24);
        Form.Margin=new Thickness(0,compact ? 16 : 26,0,0);
        SiteTabs.Columns=compact ? 3 : 1;
        SiteNav.Margin=new Thickness(0,compact ? 8 : 14,0,0);
        ArrangeDirectory();
    }

    [STAThread]
    public static int Main(string[] args)
    {
        ProcessHardening.ApplyProcessHardening();
#if PARTNER_CHECK
        // Compiled only in the separate integration test configuration.
        if (args is ["--partner", "data" or "ui" or "demo"])
            return PartnerHarness.Run(args[1]).GetAwaiter().GetResult();
        return 2;
#else
        if (args is ["--check-management" or "--check-management-data","create" or "reopen" or "verify",var managementId] &&
            Guid.TryParseExact(managementId,"N",out var checkId))
            return RunManagementChecks(checkId,args[1],args[0]=="--check-management-data");
        if (args is ["--check-batch" or "--check-batch-data", "create" or "reopen" or "verify", var runId] &&
            Guid.TryParseExact(runId,"N",out var batchId))
            return RunBatchChecks(batchId,args[1],args[0]=="--check-batch-data");
        if (args is ["--test-import"]) { Import.Test(); BrowserImportChecks.Run(); return 0; }
        if (args is ["--check-browser-import"]) return CheckBrowserImport();
        if (args is ["--check-data" or "--check-quoted-data","create" or "reopen" or "verify",var token] && Guid.TryParseExact(token,"N",out var instance))
        {
            var testApp=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            testApp.Startup += async (_,_) => {
                var view=new Shell(false,instance);
                int code=await view.CheckData(args[1],args[0]=="--check-quoted-data");
                view.Close();
                testApp.Shutdown(code);
            };
            return testApp.Run();
        }
        if (args is ["--check-desktop-workflow"]) return CheckDesktopWorkflow();
        if (args is ["--check-desktop-window"]) return CheckDesktopWindow();
        if (args is ["--render-directory"]) return RenderDirectory();
        if (args is ["--render-onboarding"]) return RenderOnboarding();
        if (args is ["--check-directory"]) return RunDirectoryChecks();
        if (args is ["--render-preview"]) return RenderPreviews();
        if (args is ["--check-lifecycle-data","create" or "open" or "verify",var dataId] &&
            Guid.TryParseExact(dataId,"N",out var dataRun)) return RunSampleData(args[1],dataRun);
        if (args is ["--check-lifecycle","create" or "open" or "verify",var reviewId] &&
            Guid.TryParseExact(reviewId,"N",out var testRun)) return RunLifecycle(args[1],testRun);
        bool legacy = args is ["--check-ui","garden.synthetic.csv"];
        Guid? flow = null;
        if (args is ["--check-vault" or "--check-quoted", "create" or "reopen" or "verify", var id] && Guid.TryParseExact(id,"N",out var trial))
            flow=trial;
        else if (args.Length!=0 && !legacy) return 2;
        var app = new Application();
        var window = new Shell(legacy, flow, args.Length==0);
        if (legacy) window.ContentRendered += window.CheckOnce;
        if (flow!=null) window.StartVaultChecks(args[1],args[0]=="--check-quoted");
        return app.Run(window);
#endif
    }

    public Shell() : this(false,null) { }

    Shell(bool legacy, Guid? testId, bool interactive=false)
    {
        storage=new DemoStorage(testId);
        legacyCheck=legacy;
        InitializeComponent();
        interactiveSession=interactive && testId==null && !legacy;
        allowWindowsPrompt=interactiveSession;
        SetupPreferences(testId,interactive);
        ConnectManagement();
        Frame.SizeChanged += (_,e) => {
            if (e.WidthChanged) ArrangeShell(e.NewSize.Width);
        };
        using var identity = WindowsIdentity.GetCurrent();
        standard = !new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        target = new Garden(this, Login, Secret);
        GardenPage.Click += (_,_) => NavigateDemo(DemoSite.Garden);
        AtlasPage.Click += (_,_) => NavigateDemo(DemoSite.Atlas);
        StudioPage.Click += (_,_) => NavigateDemo(DemoSite.Studio);
        PreviewMouseDown += (_,_) => {
            if (Cards.IsVisible && !SuggestionSurface.IsMouseOver && !Login.IsMouseOver) HideCards();
        };
        ApplyTheme();
        Theme.SelectionChanged += (_,_) => {
            ApplyTheme();
            if (Theme.SelectedIndex>=0 && settings.Appearance!=Theme.SelectedIndex)
                SavePreference(settings with { Appearance=Theme.SelectedIndex });
        };
        SystemParameters.StaticPropertyChanged += OnSettings;
        SourceInitialized += (_,_) => {
            hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hwnd).AddHook(Message);
            registered = Session.Register(hwnd);
            if (interactiveSession) ProcessHardening.ProtectWindowFromCapture(hwnd);
            if (legacyCheck) Reload();
            else ClearVault(Ready ? "" : "无法确认本地非提权会话。");
        };
        Closed += (_,_) => {
            ClosePersonal();
            StopDesktopTest();
            sessionEpoch++;
            vault.Lock();
            SystemParameters.StaticPropertyChanged -= OnSettings;
            if (registered) Session.Release(hwnd);
        };
        Deactivated += (_,_) => { HideCards(); personal?.Conceal(); };
        PersonalEntry.Click += (_,_) => StartPersonal(null);
        Login.GotKeyboardFocus += (_,_) => ShowCards();
        Login.LostKeyboardFocus += (_,_) => HideCards();
        Login.TextChanged += (_,_) => { if (!filling) { Secret.Clear(); ShowCards(); } };
        Login.PreviewKeyDown += Navigate;
        AutomationProperties.SetHelpText(Login,"方向键选择账号，Enter 填入，Esc 收起。不会提交。");
        AutomationProperties.SetHelpText(Choose,"仅选择生成的合成 CSV，预览后确认导入。");
        Secret.IsVisibleChanged += (_,_) => HideCards();
        Secret.IsEnabledChanged += (_,_) => HideCards();
        Secret.PasswordChanged += (_,_) => { if (!filling) HideCards(); };
        Login.PreviewMouseLeftButtonUp += (_,_) => {
            if (Cards.Children.Count == 0 && Login.IsKeyboardFocused) ShowCards();
        };
        Lock.Click += (_,_) => ClearVault(disk==null ? "临时示例已清空。" : "已锁定。演示库保留在本机。");
        Reset.Click += (_,_) => Reload();
        Temporary.Click += (_,_) => Reload();
        Access.Click += async (_,_) => await RunStorage(Access.Tag as string ?? "");
        Chrome.Click += (_,_) => Pick("Chrome");
        Edge.Click += (_,_) => Pick("Edge");
        Backup.Click += async (_,_) => await BeginBackup("backup");
        Restore.Click += async (_,_) => await BeginBackup("restore");
        Recover.Click += async (_,_) => await RunStorage("restore");
        ApplyChange.Click += async (_,_) => {
            if (confirmAction is string command) await RunStorage(command);
        };
        DismissChange.Click += (_,_) => Preview([], "已取消，文件未更改。");
        Choose.Click += (_,_) => Pick();
        Cancel.Click += (_,_) => CancelReview();
        Confirm.Click += async (_,_) => await Commit();
        AutomationProperties.SetLiveSetting(Feedback, AutomationLiveSetting.Polite);
    }

    IntPtr Message(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == 0x02B1)
            ClearVault("会话发生变化，已锁定。");
        if (msg is 0x0015 or 0x031A or 0x001A) Dispatcher.InvokeAsync(ApplyTheme);
        return IntPtr.Zero;
    }

    void OnSettings(object? sender, PropertyChangedEventArgs e) => Dispatcher.InvokeAsync(ApplyTheme);
    void ApplyTheme()
    {
        bool contrast = SystemParameters.HighContrast;
        bool dark = Theme.SelectedIndex == 2;
        if (Theme.SelectedIndex <= 0 && !contrast)
        {
            try { dark = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0; }
            catch (Exception) { dark = SystemColors.WindowColor.R < 128; }
        }
        contrastMode = contrast || Theme.SelectedIndex == 3;
        string[] palette = Theme.SelectedIndex == 3
            ? ["000000","000000","FFFFFF","FFFFFF","FFFF00","FFFFFF","000000",
               "000000","FFFFFF","FFFFFF","FFFF00","000000","000000","FFFFFF","000000",
               "000000","1A1A1A","000000","FFFF00","000000","FFFFFF"]
            : dark ? ["111413","181C1B","EFF3F1","8E9B96","3DD1AE","36403D","0B1A16",
                      "212725","E6ECEA","8E9B96","3DD1AE","0B1A16","1A2E29","262D2B","232927",
                      "1E2322","262C2A","162C27","28574B","2B1718","5C2A2C"]
                   : ["F3F2EE","FFFFFF","141817","5E6663","0D6E59","D1D0C7","FFFFFF",
                      "EBEAE4","1A201E","5E6663","141F1C","F7F9F8","E6F2EE","E4E3DC","F0F2F0",
                      "F8F8F5","F0EFEA","E3F2ED","A7D3C7","FDF2F2","F5C6C6"];
        Brush[] system = [SystemColors.WindowBrush,SystemColors.WindowBrush,SystemColors.WindowTextBrush,
            SystemColors.WindowTextBrush,SystemColors.HighlightBrush,SystemColors.WindowTextBrush,SystemColors.HighlightTextBrush,
            SystemColors.WindowBrush,SystemColors.WindowTextBrush,SystemColors.WindowTextBrush,SystemColors.HighlightBrush,
            SystemColors.HighlightTextBrush,SystemColors.WindowBrush,SystemColors.WindowTextBrush,SystemColors.WindowBrush,
            SystemColors.WindowBrush,SystemColors.WindowBrush,SystemColors.WindowBrush,SystemColors.HighlightBrush,
            SystemColors.WindowBrush,SystemColors.WindowTextBrush];
        for (int i=0;i<Keys.Length;i++)
            Resources[Keys[i]] = contrast ? system[i] : new BrushConverter().ConvertFromString("#"+palette[i])!;
        // .NET 10 exposes ThemeMode in XAML. Only the runtime switch is experimental.
#pragma warning disable WPF0001
        var mode=contrast || Theme.SelectedIndex<=0 ? System.Windows.ThemeMode.System :
            dark || contrastMode ? System.Windows.ThemeMode.Dark : System.Windows.ThemeMode.Light;
        if (ThemeMode!=mode) ThemeMode=mode;
#pragma warning restore WPF0001
        Resources["Star"]=contrastMode ? Resources["Accent"] :
            new BrushConverter().ConvertFromString(dark ? "#F59E0B" : "#D97706")!;
        Resources["Danger"]=contrast ? SystemColors.HighlightBrush :
            new BrushConverter().ConvertFromString(dark ? "#F87171" : "#C53030")!;
        Resources["DangerText"]=contrast ? SystemColors.HighlightTextBrush :
            new BrushConverter().ConvertFromString(dark ? "#2A0B0B" : "#FFFFFF")!;
        ArrangeShell(Frame.ActualWidth > 0 ? Frame.ActualWidth : Width);
        if (managing && detail==null) RenderResults();
        if (Login.IsKeyboardFocused && Cards.Children.Count > 0) ShowCards();
    }

    bool Ready => registered && standard && Session.Unlocked();
    void ClearVault(string message)
    {
        sessionEpoch++;
        CloseTools();
        recent.Clear();
        returnToDirectory=false;
        disk=null;
        keyIndex=-1;
        KeyChoice.SelectedIndex=0;
        HelloChoice.IsChecked=settings.PreferHello;
        vault.Lock();
        favorites.Clear();
        CloseManager();
        SetSite(DemoSite.Garden);
        HideCards();
        Login.Clear();
        Secret.Clear();
        Login.IsEnabled = Secret.IsEnabled = Choose.IsEnabled = Lock.IsEnabled = false;
        Preview([], message);
        Feedback.Text = "已锁定";
    }

    void Reload()
    {
        if (!Ready) { ClearVault("无法确认本地非提权会话，已停用。"); return; }
        ClearVault("");
        lastInteraction=Environment.TickCount64;
        vault.Start(new Account(target.Origin,"demo-jade","SYNTHETIC-garden"));
        Login.IsEnabled = Secret.IsEnabled = Choose.IsEnabled = Lock.IsEnabled = true;
        Preview([], SampleNotice);
        Feedback.Text = LoginHint;
    }

    const string PickerTitle = "Entryleaf · 仅选择生成的合成 CSV";
    bool checkingPicker;
    string? expectedSample;
    void Pick(string? source=null)
    {
        if (locked || busy || HasReview || detail!=null || (source==null)!=(disk==null) || !Ready || !Session.Foreground(this)) return;
        CloseManager();
        int epoch=sessionEpoch;
        Preview([], "已取消，列表未更改。");
        try
        {
            var root=Path.GetFullPath(@"..\..\..\..", AppContext.BaseDirectory);
            var samples=Path.Combine(root,"samples");
            string filter=source switch {
                "Chrome"=>"Chrome 合成 CSV|chrome.demo.csv;chrome.batch.csv",
                "Edge"=>"Edge 合成 CSV|edge.demo.csv;edge.batch.csv",
                _=>"Synthetic CSV|*.synthetic.csv"
            };
            var picker = new OpenFileDialog {Title=PickerTitle,Filter=filter,
                AddToRecent=false, DereferenceLinks=false,
                InitialDirectory=source!=null && Directory.Exists(samples) ? samples :
                    File.Exists(Path.Combine(root,"Entryleaf.csproj")) ? root : Environment.CurrentDirectory};
            if (picker.ShowDialog(this) != true || epoch!=sessionEpoch || locked || !Ready || !Session.Foreground(this)) return;
            if (checkingPicker && !string.Equals(expectedSample,picker.FileName,StringComparison.OrdinalIgnoreCase)) return;
            Stage(picker.FileName,source);
        }
        catch (Exception) { Preview([], "导入失败。请核对来源、样本文件名和合成内容。"); }
    }
    void Stage(string path,string? source=null)
    {
        Preview([], "预览已清空。");
        if (locked || busy || (source==null)!=(disk==null)) throw new InvalidDataException();
        if (source==null && !path.EndsWith(".synthetic.csv",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
        if (source==null)
        {
            var single=Import.Preview(path,accounts);
            if (single.Added.Length + accounts.Length > 10000 ||
                single.Added.Any(a=>a.Origin!=DemoSites.Origin(DemoSite.Garden))) throw new InvalidDataException();
            _=DemoStorage.Encode(single.Added);
            Preview(single.Added,$"新增 {single.Added.Length}，重复 {single.Conflicts}，缺账号 {single.Missing}。");
            return;
        }
        var rows=new System.Collections.Generic.List<PreviewItem>();
        var result=Import.BrowserPreview(path,accounts,source,
            (item,skip,change) => rows.Add(new PreviewItem(item,skip,change)));
        _=DemoStorage.Encode([..accounts,..result.Added]);
        bool isBatch=path.EndsWith(".batch.csv",StringComparison.Ordinal);
        if ((isBatch && result.Added.Length>0) || result.Changed>0)
        {
            if ((isBatch && rows.Count!=6) || rows.Count!=result.Added.Length+result.Conflicts)
                throw new InvalidDataException();
            // Multiple identical copies in a single-file sample share a decision.
            if (!isBatch) rows=rows.DistinctBy(x=>(x.Item.Origin,x.Item.Username)).ToList();
            HideCards();
            Login.Clear();
            Secret.Clear();
            Preview(result.Added,$"{source} · 将新增 {result.Added.Length} 个账号",
                new BatchReview(source,rows.ToArray(),rows.Count(x=>x.Skip),rows.Count(x=>x.Changed)));
        }
        else
        {
            Preview(result.Added,$"{source} 新增 {result.Added.Length}，跳过重复 {result.Conflicts}。");
        }
    }
    string EmptyVaultHint => pending.Length==0
        ? "导入示例账号后，点击账号框查看建议。"
        : "确认导入后，点击账号框查看建议。";

    void Preview(Account[] rows,string message,BatchReview? batch=null)
    {
        reviewedBackup=null;
        confirmAction=null;
        batchReview=batch;
        pending = rows;
        if (!locked && accounts.Length==0) Feedback.Text=LoginHint;
        RefreshReviewActions();
        CompactSummary.Text = Summary.Text = locked ? (storage.Exists ? "演示库已锁定" : "本地演示库尚未创建") : $"{accounts.Length} 个演示账号";
        ArrangeShell(Frame.ActualWidth > 0 ? Frame.ActualWidth : Width);
        Status.Text = message;
        SyncControls();
    }
    async System.Threading.Tasks.Task Commit()
    {
        if (busy || managing || !HasReview || CheckIdle(Environment.TickCount64)) return;
        if (locked || !Ready || !Session.Foreground(this)) { Preview([], "无法确认，已取消。"); return; }
        HideCards();
        if (pending.Length==0 && Replacements==0)
        {
            if (batchReview?.ThenEdge==true)
            {
                Preview([],"保留现有账号。");
                ReviewSamples(2);
            }
            return;
        }
        if (disk!=null) { await RunStorage(Replacements>0 ? "merge" : "save"); return; }
        vault.Append(pending);
        Preview([], "已导入，未覆盖原有账号。");
    }
}
