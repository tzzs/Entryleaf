using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Entryleaf;

public partial class Shell
{
    // Dedicated UI check only. Capture the visible client viewport, never screen pixels.
    private async Task<string> CaptureBatch(string name,bool management=false)
    {
        Dispatcher.VerifyAccess();
        if (!Regex.IsMatch(name, @"\A[a-z-]+\z") || name is "aux" or "con" or "nul" or "prn")
            throw new ArgumentException("CAPTURE_NAME");

        bool captureTools = management && name is "import-sources" or "backup-tools" or "add-sample";
        FrameworkElement surface = captureTools ? ToolPanel : Viewport;
        int epoch = sessionEpoch;
        void RequireLiveWindow()
        {
            using var secret = Secret.SecurePassword;
            if (!Ready || epoch != sessionEpoch || !IsLoaded || !IsVisible || !IsActive ||
                WindowState == WindowState.Minimized || hwnd == IntPtr.Zero || !Session.Foreground(this) ||
                Content != LayoutRoot || ToolsOpen != captureTools || !LayoutRoot.Children.Contains(surface) || !surface.IsVisible ||
                (captureTools && (Viewport.IsVisible || !managing || locked || disk==null)) ||
                PresentationSource.FromVisual(surface) is not HwndSource source || source.Handle != hwnd ||
                Login.Text.Length != 0 || secret.Length != 0 ||
                Search.Text is not ("" or "lun" or "studio"))
                throw new InvalidOperationException("CAPTURE_UNAVAILABLE");
        }

        RequireLiveWindow();
        UpdateLayout();
        var size = surface.RenderSize;
        var dpi = VisualTreeHelper.GetDpi(surface);
        await Task.Delay(120);
        await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ContextIdle);
        UpdateLayout();
        RequireLiveWindow();
        if (size != surface.RenderSize || !dpi.Equals(VisualTreeHelper.GetDpi(surface)) ||
            size.Width <= 0 || size.Height <= 0)
            throw new InvalidOperationException("CAPTURE_LAYOUT_CHANGED");

        var bitmap = new RenderTargetBitmap(
            checked((int)Math.Round(size.Width * dpi.DpiScaleX)),
            checked((int)Math.Round(size.Height * dpi.DpiScaleY)),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(surface);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var bytes = new MemoryStream();
        png.Save(bytes);

        var root = Path.GetFullPath(@"..\..\..\..", AppContext.BaseDirectory);
        if (!File.Exists(Path.Combine(root, "Entryleaf.csproj")))
            throw new InvalidOperationException("CAPTURE_ROOT");
        var directory = root;
        foreach (var part in new[] { "preview", management ? "compact-management" : "compact-batch" })
        {
            directory = Path.Combine(directory, part);
            if (Directory.CreateDirectory(directory).Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidOperationException("CAPTURE_DIRECTORY");
        }
        var path = Path.Combine(directory, name + ".png");
        if (new FileInfo(path).LinkTarget != null)
            throw new InvalidOperationException("CAPTURE_LINK");

        RequireLiveWindow();
        using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        bytes.WriteTo(output);
        return "live-wpf-client";
    }
}
