using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Entryleaf;

public partial class Shell
{
    sealed partial class PersonalPage
    {
        void Review(PersonalVault.ImportReview plan, SelectedExport? selection)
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
            if (selection != null)
                content.Children.Add(ToolBanner("所选 CSV 仍含明文密码。取消或没有可导入记录时，请自行检查并清理原文件。", "Danger", "DangerSoft", "DangerBorder"));

            var actions = new WrapPanel();
            var commit = ActionButton("确认导入", "CommitPersonal", Commit, true);
            actions.Children.Add(commit);
            actions.Children.Add(ActionButton("取消", "CancelPersonal", () => Home("已取消，个人库未更改。")));
            content.Children.Add(actions);

            bool fits = store!.Count + added.Length <= Csv.MaxRows;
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
                void BulkAction(string title, string id, bool replace)
                {
                    var button = ActionButton(title, id, () => {
                        if (replace) replacements.UnionWith(Enumerable.Range(0, conflicts.Length));
                        else replacements.Clear();
                        Update();
                        refreshPage?.Invoke();
                    });
                    button.MinHeight = 32;
                    button.Padding = new Thickness(12, 4, 12, 4);
                    button.FontSize = 12.5;
                    bulk.Children.Add(button);
                }
                BulkAction("全部使用导入值", "ReplaceAllPersonal", true);
                BulkAction("全部保留原记录", "KeepAllPersonal", false);
                content.Children.Add(bulk);
            }

            var collisions = new HashSet<(string, string)>();
            if (conflicts.Length > 0)
            {
                var seen = new HashSet<(string, string)>();
                foreach (var label in store.Listings.Select(r => (r.Origin, r.Masked))
                    .Concat(added.Select(r => (r.Origin, r.Masked))))
                    if (!seen.Add(label)) collisions.Add(label);
            }
            refreshPage = Pages(content, conflicts.Length + added.Length, (panel, index) => {
                bool conflict = index < conflicts.Length;
                var item = conflict ? conflicts[index] : added[index - conflicts.Length];
                if (!conflict) { AddToolRow(panel, item.Origin, item.Masked, ToolText("新增", 13, true, "Accent")); return; }
                var check = new CheckBox { Content = "使用导入值", IsChecked = replacements.Contains(index), MinHeight = 32,
                    VerticalContentAlignment = VerticalAlignment.Center };
                check.SetResourceReference(Control.ForegroundProperty, "Ink");
                bool ambiguous = collisions.Contains((item.Origin, item.Masked));
                string label = ambiguous ? $"{item.Masked} · 冲突 {index + 1}" : item.Masked + " · 密码冲突";
                AutomationProperties.SetName(check, item.Origin + " " + label + " 使用导入值");
                AutomationProperties.SetAutomationId(check, "ReplacePersonal" + index);
                check.Checked += ChooseReplacement;
                check.Unchecked += ChooseReplacement;
                if (ambiguous) AddConflictChoice(panel, plan, item, label, index, check);
                else AddToolRow(panel, item.Origin, label, check);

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
                Conceal();
                working = true;
                content.IsEnabled = false;
                Message("正在加密并核对写入结果…");
                try
                {
                    var selected = new HashSet<int>(replacements);
                    await Task.Run(() => plan.Commit(selected));
                    if (Current)
                    {
                        bool offerCleanup = selection?.CanDelete == true;
                        string note = selection == null ? "" : !offerCleanup
                            ? " 无法确认原 CSV 的文件标识，请自行检查并清理明文文件。"
                            : plan.Skipped > 0 || replacements.Count < conflicts.Length
                                ? " 原 CSV 中有未导入的记录。请先核对这些记录，再清理明文文件。"
                                : " 原 CSV 仍含明文密码。";
                        string summary = $"已从 {source} 新增 {added.Length} 条，替换 {replacements.Count} 条。" + note;
                        var cleanup = offerCleanup ? selection : null;
                        if (foreground()) Home(summary, justImported: source, cleanupCandidate: cleanup);
                        else
                        {
                            ShowPage("导入已完成", selection == null ? "请返回 Entryleaf 核对保存结果。"
                                : "原 CSV 仍含明文。请返回 Entryleaf 核对后清理。");
                            pendingCompletion = (summary, source, cleanup);
                            poll.Start();
                            owner.NotifyReceived();
                        }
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

        // Two accounts at the same site may have the same masked label. Allow
        // explicit, short-lived verification without showing a password or note.
        void AddConflictChoice(Panel panel, PersonalVault.ImportReview plan, VaultListing item,
            string label, int index, CheckBox check)
        {
            var controls = new StackPanel();
            var display = new ProtectedTextBlock { Visibility = Visibility.Collapsed,
                Margin = new Thickness(12, 4, 12, 8), FontSize = 14 };
            display.SetResourceReference(Control.ForegroundProperty, "Ink");
            AutomationProperties.SetAutomationId(display, "ConflictUsername" + index);
            string prompt = $"核对冲突 {index + 1} 的用户名 15 秒";
            Button verify = null!;
            verify = ActionButton("核对用户名", "CheckConflict" + index, () => {
                bool wasVisible = display.IsVisible;
                Conceal();
                if (wasVisible) return;
                try { display.Show(plan.ConflictUsername(index)); }
                catch (System.Security.Cryptography.CryptographicException)
                {
                    Message("无法安全显示用户名，请稍后再试。", true);
                    return;
                }
                display.Visibility = Visibility.Visible;
                verify.Content = "隐藏用户名";
                AutomationProperties.SetName(verify, "隐藏用户名");
                hide = () => {
                    display.Clear();
                    display.Visibility = Visibility.Collapsed;
                    verify.Content = "核对用户名";
                    AutomationProperties.SetName(verify, prompt);
                };
                reveal.Start();
            });
            AutomationProperties.SetName(verify, prompt);
            verify.Margin = new Thickness(0);
            controls.Children.Add(check);
            controls.Children.Add(verify);
            AddToolRow(panel, item.Origin, label, controls);
            panel.Children.Add(display);
        }
    }
}
