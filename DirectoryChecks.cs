using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Entryleaf;

public partial class Shell
{
    // Screenshot-only review. This isolated off-screen HWND never activates or opens a vault.
    // It stages only display metadata. No picker, login field, storage command or input automation.
    static int RenderDirectory()
    {
        var app=new Application();
        var view=new Shell(false,Guid.NewGuid()) {
            ShowInTaskbar=false, ShowActivated=false, WindowStartupLocation=WindowStartupLocation.Manual,
            Left=SystemParameters.VirtualScreenLeft-1300, Top=SystemParameters.VirtualScreenTop
        };
        async void CaptureViews(object? sender,EventArgs args)
        {
            view.ContentRendered-=CaptureViews;
            try
            {
                if (!view.Ready || !view.locked || view.disk!=null || view.accounts.Length!=0)
                    throw new InvalidOperationException();
                view.examples=ShowcaseCatalog.Create();
                foreach (var row in view.examples.Where(x=>x.Favorite)) view.favorites.Add(IdentityKey(row));
                view.managing=true;
                view.SyncControls();
                view.Theme.SelectedIndex=1;
                view.inspecting=true;
                view.ArrangeDirectory();
                await Shot("accounts");
                view.Theme.SelectedIndex=2;
                await Shot("accounts-dark");
                view.Theme.SelectedIndex=1;
                view.OpenTools("settings");
                await Shot("settings");
                view.CloseTools();
                view.inspecting=false;
                view.Search.Text="garden";
                await Shot("same-site");
                view.Theme.SelectedIndex=2;
                view.ResultRows.SelectedIndex=1;
                view.inspecting=true;
                view.ArrangeDirectory();
                await Shot("search-dark");
                view.Theme.SelectedIndex=1;
                view.inspecting=false;
                view.Width=420;
                view.Height=704;
                view.ArrangeDirectory();
                await Shot("narrow");
                view.inspecting=true;
                view.ArrangeDirectory();
                await Shot("narrow-detail");
                app.Shutdown(0);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.GetType().Name);
                app.Shutdown(1);
            }

            async Task Shot(string name)
            {
                await Task.Delay(190);
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
                view.UpdateLayout();
                if (!view.Ready || !view.locked || !view.browsing || view.disk!=null || !view.IsVisible ||
                    view.accounts.Length!=0 || view.Search.Text is not ("" or "garden") || view.Login.IsVisible ||
                    view.ResultRows.Items.Count!=(view.Search.Text=="" ? 128 : 18) || view.IsActive)
                    throw new InvalidOperationException();
                var size=view.Viewport.RenderSize;
                var dpi=VisualTreeHelper.GetDpi(view.Viewport);
                var image=new RenderTargetBitmap((int)Math.Round(size.Width*dpi.DpiScaleX),
                    (int)Math.Round(size.Height*dpi.DpiScaleY),dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);
                image.Render(view.LayoutRoot);
                var png=new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(image));
                var root=Path.GetFullPath(@"..\..\..\..",AppContext.BaseDirectory);
                if (!File.Exists(Path.Combine(root,"Entryleaf.csproj"))) throw new IOException();
                foreach (var part in new[]{"preview","compact"})
                {
                    root=Directory.CreateDirectory(Path.Combine(root,part)).FullName;
                    if (File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
                }
                string file=Path.Combine(root,name+".png");
                if (new FileInfo(file).LinkTarget!=null) throw new IOException();
                using var output=File.Create(file);
                png.Save(output);
                Console.WriteLine($"{name} {size.Width:F0}x{size.Height:F0} DIP, {dpi.PixelsPerInchX:F0} DPI, {view.ResultRows.Items.Count} rows, scroll {view.Viewport.ScrollableHeight:F1}");
            }
        }
        view.ContentRendered+=CaptureViews;
        return app.Run(view);
    }

    // This opt-in run owns a separate empty test directory. Capture only its own WPF client.
    static int RunDirectoryChecks()
    {
        var app=new Application();
        var view=new Shell(false,Guid.NewGuid());
        async void Begin(object? sender,EventArgs e)
        {
            view.ContentRendered-=Begin;
            app.Shutdown(await view.CheckDirectory());
        }
        view.ContentRendered+=Begin;
        return app.Run(view);
    }

    static System.Collections.Generic.IEnumerable<Button> VisualButtons(DependencyObject owner)
    {
        if (owner is Button button) yield return button;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(owner);i++)
            foreach(var b in VisualButtons(VisualTreeHelper.GetChild(owner,i))) yield return b;
    }

    async Task<int> CheckDirectory()
    {
        string path=Directory.CreateDirectory(Path.GetFullPath("preview/compact")).FullName;
        string log=Path.Combine(path,"window.txt");
        File.WriteAllText(log,"");
        void Check(bool condition,string label)
        {
            File.AppendAllText(log,label+(condition ? " PASS\n" : " FAIL\n"));
            if (!condition) throw new InvalidOperationException();
        }
        async Task Settle()
        {
            await Task.Delay(150);
            UpdateLayout();
            if (!Ready || !IsVisible || !IsActive || !Session.Foreground(this)) throw new InvalidOperationException("No foreground");
        }
        async Task Click(Button b)
        {
            if (!b.IsEnabled || !b.IsVisible) throw new InvalidOperationException();
            ((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)!).Invoke();
            await Settle();
        }
        async Task Query(string value)
        {
            Search.Focus();
            ((IValueProvider)new TextBoxAutomationPeer(Search).GetPattern(PatternInterface.Value)!).SetValue(value);
            await Settle();
        }
        async Task KeyPressFromSearch()
        {
            Search.Focus();
            await KeyPress(Key.Down);
            await KeyPress(Key.Enter);
        }
        async Task KeyPress(Key key)
        {
            var input=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this)!,0,key)
                { RoutedEvent=Keyboard.PreviewKeyDownEvent };
            ((UIElement)Keyboard.FocusedElement).RaiseEvent(input);
            await Settle();
            Check(input.Handled,"Local key "+key);
        }
        async Task Capture(string name)
        {
            await Settle();
            using var secret=Secret.SecurePassword;
            if (!locked || disk!=null || !IsLoaded || accounts.Length!=0 || Login.Text.Length!=0 ||
                secret.Length!=0 || Search.Text is not ("" or "garden") || !Session.Foreground(this))
                throw new InvalidOperationException("Unexpected data");
            var dpi=VisualTreeHelper.GetDpi(Viewport);
            var size=Viewport.RenderSize;
            var bitmap=new RenderTargetBitmap((int)Math.Round(size.Width*dpi.DpiScaleX),
                (int)Math.Round(size.Height*dpi.DpiScaleY),dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);
            bitmap.Render(LayoutRoot);
            var pixel=new byte[4];
            bitmap.CopyPixels(new Int32Rect(bitmap.PixelWidth-10,bitmap.PixelHeight-10,1,1),pixel,4,0);
            Check(pixel[3]==255 && (Theme.SelectedIndex==0 || (Theme.SelectedIndex==2 ? pixel[2]<100 : pixel[2]>200)),"Opaque theme "+name);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var file=File.Create(Path.Combine(path,name+".png"));
            png.Save(file);
            File.AppendAllText(log,$"{name} {size.Width:F0}x{size.Height:F0} DIP, {dpi.PixelsPerInchX:F0} DPI, scroll {Viewport.ScrollableHeight:F1}\n");
            Check(Viewport.ScrollableWidth<1 && Viewport.ScrollableHeight<1,"Fit "+name);
        }
        try
        {
            Activate();
            await Task.Delay(400);
            Check(Ready && Session.Foreground(this) && locked && Gate.IsVisible && !storage.Exists,"Isolated locked startup");
            Theme.SelectedIndex=1;
            await Capture("locked");
            await Click(QuickBrowse);
            Check(locked && browsing && !Gate.IsVisible && !Access.IsVisible && !Login.IsVisible &&
                ResultRows.Items.Count==128 && directory.Select(x=>x.Entry.Domain).Distinct().Count()==32 &&
                directory.Select(x=>x.Entry.Alias).Distinct().Count()==128,"128 metadata-only rows, 32 domains");
            Check(ResultRows.Items.Cast<DirectoryRow>().Count(x=>x.Pinned)==8 &&
                ResultRows.Items.Cast<DirectoryRow>().Take(16).Count(x=>x.Pinned)==1,"Eight stars and site-first ordering");
            Check(SelectedSite.Text=="GitHub" && Related.Children.Count==1 && InspectActions.Children.Count==0 &&
                ResultRows.ItemContainerGenerator.ContainerFromIndex(127)==null,"Inspector and virtualization");
            await KeyPress(Key.Down);
            Check(ResultRows.IsKeyboardFocusWithin,"Keyboard focus on result");
            await KeyPress(Key.Enter);
            Check(expanded?.Inline?.IsVisible==true,"Enter expands inline");
            await Capture("accounts");
            Theme.SelectedIndex=2;
            await Capture("accounts-dark");
            Theme.SelectedIndex=1;
            await Settle();
            Button Pin() => VisualButtons((ListBoxItem)ResultRows.ItemContainerGenerator.ContainerFromIndex(0)!)
                .Single(b=>b.Tag as string=="pin");
            await Click(Pin());
            Check(FavTabCount.Text=="7" && SelectedSite.Text=="GitHub","Unpin preserves selection");
            await Click(Pin());
            await Click(Recents);
            Check(ResultRows.Items.Count==1 && SelectedSite.Text=="GitHub","Session history");
            await Click(AllTab);
            await Click(SettingsButton);
            Check(ToolsOpen && !ResultRows.IsVisible && ToolPanel.Content is Border { Background.Opacity:1 }, "Settings replace the directory");
            await Click(VisualButtons(ToolPanel).Single(b=>AutomationProperties.GetAutomationId(b)=="Appearance0"));
            Check(Theme.SelectedIndex==0,"System theme selected");
            if(!SystemParameters.HighContrast) await Capture("settings");
            await Click(VisualButtons(ToolPanel).Single(b=>AutomationProperties.GetAutomationId(b)=="CloseTools"));
            Check(ResultRows.IsVisible && !ToolsOpen, "Settings return to list");
            Theme.SelectedIndex=1;
            await Settle();
            await Click(FavTab);
            Check(ResultRows.Items.Count==8,"Favorites filter");
            await Click(AllTab);
            ResultRows.SelectedIndex=127;
            FocusSelection();
            await Settle();
            Check(ResultRows.ItemContainerGenerator.ContainerFromIndex(127) is ListBoxItem { IsVisible:true },
                "Last row reachable");
            await Query("GARDEN robin");
            Check(ResultRows.Items.Count==1 && SelectedUser.Text=="ro••41","Two term case insensitive search");
            await Query("missing-example");
            Check(ResultRows.Items.Count==0 && SearchEmpty.IsVisible && SelectedUser.Text=="" && !InspectPane.IsVisible,"No stale details");
            await KeyPress(Key.Escape);
            Check(ResultRows.Items.Count==128,"Escape restores all");
            await Query("garden");
            Check(ResultRows.Items.Count==18 && SelectedSite.Text=="Garden","18 identities on one site");
            await Capture("same-site");
            Theme.SelectedIndex=2;
            await Settle();
            await KeyPressFromSearch();
            await Capture("search-dark");
            Width=720;
            await Settle();
            await Click((Button)Related.Children[0]);
            Check(Search.Text=="garden" && SelectedUser.Text=="ro••41","Switch related identity");
            Theme.SelectedIndex=1;
            Width=420;
            Height=704;
            await Settle();
            if (ListBack.IsVisible) await Click(ListBack);
            await Query("garden");
            Check(singlePane && compact && ListPane.IsVisible && !InspectPane.IsVisible && Lock.IsVisible,"Narrow list");
            await Capture("narrow");
            await KeyPress(Key.Down);
            await KeyPress(Key.Enter);
            Check(InspectPane.IsVisible && !ListPane.IsVisible,"Narrow detail");
            await Capture("narrow-detail");
            await KeyPress(Key.Escape);
            Check(ListPane.IsVisible && Search.Text=="garden","Return keeps search");
            await Click(Lock);
            Check(locked && !browsing && Gate.IsVisible && !Manager.IsVisible && ResultRows.Items.Count==0 &&
                Search.Text=="" && SelectedUser.Text=="" && favorites.Count==0 && !storage.Exists,"Close clears volatile state");
            return 0;
        }
        catch (Exception e)
        {
            File.AppendAllText(log,$"Stopped {e.GetType().Name} ready={Ready} foreground={Session.Foreground(this)} active={IsActive}\n");
            return 1;
        }
    }
}
