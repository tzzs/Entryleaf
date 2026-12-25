using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Product = Entryleaf.WindowsBrowserSources.Product;

namespace Entryleaf;

public partial class Shell
{
    sealed partial class PersonalPage
    {
        Product source;
        (BrowserImport Plan, bool Received, string? SelectedPath)? pendingReview;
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
            return field;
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
                byte[] bytes = BrowserTransfer.ReadSelected(path);
                StopTransfer();
                PreviewExport(bytes, received: false, selectedPath: path);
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
            var note = ToolText("点击下方按钮后，接收路径会自动复制。在「另存为」文件名栏按 Ctrl+V 粘贴并回车保存即可自动接管（5 分钟有效，读取后立即删除临时文件）。", 13, false, "Muted");
            note.Margin = new Thickness(0, 6, 0, 0);
            note.LineHeight = 19;
            guideStack.Children.Add(note);
            var destination = new StackPanel();
            var existing = new StackPanel();
            var actions = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            actions.Children.Add(ActionButton($"复制路径并打开 {browser}", "ReceiveExport", Start, true));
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

            ToolHeading(existing, "已经导出过密码？");
            var select = ActionButton("选择 CSV…", "PickExport", SelectFile);
            select.Margin = new Thickness(0);
            AddToolRow(existing, "从本机文件导入", "或将导出的 CSV 直接拖放到下方区域。导入后可一键删除明文副本。", select);
            existing.Children.Add(CreateDropZone("将导出的 CSV 文件拖放到此处", "支持 Chrome / Edge 标准导出格式 · 仅限本机单个文件", "DropCsvZone"));

            void Start()
            {
                try { transfer = new BrowserTransfer(directory, browser, Environment.TickCount64); }
                catch (Exception) { Message("无法创建接收目录。请检查文件权限，或选择已有的 CSV。", true); return; }
                string destPath = transfer.Destination;
                string settingsUrl = WindowsBrowserSources.SettingsAddress(browser);
                stepHost.Content = StepBar(2);
                existing.Visibility = Visibility.Collapsed;
                actions.Children.Clear();
                actions.Children.Add(ActionButton("取消接收", "CancelTransfer", () => Home("已取消接收，个人库未更改。")));

                var pathCard = new StackPanel();
                var pathHeader = new DockPanel();
                var recopy = ActionButton("重新复制路径", "CopyDestination", () => {
                    try { CopyText(destPath); Message("已重新复制接收路径，请在「另存为」文件名栏按 Ctrl+V 粘贴。"); }
                    catch (Exception) { Message("无法访问剪贴板，请手动复制下方路径。", true); }
                });
                recopy.Margin = new Thickness(8, 0, 0, 0);
                recopy.MinHeight = 30;
                recopy.Padding = new Thickness(11, 3, 11, 3);
                recopy.FontSize = 12.5;
                DockPanel.SetDock(recopy, Dock.Right);
                pathHeader.Children.Add(recopy);
                pathHeader.Children.Add(ToolText("接收路径 · 在「另存为」文件名栏按 Ctrl+V", 13, true));
                pathCard.Children.Add(pathHeader);
                pathCard.Children.Add(CopyableText(destPath, "本次导出的完整接收路径"));

                var destBox = new Border {
                    Child = pathCard, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1),
                    Padding = new Thickness(16, 14, 16, 15), Margin = new Thickness(0, 8, 0, 6)
                };
                destBox.SetResourceReference(Border.BackgroundProperty, "Card");
                destBox.SetResourceReference(Border.BorderBrushProperty, "SoftEdge");
                destination.Children.Add(destBox);

                var urlCard = new StackPanel();
                var urlHeader = new DockPanel();
                var copyUrl = ActionButton("复制地址", "CopySettingsUrl", () => {
                    try { CopyText(settingsUrl); Message($"已复制 {browser} 设置地址，请粘贴到浏览器地址栏打开，随后再点击上方的「重新复制路径」。"); }
                    catch (Exception) { Message("无法访问剪贴板，请手动复制下方地址。", true); }
                });
                copyUrl.Margin = new Thickness(8, 0, 0, 0);
                copyUrl.MinHeight = 30;
                copyUrl.Padding = new Thickness(11, 3, 11, 3);
                copyUrl.FontSize = 12.5;
                DockPanel.SetDock(copyUrl, Dock.Right);
                urlHeader.Children.Add(copyUrl);
                urlHeader.Children.Add(ToolText("浏览器没有自动打开密码管理器？", 13, true));
                urlCard.Children.Add(urlHeader);
                var urlHint = ToolText($"在 {browser} 地址栏打开下方地址，导出前再点上方「重新复制路径」。", 12.5, false, "Muted");
                urlHint.Margin = new Thickness(0, 4, 0, 0);
                urlCard.Children.Add(urlHint);
                urlCard.Children.Add(CopyableText(settingsUrl, "浏览器设置地址"));

