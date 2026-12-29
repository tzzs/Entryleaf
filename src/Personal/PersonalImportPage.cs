using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Product = Entryleaf.WindowsBrowserSources.Product;

namespace Entryleaf;

public partial class Shell
{
    sealed partial class PersonalPage
    {
        Product source;
        // Only a user-selected file survives the handoff and can be offered for deletion.
        (PersonalVault.ImportReview Plan, SelectedExport? Selection)? pendingReview;
        (string Message, Product Source, SelectedExport? Cleanup)? pendingCompletion;
        bool acceptingDrop;

        TextBox CopyableText(string value, string label)
        {
            var field = new TextBox {
                Text = value, IsReadOnly = true, IsUndoEnabled = false, TextWrapping = TextWrapping.Wrap,
                Style = (Style)owner.FindResource("Field"), FontSize = 13, Height = double.NaN,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                Padding = new Thickness(11, 8, 11, 8), Margin = new Thickness(0, 6, 0, 0)
            };
            AutomationProperties.SetName(field, label);
            field.GotKeyboardFocus += (_, _) => field.SelectAll();
            // Ctrl+C and the context menu must use the same protected copy as the button.
            CommandManager.AddPreviewExecutedHandler(field, (_, e) => {
                if (e.Command != ApplicationCommands.Copy) return;
                e.Handled = true;
                if (!Active || working || field.SelectionLength == 0) return;
                try { copy(field.SelectedText); }
                catch (Exception) { Message("暂时无法访问剪贴板，请稍后重试。", true); }
            });
            return field;
        }

        Border CopyCard(string title, string value, string label, string action, string id,
            string confirmation, string? help = null)
        {
            var stack = new StackPanel();
            var header = new DockPanel();
            var button = ActionButton(action, id, () => {
                try { copy(value); Message(confirmation); }
                catch (Exception) { Message("暂时无法访问剪贴板，请稍后重试。", true); }
            });
            button.Margin = new Thickness(8, 0, 0, 0);
            button.MinHeight = 30;
            button.Padding = new Thickness(11, 3, 11, 3);
            button.FontSize = 12.5;
            DockPanel.SetDock(button, Dock.Right);
            header.Children.Add(button);
            header.Children.Add(ToolText(title, 13, true));
            stack.Children.Add(header);
            if (help != null)
            {
                var hint = ToolText(help, 12.5, false, "Muted");
                hint.Margin = new Thickness(0, 4, 0, 0);
                stack.Children.Add(hint);
            }
            stack.Children.Add(CopyableText(value, label));
            var card = new Border {
                Child = stack, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 14, 16, 15), Margin = new Thickness(0, help == null ? 8 : 4, 0, 6)
            };
            card.SetResourceReference(Border.BackgroundProperty, "Card");
            card.SetResourceReference(Border.BorderBrushProperty, "SoftEdge");
            return card;
        }

