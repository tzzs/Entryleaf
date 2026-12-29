using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Product = Entryleaf.WindowsBrowserSources.Product;

namespace Entryleaf;

public partial class Shell
{
    sealed partial class PersonalPage
    {
        void Home(string message = "", Product? justImported = null, SelectedExport? cleanupCandidate = null)
        {
            acceptingDrop = false;
            var listings = store!.Listings;
            ShowPage($"已保存 {listings.Length} 个账号", "离开此页时会锁定个人库。导入不会更改浏览器中的密码。");
            Message(message);

            if (cleanupCandidate != null)
            {
                var cleanBox = new Border {
                    CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
                    Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 12, 0, 4)
                };
                cleanBox.SetResourceReference(Border.BackgroundProperty, "DangerSoft");
                cleanBox.SetResourceReference(Border.BorderBrushProperty, "DangerBorder");
                var delete = ActionButton("覆盖并删除 CSV", "DeleteImportedCsv", () => {
                    bool removed = cleanupCandidate.TryDelete(out bool overwritten);
                    if (removed) cleanBox.Visibility = Visibility.Collapsed;
                    Message(!removed ? "未删除 CSV。请检查文件是否被移动、修改、占用或禁止写入。"
                        : overwritten ? "已覆盖并请求删除该 CSV。旧数据块或其他副本仍可能保留明文。"
                        : "已请求删除 CSV，但无法确认覆盖完成。请检查原位置，明文可能仍有残留。", !overwritten);
                });
                delete.SetResourceReference(Control.ForegroundProperty, "Danger");
                delete.SetResourceReference(Control.BorderBrushProperty, "DangerBorder");
                cleanBox.Child = ToolRow("清理刚才导入的明文 CSV", "请先核对记录。将尝试覆盖并删除未变化的原文件，无法保证物理擦除。",
                    delete, "Danger");
                content.Children.Add(cleanBox);
            }

            if (justImported is Product done)
            {
                Product other = done == Product.Chrome ? Product.Edge : Product.Chrome;
                if (!listings.Any(r => r.Source == other))
                {
                    var nextBtn = ActionButton($"继续导入 {other}  →", "ContinueOtherBrowser", () => Offer(other), true);
                    var nextRow = ToolRow($"已完成 {done} 迁移", $"还要把 {other} 保存的密码一并合并到个人库吗？",
                        nextBtn, "Accent");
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
            var controls = new WrapPanel();
            if (listings.Length > 0) controls.Children.Add(ActionButton("创建加密备份…", "BackupPersonal", BackupPage));
            controls.Children.Add(ActionButton("更改主密码…", "ChangeMaster", ChangeMasterPage));
            content.Children.Add(controls);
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
                FontSize = 13.5, FontFamily = new FontFamily("Cascadia Mono, Consolas")
            };
            details.SetResourceReference(Control.ForegroundProperty, "Ink");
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
                try { details.Show(store!.Reveal(item.Index)); }
                catch (System.Security.Cryptography.CryptographicException)
                {
                    Message("无法安全显示凭据，请稍后再试。", true);
                    return;
                }
                detailsCard.Visibility = Visibility.Visible;
                show.Content = "隐藏";
                AutomationProperties.SetName(show, "隐藏账号和密码");
                hide = () => {
                    details.Clear();
                    detailsCard.Visibility = Visibility.Collapsed;
                    show.Content = "显示 15 秒";
                    AutomationProperties.SetName(show, "显示账号和密码 15 秒");
                };
                reveal.Start();
            }
        }
    }
}
