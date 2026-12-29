using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;

namespace Entryleaf;

// Supply a temporary character array directly to the layout engine. There is no
// Text property, binding or UI Automation text provider holding a clear string.
internal sealed partial class ProtectedTextBlock : Control
{
    LockedText? visible;

    internal ProtectedTextBlock()
    {
        Focusable = false;
        Unloaded += (_, _) => Clear();
    }

    internal void Show(LockedText text)
    {
        Clear();
        visible = text;
        InvalidateMeasure();
        InvalidateVisual();
    }

    internal void Clear()
    {
        if (visible == null) return;
        visible.Dispose();
        visible = null;
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size constraint) => Layout(constraint.Width, null);
    protected override void OnRender(DrawingContext drawingContext) => Layout(RenderSize.Width, drawingContext);

    Size Layout(double width, DrawingContext? context)
    {
        if (visible == null) return default;
        var run = new Run(this) { PixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip };
        var source = new Source(visible, run) { PixelsPerDip = run.PixelsPerDip };
        var paragraph = new Paragraph(run);
        using var formatter = TextFormatter.Create();
        double widest = 0, y = 0;
        TextLineBreak? previous = null;
        try
        {
            for (int start = 0; start < visible.Length;)
            {
                using var line = formatter.FormatLine(source, start, Math.Clamp(width, 1, 100000), paragraph, previous);
                if (line.Length == 0) break;
                previous?.Dispose();
                previous = line.GetTextLineBreak();
                if (context != null) line.Draw(context, new Point(0, y), InvertAxes.None);
                widest = Math.Max(widest, line.WidthIncludingTrailingWhitespace);
                y += Math.Max(22, line.Height);
                start += line.Length;
            }
        }
        finally { previous?.Dispose(); }
        return new Size(Math.Min(width, Math.Ceiling(widest)), Math.Ceiling(y));
    }

    sealed class Source(LockedText text, Run run) : TextSource
    {
        public override TextRun GetTextRun(int index) => index >= text.Length
            ? new TextEndOfParagraph(1)
            : new TextCharacters(text.Buffer, text.Offset + index, text.Length - index, run);

        public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int limit)
        {
            int count = Math.Min(limit, text.Length);
            return new(count, new CultureSpecificCharacterBufferRange(run.CultureInfo,
                new CharacterBufferRange(text.Buffer, text.Offset, count)));
        }

        public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int index) => index;
    }

    sealed class Run(ProtectedTextBlock owner) : TextRunProperties
    {
        public override Typeface Typeface { get; } =
            new(owner.FontFamily, owner.FontStyle, owner.FontWeight, owner.FontStretch);
        public override double FontRenderingEmSize => owner.FontSize;
        public override double FontHintingEmSize => owner.FontSize;
        public override TextDecorationCollection? TextDecorations => null;
        public override Brush ForegroundBrush => owner.Foreground;
        public override Brush? BackgroundBrush => null;
        public override CultureInfo CultureInfo => CultureInfo.CurrentCulture;
        public override TextEffectCollection? TextEffects => null;
    }

    sealed class Paragraph(Run run) : TextParagraphProperties
    {
        public override FlowDirection FlowDirection => FlowDirection.LeftToRight;
        public override TextAlignment TextAlignment => TextAlignment.Left;
        public override double LineHeight => 0;
        public override bool FirstLineInParagraph => true;
        public override TextRunProperties DefaultTextRunProperties => run;
        public override TextWrapping TextWrapping => TextWrapping.Wrap;
        public override TextMarkerProperties? TextMarkerProperties => null;
        public override double Indent => 0;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new RedactedAutomationPeer(this);

    sealed class RedactedAutomationPeer(ProtectedTextBlock owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetNameCore() => "受保护的凭据内容";
        protected override string GetHelpTextCore() => "";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;
        protected override bool IsPasswordCore() => true;
        public override object? GetPattern(PatternInterface patternInterface) => null;
    }
}