        static WrapPanel StepBar(int activeStep)
        {
            var bar = new WrapPanel { Margin = new Thickness(0, 12, 0, 6) };
            string[] steps = ["1. 打开浏览器并复制路径", "2. 导出并保存 CSV", "3. 核对并安全入库"];
            for (int i = 0; i < steps.Length; i++)
            {
                int step = i + 1;
                bool current = step == activeStep;
                bool completed = step < activeStep;
                var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                if (completed)
                {
                    var check = new TextBlock {
                        Text = "\uE73E", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                        FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0)
                    };
                    check.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                    row.Children.Add(check);
                }
                var label = ToolText(steps[i], 12, current || completed, current || completed ? "Accent" : "Muted");
                row.Children.Add(label);
                var pill = new Border {
                    Child = row, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 6)
                };
                pill.SetResourceReference(Border.BackgroundProperty, current ? "Soft" : completed ? "AccentSoft" : "Card");
                pill.SetResourceReference(Border.BorderBrushProperty, current || completed ? "AccentBorder" : "SoftEdge");
                bar.Children.Add(pill);
            }
            return bar;
        }

        Border CreateDropZone(string caption, string hint, string id)
        {
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var icon = new TextBlock {
                Text = "\uE898", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6)
            };
            icon.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            stack.Children.Add(icon);
            var title = ToolText(caption, 13.5, true);
            title.TextAlignment = TextAlignment.Center;
            stack.Children.Add(title);
            var sub = ToolText(hint, 12.5, false, "Muted");
            sub.TextAlignment = TextAlignment.Center;
            sub.Margin = new Thickness(0, 3, 0, 0);
            stack.Children.Add(sub);

            var zone = new Border {
                Child = stack, AllowDrop = true, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.5),
                Padding = new Thickness(16, 16, 16, 16), Margin = new Thickness(0, 10, 0, 4)
            };
            zone.SetResourceReference(Border.BackgroundProperty, "Card");
            zone.SetResourceReference(Border.BorderBrushProperty, "Edge");
            AutomationProperties.SetAutomationId(zone, id);
            AutomationProperties.SetName(zone, caption);

            void Highlight(bool on)
            {
                zone.SetResourceReference(Border.BackgroundProperty, on ? "Soft" : "Card");
                zone.SetResourceReference(Border.BorderBrushProperty, on ? "Accent" : "Edge");
            }

            zone.DragEnter += (_, e) => {
                bool ok = SingleDroppedCsv(e.Data) != null;
                e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
                Highlight(ok);
                e.Handled = true;
            };
            zone.DragOver += (_, e) => {
                e.Effects = SingleDroppedCsv(e.Data) != null ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            zone.DragLeave += (_, _) => Highlight(false);
            zone.Drop += (_, e) => {
                Highlight(false);
                e.Handled = true;
                if (SingleDroppedCsv(e.Data) is string path) TryImportDroppedPath(path);
                else if (Active) Message("请拖入单个本机 .csv 导出文件。", true);
            };
            return zone;
        }

        static string? SingleDroppedCsv(IDataObject data)
        {
            if (!data.GetDataPresent(DataFormats.FileDrop) ||
                data.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } files) return null;
            string path = files[0];
            return path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? path : null;
        }

        internal bool TryImportDroppedPath(string path)
        {
            if (!acceptingDrop || working || !Active) return false;
            try
            {
                if (BrowserTransfer.IsAutomaticPath(directory, path))
                {
                    Message("这是自动接收目录，请等待接收完成。手动导入请选择独立保存的文件。", true);
                    return false;
                }
                byte[] bytes = SelectedExport.Read(path, out var selection);
                StopTransfer();
                PreviewExport(bytes, selection);
                return true;
            }
            catch (Exception ex)
            {
                if (Current) Message(ImportError(ex) + " 请检查拖入的 CSV 文件。", true);
                return false;
            }
        }

        void Offer(Product browser)
        {
            source = browser;
            var info = WindowsBrowserSources.Inspect(browser);
            ShowPage($"从 {info.Title} 导入", "先确认浏览器使用的是要迁移的个人资料。身份验证和导出授权都在浏览器内完成。");
            acceptingDrop = true;

            var stepHost = new ContentControl { Focusable = false, Content = StepBar(1) };
            content.Children.Add(stepHost);

            var guideStack = new StackPanel();
            var guideTitle = ToolText("快速导入步骤", 13, true, "Accent");
            guideStack.Children.Add(guideTitle);
            var instruction = ToolText(info.Instructions, 14, true);
            instruction.Margin = new Thickness(0, 6, 0, 0);
            guideStack.Children.Add(instruction);
            var note = ToolText("接收路径有效 5 分钟。点击复制路径会启用 Windows EFS 加密临时目录，首次使用可能为当前用户创建加密证书。浏览器仍能读取导出内容。", 13, false, "Muted");
            note.Margin = new Thickness(0, 6, 0, 0);
            note.LineHeight = 19;
            guideStack.Children.Add(note);
            var destination = new StackPanel();
            var existing = new StackPanel();
            string settingsUrl = WindowsBrowserSources.SettingsAddress(browser);
            var actions = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            actions.Children.Add(ActionButton($"复制路径并打开 {browser}", "ReceiveExport", () => Start(true), true));
            actions.Children.Add(ActionButton("只复制接收路径", "ReceiveExportOnly", () => Start(false)));
            actions.Children.Add(ActionButton("取消", "CancelTransfer", () => Home()));
            guideStack.Children.Add(actions);

            var guideCard = new Border {
                Child = guideStack, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1),
                Padding = new Thickness(18, 16, 18, 18), Margin = new Thickness(0, 8, 0, 6)
            };
            guideCard.SetResourceReference(Border.BackgroundProperty, "Soft");
            guideCard.SetResourceReference(Border.BorderBrushProperty, "AccentBorder");
            content.Children.Add(guideCard);
            content.Children.Add(destination);
            content.Children.Add(existing);

            existing.Children.Add(CopyCard("手动打开密码管理器", settingsUrl, "浏览器设置地址",
                "复制地址", "CopySettingsUrl", $"请在 {browser} 地址栏粘贴并打开，然后回来点「只复制接收路径」。"));
            ToolHeading(existing, "已经导出过密码？");
            var select = ActionButton("选择 CSV…", "PickExport", SelectFile);
            select.Margin = new Thickness(0);
            AddToolRow(existing, "从本机文件导入", "已有的 CSV 可能留下明文。导入后的覆盖和删除无法保证物理擦除。", select);
            existing.Children.Add(CreateDropZone("将导出的 CSV 文件拖放到此处", "支持 Chrome / Edge 标准导出格式 · 仅限本机单个文件", "DropCsvZone"));

            void Start(bool openBrowser)
            {
                if (transfer != null) return;
                try { transfer = new BrowserTransfer(directory, browser, Environment.TickCount64); }
                catch (Exception) { Message("无法创建 EFS 加密接收目录。请检查 Windows 版本、文件系统和权限。未复制接收路径。", true); return; }
                string destPath = transfer.Destination;
                note.Text = "请在 5 分钟内直接另存到此 EFS 加密目录。不要从别处移动文件。读取后将尝试删除临时 CSV。";
                stepHost.Content = StepBar(2);
                existing.Children.Clear();
                actions.Children.Clear();
                actions.Children.Add(ActionButton("取消接收", "CancelTransfer", () => Home("已取消接收，个人库未更改。")));

                destination.Children.Add(CopyCard("接收路径 · 在「另存为」文件名栏按 Ctrl+V", destPath,
                    "本次导出的完整接收路径", "重新复制路径", "CopyDestination",
                    "已重新复制接收路径，请在「另存为」文件名栏按 Ctrl+V 粘贴。"));
                destination.Children.Add(CopyCard("浏览器没有自动打开密码管理器？", settingsUrl,
                    "浏览器设置地址", "复制地址", "CopySettingsUrl",
                    $"已复制 {browser} 设置地址，请粘贴到浏览器地址栏打开，随后再点击上方的「重新复制路径」。",
                    $"在 {browser} 地址栏打开下方地址，导出前再点上方「重新复制路径」。"));
                destination.Children.Add(CreateDropZone("顺手存到了桌面或下载文件夹？", "可直接把导出的 CSV 拖到这里，无需取消重来", "WaitingDropZone"));

                poll.Start();
                try { copy(destPath); }
                catch (Exception) { Message("未能复制接收路径，请点「重新复制路径」并核对后再保存。", true); return; }
                Message(openBrowser
                    ? "已复制接收路径。如果只打开了新标签页，请用下方的设置地址打开密码管理器，再重新复制路径。"
                    : $"已复制接收路径，请切回 {browser} 导出。保存后回到这里核对。");
                if (!openBrowser) return;
                try { launch(browser); }
                catch (Exception) { Message($"请手动打开 {browser}。接收路径已复制，锁定后将取消接收。", true); }
            }

            void SelectFile()
            {
                if (transfer != null) return;
                try
                {
                    string? file = pick();
                    if (!Active || file == null) return;
                    if (BrowserTransfer.IsAutomaticPath(directory, file))
                    {
                        Message("这是自动接收目录，请选择独立保存的文件。", true);
                        return;
                    }
                    var bytes = SelectedExport.Read(file, out var selection);
                    PreviewExport(bytes, selection);
                }
                catch (Exception ex) { if (Current) Message(ImportError(ex) + " 请检查原文件。", true); }
            }
        }

        void Receive()
        {
            if (!Current || working) return;
            if (!owner.Ready) { owner.ClearVault("会话已变化，已取消接收。"); return; }
            if (pendingCompletion is { } completed)
            {
                if (foreground()) Home(completed.Message, completed.Source, completed.Cleanup);
                return;
            }
            if (pendingReview is { } ready)
            {
                if (foreground()) Review(ready.Plan, ready.Selection);
                return;
            }
            if (transfer == null) return;
            try
            {
                var bytes = transfer.TryReceive(Environment.TickCount64);
                if (bytes == null) return;
                StopTransfer();
                PreviewExport(bytes, selection: null);
            }
            catch (Exception ex)
            {
                Offer(source);
                Message(ex is TimeoutException ? "接收已超时。请重新获取路径。" : ImportError(ex), true);
            }
        }

        static string ImportError(Exception ex) => (ex as InvalidDataException)?.Message switch {
            "TRANSFER_UNPROTECTED" => "文件未继承 EFS 加密，已停止导入。请检查原保存位置，明文可能仍有残留。",
            "INPUT_SIZE" => "文件超过 2 MiB，请分批导入。",
            "FIELD_SIZE" or "ROW_LIMIT" or "VAULT_CAPACITY" => "每个字段最多 16,384 个字符，个人库最多保存 10,000 条。",
            "HEADER" or "COLUMN_COUNT" or "CSV_SYNTAX" => "CSV 表头、列数或引号有误，请从浏览器重新导出。",
            "INPUT_ENCODING" or "NUL_CHARACTER" => "文件不是有效的 UTF-8 文本，请使用浏览器原始导出文件。",
            _ => "无法读取导出内容。请使用本机固定磁盘上未被占用的 CSV 文件。"
        };

        async void PreviewExport(byte[] bytes, SelectedExport? selection)
        {
            acceptingDrop = false;
            working = true;
            ShowPage($"核对 {source} 密码", "正在读取本次导出…");
            try
            {
                var target = store!;
                var plan = await Task.Run(() => target.PreviewImport(bytes, source));
                if (!Current) return;
                if (foreground()) Review(plan, selection);
                else
                {
                    // Finish consuming the temporary file while the browser has focus, notify via
                    // taskbar flash, and keep sites and account labels hidden until the user returns.
                    ShowPage($"核对 {source} 密码", selection == null
                        ? "文件已接收。请返回 Entryleaf 查看预览，并检查是否有清理提醒。"
                        : "文件已读取，原文件仍保留。请返回 Entryleaf 查看预览。");
                    pendingReview = (plan, selection);
                    poll.Start();
                    owner.NotifyReceived();
                }
            }
            catch (Exception ex)
            {
                if (!Current) return;
                Offer(source);
                Message(ImportError(ex) + (selection == null ? " 请重新发起接收。" : " 原文件仍保留。"), true);
            }
            finally { CryptographicOperations.ZeroMemory(bytes); working = false; }
        }
    }
}
