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
    const string PendingExport = @"接收目录可能仍有明文。请关闭导出窗口，检查 %LOCALAPPDATA%\Entryleaf\transfer-*，再重新打开个人库重试清理。";

    void RecoverTransfers()
    {
        if (!interactiveSession || !Ready) return;
        try { CheckTransfers(PersonalVault.DefaultDirectory); }
        catch (Exception) { cleanupWarning = PendingExport; }
        SyncGateMessage();
    }

    void CheckTransfers(string directory)
    {
        cleanupWarning = BrowserTransfer.Recover(directory, interactiveSession ? TransferClipboard.Recover : null)
            ? "" : PendingExport;
    }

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
            var clipboard = new TransferClipboard();
            MountPersonal(new PersonalPage(this, PersonalVault.DefaultDirectory, Foreground, OpenBrowser,
                PickExport, clipboard.Copy, clipboard.Clear, PickBackup), source);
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
        if (page != null) SyncGateMessage();
    }

    static void OpenBrowser(Product browser)
    {
        if (!WindowsBrowserSources.WithSettingsPage(browser, settings => {
            using var process = Process.Start(settings) ?? throw new IOException();
        })) throw new FileNotFoundException();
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
        Action<Product> launch, Func<string?> pick, Action<string> copy, Action clearCopy,
        Func<bool, string?> pickBackup) : IDisposable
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
            owner.CheckTransfers(directory);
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
                owner.cleanupWarning = PendingExport;
            transfer = null;
            clearCopy();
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
            pendingCompletion = null;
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

        PasswordBox PasswordField(Panel form, string label, string id)
        {
            var caption = ToolText(label, 12.5, true, "Muted");
            caption.Margin = new Thickness(1, form.Children.Count == 0 ? 0 : 14, 0, 7);
            form.Children.Add(caption);
            var field = new PasswordBox { MaxLength = 257, Style = (Style)owner.FindResource("Field"),
                Tag = owner.FindResource("LockGlyph") };
            AutomationProperties.SetName(field, label);
            AutomationProperties.SetAutomationId(field, id);
            form.Children.Add(field);
            return field;
        }

        void Gate(Product? source, bool create, string? backup = null)
        {
            string title = backup != null ? "从备份新建个人库" : create ? "创建个人库" : "解锁个人库";
            ShowPage(source.HasValue ? $"从 {source} 导入 · {title}" : title, backup != null
                ? "输入原备份口令，再设置一个不同的本机主密码。恢复会创建新库，不会覆盖已有个人库。"
                : create
                ? "请设置 12–256 个字符的独立主密码。仅当前 Windows 账户可在本机打开。请另存加密备份，防止丢失账户后无法恢复。"
                : "输入本机个人库的主密码。演示库的测试口令不能用于解锁个人库。");
            content.Children.Add(ToolBanner("开发版尚未通过独立安全审计和真实环境验收。请仅使用测试账号。", "Danger", "DangerSoft", "DangerBorder"));
            var form = new StackPanel();
            var formCard = new Border {
                Child = form, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1),
                Padding = new Thickness(20, 18, 20, 20), Margin = new Thickness(0, 14, 0, 0)
            };
            formCard.SetResourceReference(Border.BackgroundProperty, "Card");
            formCard.SetResourceReference(Border.BorderBrushProperty, "SoftEdge");
            content.Children.Add(formCard);
            var recovery = backup != null ? PasswordField(form, "备份口令", "RecoveryKey") : null;
            var master = PasswordField(form, backup == null ? "主密码" : "新主密码", "PersonalMaster");
            var repeat = create ? PasswordField(form, "再次输入主密码", "RepeatMaster") : null;
            var button = ActionButton(title, "OpenPersonal", Open, true);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.Margin = new Thickness(0, 18, 0, 0);
            form.Children.Add(button);
            if (create && backup == null)
                form.Children.Add(ActionButton("从加密备份恢复…", "RestorePersonal", () => {
                    try
                    {
                        var file = pickBackup(false);
                        if (file != null && Active) Gate(null, true, file);
                    }
                    catch (Exception) { if (Current) Message("无法选择备份文件。", true); }
                }));
            if (backup != null)
                form.Children.Add(ActionButton("取消恢复", "CancelRestore", () => Gate(null, true)));
            form.PreviewKeyDown += (_, e) => {
                if (e.Key != Key.Enter || e.OriginalSource is not PasswordBox || working || !Active) return;
                e.Handled = true;
                if (recovery?.IsKeyboardFocused == true) master.Focus();
                else if (repeat != null && master.IsKeyboardFocused) repeat.Focus();
                else Open();
            };
            async void Open()
            {
                using var first = master.SecurePassword;
                if (first.Length is < 12 or > 256) { Message("主密码需要 12–256 个字符。", true); if (owner.IsActive) master.Focus(); return; }
                byte[] key = [], recoveryKey = [];
                PersonalVault? opened = null;
                try
                {
                    key = PasswordBytes(first);
                    if (recovery != null)
                    {
                        using var secret = recovery.SecurePassword;
                        recoveryKey = PasswordBytes(secret);
                    }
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
                    recovery?.Clear();
                    Message(backup != null ? "正在验证并恢复备份…" : create ? "正在创建个人库…" : "正在解锁…");
                    opened = await Task.Run(() => backup == null ? PersonalVault.Open(directory, key, create)
                        : PersonalVault.Restore(directory, backup, recoveryKey, key));
                    if (!Current) return;
                    if (!foreground()) { owner.ClearVault("窗口已切换，请重新打开个人库。"); return; }
                    store = opened;
                    opened = null;
                    if (source.HasValue) Offer(source.Value);
                    else Home(backup == null ? "" : "已恢复到本机新库。请核对记录，并保留原加密备份。");
                }
                catch (Exception)
                {
                    if (Current) Message(backup != null ? "恢复失败。请检查备份、独立口令和存储权限，已有库不会被覆盖。"
                        : create ? "无法创建个人库，请返回并检查文件或存储权限。" : "无法解锁。请核对主密码、Windows 账户和库文件。", true);
                }
                finally
                {
                    opened?.Dispose();
                    CryptographicOperations.ZeroMemory(key);
                    CryptographicOperations.ZeroMemory(recoveryKey);
                    working = false;
                    form.IsEnabled = true;
                }
            }
        }

        static byte[] PasswordBytes(System.Security.SecureString password)
        {
            char[] characters = GC.AllocateArray<char>(password.Length, pinned: true);
            // BSTR cleanup uses its recorded length even if the input contains a NUL.
            var ptr = Marshal.SecureStringToBSTR(password);
            try
            {
                Marshal.Copy(ptr, characters, 0, characters.Length);
                var encoding = new UTF8Encoding(false, true);
                var bytes = GC.AllocateArray<byte>(encoding.GetByteCount(characters), pinned: true);
                try { encoding.GetBytes(characters, bytes); return bytes; }
                catch { CryptographicOperations.ZeroMemory(bytes); throw; }
            }
            finally { Array.Clear(characters); Marshal.ZeroFreeBSTR(ptr); }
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
