using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Entryleaf;

public partial class Shell
{
    bool ToolsOpen => ToolPanel?.Visibility == Visibility.Visible;
    UIElement? toolReturnFocus;

    void CloseTools()
    {
        StopDesktopTest();
        if (!ToolsOpen) return;
        ToolPanel.Visibility = Visibility.Collapsed;
        ToolPanel.Content = null;
        preferenceWarning = null;
        Viewport.Visibility = Visibility.Visible;
        Viewport.IsEnabled = true;
        var previous = toolReturnFocus;
        toolReturnFocus = null;
        if (previous is { IsVisible: true, IsEnabled: true } && previous != Login &&
            previous != Secret && IsActive && Session.Foreground(this))
            previous.Focus();
    }

    void OpenTools(string page)
    {
        if (ToolsOpen || busy || HasReview || confirmAction != null || detail != null) return;
        string title = page switch {
            "settings" => "设置", "import" => "导入账号", "backup" => "备份与恢复",
            "add" => "新增账号", _ => ""
        };
        if (title.Length == 0) return;
        MountTools(title, body => {
            if (page is "settings" or "import") AddPreferenceNotice(body);
            if (page == "settings") ShowAppearance(body);
            else if (page == "add" && browsing) ShowExampleAdd(body);
            else if (disk == null || locked)
            {
                AddToolRow(body, "需要本地演示库", "退出目录预览后，创建或解锁演示库。预览账号不会写入密码库。",
                    ToolAction("返回入口", "LeaveExamples", () => {
                        CloseTools();
                        ClearVault("请创建或解锁本地演示库。");
                    }));
            }
            else if (page == "import") ShowSources(body);
            else if (page == "backup") ShowBackup(body);
            else ShowSampleAdd(body);
        });
    }

    void MountTools(string title, Action<StackPanel> populate)
    {
        toolReturnFocus = Keyboard.FocusedElement as UIElement;
        HideCards();

        var body = new StackPanel { MaxWidth = 704, Margin = new Thickness(22, 20, 22, 28) };
        var back = ToolAction("←   返回", "CloseTools", CloseTools);
        back.HorizontalAlignment = HorizontalAlignment.Left;
        back.BorderThickness = new Thickness(0);
        back.Padding = new Thickness(0, 2, 8, 2);
        AutomationProperties.SetAcceleratorKey(back, "Esc");
        body.Children.Add(back);
        var header = ToolText(title, 22, true);
        header.Margin = new Thickness(0, 13, 0, 5);
        body.Children.Add(header);

        populate(body);

        var scroll = new ScrollViewer {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, Content = body
        };
        KeyboardNavigation.SetTabNavigation(scroll, KeyboardNavigationMode.Cycle);
        scroll.PreviewKeyDown += (_, e) => {
            if (e.Key != Key.Escape || e.OriginalSource is ComboBox { IsDropDownOpen: true }) return;
            e.Handled = true;
            CloseTools();
        };
        ToolPanel.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        ToolPanel.VerticalContentAlignment = VerticalAlignment.Stretch;
        // The Fluent ScrollViewer template does not paint its background in all themes.
        var pageSurface = new Border { Child = scroll };
        pageSurface.SetResourceReference(Border.BackgroundProperty, "Canvas");
        ToolPanel.Content = pageSurface;
        AutomationProperties.SetName(ToolPanel, title);
        Viewport.IsEnabled = false;
        Viewport.Visibility = Visibility.Hidden;
        ToolPanel.Visibility = Visibility.Visible;
        if (IsActive && Session.Foreground(this)) back.Focus();
    }

    static TextBlock ToolText(string text, int size = 14, bool strong = false, string tone = "Ink")
    {
        var line = new TextBlock {
            Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
            FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center
        };
        line.SetResourceReference(TextBlock.ForegroundProperty, tone);
        return line;
    }

    Button ToolAction(string text, string id, Action click, bool primary = false)
    {
        var button = new Button { Content = text, MinHeight = 34, Padding = new Thickness(14, 5, 14, 5) };
        if (primary) button.SetResourceReference(StyleProperty, "Primary");
        else button.SetResourceReference(BorderBrushProperty, "Edge");
        AutomationProperties.SetName(button, text);
        AutomationProperties.SetAutomationId(button, id);
        button.Click += (_, _) => {
            if (ToolsOpen && button.IsVisible && button.IsEnabled && !busy &&
                !CheckIdle(Environment.TickCount64)) click();
        };
        return button;
    }

