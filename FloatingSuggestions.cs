using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Entryleaf;

public partial class Shell
{
    int highlightedSuggestion;

    const string SuggestionsOff = "登录建议已关闭，可在账号目录的「设置」中开启。";
    const string EmptySiteHint = "本站暂无演示账号，请切换网站或添加账号。";
    string LoginHint => !suggestionsEnabled ? SuggestionsOff :
        accounts.Length == 0 ? EmptyVaultHint :
        !accounts.Any(a => a.Origin == target.Origin) ? EmptySiteHint :
        "点击账号框查看本站建议。";

    void RefreshSuggestionHelp()
    {
        string help = !suggestionsEnabled ? SuggestionsOff :
            HasReview ? "确认或取消导入后可使用登录建议。" :
            !locked && !accounts.Any(a => a.Origin == target.Origin) ? LoginHint :
            "单击建议填入，或用方向键选择后按 Enter 填入。Esc 收起，不会提交。";
        AutomationProperties.SetHelpText(Login, help);
    }

    // The host owns the surface. Suggestions never become a second focus target.
    void HideCards()
    {
        ++generation;
        SuggestionSurface.Visibility = Cards.Visibility = Visibility.Collapsed;
        Cards.Children.Clear();
        SuggestionHost.Text = "";
        selected = -1;
        highlightedSuggestion = 0;
        if (!locked) Feedback.Text = suggestionsEnabled ? "" : SuggestionsOff;
    }

    bool CanSuggest => suggestionsEnabled && !locked && !busy && !managing &&
        !HasReview && confirmAction == null && Login.IsKeyboardFocused;

