using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Entryleaf;
public partial class Shell
{
    // A non-activated, empty window. No success path for a credential operation exists in this mode.
    static int RenderOnboarding()
    {
        var app = new Application();
        var view = new Shell(false,Guid.NewGuid()) {
            ShowInTaskbar=false, ShowActivated=false, WindowStartupLocation=WindowStartupLocation.Manual,
            Left=SystemParameters.VirtualScreenLeft-1400, Top=SystemParameters.VirtualScreenTop
        };
        string folder=LoginPreviewDirectory("sessions");
        void Guard()
        {
            using var secret=view.Secret.SecurePassword;
            if (!view.Ready || !view.IsVisible || view.IsActive || Session.Foreground(view) ||
                !view.locked || view.disk!=null || view.storage.Exists || view.allowWindowsPrompt ||
                view.prefs!=null || secret.Length!=0 || view.accounts.Length!=0 ||
                view.Login.Text.Length!=0 || view.Search.Text.Length!=0)
                throw new InvalidOperationException();
        }
        async Task Capture(string name)
        {
            await Task.Delay(170);
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ContextIdle);
            view.UpdateLayout();
            Guard();
            if (view.ToolsOpen && (view.Viewport.IsVisible ||
                Elements<ScrollViewer>(view.ToolPanel).Any(s=>s.ScrollableWidth>0)))
                throw new InvalidOperationException();
            var dpi=VisualTreeHelper.GetDpi(view.LayoutRoot);
            SaveLoginPreview(view.LayoutRoot,dpi.PixelsPerInchX,Path.Combine(folder,"display-"+name+".png"),Guard);
            Console.WriteLine($"{name} {view.LayoutRoot.ActualWidth:F0}x{view.LayoutRoot.ActualHeight:F0} DIP at {dpi.PixelsPerInchX:F0} DPI");
        }
        async void Render(object? sender,EventArgs args)
        {
            view.ContentRendered-=Render;
            try
            {
                view.LayoutRoot.IsHitTestVisible=false;
                view.Theme.SelectedIndex=1;
                await Capture("gate");
                view.MountTools("导入账号",view.ShowSources);
                await Capture("sources");
                view.Width=460;
                await Capture("narrow");
                view.CloseTools();
                view.Width=1100;
                view.Height=980;
                view.Theme.SelectedIndex=2;
                view.OpenTools("settings");
                await Capture("preferences");
                app.Shutdown(0);
            }
            catch(Exception ex) { Console.Error.WriteLine(ex.GetType().Name); app.Shutdown(1); }
        }
        view.ContentRendered+=Render;
        return app.Run(view);
    }
}
