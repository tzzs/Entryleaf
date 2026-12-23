using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Entryleaf;

// Standalone checks. Never start applications, open accounts or navigate the user's UI.
internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        bool report = args is ["--report"] or ["--music-roles"];
        bool preview = args is ["--video-preview"];
        bool focusCheck = args is ["--focus-check"];
#if DESKTOP_PROOF
        bool proof = args is ["--video-once"] or ["--video-preflight"] or ["--video-receipt"];
#else
        const bool proof = false;
#endif
        if (!report && !preview && !focusCheck && !proof) return 2;
        var root = Path.GetFullPath(@"..\..", AppContext.BaseDirectory);
        if (!File.Exists(Path.Combine(root, "Entryleaf.csproj"))) return 3;
        var parent = Directory.CreateDirectory(Path.Combine(root, "preview"));
        if (parent.Attributes.HasFlag(FileAttributes.ReparsePoint)) return 3;
        var dir = parent.CreateSubdirectory("desktop");
        if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return 3;
        var file = Path.Combine(dir.FullName, $"check-{Environment.ProcessId}.txt");
        using var output = new StreamWriter(File.Open(file,FileMode.CreateNew,FileAccess.Write,FileShare.Read)) { AutoFlush = true };
        void Log(string value) => output.WriteLine(value);
        if (report)
        {
            foreach (var app in Enum.GetValues<DesktopTarget.App>())
            {
                if (args is ["--music-roles"] && app != DesktopTarget.App.Music) continue;
                try { using var t = new DesktopTarget(app); t.Report(Log); }
                catch (Exception ex) { Log($"{app} | not confirmed | {ex.GetType().Name}"); }
            }
            return 0;
        }
        try
        {
#if DESKTOP_PROOF
            if (args is ["--video-receipt"]) return VideoVerification.Receipt(Log);
            if (proof) return VideoVerification.Run(Log, args is ["--video-preflight"]);
#endif
            using var video = new DesktopTarget(DesktopTarget.App.Video);
            return Preview(video,Log,focusCheck);
        }
        catch (Exception ex) { Log("skipped | " + ex.GetType().Name); return 4; }
    }

    // Capture only our own WPF visual. Never sample the desktop or underlying video window.
    static void Measure(TrialNotice notice, Rect account, Action<string> log)
    {
        var origin = notice.PointToScreen(new Point(0,0));
        var end = notice.PointToScreen(new Point(notice.ActualWidth, notice.ActualHeight));
        double gap = origin.Y - account.Bottom;
        if (Math.Abs(origin.X - account.Left) > 1 || Math.Abs(end.X - account.Right) > 1 ||
            gap < 1 || gap > 18) throw new InvalidOperationException();
        log($"left+right aligned | physical width={Math.Round(end.X - origin.X)} | gap={gap}");
        var dpi = VisualTreeHelper.GetDpi(notice);
        var image = new RenderTargetBitmap((int)Math.Round(end.X-origin.X), (int)Math.Round(end.Y-origin.Y),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        image.Render((UIElement)notice.Content);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        string file = $"notice-{Environment.ProcessId}.png";
        var dir = new DirectoryInfo(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\preview\desktop")));
        if (dir.LinkTarget != null || dir.Parent?.LinkTarget != null) throw new InvalidOperationException();
        using var stream = File.Open(Path.Combine(dir.FullName,file), FileMode.CreateNew, FileAccess.Write);
        png.Save(stream);
        log("Entryleaf visual only | " + file);
    }

    static int Preview(DesktopTarget video, Action<string> log, bool check)
    {
        DesktopTarget.Pair? expected = null;
        int step = 0;
        if (check)
        {
            if (!video.Foreground() || (expected = video.VideoForm()) == null || !video.Foreground())
            { log("skipped | requires original foreground video form"); return 6; }
            expected.User.SetFocus();
        }
        var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        var time = Stopwatch.StartNew();
        TrialNotice? notice = null;
        DesktopTarget.Pair? bound = null;
        long shown = 0;
        bool dismissed = false;
        void Hide()
        {
            if (notice?.IsVisible == true) { notice.Hide(); log("notice dismissed"); }
            dismissed = true;
        }
        void Exit(int code) { timer.Stop(); notice?.Close(); app.Shutdown(code); }
        timer.Tick += (_,_) =>
        {
            timer.Stop();
            try
            {
                if (time.ElapsedMilliseconds > 45000) { log("ended"); Exit(0); return; }
                var pair = video.Foreground() ? video.VideoForm() : null;
                if (pair == null || !pair.User.Current.HasKeyboardFocus)
                {
                    Hide();
                    bound = null;
                    dismissed = false;
                }
                else if (bound != null)
                {
                    if (!bound.Same(pair) || time.ElapsedMilliseconds - shown > 6500) Hide();
                }
                else if (!dismissed)
                {
                    notice ??= new TrialNotice(Hide, video:true);
                    if (video.Foreground() && pair.User.Current.HasKeyboardFocus)
                    {
                        bound = pair;
                        notice.PlaceField(pair.Account);
                        shown = time.ElapsedMilliseconds;
                        log("account focused | preview only | no writes");
                    }
                }
                if (check)
                {
                    if (pair == null || !expected!.Same(pair) || !video.Foreground() || time.ElapsedMilliseconds > 9000)
                    { log("unconfirmed | check stopped"); Exit(7); return; }
                    if (step == 0 && notice?.IsVisible == true && pair.User.Current.HasKeyboardFocus &&
                        time.ElapsedMilliseconds - shown >= 900)
                    {
                        log($"notice visible | account kept focus | width={pair.Account.Width} | field offset={pair.Password.Top - pair.Account.Top}");
                        Measure(notice, pair.Account, log);
                        if (!video.Foreground() || !pair.User.Current.HasKeyboardFocus) { Exit(7); return; }
                        step = 1;
                        pair.Secret.SetFocus();
                    }
                    else if (step == 1 && pair.Secret.Current.HasKeyboardFocus && notice?.IsVisible == false)
                    {
                        log("password focus | notice hidden | layout unchanged | no write or submit");
                        Exit(0);
                        return;
                    }
                }
                timer.Start();
            }
            catch (Exception ex) { log("stopped | " + ex.GetType().Name); Exit(5); }
        };
        timer.Start();
        return app.Run();
    }
}
