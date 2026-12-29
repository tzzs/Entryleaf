using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Product = Entryleaf.WindowsBrowserSources.Product;

namespace Entryleaf;

internal sealed partial class ProtectedTextBlock
{
    internal bool ShowsForTest(string text) =>
        visible != null && visible.Span.Contains(text, StringComparison.Ordinal);

    internal char[]? BufferForTest => visible?.Buffer;
}

public partial class Shell
{
    sealed partial class PersonalPage
    {
        internal static bool CheckPasswordEncoding()
        {
            using var input = new System.Security.SecureString();
            foreach (char c in "合成\0示例🌱") input.AppendChar(c);
            var bytes = PasswordBytes(input);
            try { return bytes.AsSpan().SequenceEqual("合成\0示例🌱"u8); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
    }

    // No command-line paths. All test exports, passwords and destinations are synthetic.
    static int CheckBrowserImport()
    {
        var id = Guid.NewGuid();
        string root = Directory.CreateTempSubdirectory("Entryleaf-browser-").FullName;
        try { return CheckBrowserImport(id, root); }
        finally { Directory.Delete(root, recursive: true); }
    }

    static int CheckBrowserImport(Guid id, string root)
    {
        using var snapshotBuffers = new CredentialBuffers();
        LocalPath.Check(root);
        ProcessHardening.HardenDirectory(root);
        string report = File.Exists(Path.GetFullPath(@"..\..\..\..\Entryleaf.csproj", AppContext.BaseDirectory))
            ? LoginPreviewDirectory("browser-" + id.ToString("N")) : root;
        using var log = new StreamWriter(File.Open(Path.Combine(report, "checks.txt"), FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
        Console.WriteLine(report);
        void Note(string text) { Console.WriteLine(text); log.WriteLine(text); }
        void Require(bool test, string label)
        {
            if (!test) throw new InvalidOperationException(label);
            Note("PASS | " + label);
        }
        string phase = "vault";
        const string chrome = "name,url,username,password,note\r\n" +
            "Garden,https://garden.example/login,synthetic-iris,\"SYNTHETIC-a,1\",\"两行\r\n备注\"\r\n" +
            "Atlas,https://atlas.example,synthetic-iris,SYNTHETIC-atlas,\r\n";
        const string edge = "name,url,username,password\n" +
            "Garden,https://GARDEN.example:443/,synthetic-iris,SYNTHETIC-new\n" +
            "Atlas,https://atlas.example/,synthetic-iris,SYNTHETIC-atlas\n" +
            "Garden,https://garden.example/,synthetic-fern,SYNTHETIC-fern";
        void WriteFixture(string path, string csv)
        {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            file.Write(Encoding.UTF8.GetBytes(csv));
        }
        string selected = Path.Combine(root, "selected.csv");
        try
        {
            Require(ProcessHardening.HeapDumpsDisabled, "Windows Error Reporting no-heap flag set and read back");
            var data = ProcessHardening.ProtectedText(selected);
            bool Marker(string format, byte value) =>
                data.GetData(format, autoConvert: false) is MemoryStream stream &&
                stream.ToArray().AsSpan().SequenceEqual(new byte[] { value, 0, 0, 0 });
            Require(data.GetData(DataFormats.UnicodeText, autoConvert: false) as string == selected &&
                Marker("ExcludeClipboardContentFromMonitorProcessing", 1) &&
                Marker("CanIncludeInClipboardHistory", 0) && Marker("CanUploadToCloudClipboard", 0),
                "path object excludes clipboard history and cloud sync without touching the clipboard");
            Require(data.GetData(ProcessHardening.TransferFormat, autoConvert: false) is MemoryStream tag &&
                tag.ToArray().AsSpan().SequenceEqual(ProcessHardening.TransferTag(selected)) &&
                !tag.ToArray().AsSpan().SequenceEqual(ProcessHardening.TransferTag(selected + ".other")),
                "private cleanup marker binds the exact copied value");
            Require(ProcessHardening.ImageLoadHardened, "remote and non-system DLL image loads hardened");
            Require(ProcessHardening.ProcessDaclRestricted && ProcessHardening.ExternalVmReadBlocked(),
                "process DACL blocks same-user PROCESS_VM_READ");
            PersonalVaultChecks.Run(Path.Combine(root, "checks"));
            Note("PASS | DPAPI, passphrase, encrypted read-back, on-demand memory sealing, ACLs, tamper rejection, stale revisions, concurrent saves and limits");
            phase = "file handoff";
            WriteFixture(selected, edge);
            using (var receipt = new BrowserTransfer(root, Product.Chrome, 0))
            {
                Require(ProcessHardening.IsDirectoryHardened(Path.GetDirectoryName(receipt.Destination)!),
                    "transfer directory NTFS ACL restricted");
                Require(receipt.TryReceive(0) == null, "an unrelated CSV is ignored");
                using (var writer = new FileStream(receipt.Destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    writer.Write(Encoding.UTF8.GetBytes(chrome));
                    writer.Flush();
                    Require(receipt.TryReceive(100) == null && receipt.TryReceive(1200) == null, "exclusive writer blocks handoff");
                }
                var result = receipt.TryReceive(1300) ?? receipt.TryReceive(2100);
                Require(result != null && result.SequenceEqual(Encoding.UTF8.GetBytes(chrome)) &&
                    !File.Exists(receipt.Destination) && !receipt.CleanupFailed, "stable export consumed once and removed");
                bool closed = false;
                try { receipt.TryReceive(4000); } catch (ObjectDisposedException) { closed = true; }
                Require(closed, "second delivery rejected");
            }
            using (var late = new BrowserTransfer(root, Product.Edge, 0))
            {
                WriteFixture(late.Destination, edge);
                bool expired = false;
                try { late.TryReceive(300_000); } catch (TimeoutException) { expired = true; }
                Require(expired && !File.Exists(late.Destination) && File.Exists(selected), "expired export removed, independent file retained");
            }
            using (var delayed = new BrowserTransfer(root, Product.Edge, 0))
            {
                WriteFixture(delayed.Destination, "");
                Require(delayed.TryReceive(0) == null && delayed.TryReceive(1600) == null && File.Exists(delayed.Destination),
                    "empty placeholder stays available for the browser writer");
                File.AppendAllText(delayed.Destination, edge);
                Require(delayed.TryReceive(2000) == null && delayed.TryReceive(2600)!.SequenceEqual(Encoding.UTF8.GetBytes(edge)),
                    "a completed export replaces the placeholder");
            }
            using (var rename = new BrowserTransfer(root, Product.Chrome, 0))
            {
                WriteFixture(rename.Destination, chrome);
                string staging = rename.Destination + ".partial";
                Require(rename.TryReceive(0) == null, "first observation of a new export waits for stability");
                File.Move(rename.Destination, staging);
                Require(rename.TryReceive(700) == null && File.Exists(staging), "temporary browser filename is ignored");
                File.Move(staging, rename.Destination);
                Require(rename.TryReceive(900) == null && rename.TryReceive(1500)!.SequenceEqual(Encoding.UTF8.GetBytes(chrome)),
                    "file returning after a rename needs a fresh stability interval");
            }
            using (var tooLarge = new BrowserTransfer(root, Product.Chrome, 0))
            {
                using (var file = File.Create(tooLarge.Destination)) file.SetLength(Csv.MaxBytes + 1);
                bool rejected = false;
                tooLarge.TryReceive(100);
                try { tooLarge.TryReceive(900); } catch (InvalidDataException e) when (e.Message == "INPUT_SIZE") { rejected = true; }
                Require(rejected && !File.Exists(tooLarge.Destination) && !tooLarge.CleanupFailed, "oversize transfer rejected and removed");
            }
            foreach (string name in new[] { @"\\server\shared\no.csv", @"C:\folder\test.csv:ads.csv", @"C:\one\..\two.csv", "relative.csv", "bad.txt" })
            {
                bool denied = false;
                try { Csv.ReadSelected(name); } catch (InvalidDataException) { denied = true; }
                bool manualDenied = false;
                try { SelectedExport.Read(name, out _); } catch (InvalidDataException) { manualDenied = true; }
                if (!denied || !manualDenied) throw new InvalidOperationException("unsafe picker result");
            }
            Note("PASS | nonlocal, alternate streams, relative and non-CSV selections cannot produce a cleanup action");
        }
        catch (Exception ex) { Note($"FAIL | {phase} | {ex.GetType().Name} {ex.HResult:X8} | {ex.StackTrace?.Split('\n')[0]}"); return 1; }

        var app = new Application();
        var w = new Shell(false, id) { ShowActivated = false, ShowInTaskbar = false, Width = 860, Height = 850,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = SystemParameters.VirtualScreenLeft - 1600,
            Top = SystemParameters.VirtualScreenTop };
        string directory = Path.Combine(root, "personal");
        string snapshot = Path.Combine(root, "personal.elbackup");
        const string recovery = "SYNTHETIC-recovery-2026";
        const string master = "SYNTHETIC-personal-suite";
        bool permitted = true;
        bool browserUnavailable = false;
        string? destination = null;
        string? copied = null;
        Product? launched = null;
        void Isolated()
        {
            if (w.IsActive || Session.Foreground(w) || !w.IsVisible || !w.Ready || w.interactiveSession ||
                w.allowWindowsPrompt || w.prefs != null || w.disk != null || !w.locked || w.accounts.Length != 0)
            {
                Note($"Guard | active={w.IsActive} foreground={Session.Foreground(w)} visible={w.IsVisible} ready={w.Ready} demo locked={w.locked}");
                throw new InvalidOperationException("isolation");
            }
        }
        void Mount(Product? browser = null)
        {
            Isolated();
            var page = new PersonalPage(w, directory, () => permitted, browser => {
                if (browserUnavailable) throw new FileNotFoundException();
                launched = browser;
            }, () => selected, text => {
                copied = text;
                if (Path.IsPathFullyQualified(text)) destination = text;
            }, () => copied = null, _ => snapshot);
            w.MountPersonal(page, browser);
            w.UpdateLayout();
        }
        T? Find<T>(string control) where T : FrameworkElement => Elements<T>(w.ToolPanel)
            .SingleOrDefault(x => x.IsVisible && AutomationProperties.GetAutomationId(x) == control);
        async Task Until(string id, Func<bool>? ready = null, int timeoutMs = 8000)
        {
            phase = "wait for " + id;
            long start = Environment.TickCount64;
            while (Environment.TickCount64 - start < timeoutMs)
            {
                await Task.Delay(40);
                Isolated();
                w.UpdateLayout();
                if (ready?.Invoke() ?? Find<Button>(id) != null) return;
            }
            throw new TimeoutException();
        }
        async Task Click(string id)
        {
            phase = "invoke " + id;
            Isolated();
            var button = Find<Button>(id);
            if (button == null || !button.IsEnabled ||
                new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke) is not IInvokeProvider invoke)
                throw new InvalidOperationException("action unavailable");
            invoke.Invoke();
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ContextIdle);
            w.UpdateLayout();
        }
        bool Shows(string text) => Elements<TextBlock>(w.ToolPanel).Any(t => t.IsVisible && t.Text.Contains(text)) ||
            Elements<ProtectedTextBlock>(w.ToolPanel).Any(t => t.IsVisible && t.ShowsForTest(text));
        void Shot(string name)
        {
            phase = "capture " + name;
            Isolated();
            if (Shows("SYNTHETIC-") || Shows("synthetic-iris") || Shows("synthetic-fern") ||
                Elements<PasswordBox>(w.ToolPanel).Any(p => p.Password.Length > 0) ||
                Elements<ScrollViewer>(w.ToolPanel).Any(s => s.ScrollableWidth > 0)) throw new InvalidOperationException("unsafe preview");
            SaveLoginPreview(w.LayoutRoot, VisualTreeHelper.GetDpi(w.LayoutRoot).PixelsPerInchX,
                Path.Combine(report, name + ".png"), Isolated);
        }
        BrowserCredential[] Reopen()
        {
            var key = Encoding.UTF8.GetBytes(master);
            try { using var vault = PersonalVault.Open(directory, key, false); return vault.ReadForTest(snapshotBuffers); }
            finally { CryptographicOperations.ZeroMemory(key); }
        }
        async void Run(object? sender, EventArgs args)
        {
            w.ContentRendered -= Run;
            try
            {
                phase = "gate";
                Require(PersonalPage.CheckPasswordEncoding(), "full length of protected Unicode input");
                w.Theme.SelectedIndex = 1;
                w.UpdateLayout();
                Shot("start");
                Require(w.PersonalEntry.IsVisible && w.PersonalEntry.IsEnabled && w.PersonalEntry.Focusable,
                    "personal vault accessible from the locked startup screen");
                ((IInvokeProvider)new ButtonAutomationPeer(w.PersonalEntry).GetPattern(PatternInterface.Invoke)!).Invoke();
                await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ContextIdle);
                Require(w.personal == null && !w.ToolsOpen, "test instance cannot start a real personal vault session");
                Mount();
                Require(ProcessHardening.IsWindowCaptureProtected(w.hwnd), "personal vault window excluded from screen capture");
                Shot("create");
                Find<PasswordBox>("PersonalMaster")!.Password = master;
                Find<PasswordBox>("RepeatMaster")!.Password = master + "x";
                await Click("OpenPersonal");
                Require(!PersonalVault.Exists(directory), "mismatched confirmation creates no vault");
                Find<PasswordBox>("RepeatMaster")!.Password = master;
                await Click("OpenPersonal");
                await Until("TransferChrome");
                await Click("TransferChrome");
                Shot("chrome");
                await Click("CopySettingsUrl");
                Require(copied == "chrome://password-manager/settings" && launched == null && destination == null,
                    "can navigate to settings before a timed transfer starts");
                await Click("ReceiveExportOnly");
                Require(launched == null && destination != null && copied == destination &&
                    Directory.Exists(Path.GetDirectoryName(destination)), "path-only mode does not launch a browser");
                await Click("CancelTransfer");
                Require(copied == null && !Directory.Exists(Path.GetDirectoryName(destination)),
                    "cancel retires path-only clipboard and folder");
                await Click("TransferChrome");
                await Click("ReceiveExport");
                Require(launched == Product.Chrome && destination != null, "Chrome requested by explicit action");
                Require(Find<Button>("PickExport") == null && Elements<TextBox>(w.ToolPanel).Any(t => t.IsVisible &&
                    t.IsReadOnly && t.Text == "chrome://password-manager/settings"), "handoff offers the settings address and excludes parallel file selection");
                Shot("waiting");
                copied = null;
                await Click("CopyDestination");
                Require(copied == destination, "one-click recopy puts exact destination in clipboard handler");
                await Click("CopySettingsUrl");
                Require(copied == "chrome://password-manager/settings", "one-click copy settings address works");
                WriteFixture(destination!, chrome + "\"unfinished");
                await Until("ReceiveExport");
                Require(copied == null && Shows("引号有误") && !Shows("SYNTHETIC-") && !Shows("garden.example") && !File.Exists(destination) &&
                    Reopen().Length == 0, "invalid final row cleared without exposing or saving earlier rows");
                await Click("ReceiveExport");
                permitted = false;
                WriteFixture(destination!, chrome);
                await Until("return to window", () => Shows("文件已接收"));
                Require(copied == null && !File.Exists(destination) && !Shows("garden.example") && Find<Button>("CommitPersonal") == null,
                    "background receipt removes the export but keeps sites and review actions hidden");
                permitted = true;
                await Until("CommitPersonal");
                Require(!File.Exists(destination) && Reopen().Length == 0 && !Shows("SYNTHETIC-") &&
                    Shows("garden.example") && Shows("atlas.example"), "masked preview after receipt, no write before confirmation");
                await Click("CancelPersonal");
                Require(Reopen().Length == 0, "cancel leaves vault empty");
                await Click("TransferChrome");
                await Click("ReceiveExport");
                WriteFixture(destination!, chrome);
                await Until("CommitPersonal");
                permitted = false;
                await Click("CommitPersonal");
                Require(Reopen().Length == 0, "background confirmation refused");
                permitted = true;
                await Click("CommitPersonal");
                await Until("TransferEdge");
                var initial = Reopen();
                Require(initial.Length == 2 && initial.All(x => x.Source == Product.Chrome) &&
                    initial[0].Password == "SYNTHETIC-a,1" && initial[0].Note == "两行\r\n备注", "Chrome fields persisted in encrypted personal vault");
                Require(Find<Button>("ContinueOtherBrowser") != null, "chained migration suggests continuing with Edge after Chrome");
                Shot("home-chained");
                w.Theme.SelectedIndex = 2;
                w.Width = 430;
                await Click("ContinueOtherBrowser");
                Shot("edge-narrow");
                await Click("ReceiveExport");
                Require(launched == Product.Edge, "Edge requested by explicit action");
                Require(Elements<TextBox>(w.ToolPanel).Any(t => t.IsVisible && t.IsReadOnly && t.Text == destination),
                    "manual fallback exposes this request's exact destination");
                WriteFixture(destination!, edge);
                Require(!w.personal!.TryImportDroppedPath(destination!) && File.Exists(destination),
                    "automatic target cannot become a manual selection");
                await Click("CancelTransfer");
                Require(!File.Exists(destination) && Reopen().SequenceEqual(initial), "cancel while waiting removes only the pending transfer");
                await Click("TransferEdge");
                browserUnavailable = true;
                await Click("ReceiveExport");
                browserUnavailable = false;
                Require(Shows("请手动打开 Edge") && Elements<TextBox>(w.ToolPanel).Any(t => t.IsVisible &&
                    t.IsReadOnly && t.Text == "edge://settings/autofill/passwords"), "missing browser launcher still allows manual handoff");
                WriteFixture(destination!, edge);
                await Until("CommitPersonal");
                var choice = Find<CheckBox>("ReplacePersonal0")!;
                Require(choice.IsChecked == false && Reopen().SequenceEqual(initial) && !File.Exists(destination),
                    "Edge conflict defaults to retaining the original");
                Shot("conflict-narrow");
                permitted = false;
                await Click("ReplaceAllPersonal");
                Require(Shows("替换 0 条"), "background bulk replace refused");
                permitted = true;
                await Click("ReplaceAllPersonal");
                Require(Shows("替换 1 条"), "foreground bulk replace selects all conflicts");
                await Click("KeepAllPersonal");
                Require(Shows("替换 0 条"), "foreground bulk keep clears all conflict selections");
                choice = Find<CheckBox>("ReplacePersonal0")!;
                var toggle = (IToggleProvider)new CheckBoxAutomationPeer(choice).GetPattern(PatternInterface.Toggle)!;
                phase = "background conflict selection";
                permitted = false;
                toggle.Toggle();
                await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ContextIdle);
                Require(choice.IsChecked == false && Shows("替换 0 条"), "background selection cannot opt into replacing an existing password");
                permitted = true;
                toggle.Toggle();
                await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ContextIdle);
                Require(choice.IsChecked == true && Shows("替换 1 条"), "foreground conflict selection updates the replacement count");
                permitted = false;
                toggle.Toggle();
                await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ContextIdle);
                Require(choice.IsChecked == true && Shows("替换 1 条"), "background action cannot revoke the user's conflict choice");
                permitted = true;
                await Click("CommitPersonal");
                await Until("TransferChrome");
                var merged = Reopen();
                Require(merged.Length == 3 && merged[0].Password == "SYNTHETIC-new" && merged[0].Source == Product.Edge &&
                    merged[1] == initial[1] && merged[2].Username == "synthetic-fern", "one replacement, one duplicate, one addition");
                await Click("CloseTools");
                Require(!w.ToolsOpen && w.personal == null && w.Gate.IsVisible, "return locks personal session");
                using (var pending = new BrowserTransfer(directory, Product.Chrome, 0))
                {
                    using (var writer = File.Open(pending.Destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        writer.Write(Encoding.UTF8.GetBytes(chrome));
                        pending.Dispose();
                        Mount();
                        Require(Shows("接收目录可能仍有明文") && File.Exists(pending.Destination),
                            "reopening with an occupied export warns before unlock");
                        await Click("CloseTools");
                    }
                    Mount();
                    Require(!Shows("接收目录可能仍有明文") && !File.Exists(pending.Destination) &&
                        File.ReadAllText(selected) == edge && Reopen().SequenceEqual(merged),
                        "reopening after the writer exits removes only the pending export");
                    await Click("CloseTools");
                    Require(!w.GateMessage.Text.Contains(PendingExport), "cleanup warning removed from locked entry");
                }
                Mount(Product.Edge);
                Find<PasswordBox>("PersonalMaster")!.Password = master;
                await Click("OpenPersonal");
                await Until("PickExport");
                await Click("PickExport");
                await Until("CommitPersonal");
                Require(!Find<Button>("CommitPersonal")!.IsEnabled && File.ReadAllText(selected) == edge, "duplicate-only import disabled and selected file untouched");
                await Click("CancelPersonal");
                // Verify drag-and-drop fallback during active waiting + explicit post-import CSV deletion.
                string dropped = Path.Combine(root, "dropped.csv");
                WriteFixture(dropped, "name,url,username,password\nStudio,https://studio.example/,synthetic-drop,SYNTHETIC-drop\n");
                await Click("TransferEdge");
                await Click("ReceiveExport");
                permitted = false;
                Require(!w.personal!.TryImportDroppedPath(dropped), "background drop rejected");
                permitted = true;
                Require(w.personal!.TryImportDroppedPath(dropped), "foreground drop cancels waiting transfer and opens preview");
                await Until("CommitPersonal");
                // Keep the save in flight while the simulated foreground changes.
                using (File.Open(Path.Combine(directory, "personal.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    await Click("CommitPersonal");
                    permitted = false;
                }
                await Until("background save", () => Shows("导入已完成") || Find<Button>("DeleteImportedCsv") != null);
                Require(!Shows("garden.example") && !Shows("studio.example") && Find<Button>("DeleteImportedCsv") == null &&
                    Reopen().Length == 4, "background save commits without showing the directory or cleanup controls");
                permitted = true;
                await Until("DeleteImportedCsv");
                Require(File.Exists(dropped) && Reopen().Length == 4, "dropped CSV retained until user clicks explicit delete");
                string original = File.ReadAllText(dropped);
                File.Move(dropped, dropped + ".first");
                WriteFixture(dropped, "other test CSV");
                await Click("DeleteImportedCsv");
                Require(File.ReadAllText(dropped) == "other test CSV" && Shows("未删除 CSV"),
                    "replacing the manual selection cannot delete an unrelated file");
                File.WriteAllText(dropped, original);
                await Click("DeleteImportedCsv");
                Require(File.Exists(dropped), "a byte-identical replacement has a different file identity");
                File.Move(dropped + ".first", dropped, overwrite: true);
                File.WriteAllText(dropped, original.Replace("synthetic-drop", "synthetic-edit"));
                await Click("DeleteImportedCsv");
                Require(File.ReadAllText(dropped).Contains("synthetic-edit"), "same-size edits prevent manual cleanup");
                File.WriteAllText(dropped, original);
                using (File.OpenRead(dropped))
                {
                    await Click("DeleteImportedCsv");
                    Require(File.Exists(dropped) && Find<Button>("DeleteImportedCsv") != null,
                        "busy manual selection remains available for retry");
                }
                await Click("DeleteImportedCsv");
                merged = Reopen();
                Require(!File.Exists(dropped) && Find<Button>("DeleteImportedCsv") == null && merged.Length == 4,
                    "explicit cleanup deletes the dropped plaintext CSV without altering vault");
                await Click("BackupPersonal");
                Find<PasswordBox>("ConfirmCurrentMaster")!.Password = master + "x";
                Find<PasswordBox>("BackupKey")!.Password = recovery;
                Find<PasswordBox>("RepeatBackupKey")!.Password = recovery + "x";
                await Click("SavePersonalBackup");
                Require(!File.Exists(snapshot) && Shows("两次输入不一致"), "mismatched recovery key refuses backup");
                Find<PasswordBox>("RepeatBackupKey")!.Password = recovery;
                permitted = false;
                await Click("SavePersonalBackup");
                Require(!File.Exists(snapshot), "background backup refused");
                permitted = true;
                await Click("SavePersonalBackup");
                await Until("backup authorization rejection", () => Shows("备份失败"));
                Require(!File.Exists(snapshot) && Elements<PasswordBox>(w.ToolPanel).All(p => p.Password.Length == 0),
                    "incorrect master blocks export and clears the backup form");
                Find<PasswordBox>("ConfirmCurrentMaster")!.Password = master;
                Find<PasswordBox>("BackupKey")!.Password = recovery;
                Find<PasswordBox>("RepeatBackupKey")!.Password = recovery;
                await Click("SavePersonalBackup");
                await Until("BackupPersonal");
                Require(File.Exists(snapshot) && Shows("已保存并回读核对"), "verified portable snapshot from personal page");
                w.Width = 860;
                w.Theme.SelectedIndex = 3;
                w.UpdateLayout();
                Shot("directory-contrast");
                var query = Find<TextBox>("FindPersonal")!;
                query.Text = "atlas";
                w.UpdateLayout();
                Require(Shows("atlas.example") && !Shows("garden.example") && !Shows("SYNTHETIC-"), "search limits masked directory");
                await Click("RevealPersonal0");
                Require(Shows("SYNTHETIC-atlas") && !Shows("SYNTHETIC-new"), "explicit reveal after search");
                var secretDisplay = Find<ProtectedTextBlock>("SecretDisplay0")!;
                var displayBuffer = secretDisplay.BufferForTest!;
                Require(secretDisplay.ActualWidth > 0 && secretDisplay.ActualHeight >= 44 &&
                    displayBuffer.AsSpan().ContainsAnyExcept('\0'), "reveal measures both lines");
                var secretPeer = UIElementAutomationPeer.CreatePeerForElement(secretDisplay)!;
                Require(secretPeer.IsPassword() && !secretPeer.GetName().Contains("SYNTHETIC-") &&
                    !secretPeer.GetName().Contains("synthetic-iris") &&
                    secretPeer.GetPattern(PatternInterface.Value) == null &&
                    secretPeer.GetPattern(PatternInterface.Text) == null,
                    "revealed password hidden from Windows UI Automation tree");
                query.Clear();
                w.UpdateLayout();
                Require(!displayBuffer.AsSpan().ContainsAnyExcept('\0') && secretDisplay.BufferForTest == null,
                    "changing search erases the source of the displayed text");
                Require(!Shows("SYNTHETIC-") && Shows("garden.example"), "search change hides the previously revealed result");
                await Click("RevealPersonal0");
                Require(Shows("SYNTHETIC-new") && !Shows("SYNTHETIC-atlas"), "first row is revealed independently");
                long revealedAt = Environment.TickCount64;
                await Click("RevealPersonal1");
                Require(Shows("SYNTHETIC-atlas") && !Shows("SYNTHETIC-new"), "revealing another row immediately conceals the first");
                await Until("timed concealment", () => !Shows("SYNTHETIC-"), 22000);
                Require(Environment.TickCount64 - revealedAt >= 14_000 && Find<Button>("RevealPersonal1")?.Content as string == "显示 15 秒" &&
                    !Shows("synthetic-iris"), "15-second display automatically hides username and password");
                await Click("RevealPersonal1");
                w.OnDeactivated(EventArgs.Empty);
                Require(!Shows("SYNTHETIC-atlas"), "hide removes revealed text");
                await Click("TransferEdge");
                await Click("ReceiveExport");
                WriteFixture(destination!, edge);
                Require(w.CheckIdle(w.lastInteraction + 300_000) && copied == null && !File.Exists(destination) &&
                    w.personal == null && !w.ToolsOpen && Reopen().SequenceEqual(merged), "idle lock revokes pending transfer without changing saved entries");

                directory = Path.Combine(root, "matching-labels");
                var alice = new BrowserCredential("A", "https://same.example/", "alice1", "SYNTHETIC-first", "keep", Product.Chrome);
                var anne = alice with { Username = "anne1", Password = "SYNTHETIC-second" };
                var initialKey = Encoding.UTF8.GetBytes(master);
                try
                {
                    using var matchVault = PersonalVault.Open(directory, initialKey, true);
                    matchVault.Save([alice, anne]);
                }
                finally { CryptographicOperations.ZeroMemory(initialKey); }
                string conflictFile = Path.Combine(root, "matching-labels.csv");
                WriteFixture(conflictFile, "name,url,username,password,note\r\n" +
                    "Garden,https://same.example/,anne1,SYNTHETIC-new-second,五列备注\r\n" +
                    "Garden,https://same.example/,alice1,SYNTHETIC-new-first,unused\r\n");
                Mount(Product.Edge);
                Find<PasswordBox>("PersonalMaster")!.Password = master;
                await Click("OpenPersonal");
                await Until("PickExport");
                Require(w.personal!.TryImportDroppedPath(conflictFile), "Edge five-column fixture received");
                await Until("CheckConflict0");
                var firstChoice = Find<CheckBox>("ReplacePersonal0")!;
                var secondChoice = Find<CheckBox>("ReplacePersonal1")!;
                Require(alice.Masked == anne.Masked && AutomationProperties.GetName(firstChoice) != AutomationProperties.GetName(secondChoice)
                    && !Shows("alice1") && !Shows("anne1") && !Shows("SYNTHETIC-"), "masked collision has distinct accessible choices");
                permitted = false;
                await Click("CheckConflict0");
                Require(!Shows("anne1"), "background conflict reveal refused");
                permitted = true;
                await Click("CheckConflict1");
                Require(Shows("alice1") && !Shows("anne1") && !Shows("SYNTHETIC-"), "collision reveals only one username");
                await Click("CheckConflict0");
                var peer = UIElementAutomationPeer.CreatePeerForElement(Find<ProtectedTextBlock>("ConflictUsername0")!)!;
                Require(Shows("anne1") && !Shows("alice1") && !Shows("SYNTHETIC-") && !Shows("五列备注") &&
                    peer.IsPassword() && !peer.GetName().Contains("anne1") && peer.GetPattern(PatternInterface.Text) == null,
                    "second collision reveal conceals first and redacts UI automation");
                permitted = false;
                w.OnDeactivated(EventArgs.Empty);
                Require(!Shows("alice1") && !Shows("anne1"), "collision reveal cleared by the deactivation handler");
                permitted = true;
                long checkedAt = Environment.TickCount64;
                await Click("CheckConflict1");
                Require(Shows("alice1"), "collision reveal can resume after activation");
                await Until("timed collision concealment", () => !Shows("alice1"), 22000);
                Require(Environment.TickCount64 - checkedAt >= 14_000 &&
                    Find<Button>("CheckConflict1")?.Content as string == "核对用户名" &&
                    !Shows("anne1") && !Shows("SYNTHETIC-") && !Shows("五列备注"),
                    "15-second conflict timer hides the username and resets the button");
                ((IToggleProvider)new CheckBoxAutomationPeer(firstChoice).GetPattern(PatternInterface.Toggle)!).Toggle();
                await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ContextIdle);
                await Click("CommitPersonal");
                await Until("DeleteImportedCsv");
                var afterConflict = Reopen();
                Require(afterConflict.Length == 2 && afterConflict[0] == alice && afterConflict[1] ==
                    (anne with { Name = "Garden", Password = "SYNTHETIC-new-second", Note = "五列备注", Source = Product.Edge }),
                    "reversed conflict order replaces only the selected account and preserves the Edge note");
                await Click("DeleteImportedCsv");
                await Click("CloseTools");
                directory = Path.Combine(root, "new-account");
                Mount();
                await Click("RestorePersonal");
                Find<PasswordBox>("RecoveryKey")!.Password = recovery + "x";
                Find<PasswordBox>("PersonalMaster")!.Password = master;
                Find<PasswordBox>("RepeatMaster")!.Password = master;
                await Click("OpenPersonal");
                await Until("restore rejection", () => Shows("恢复失败"));
                Require(!PersonalVault.Exists(directory), "wrong backup password creates no personal vault");
                Find<PasswordBox>("RecoveryKey")!.Password = recovery;
                Find<PasswordBox>("PersonalMaster")!.Password = master;
                Find<PasswordBox>("RepeatMaster")!.Password = master;
                await Click("OpenPersonal");
                await Until("FindPersonal", () => Find<TextBox>("FindPersonal") != null);
                Require(Reopen().SequenceEqual(merged) && !Shows("SYNTHETIC-"), "restore matches every field and masks contents");
                await Click("ChangeMaster");
                const string changed = "SYNTHETIC-updated-personal-suite";
                Find<PasswordBox>("ConfirmCurrentMaster")!.Password = master;
                Find<PasswordBox>("NewMaster")!.Password = changed;
                Find<PasswordBox>("RepeatNewMaster")!.Password = changed + "x";
                await Click("SaveNewMaster");
                Require(Shows("两次输入不一致") && Reopen().SequenceEqual(merged), "master confirmation mismatch");
                Find<PasswordBox>("RepeatNewMaster")!.Password = changed;
                await Click("SaveNewMaster");
                await Until("master change closes session", () => w.personal == null && !w.ToolsOpen);
                Require(Find<Button>("RevealPersonal0") == null, "master change locks the personal vault");
                Mount();
                Find<PasswordBox>("PersonalMaster")!.Password = master;
                await Click("OpenPersonal");
                await Until("old master refused", () => Shows("无法解锁"));
                Find<PasswordBox>("PersonalMaster")!.Password = changed;
                await Click("OpenPersonal");
                await Until("FindPersonal", () => Find<TextBox>("FindPersonal") != null);
                Require(Shows("garden.example") && !Shows("SYNTHETIC-"), "new master reopens masked directory");
                bool sessionHandled = false;
                w.Message(IntPtr.Zero, 0x02B1, 0, 0, ref sessionHandled);
                Require(w.personal == null && !w.ToolsOpen && Find<Button>("RevealPersonal0") == null,
                    "session change revokes restored vault");
                Note("PASS | isolated non-activated WPF, no live browser, credentials, system picker or clipboard used");
                app.Shutdown(0);
            }
            catch (Exception ex)
            {
                Note($"FAIL | {phase} | {ex.GetType().Name} | {ex.StackTrace?.Split('\n')[0]}");
                app.Shutdown(1);
            }
        }
        w.ContentRendered += Run;
        return app.Run(w);
    }
}