    static bool PrefixMatches(string alias, string prefix) =>
        alias.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
        (alias.StartsWith("demo-", StringComparison.Ordinal) &&
         alias.AsSpan(5).StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    void ShowCards()
    {
        // ClearVault may itself clear Login and re-enter this handler after locking.
        if (!locked && CheckIdle(Environment.TickCount64)) return;
        HideCards();
        if (!CanSuggest)
        {
            if (!locked && HasReview && accounts.Length == 0) Feedback.Text = LoginHint;
            return;
        }
        if (disk != null && !storage.Current(disk))
        {
            ClearVault("文件已变更，请重新解锁。");
            return;
        }
        if (!Ready || !target.IsCurrent())
        {
            Feedback.Text = "无法确认目标或密码框已有内容。";
            return;
        }

        var adapter = target;
        int token = generation;
        string domain = adapter.Origin["https://".Length..];
        string prefix = Login.Text;
        var records = accounts;
        // Sort indices only. No password-bearing account is attached to a button.
        var matches = Enumerable.Range(0, records.Length)
            .Where(i => records[i].Origin == adapter.Origin && PrefixMatches(records[i].Username, prefix))
            .Select(i => (Index: i, Pinned: favorites.Contains(domain + "/" + records[i].Username)))
            .OrderByDescending(m => prioritizeFavorites && m.Pinned)
            .ToArray();
        if (matches.Length == 0)
        {
            Feedback.Text = records.Any(a => a.Origin == adapter.Origin)
                ? "没有匹配账号，清空账号框可重新选择。" : LoginHint;
            return;
        }

        foreach (var match in matches)
        {
            int position = Cards.Children.Count;
            var item = records[match.Index];
            var card = CreateCard(item, position + 1, matches.Length, match.Pinned);
            ConnectSuggestion(card, position, token, adapter, match.Index, item.Username);
            Cards.Children.Add(card);
        }
        SuggestionHost.Text = domain;
        SuggestionSurface.Visibility = Cards.Visibility = Visibility.Visible;
        SuggestionScroll.ScrollToTop();
        Feedback.Text = InteractionHint;
    }

    void ConnectSuggestion(Button card, int position, int token, ILoginIntegration adapter,
                           int index, string alias)
    {
        card.MouseMove += (_, _) => {
            if (token != generation || highlightedSuggestion == position) return;
            if (selected >= 0) Feedback.Text = InteractionHint;
            selected = -1; // Hover is not a keyboard selection.
            Highlight(position);
        };
        card.Click += (_, _) => {
            if (token != generation || CheckIdle(Environment.TickCount64)) return;
            if (disk != null && !storage.Current(disk))
            {
                ClearVault("文件已变更，请重新解锁。");
                return;
            }
            var current = accounts;
            if (!CanSuggest || adapter != target || !Ready || !adapter.IsCurrent() ||
                !card.IsVisible || !card.IsEnabled || index >= current.Length ||
                current[index].Origin != adapter.Origin || current[index].Username != alias ||
                !PrefixMatches(alias, Login.Text))
            {
                HideCards();
                Feedback.Text = "目标已变化，已取消。";
                return;
            }
            HideCards();
            filling = true;
            try
            {
                if (adapter.TryFill(current[index]))
                {
                    Remember(adapter.Origin["https://".Length..], alias);
                    Feedback.Text = "已填入演示字段，未提交。";
                }
                else Feedback.Text = "无法确认目标。";
            }
            finally { filling = false; }
        };
    }

    sealed class SuggestionRow : DockPanel
    {
        readonly Path returnGlyph = Glyph("ReturnGlyph", 12, 5, 0, "Accent");
        readonly Border pill = new()
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 2, 7, 2),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center
        };
        readonly Border badge = new()
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(7),
            Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center
        };

        public SuggestionRow(string masked, bool pinned)
        {
            IsHitTestVisible = false;
            var hint = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var fillText = new TextBlock { Text = "填入", FontSize = 11.5, FontWeight = FontWeights.SemiBold };
            fillText.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            hint.Children.Add(fillText);
            hint.Children.Add(returnGlyph);
            pill.Child = hint;
            pill.SetResourceReference(Border.BackgroundProperty, "Panel");
            pill.SetResourceReference(Border.BorderBrushProperty, "AccentBorder");
            SetDock(pill, Dock.Right);
            Children.Add(pill);

            badge.SetResourceReference(Border.BackgroundProperty, "Avatar");
            badge.Child = Glyph("UserGlyph", 13, 0, 0, "Muted");
            SetDock(badge, Dock.Left);
            Children.Add(badge);

            var identity = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            identity.Children.Add(new TextBlock {
                Text = masked, FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontWeight = FontWeights.SemiBold, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center
            });
            if (pinned)
            {
                var star = new TextBlock { Text = "\u2605", Margin = new Thickness(7, 0, 0, 0), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
                star.SetResourceReference(TextBlock.ForegroundProperty, "Star");
                identity.Children.Add(star);
            }
            Children.Add(identity);
        }

        static Path Glyph(string resource, int size, int left, int right, string stroke)
        {
            var path = new Path { Width = size, Height = size, Margin = new Thickness(left, 0, right, 0),
                Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                StrokeThickness = 1.45, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            path.SetResourceReference(Path.DataProperty, resource);
            path.SetResourceReference(Shape.StrokeProperty, stroke);
            return path;
        }

        public void Display(Button owner, bool active, bool keyboardSelected = false)
        {
            returnGlyph.Visibility = keyboardSelected ? Visibility.Visible : Visibility.Collapsed;
            pill.Visibility = active ? Visibility.Visible : Visibility.Hidden;
            owner.SetResourceReference(Button.BackgroundProperty, active ? "Soft" : "Panel");
            if (active) owner.SetResourceReference(Button.BorderBrushProperty, "AccentBorder");
            else owner.BorderBrush = Brushes.Transparent;
        }
    }

    Button CreateCard(Account item, int position, int total, bool pinned = false)
    {
        string masked = DemoSites.Mask(item);
        string label = DemoSites.Title(DemoSites.FromOrigin(item.Origin));
        var row = new SuggestionRow(masked, pinned);
        var card = new Button {
            Content = row, Focusable = false, IsTabStop = false, Height = 36, MinHeight = 36,
            Cursor = Cursors.Hand, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(9, 0, 10, 0), Margin = new Thickness(0, 1, 0, 1),
            BorderThickness = new Thickness(1)
        };
        card.SetResourceReference(ForegroundProperty, "Ink");
        row.Display(card, position == 1);
        AutomationProperties.SetName(card, $"填入 {label}  {masked}");
        AutomationProperties.SetAutomationId(card, $"Suggestion{position}");
        AutomationProperties.SetPositionInSet(card, position);
        AutomationProperties.SetSizeOfSet(card, total);
        AutomationProperties.SetHelpText(card, "填入演示账号和密码，不提交。");
        return card;
    }

    void Highlight(int position)
    {
        var old = (Button)Cards.Children[highlightedSuggestion];
        ((SuggestionRow)old.Content).Display(old, false);
        highlightedSuggestion = position;
        var next = (Button)Cards.Children[position];
        ((SuggestionRow)next.Content).Display(next, true, selected == position);
    }

    void Navigate(object sender, KeyEventArgs e)
    {
        if (!Login.IsKeyboardFocused || Keyboard.Modifiers != ModifierKeys.None) return;
        if (Cards.Children.Count == 0 && e.Key is Key.Up or Key.Down) ShowCards();
        int count = Cards.Children.Count;
        if (count == 0) return;
        if (e.Key == Key.Escape) HideCards();
        else if (e.Key == Key.Enter && selected >= 0)
            ((Button)Cards.Children[selected]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        else if (e.Key is Key.Down or Key.Up)
        {
            int direction = e.Key == Key.Down ? 1 : -1;
            selected = selected < 0 ? (direction == 1 ? 0 : count - 1) : (selected + count + direction) % count;
            Highlight(selected);
            var button = (Button)Cards.Children[selected];
            Feedback.Text = $"第 {selected+1} 项，共 {count} 项。{AutomationProperties.GetName(button)}，按 Enter 填入。";
            UIElementAutomationPeer.CreatePeerForElement(Feedback)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            // Scroll only inside the suggestion layer, never the surrounding form.
            double top = selected * button.Height;
            double bottom = top + button.Height;
            if (top < SuggestionScroll.VerticalOffset) SuggestionScroll.ScrollToVerticalOffset(top);
            else if (bottom > SuggestionScroll.VerticalOffset + SuggestionScroll.ViewportHeight)
                SuggestionScroll.ScrollToVerticalOffset(bottom - SuggestionScroll.ViewportHeight);
        }
        else return;
        e.Handled = true;
    }
}
