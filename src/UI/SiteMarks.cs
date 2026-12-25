using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Entryleaf;

// Small local illustrations for the display catalog. No web requests, URI handling or file cache.
public sealed class SiteMark : FrameworkElement
{
    public static readonly DependencyProperty SiteProperty = DependencyProperty.Register(
        nameof(Site), typeof(string), typeof(SiteMark),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public string Site
    {
        get => (string)GetValue(SiteProperty);
        set => SetValue(SiteProperty, value);
    }

    static readonly DependencyProperty InkProperty = DependencyProperty.Register(
        "Ink", typeof(Brush), typeof(SiteMark),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

    public SiteMark()
    {
        IsHitTestVisible = false;
        SetResourceReference(InkProperty, "Ink");
    }

    protected override void OnRender(DrawingContext dc)
    {
        string site = Site;
        double size = Math.Min(RenderSize.Width, RenderSize.Height);
        if (size <= 0 || string.IsNullOrEmpty(site)) return;
        var ink = (Brush)GetValue(InkProperty);
        double scale = size / 24;
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale,
            (RenderSize.Width - size) / 2, (RenderSize.Height - size) / 2));

        if (!SystemParameters.HighContrast && Marks.TryGetValue(site, out var pieces))
        {
            foreach (var piece in pieces)
                dc.DrawGeometry(piece.Paint ?? ink, null, piece.Shape);
            if (site == "淘宝") DrawInitial(dc, "淘", Brushes.White, 17);
        }
        else
        {
            dc.PushOpacity(.1);
            dc.DrawRoundedRectangle(ink, null, new Rect(0, 0, 24, 24), 6, 6);
            dc.Pop();
            DrawInitial(dc, StringInfo.GetNextTextElement(site), ink, 16);
        }
        dc.Pop();
    }