                var urlBox = new Border {
                    Child = urlCard, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1),
                    Padding = new Thickness(16, 14, 16, 15), Margin = new Thickness(0, 4, 0, 6)
                };
                urlBox.SetResourceReference(Border.BackgroundProperty, "Card");
                urlBox.SetResourceReference(Border.BorderBrushProperty, "SoftEdge");
                destination.Children.Add(urlBox);

                destination.Children.Add(CreateDropZone("顺手存到了桌面或下载文件夹？", "可直接把导出的 CSV 拖到这里，无需取消重来", "WaitingDropZone"));

                poll.Start();
                Message($"正在等待 {browser} 保存。保存后会自动接管并提醒你切回核对。");
                try { launch(browser, destPath); }
                catch (Exception) { Message($"请手动打开 {browser}，并复制下方的接收路径。锁定后将取消接收。", true); }
            }

            void SelectFile()
            {
                if (transfer != null) return;
                try
                {
                    string? file = pick();
                    if (!Active || file == null) return;
                    PreviewExport(BrowserTransfer.ReadSelected(file), received: false, selectedPath: file);
                }
                catch (Exception ex) { if (Current) Message(ImportError(ex) + " 请检查原文件。", true); }
            }
        }

        void Receive()
        {
            if (!Current || working) return;
            if (!owner.Ready) { owner.ClearVault("会话已变化，已取消接收。"); return; }
            if (pendingReview is { } ready)
            {
                if (foreground()) Review(ready.Plan, ready.Received, ready.SelectedPath);
                return;
            }
            if (transfer == null) return;
            try
            {
                var bytes = transfer.TryReceive(Environment.TickCount64);
                if (bytes == null) return;
                StopTransfer();
                PreviewExport(bytes, received: true, selectedPath: null);
            }
            catch (Exception ex)
            {
                Offer(source);
                Message(ex is TimeoutException ? "接收已超时。请重新获取路径。" : ImportError(ex), true);
            }
        }

        static string ImportError(Exception ex) => (ex as InvalidDataException)?.Message switch {
            "INPUT_SIZE" => "文件超过 2 MiB，请分批导入。",
            "FIELD_SIZE" or "ROW_LIMIT" or "VAULT_CAPACITY" => "每个字段最多 16,384 个字符，个人库最多保存 10,000 条。",
            "HEADER" or "COLUMN_COUNT" or "CSV_SYNTAX" => "CSV 表头、列数或引号有误，请从浏览器重新导出。",
            "INPUT_ENCODING" or "NUL_CHARACTER" => "文件不是有效的 UTF-8 文本，请使用浏览器原始导出文件。",
            _ => "无法读取导出内容。请使用本机固定磁盘上未被占用的 CSV 文件。"
        };

        async void PreviewExport(byte[] bytes, bool received, string? selectedPath)
        {
            acceptingDrop = false;
            working = true;
            ShowPage($"核对 {source} 密码", "正在读取本次导出…");
            try
            {
                var original = store!.Rows;
                var plan = await Task.Run(() => BrowserImport.Preview(bytes, source, original));
                if (!Current) return;
                if (foreground()) Review(plan, received, selectedPath);
                else
                {
                    // Finish consuming the temporary file while the browser has focus, notify via
                    // taskbar flash, and keep sites and account labels hidden until the user returns.
                    ShowPage($"核对 {source} 密码", "文件已接收并安全移除临时明文。请返回 Entryleaf 查看预览。");
                    pendingReview = (plan, received, selectedPath);
                    poll.Start();
                    owner.NotifyReceived();
                }
            }
            catch (Exception ex)
            {
                if (!Current) return;
                Offer(source);
                Message(ImportError(ex) + (received ? " 请重新发起接收。" : " 原文件仍保留。"), true);
            }
            finally { CryptographicOperations.ZeroMemory(bytes); working = false; }
        }

        void Review(BrowserImport plan, bool received, string? selectedPath)
        {
            acceptingDrop = false;
            var added = plan.Added;
            var conflicts = plan.Conflicts;
            var replacements = new HashSet<int>();
            string summary = $"新增 {added.Length}    密码冲突 {conflicts.Length}    重复 {plan.Duplicates}    跳过 {plan.Skipped}";
            ShowPage($"核对 {source} 密码", summary);
            content.Children.Add(StepBar(3));

            var metrics = new UniformGrid { Columns = 2, Margin = new Thickness(-4, 4, -4, 4) };
            void Stat(string label, int value, string tone)
            {
                var stack = new StackPanel();
                var num = ToolText(value.ToString(), 20, true, tone);
                num.FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
                stack.Children.Add(num);
                stack.Children.Add(ToolText(label, 12, false, "Muted"));
                var tile = new Border {
                    Child = stack, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1),
                    Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(4)
                };
                tile.SetResourceReference(Border.BackgroundProperty, "Card");
                tile.SetResourceReference(Border.BorderBrushProperty, "SoftEdge");
                metrics.Children.Add(tile);
            }
            Stat("将新增账号", added.Length, added.Length > 0 ? "Accent" : "Ink");
            Stat("密码冲突", conflicts.Length, conflicts.Length > 0 ? "Star" : "Ink");
            Stat("跳过重复", plan.Duplicates, "Muted");
            Stat("无效或歧义跳过", plan.Skipped, "Muted");
            content.Children.Add(metrics);

            if (plan.Skipped > 0)
                content.Children.Add(ToolText($"跳过的记录中，{plan.Ambiguous} 条在文件内存在同站同名的不同密码，其余网址无效、不受支持或密码为空。", 12.5, false, "Muted"));
            if (conflicts.Length > 0)
                content.Children.Add(ToolText("冲突项默认保留原记录。勾选后将使用导入的整条记录，包括密码、网址和备注。", 13));
            if (!received)
                content.Children.Add(ToolBanner("所选 CSV 仍含明文密码。确认导入后可一键删除该文件，或自行清理。", "Danger", "DangerSoft", "DangerBorder"));

            var actions = new WrapPanel();
            var commit = ActionButton("确认导入", "CommitPersonal", Commit, true);
            actions.Children.Add(commit);
            actions.Children.Add(ActionButton("取消", "CancelPersonal", () => Home("已取消，个人库未更改。")));
            content.Children.Add(actions);

            bool fits = store!.Count + added.Length <= Import.MaxRows;
            void Update()
            {
                commit.IsEnabled = fits && added.Length + replacements.Count > 0;
                Message(!fits ? "导入后会超过 10,000 条，无法提交。" :
                    added.Length + conflicts.Length == 0 ? "没有需要写入的记录。" :
                    $"确认后将新增 {added.Length} 条，替换 {replacements.Count} 条。", !fits);
            }
            Update();

            Action? refreshPage = null;
            if (conflicts.Length > 0)
            {
                var bulk = new WrapPanel { Margin = new Thickness(0, 6, 0, 2) };
                var useAll = ActionButton("全部使用导入值", "ReplaceAllPersonal", () => {
                    for (int i = 0; i < conflicts.Length; i++) replacements.Add(i);
                    Update();
                    refreshPage?.Invoke();
                });
                useAll.MinHeight = 32;
                useAll.Padding = new Thickness(12, 4, 12, 4);
                useAll.FontSize = 12.5;
                var keepAll = ActionButton("全部保留原记录", "KeepAllPersonal", () => {
                    replacements.Clear();
                    Update();
                    refreshPage?.Invoke();
                });
                keepAll.MinHeight = 32;
                keepAll.Padding = new Thickness(12, 4, 12, 4);
                keepAll.FontSize = 12.5;
                bulk.Children.Add(useAll);
                bulk.Children.Add(keepAll);
                content.Children.Add(bulk);
            }

            refreshPage = Pages(content, conflicts.Length + added.Length, (panel, index) => {
                bool conflict = index < conflicts.Length;
                var item = conflict ? conflicts[index] : added[index - conflicts.Length];
                if (!conflict) { AddToolRow(panel, item.Origin, item.Masked, ToolText("新增", 13, true, "Accent")); return; }
                var check = new CheckBox { Content = "使用导入值", IsChecked = replacements.Contains(index), MinHeight = 32,
                    VerticalContentAlignment = VerticalAlignment.Center };
                check.SetResourceReference(Control.ForegroundProperty, "Ink");
                AutomationProperties.SetName(check, item.Origin + " " + item.Masked + " 使用导入值");
                AutomationProperties.SetAutomationId(check, "ReplacePersonal" + index);
                check.Checked += ChooseReplacement;
                check.Unchecked += ChooseReplacement;
                AddToolRow(panel, item.Origin, item.Masked + " · 密码冲突", check);

                void ChooseReplacement(object sender, RoutedEventArgs e)
                {
                    bool previous = replacements.Contains(index);
                    if (check.IsChecked == previous) return;
                    if (working || !check.IsEnabled || !check.IsVisible || !Active)
                    {
                        check.IsChecked = previous;
                        return;
                    }
                    if (check.IsChecked == true) replacements.Add(index);
                    else replacements.Remove(index);
                    Update();
                }
            });

            async void Commit()
            {
                if (added.Length + replacements.Count == 0 || !Active) return;
                var target = store!;
                working = true;
                content.IsEnabled = false;
                Message("正在加密并核对写入结果…");
                try
                {
                    var rows = plan.Merge(replacements);
                    await Task.Run(() => target.Save(rows));
                    if (Current)
                    {
                        string note = received ? "" : " 如不再需要原始 CSV，可点击下方按钮立即删除。";
                        Home($"已从 {source} 新增 {added.Length} 条，替换 {replacements.Count} 条。" + note,
                            justImported: source, cleanupCandidate: received ? null : selectedPath);
                    }
                }
                catch (PersonalVaultChangedException)
                {
                    if (Current) owner.ClearVault("个人库已被其他窗口更改。请重新解锁并核对后再导入。");
                }
                catch (Exception)
                {
                    if (Current) owner.ClearVault("无法确认写入结果。请重新打开个人库，检查文件权限和容量。");
                }
                finally { working = false; content.IsEnabled = true; }
            }
        }

        void Home(string message = "", Product? justImported = null, string? cleanupCandidate = null)
        {
            acceptingDrop = false;
            var listings = store!.Listings;
            ShowPage($"已保存 {listings.Length} 个账号", "离开此页时会锁定个人库。导入不会更改浏览器中的密码。");
            Message(message);

            if (!string.IsNullOrEmpty(cleanupCandidate))
            {
                var cleanStack = new DockPanel();
                var cleanBox = new Border {
                    Child = cleanStack, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
                    Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 12, 0, 4)
                };
                cleanBox.SetResourceReference(Border.BackgroundProperty, "DangerSoft");
                cleanBox.SetResourceReference(Border.BorderBrushProperty, "DangerBorder");
                var delete = ActionButton("删除明文 CSV", "DeleteImportedCsv", () => {
                    bool removed = BrowserTransfer.TryDeleteSelected(cleanupCandidate);
                    cleanBox.Visibility = Visibility.Collapsed;
                    Message(removed ? "已删除刚才导入的明文 CSV 文件。" : "未能删除原文件（可能已被移动或正在占用），请自行检查并清理。", !removed);
                });
                delete.Margin = new Thickness(12, 0, 0, 0);
                delete.SetResourceReference(Control.ForegroundProperty, "Danger");
                delete.SetResourceReference(Control.BorderBrushProperty, "DangerBorder");
                DockPanel.SetDock(delete, Dock.Right);
                cleanStack.Children.Add(delete);
                var cleanLabels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                cleanLabels.Children.Add(ToolText("清理刚才导入的明文 CSV", 13.5, true, "Danger"));
                var cleanHelp = ToolText("密码已安全加密入库，建议立即删除原明文文件。", 12.5, false, "Muted");
                cleanHelp.Margin = new Thickness(0, 3, 0, 0);
                cleanLabels.Children.Add(cleanHelp);
                cleanStack.Children.Add(cleanLabels);
                content.Children.Add(cleanBox);
            }

            if (justImported is Product done)
            {
                Product other = done == Product.Chrome ? Product.Edge : Product.Chrome;
                if (!listings.Any(r => r.Source == other))
                {
                    var nextRow = new DockPanel();
                    var nextBtn = ActionButton($"继续导入 {other}  →", "ContinueOtherBrowser", () => Offer(other), true);
                    nextBtn.Margin = new Thickness(12, 0, 0, 0);
                    DockPanel.SetDock(nextBtn, Dock.Right);
                    nextRow.Children.Add(nextBtn);
                    var nextLabels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    nextLabels.Children.Add(ToolText($"已完成 {done} 迁移", 14, true, "Accent"));
                    var nextHelp = ToolText($"还要把 {other} 保存的密码一并合并到个人库吗？", 12.5, false, "Muted");
                    nextHelp.Margin = new Thickness(0, 3, 0, 0);
                    nextLabels.Children.Add(nextHelp);
                    nextRow.Children.Add(nextLabels);
                    var nextCard = new Border {
                        Child = nextRow, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1),
                        Padding = new Thickness(16, 13, 16, 13), Margin = new Thickness(0, 10, 0, 2)
                    };
                    nextCard.SetResourceReference(Border.BackgroundProperty, "Soft");
                    nextCard.SetResourceReference(Border.BorderBrushProperty, "AccentBorder");
                    content.Children.Add(nextCard);
                }
            }

            owner.BrowserAvailability(content, browser => { if (!working && Active) Offer(browser); });
            if (listings.Length == 0) return;
            ToolHeading(content, "按网站或用户名查找");
            var query = new TextBox { MaxLength = 128, IsUndoEnabled = false, Padding = new Thickness(12, 0, 12, 0),
                Style = (Style)owner.FindResource("Field"), FontSize = 14, Height = 40 };
            AutomationProperties.SetName(query, "搜索个人库的网站或用户名");
            AutomationProperties.SetAutomationId(query, "FindPersonal");
            content.Children.Add(query);
            var results = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            content.Children.Add(results);
            query.TextChanged += (_, _) => Refresh();
            Refresh();
            void Refresh()
            {
                Conceal();
                results.Children.Clear();
                string term = query.Text.Trim();
                var matches = term.Length == 0 ? listings : store!.Search(term);
                if (matches.Length == 0) results.Children.Add(ToolText("没有匹配的账号。"));
                Pages(results, matches.Length, (panel, index) => DisplayRow(panel, matches[index], index));
            }
        }

        void DisplayRow(Panel panel, VaultListing item, int index)
        {
            var details = new ProtectedTextBlock {
                Text = "", FontSize = 13.5, TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"), LineHeight = 22
            };
            details.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            AutomationProperties.SetAutomationId(details, "SecretDisplay" + index);
            var detailsCard = new Border {
                Child = details, Visibility = Visibility.Collapsed, CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1), Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 6, 0, 10)
            };
            detailsCard.SetResourceReference(Border.BackgroundProperty, "Soft");
            detailsCard.SetResourceReference(Border.BorderBrushProperty, "AccentBorder");
            Button show = null!;
            show = ActionButton("显示 15 秒", "RevealPersonal" + index, Toggle);
            show.Margin = new Thickness(0);
            AutomationProperties.SetName(show, "显示账号和密码 15 秒");
            AddToolRow(panel, item.Origin, item.Masked + " · " + item.Source, show);
            panel.Children.Add(detailsCard);
            void Toggle()
            {
                bool visible = detailsCard.IsVisible;
                Conceal();
                if (visible) return;
                var secret = store!.Reveal(item.Index);
                details.Text = $"用户名    {secret.Username}\n密码    {secret.Password}" + (secret.Note.Length > 0 ? "\n备注    " + secret.Note : "");
                detailsCard.Visibility = Visibility.Visible;
                show.Content = "隐藏";
                AutomationProperties.SetName(show, "隐藏账号和密码");
                hide = () => {
                    details.Text = "";
                    detailsCard.Visibility = Visibility.Collapsed;
                    show.Content = "显示 15 秒";
                    AutomationProperties.SetName(show, "显示账号和密码 15 秒");
                };
                reveal.Start();
            }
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
