using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Entryleaf;

#if !DESKTOP_CHECK
internal sealed class QqNotice(Action dismiss, Action? selectTest = null) : TrialNotice(dismiss, selectTest)
{
    internal void Place(QqLogin.Form form) => PlaceField(form.Field);
}
#endif

internal class TrialNotice : Window
{
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLongW(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y,
        int width, int height, uint flags);
    internal IntPtr Hwnd => new WindowInteropHelper(this).Handle;
    IntPtr registeredWindow;

    internal static Border Surface(Action dismiss, Action? selectTest, bool video,
        ResourceDictionary? palette, out Button? choice)
    {
        Brush Ink(string hex, Brush highContrast) => SystemParameters.HighContrast ? highContrast :
            (Brush)new BrushConverter().ConvertFromString(hex)!;
        Brush Tone(string key, Brush fallback) => palette?[key] as Brush ?? fallback;
        var primary = Tone("Ink", Ink("#222623", SystemColors.WindowTextBrush));
        var secondary = Tone("Muted", Ink("#535956", SystemColors.WindowTextBrush));
        choice = null;
        var grid = new Grid { Margin = new Thickness(4,0,4,0) };
        var row = new Grid { Margin = new Thickness(6,0,0,0) };
        // Geometry from art/Entryleaf.svg; no upscaling of the ICO's 16px frame.
        var icon = new Path { Width = 18, Height = 18, Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Fill = Tone("Accent", Ink("#14896F", SystemColors.WindowTextBrush)),
            Data = Geometry.Parse("F0 M2,30 L2,7 C2,4 4,2 7,2 L21,2 C24,2 26,4 26,7 L26,9 21,9 21,7 7,7 7,30Z " +
                "M10,30 C10,17 17,12 30,12 C30,25 25,30 13,30Z M15,26 C15,20 19,17 25,16 C24,22 21,26 15,26Z") };
        icon.IsHitTestVisible = false;
        row.Children.Add(icon);
        var lines = new StackPanel { Margin = new Thickness(29,0,0,0), VerticalAlignment = VerticalAlignment.Center };
        lines.Children.Add(new TextBlock { Text = video ? "Entryleaf  ·  爱奇艺" : "Entryleaf   ·   QQ   00•••000", Foreground = primary,
            FontWeight = FontWeights.SemiBold, FontSize = 12 });
        lines.Children.Add(new TextBlock { Text = video ? (selectTest == null ? "d•••@example.invalid  ·  仅预览" : "d•••@example.invalid  ·  填入") : (selectTest == null ? "测试账号  ·  密码填入未通过" : "填入测试账号和密码  ·  不登录"), Foreground = secondary, FontSize = 11.5 });
        lines.IsHitTestVisible = false;
        row.Children.Add(lines);
        if (selectTest != null)
        {
            var choose = new Button { Focusable = false, Background = Brushes.Transparent, Content = row,
                Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch,
                BorderThickness = new Thickness(0), Margin = new Thickness(0,0,26,0) };
            choose.Cursor = System.Windows.Input.Cursors.Hand;
            choose.Foreground = primary;
            AutomationProperties.SetName(choose, video ? "Entryleaf 尝试填写爱奇艺测试账号和临时密码，不提交" : "Entryleaf 填入 QQ 固定测试账号和密码，不登录");
            AutomationProperties.SetAutomationId(choose, video ? "VideoFixture" : "QqOneFixture");
            choose.Click += (_,_) => selectTest();
            choice = choose;
            grid.Children.Add(choose);
        }
        else
        {
            row.Margin = new Thickness(6,0,26,0);
            grid.Children.Add(row);
        }
        var close = new Button { Content = "×", FontSize = 17, Height = 28, MinHeight = 0, Padding = new Thickness(0), Width = 26, Foreground = secondary,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Focusable = false,
            HorizontalAlignment = HorizontalAlignment.Right };
        AutomationProperties.SetName(close, "收起 Entryleaf 提示");
        AutomationProperties.SetAutomationId(close, "DismissNotice");
        close.Click += (_,_) => dismiss();
        grid.Children.Add(close);
        var border = new Border { Background = Tone("Panel", Ink("#FFFEFC", SystemColors.WindowBrush)),
            BorderBrush = Tone("Edge", Ink("#AAAFAE", SystemColors.WindowTextBrush)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Child = grid };
        if (palette?[typeof(Button)] is Style buttonStyle)
        {
            close.Style = buttonStyle;
            if (choice != null) choice.Style = buttonStyle;
        }
        return border;
    }

    internal TrialNotice(Action dismiss, Action? selectTest = null, bool video = false, ResourceDictionary? palette = null)
    {
        Title = video ? "Entryleaf · 爱奇艺兼容性" : "Entryleaf · QQ 兼容性";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = ShowActivated = Focusable = false;
        Width = 256;
        Height = 48;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        UseLayoutRounding = true;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        Content = Surface(dismiss, selectTest, video, palette, out var action);
#if (QQ_ONE_SHOT && QQ_UI_CHECK) || DESKTOP_PROOF
        testSuggestion = action;
#endif
        SourceInitialized += (_,_) =>
        {
            var hwnd = Hwnd;
            const int noActivate = 0x08000000, toolWindow = 0x80;
            SetWindowLongW(hwnd, -20, GetWindowLongW(hwnd, -20) | noActivate | toolWindow);
            if ((GetWindowLongW(hwnd, -20) & noActivate) == 0 || !Session.Register(hwnd))
                throw new InvalidOperationException("notification");
            registeredWindow = hwnd;
            HwndSource.FromHwnd(hwnd)!.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg == 0x0021) { handled = true; return 3; } // MA_NOACTIVATE
                if (msg == 0x02B1) dismiss(); // WTS session changed
                return IntPtr.Zero;
            });
        };
        Closed += (_,_) => { if (registeredWindow != 0) Session.Release(registeredWindow); };
        new WindowInteropHelper(this).EnsureHandle();
    }

#if (QQ_ONE_SHOT && QQ_UI_CHECK) || DESKTOP_PROOF
    readonly Button? testSuggestion;
    internal void InvokeVisibleSuggestionForTest(bool videoFixture = false)
    {
        if (testSuggestion is not { IsVisible: true, IsEnabled: true } button ||
            AutomationProperties.GetAutomationId(button) != (videoFixture ? "VideoFixture" : "QqOneFixture") || button.ActualWidth <= 0)
            throw new InvalidOperationException();
        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(button);
        if (peer?.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)
                is not System.Windows.Automation.Provider.IInvokeProvider invoke)
            throw new InvalidOperationException();
        invoke.Invoke();
    }
#endif
    internal void PlaceField(Rect field)
    {
        int x = (int)field.X, y = (int)field.Bottom + (int)Math.Round(field.Width * 5 / 256);
        int w = (int)field.Width, h = (int)Math.Round(field.Width * 48 / 256);
        if (!SetWindowPos(Hwnd, IntPtr.Zero, x,y,w,h, 0x0010)) throw new InvalidOperationException("position");
        Show();
        if (!SetWindowPos(Hwnd, IntPtr.Zero, x,y,w,h, 0x0010)) throw new InvalidOperationException("position");
    }
}