    static readonly Typeface InitialFont = new(new FontFamily("Segoe UI, Microsoft YaHei UI"),
        FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    void DrawInitial(DrawingContext dc, string text, Brush paint, double fontSize)
    {
        var glyph = new FormattedText(text, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
            InitialFont, fontSize, paint, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(glyph, new Point((24 - glyph.Width) / 2, (24 - glyph.Height) / 2));
    }

    // Shared 24-unit geometry is parsed once. An omitted fill tracks the active theme's Ink brush.
    readonly record struct Layer(Geometry Shape, Brush? Paint);

    static Layer Path(string data, string? rgb = null)
    {
        var shape = Geometry.Parse(data);
        shape.Freeze();
        if (rgb == null) return new(shape, null);
        var paint = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#" + rgb));
        paint.Freeze();
        return new(shape, paint);
    }

    static readonly Dictionary<string, Layer[]> Marks = new(StringComparer.Ordinal)
    {
        ["GitHub"] =
        [
            Path("M8.9,23 A11.4,11.4 0 1 1 15.1,23 L15.1,19.4 Q15.1,17.9 14.2,17.1 " +
                 "C17.7,16.7 20,15.5 20,11.4 Q20,9.3 18.6,7.9 Q19.1,6.2 18.3,4.6 " +
                 "Q16.9,4.5 14.5,6 Q12,5.3 9.5,6 Q7.1,4.5 5.7,4.6 Q4.9,6.2 5.4,7.9 " +
                 "Q4,9.3 4,11.4 C4,15.5 6.3,16.7 9.8,17.1 L9,18.6 " +
                 "Q6.9,19.4 5.9,17.8 Q5.1,16.4 3.6,16.5 Q3.3,16.7 4.3,17.5 " +
                 "C5.3,18.4 5.1,20.7 8.9,20 Z")
        ],
        ["Google"] =
        [
            Path("M1.8,6.8 A11.5,11.5 0 0 1 20,3.7 L16.5,7.1 A6.8,6.8 0 0 0 5.5,10 Z", "EA4335"),
            Path("M1.8,6.8 L5.5,10 Q4.8,12 5.5,14 L1.8,17.2 A11.5,11.5 0 0 1 1.8,6.8 Z", "FBBC05"),
            Path("M1.8,17.2 L5.5,14 A6.8,6.8 0 0 0 16.6,17 L20.3,20 A11.5,11.5 0 0 1 1.8,17.2 Z", "34A853"),
            Path("M12,10 H23 Q24,16 20.3,20 L16.6,17 Q17.9,16 18.3,14.4 H12 Z", "4285F4")
        ],
        ["Figma"] =
        [
            Path("M8,0 H12 V8 H8 A4,4 0 0 1 8,0 Z", "F24E1E"),
            Path("M12,0 H16 A4,4 0 0 1 16,8 H12 Z", "FF7262"),
            Path("M8,8 H12 V16 H8 A4,4 0 0 1 8,8 Z", "A259FF"),
            Path("M12,12 A4,4 0 1 1 20,12 A4,4 0 1 1 12,12 Z", "1ABCFE"),
            Path("M8,16 H12 V20 A4,4 0 1 1 8,16 Z", "0ACF83")
        ],
        ["Notion"] =
        [
            Path("F0 M.8,2.1 L16.8,.7 L23.3,5.5 V21.8 L6.5,23.4 L.8,18.6 Z " +
                 "M3.6,3.5 L16.2,2.5 L20.4,5.4 L7.5,6.6 Z " +
                 "M7.8,8.4 L21.5,7.2 V20.2 L7.8,21.5 Z"),
            Path("M9.2,9.6 L12.8,9.3 L17.4,15.3 V10.2 H16.2 V9 L20.3,8.6 V9.9 H19.4 V18.8 " +
                 "L17.4,19 L12.2,12.2 V18.1 H13.4 V19.5 L9.4,19.9 V18.6 H10.3 V10.9 H9.2 Z")
        ],
        ["Microsoft"] =
        [
            Path("M1,1 H11.4 V11.4 H1 Z", "F25022"),
            Path("M12.6,1 H23 V11.4 H12.6 Z", "7FBA00"),
            Path("M1,12.6 H11.4 V23 H1 Z", "00A4EF"),
            Path("M12.6,12.6 H23 V23 H12.6 Z", "FFB900")
        ],
        ["哔哩哔哩"] =
        [
            Path("F0 M6,4.8 L3.8,2.5 Q3,.6 5.2,1 L9,4.8 H15 L18.8,1 Q21,.6 20.2,2.5 L18,4.8 H20 " +
                 "Q23.7,4.8 23.7,8.5 V18 Q23.7,21.5 20,21.5 H18.5 V23 H15.7 V21.5 H8.3 V23 H5.5 " +
                 "V21.5 H4 Q.3,21.5 .3,18 V8.5 Q.3,4.8 4,4.8 Z M4,7.2 H20 Q21.3,7.2 21.3,8.5 " +
                 "V18 Q21.3,19.2 20,19.2 H4 Q2.7,19.2 2.7,18 V8.5 Q2.7,7.2 4,7.2 Z " +
                 "M5,12.6 L9.8,11 V13.4 L5,15 Z M19,12.6 L14.2,11 V13.4 L19,15 Z", "00AEEC")
        ],
        ["淘宝"] =
        [
            Path("M6,0 H18 Q24,0 24,6 V18 Q24,24 18,24 H6 Q0,24 0,18 V6 Q0,0 6,0 Z", "FF6200")
        ],
        ["Linear"] =
        [
            Path("M3.4,4.4 A11.5,11.5 0 0 1 19.6,20.6 Z M2.5,5.5 L18.5,21.5 A11.5,11.5 0 0 1 16.55,22.55 " +
                 "L1.45,7.45 A11.5,11.5 0 0 1 2.5,5.5 Z M.9,8.9 L15.1,23.1 A11.5,11.5 0 0 1 12.5,23.5 " +
                 "L.5,11.5 A11.5,11.5 0 0 1 .9,8.9 Z M.6,13.6 L10.4,23.4 A11.5,11.5 0 0 1 .6,13.6 Z", "6868F1")
        ],
        ["Slack"] =
        [
            Path("M3,6.4 H8.9 A2.4,2.4 0 1 1 8.9,11.2 H3 A2.4,2.4 0 1 1 3,6.4 Z " +
                 "M11.3,3 V5.4 H8.9 A2.4,2.4 0 1 1 11.3,3 Z", "36C5F0"),
            Path("M12.8,3 A2.4,2.4 0 1 1 17.6,3 V8.9 A2.4,2.4 0 1 1 12.8,8.9 Z " +
                 "M18.6,11.3 V8.9 A2.4,2.4 0 1 1 21,11.3 Z", "2EB67D"),
            Path("M15.1,12.8 H21 A2.4,2.4 0 1 1 21,17.6 H15.1 A2.4,2.4 0 1 1 15.1,12.8 Z " +
                 "M12.7,18.6 H15.1 A2.4,2.4 0 1 1 12.7,21 Z", "ECB22E"),
            Path("M6.4,15.1 A2.4,2.4 0 1 1 11.2,15.1 V21 A2.4,2.4 0 1 1 6.4,21 Z " +
                 "M5.4,12.7 V15.1 A2.4,2.4 0 1 1 3,12.7 Z", "E01E5A")
        ],
        ["Vercel"] = [Path("M12,1 L24,22 H0 Z")],
        ["Dropbox"] =
        [
            Path("M6,1 L12,5 L6,9 L0,5 Z M18,1 L24,5 L18,9 L12,5 Z " +
                 "M6,9 L12,13 L6,17 L0,13 Z M18,9 L24,13 L18,17 L12,13 Z M12,14 L18,18 L12,22 L6,18 Z", "1678FF")
        ],
        ["GitLab"] =
        [
            Path("M.7,12 L4.2,2 Q4.6,1 5.1,2 L8.1,9.3 H15.9 L18.9,2 Q19.4,1 19.8,2 L23.3,12 L12,22.6 Z", "E24329"),
            Path("M.7,12 L8.1,9.3 L12,22.6 L15.9,9.3 L23.3,12 L12,22.6 Z", "FC6D26"),
            Path("M.7,12 L12,22.6 L23.3,12 Q24.3,14.5 22.4,16 L12,23.1 L1.6,16 Q-.3,14.5 .7,12 Z", "FCA326")
        ],
        ["Discord"] =
        [
            Path("F0 M4.7,4.7 Q7,3.3 9.6,3.3 L10.3,4.8 H13.7 L14.4,3.3 Q17,3.3 19.3,4.7 Q23.9,11 23.5,17.5 " +
                 "Q20.6,19.8 17,20.8 L15.7,18.6 L17.7,17.5 L17,16.8 Q12,19 7,16.8 L6.3,17.5 L8.3,18.6 L7,20.8 " +
                 "Q3.4,19.8 .5,17.5 Q.1,11 4.7,4.7 Z M6,12.5 A2.1,2.5 0 1 1 10.2,12.5 A2.1,2.5 0 1 1 6,12.5 Z " +
                 "M13.8,12.5 A2.1,2.5 0 1 1 18,12.5 A2.1,2.5 0 1 1 13.8,12.5 Z", "6975F7")
        ],
        ["Spotify"] =
        [
            Path("M.5,12 A11.5,11.5 0 1 1 23.5,12 A11.5,11.5 0 1 1 .5,12 Z", "13CB61"),
            Path("M4,7.3 Q12,4.8 20.3,9 Q21.7,11 19.3,11 Q12,7.3 4.6,9.4 Q2.5,9.2 4,7.3 Z " +
                 "M5.4,11.3 Q12.5,9.4 18.9,13 Q19.8,14.9 18,14.8 Q12,11.6 5.8,13.2 Q4,13 5.4,11.3 Z " +
                 "M6.4,15.1 Q12,13.5 17.5,16.6 Q18.4,18.4 16.7,18.1 Q11.7,15.5 6.7,16.8 Q5.2,16.3 6.4,15.1 Z", "FFFFFF")
        ],
        ["Zoom"] =
        [
            Path("M.5,12 A11.5,11.5 0 1 1 23.5,12 A11.5,11.5 0 1 1 .5,12 Z", "2484FF"),
            Path("M4.5,7.6 H12 Q14.8,7.6 14.8,10.4 V16.4 H7.3 Q4.5,16.4 4.5,13.6 Z " +
                 "M15.8,10 L19.7,7.8 V16.2 L15.8,14 Z", "FFFFFF")
        ]
    };
}
