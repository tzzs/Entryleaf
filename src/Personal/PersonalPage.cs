using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Product = Entryleaf.WindowsBrowserSources.Product;

namespace Entryleaf;

public partial class Shell
{
    PersonalPage? personal;
    string cleanupWarning = "";

    void StartPersonal(Product? source)
    {
        if (!interactiveSession || busy || personal != null || !Ready || !IsActive ||
            !Session.Foreground(this) || CheckIdle(Environment.TickCount64)) return;
        // Close all demo state before requesting a personal passphrase.
        ClearVault("");
        int epoch = sessionEpoch;
        bool Foreground() => epoch == sessionEpoch && Ready && IsActive && Session.Foreground(this);
        try
        {
            MountPersonal(new PersonalPage(this, PersonalVault.DefaultDirectory, Foreground, OpenBrowser, PickExport, ProcessHardening.CopyProtectedText), source);
        }
        catch (Exception) { ClearVault("无法打开个人库目录，请检查本机存储权限。"); }
    }

    void NotifyReceived()
    {
        if (interactiveSession && hwnd != IntPtr.Zero) Session.FlashTaskbar(hwnd);
    }

    void MountPersonal(PersonalPage page, Product? source)
    {
        lastInteraction = Environment.TickCount64;
        personal = page;
        if (hwnd != IntPtr.Zero) ProcessHardening.ProtectWindowFromCapture(hwnd);
        MountTools("个人密码库", body => page.Begin(body, source));
    }

    void ClosePersonal()
    {
        var page = personal;
        personal = null;
        page?.Dispose();
        if (cleanupWarning.Length > 0) GateMessage.Text = cleanupWarning;
    }

    static void OpenBrowser(Product browser, string path)
    {
        // Only copy the destination, never a secret, and exclude from clipboard history/monitors.
        ProcessHardening.CopyProtectedText(path);
        var settings = WindowsBrowserSources.SettingsPage(browser) ?? throw new FileNotFoundException();
        using var process = Process.Start(settings) ?? throw new IOException();
    }