    static void ToolHeading(Panel body, string text)
    {
        var h = ToolText(text, 16, true);
        h.Margin = new Thickness(0, 24, 0, 6);
        body.Children.Add(h);
    }

    static void AddToolRow(Panel body, string title, string hint, FrameworkElement action)
    {
        var line = new DockPanel();
        action.VerticalAlignment = VerticalAlignment.Center;
        action.Margin = new Thickness(14, 0, 0, 0);
        DockPanel.SetDock(action, Dock.Right);
        line.Children.Add(action);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(ToolText(title));
        if (hint.Length > 0)
        {
            var help = ToolText(hint, 13, false, "Muted");
            help.Margin = new Thickness(0, 4, 0, 0);
            labels.Children.Add(help);
        }
        line.Children.Add(labels);
        var box = new Border {
            Child = line, BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 13, 0, 13)
        };
        box.SetResourceReference(BorderBrushProperty, "SoftEdge");
        body.Children.Add(box);
    }

    // Tiny previews are drawings only, with no connection to accounts or search results.
    static Viewbox ThemeSketch(int mode)
    {
        var panel = new Canvas { Width = 192, Height = 86 };
        void Block(int x, int y, int w, int h, byte color)
        {
            var mark = new Border {
                Width = w, Height = h, Background = new SolidColorBrush(Color.FromRgb(color, color, color))
            };
            Canvas.SetLeft(mark, x);
            Canvas.SetTop(mark, y);
            panel.Children.Add(mark);
        }
        bool dark = mode == 2;
        Block(0, 0, 192, 86, dark ? (byte)28 : (byte)255);
        if (mode == 0) Block(96, 0, 96, 86, 28);
        Block(0, 0, 44, 86, dark ? (byte)18 : (byte)242);
        Block(7, 8, 29, 5, dark ? (byte)216 : (byte)62);
        Block(53, 8, 37, 5, dark ? (byte)216 : (byte)62);
        Block(161, 7, 22, 8, mode == 1 ? (byte)62 : (byte)216);
        for (int i = 0; i < 5; i++)
        {
            int y = 25 + i * 12;
            byte ink = dark ? (byte)135 : (byte)185;
            Block(7, y, 21, 3, ink);
            Block(53, y - 1, 5, 5, ink);
            Block(64, y, 24, 3, ink);
            Block(133, y, 25, 3, mode == 1 ? (byte)185 : (byte)135);
        }
        return new Viewbox { Child = panel, Stretch = Stretch.Uniform, MaxHeight = 86, IsHitTestVisible = false };
    }

    void ShowAppearance(Panel body)
    {
        ToolHeading(body, "外观");
        var tiles = new UniformGrid { Columns = 3, Margin = new Thickness(-4, 6, -4, 8) };
        string[] labels = ["跟随系统", "浅色", "深色"];
        var buttons = new Button[4];
        var contrast = buttons[3] = ToolAction("高对比", "Appearance3", () => Set(3));
        for (int i = 0; i < labels.Length; i++)
        {
            int option = i;
            var b = ToolAction(labels[i], "Appearance" + i, () => Set(option));
            buttons[i] = b;
            var content = new StackPanel();
            content.Children.Add(ThemeSketch(i));
            var caption = ToolText(labels[i], 13);
            caption.HorizontalAlignment = HorizontalAlignment.Center;
            caption.Margin = new Thickness(0, 6, 0, 0);
            content.Children.Add(caption);
            b.Content = content;
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Padding = new Thickness(7, 9, 7, 8);
            b.Margin = new Thickness(4, 0, 4, 0);
            tiles.Children.Add(b);
        }
        body.Children.Add(tiles);
        AddToolRow(body, "主窗口和登录建议使用同一外观", "跟随系统时响应 Windows 的应用主题。", contrast);
        Set(Theme.SelectedIndex);
        void Set(int index)
        {
            if (index is < 0 or > 3) return;
            if (Theme.SelectedIndex != index) Theme.SelectedIndex = index;
            for (int i = 0; i < buttons.Length; i++)
            {
                var target = buttons[i];
                target.SetResourceReference(BorderBrushProperty, i == index ? "Accent" : "Edge");
                target.SetResourceReference(BackgroundProperty, i == index ? "Soft" : "Panel");
                target.BorderThickness = new Thickness(i == index ? 2 : 1);
                AutomationProperties.SetItemStatus(target, i == index ? "已选中" : "未选中");
            }
        }

        ToolHeading(body, "登录建议");
        CheckBox Setting(string label, string hint, string id, bool value, Action<bool> change)
        {
            var check = new CheckBox { IsChecked = value, Content = "开启" };
            check.SetResourceReference(ForegroundProperty, "Ink");
            AutomationProperties.SetName(check, label);
            AutomationProperties.SetAutomationId(check, id);
            void Changed(object sender, RoutedEventArgs e)
            {
                if (ToolsOpen && check.IsVisible) change(check.IsChecked == true);
            }
            check.Checked += Changed;
            check.Unchecked += Changed;
            AddToolRow(body, label, hint, check);
            return check;
        }
        var show = Setting("聚焦账号框时显示建议", "内置演示与主动开启的桌面测试共用此开关。", "ShowSuggestions",
            suggestionsEnabled, enabled => SavePreference(settings with { Suggestions = enabled }));
        var first = Setting("常用账号优先", "只调整匹配结果的顺序。", "FavoriteSuggestions",
            prioritizeFavorites, enabled => SavePreference(settings with { StarsFirst = enabled }));
        first.IsEnabled = suggestionsEnabled;
        show.Checked += (_, _) => first.IsEnabled = suggestionsEnabled;
        show.Unchecked += (_, _) => { first.IsEnabled = suggestionsEnabled; StopDesktopTest(); };
        DesktopOptions(body);
        ToolHeading(body, "启动与锁定");
        Setting("解锁后打开账号目录", "关闭后进入登录演示。", "OpenDirectory",
            settings.OpenDirectory, on => SavePreference(settings with { OpenDirectory = on }));
        Setting("默认勾选 Windows Hello", "仅验证本机用户。演示库仍使用公开测试口令。", "PreferHello",
            settings.PreferHello, on => SavePreference(settings with { PreferHello = on }));
        int[] mins = [1,5,15,30];
        var duration = OptionList("闲置后自动锁定","IdleMinutes",mins.Select(i => i+" 分钟").ToArray(),
            Array.IndexOf(mins,settings.IdleMinutes), i => SavePreference(settings with { IdleMinutes=mins[i] }));
        AddToolRow(body, "闲置后自动锁定", "仅计入 Entryleaf 窗口中的操作。", duration);
        Setting("最小化时锁定", "关闭当前预览并清空未提交的内容。", "MinimizeLock",
            settings.MinimizeLock, on => SavePreference(settings with { MinimizeLock = on }));
        AddToolRow(body, "系统会话变更时锁定", "", ToolText("始终开启", 13, false, "Muted"));
    }

    // Capture a revision and session when constructing the page, not a copy of any credentials.
    VaultContext GuardTools() => new(sessionEpoch, disk);
    sealed record VaultContext(int Epoch, DemoStorage.State? Snapshot);

    bool LeaveForVault(VaultContext guard)
    {
        if (!ToolsOpen || guard.Epoch != sessionEpoch || guard.Snapshot == null ||
            guard.Snapshot != disk || detail != null || !ManagementReady()) return false;
        returnToDirectory=managing;
        CloseTools();
        CloseManager();
        return true;
    }

    void ShowSources(Panel body)
    {
        var guard = GuardTools();
        BrowserAvailability(body);
        ToolHeading(body, "内置合成数据");
        foreach (var (title,mode,hint) in new[] {
            ("Chrome 样本",1,"6 个账号  ·  3 个网站"),
            ("Edge 样本",2,"6 个账号  ·  3 个网站"),
            ("两组合成样本",3,"按顺序预览，逐条处理密码冲突。")
        })
        {
            var start = ToolAction("预览", "Source"+mode, () => {
                if (LeaveForVault(guard)) ReviewSamples(mode);
            },mode==3);
            AutomationProperties.SetName(start, "预览"+title);
            AddToolRow(body,title,hint,start);
        }
        ReviewSetting(body);
        ToolHeading(body, "项目样本文件");
        foreach (var browser in new[] { "Chrome", "Edge" })
        {
            var pick = ToolAction("选择文件", "Pick" + browser, () => {
                if (!LeaveForVault(guard)) return;
                Pick(browser);
                if (!locked && !HasReview && returnToDirectory) FinishReview(Status.Text);
            });
            AutomationProperties.SetName(pick, $"选择 {browser} 合成 CSV");
            string prefix = browser.ToLowerInvariant();
            AddToolRow(body, browser == "Edge" ? "Microsoft Edge" : "Google Chrome",
                $"{prefix}.demo.csv  ·  {prefix}.batch.csv", pick);
        }
        var note = ToolText("以上入口仅接受指定的项目样本。请勿选择个人文件。", 13);
        var banner = new Border { CornerRadius = new CornerRadius(6), Child = note,
            Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(12, 11, 12, 11) };
        banner.SetResourceReference(Border.BackgroundProperty, "Soft");
        body.Children.Add(banner);
    }

    void ShowBackup(Panel body)
    {
        var guard = GuardTools();
        bool exists = storage.HasBackup;
        ToolHeading(body, "本地演示库");
        async void Begin(string command)
        {
            if (guard.Epoch != sessionEpoch || guard.Snapshot != disk || !ManagementReady()) return;
            CloseTools();
            await BeginBackup(command);
        }
        var create = ToolAction(exists ? "替换备份…" : "创建备份", "CreateBackup", () => Begin("backup"), true);
        AddToolRow(body, "demo.kdbx", $"{accounts.Length} 个账号", create);
        var restore = ToolAction("核验与恢复…", "ReviewRestore", () => Begin("restore"));
        restore.IsEnabled = exists;
        AddToolRow(body, "backup.kdbx", exists ? "先核验备份并比较差异，确认后才会替换。" : "尚未创建备份。", restore);
        var hint = ToolText("仅保留一份本地备份。恢复会替换当前内容，包括备份后的新增、修改与删除。", 13, false, "Muted");
        hint.Margin = new Thickness(0, 18, 0, 0);
        body.Children.Add(hint);
    }

    void ShowSampleAdd(Panel body)
    {
        var guard = GuardTools();
        ToolHeading(body, "选择演示账号");
        body.Children.Add(ToolText("只可添加预设的合成账号，确认前不会写入本地库。", 13, false, "Muted"));
        foreach (int index in new[] { 0, 1, 2, 8, 9, 10, 11, 12, 13 })
        {
            var item = DemoStorage.Sample(index);
            bool duplicate = accounts.Any(x => x.Origin == item.Origin && x.Username == item.Username);
            string label = $"{DemoSites.FromOrigin(item.Origin)}   {DemoSites.Mask(item)}";
            var add = ToolAction(duplicate ? "已存在" : "选择", "AddSample" + index, () => {
                if (!LeaveForVault(guard)) return;
                var chosen = DemoStorage.Sample(index);
                HideCards();
                Login.Clear();
                Secret.Clear();
                Preview([chosen], $"将新增 {DemoSites.FromOrigin(chosen.Origin)} · {DemoSites.Mask(chosen)}，请确认。");
            });
            add.IsEnabled = !duplicate;
            AutomationProperties.SetName(add, (duplicate ? "已存在 " : "选择 ") + label);
            AddToolRow(body, label, item.Origin[8..], add);
        }
    }

    void ShowExampleAdd(Panel body)
    {
        ToolHeading(body, "添加到示例目录");
        body.Children.Add(ToolText("仅增加无密码的展示记录。退出预览后清空，不会写入本地库。", 13, false, "Muted"));
        ShowcaseEntry[] choices = [
            new("Pacific", "pacific.example", "demo-fern-pacific-74", "fe••74", "", false),
            new("Juniper", "juniper.example", "demo-iris-juniper-52", "ir••52", "", false),
            new("Garden", "garden.example", "demo-pine-garden-29", "pi••29", "", false)
        ];
        foreach (var row in choices)
        {
            bool present = examples!.Any(x => IdentityKey(x) == IdentityKey(row));
            var add = ToolAction(present ? "已添加" : "添加", "AddDisplay" + row.Site, () => {
                if (examples == null || !locked || disk != null || !managing ||
                    !Ready || !Session.Foreground(this) ||
                    examples.Any(x => IdentityKey(x) == IdentityKey(row))) return;
                examples = [.. examples, row];
                CloseTools();
                AllTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Search.Text = row.Alias;
                Search.Focus();
                Search.SelectAll();
            });
            add.IsEnabled = !present;
            AutomationProperties.SetName(add, $"添加示例 {row.Site} {row.Masked}");
            AddToolRow(body, row.Site + "   " + row.Masked, row.Domain, add);
        }
    }
}