    string? PickExport()
    {
        var dialog = new OpenFileDialog {
            Title = "选择自己从浏览器导出的密码 CSV", Filter = "浏览器密码 CSV|*.csv",
            AddToRecent = false, DereferenceLinks = false, CheckFileExists = true, Multiselect = false
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    // Keep the personal workflow inside the existing tool surface. The isolated UI checks
    // supply an empty test directory and replace external interactions with fixtures.
    sealed partial class PersonalPage(Shell owner, string directory, Func<bool> foreground,
        Action<Product, string> launch, Func<string?> pick, Action<string> copy) : IDisposable
    {
        readonly StackPanel content = new();
        readonly DispatcherTimer poll = new() { Interval = TimeSpan.FromMilliseconds(400) };
        readonly DispatcherTimer reveal = new() { Interval = TimeSpan.FromSeconds(15) };
        PersonalVault? store;
        BrowserTransfer? transfer;
        Action? hide;
        bool working;
        TextBlock status = null!;

        bool Current => owner.personal == this && owner.ToolsOpen && !owner.CheckIdle(Environment.TickCount64);
        bool Active => Current && foreground();

        internal void Begin(Panel body, Product? source)
        {
            body.Children.Add(content);
            reveal.Tick += (_, _) => Conceal();
            poll.Tick += (_, _) => Receive();
            Gate(source, !PersonalVault.Exists(directory));
        }

        internal void Conceal()
        {
            reveal.Stop();
            hide?.Invoke();
            hide = null;
        }

        void StopTransfer()
        {
            poll.Stop();
            transfer?.Dispose();
            if (transfer?.CleanupFailed == true)
                owner.cleanupWarning = "临时文件可能仍在 %LOCALAPPDATA%\\Entryleaf 的 transfer- 子目录中，请检查并删除导出的明文 CSV。";
            transfer = null;
        }

        public void Dispose()
        {
            Reset();
            store?.Dispose();
            store = null;
        }

        void Reset()
        {
            StopTransfer();
            pendingReview = null;
            Conceal();
            foreach (var field in Elements<PasswordBox>(content)) field.Clear();
            content.Children.Clear();
        }

        void ShowPage(string title, string help)
        {
            Reset();
            ToolHeading(content, title);
            if (help.Length > 0) content.Children.Add(ToolText(help, 14, false, "Muted"));
            status = ToolText("", 14);
            status.Visibility = Visibility.Collapsed;
            status.Margin = new Thickness(0, 9, 0, 0);
            AutomationProperties.SetAutomationId(status, "PersonalStatus");
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            content.Children.Add(status);
            if (owner.cleanupWarning.Length > 0) content.Children.Add(ToolText(owner.cleanupWarning, 13, false, "Danger"));
            content.BringIntoView(new Rect(0, 0, 1, 1));
        }

        void Message(string text, bool error = false)
        {
            status.Visibility = Show(text.Length > 0);
            status.Text = text;
            status.SetResourceReference(TextBlock.ForegroundProperty, error ? "Danger" : "Ink");
            if (error) status.BringIntoView();
        }

        Button ActionButton(string text, string id, Action click, bool primary = false)
        {
            var button = owner.ToolAction(text, id, () => { if (!working && Active) click(); }, primary);
            button.Margin = new Thickness(0, 12, 8, 0);
            return button;
        }

        void Gate(Product? source, bool create)
        {
            string title = create ? "创建个人库" : "解锁个人库";
            ShowPage(source.HasValue ? $"从 {source} 导入 · {title}" : title, create
                ? "请设置 12–256 个字符的独立主密码。仅当前 Windows 账户可在本机打开。忘记主密码或失去该账户将无法恢复。"
                : "输入本机个人库的主密码。演示库的测试口令不能用于解锁个人库。");
            if (create) content.Children.Add(ToolBanner("开发版尚未通过独立安全审计，也没有备份恢复功能。建议仅用测试账号。", "Danger", "DangerSoft", "DangerBorder"));
            var form = new StackPanel();
            var formCard = new Border {
                Child = form, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1),
                Padding = new Thickness(20, 18, 20, 20), Margin = new Thickness(0, 14, 0, 0)
            };
            formCard.SetResourceReference(Border.BackgroundProperty, "Card");
            formCard.SetResourceReference(Border.BorderBrushProperty, "SoftEdge");
            content.Children.Add(formCard);
            PasswordBox Field(string label, string id)
            {
                var caption = ToolText(label, 12.5, true, "Muted");
                caption.Margin = new Thickness(1, form.Children.Count == 0 ? 0 : 14, 0, 7);
                form.Children.Add(caption);
                var field = new PasswordBox { MaxLength = 256, Style = (Style)owner.FindResource("Field"),
                    Tag = owner.FindResource("LockGlyph") };
                AutomationProperties.SetName(field, label);
                AutomationProperties.SetAutomationId(field, id);
                form.Children.Add(field);
                return field;
            }
            var master = Field("主密码", "PersonalMaster");
            var repeat = create ? Field("再次输入主密码", "RepeatMaster") : null;
            var button = ActionButton(title, "OpenPersonal", Open, true);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.Margin = new Thickness(0, 18, 0, 0);
            form.Children.Add(button);
            form.PreviewKeyDown += (_, e) => {
                if (e.Key != Key.Enter || e.OriginalSource is not PasswordBox || working || !Active) return;
                e.Handled = true;
                if (repeat != null && master.IsKeyboardFocused) repeat.Focus();
                else Open();
            };
            async void Open()
            {
                using var first = master.SecurePassword;
                if (first.Length < 12) { Message("主密码至少需要 12 个字符。", true); if (owner.IsActive) master.Focus(); return; }
                byte[] key = PasswordBytes(first);
                PersonalVault? opened = null;
                try
                {
                    if (repeat != null)
                    {
                        using var second = repeat.SecurePassword;
                        var confirmation = PasswordBytes(second);
                        bool matches = CryptographicOperations.FixedTimeEquals(key, confirmation);
                        CryptographicOperations.ZeroMemory(confirmation);
                        if (!matches) { repeat.Clear(); Message("两次输入不一致，请重新确认。", true); if (owner.IsActive) repeat.Focus(); return; }
                    }
                    working = true;
                    form.IsEnabled = false;
                    master.Clear();
                    repeat?.Clear();
                    Message(create ? "正在创建个人库…" : "正在解锁…");
                    opened = await Task.Run(() => PersonalVault.Open(directory, key, create));
                    if (!Current) return;
                    if (!foreground()) { owner.ClearVault("窗口已切换，请重新打开个人库。"); return; }
                    store = opened;
                    opened = null;
                    if (source.HasValue) Offer(source.Value);
                    else Home();
                }
                catch (Exception)
                {
                    if (Current) Message(create ? "无法创建个人库，请返回并检查文件或存储权限。" : "无法解锁。请核对主密码、Windows 账户和库文件。", true);
                }
                finally
                {
                    opened?.Dispose();
                    CryptographicOperations.ZeroMemory(key);
                    working = false;
                    form.IsEnabled = true;
                }
            }
        }

        static byte[] PasswordBytes(System.Security.SecureString password)
        {
            char[] characters = new char[password.Length];
            var ptr = Marshal.SecureStringToGlobalAllocUnicode(password);
            try
            {
                Marshal.Copy(ptr, characters, 0, characters.Length);
                return Encoding.UTF8.GetBytes(characters);
            }
            finally { Array.Clear(characters); Marshal.ZeroFreeGlobalAllocUnicode(ptr); }
        }

        // Only create controls for the current page, even for a 10,000-row export.
        Action Pages(Panel parent, int count, Action<Panel, int> render)
        {
            const int size = 20;
            int currentFirst = 0;
            var page = new StackPanel();
            parent.Children.Add(page);
            void Draw(int first)
            {
                currentFirst = first;
                Conceal();
                page.Children.Clear();
                int end = Math.Min(first + size, count);
                if (count > size)
                {
                    var controls = new WrapPanel();
                    var prev = ActionButton("上一页", "PreviousPersonal", () => Draw(first - size));
                    var next = ActionButton("下一页", "NextPersonal", () => Draw(first + size));
                    prev.IsEnabled = first > 0;
                    next.IsEnabled = end < count;
                    controls.Children.Add(prev);
                    controls.Children.Add(next);
                    controls.Children.Add(ToolText($"{first + 1}–{end} / {count}", 13));
                    page.Children.Add(controls);
                }
                for (int i = first; i < end; i++) render(page, i);
            }
            Draw(0);
            return () => Draw(currentFirst);
        }
    }
}
