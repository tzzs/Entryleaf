using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Entryleaf;
public partial class Shell
{
    static string LoginPreviewDirectory(string? subfolder=null)
    {
        var root=Path.GetFullPath(@"..\..\..\..",AppContext.BaseDirectory);
        if (!File.Exists(Path.Combine(root,"Entryleaf.csproj"))) throw new IOException("PREVIEW_ROOT");
        foreach (var part in new[]{"preview","compact-login",subfolder})
        {
            if (part==null) continue;
            root=Path.Combine(root,part);
            if (Directory.CreateDirectory(root).Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("PREVIEW_LINK");
        }
        return root;
    }

    static void SaveLoginPreview(FrameworkElement root,double dpi,string path,Action? validate=null)
    {
        validate?.Invoke();
        var bmp=new RenderTargetBitmap(checked((int)Math.Ceiling(root.ActualWidth*dpi/96)),
            checked((int)Math.Ceiling(root.ActualHeight*dpi/96)),dpi,dpi,PixelFormats.Pbgra32);
        bmp.Render(root);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var bytes=new MemoryStream();
        png.Save(bytes);
        validate?.Invoke();
        if (new FileInfo(path).LinkTarget!=null) throw new IOException("PREVIEW_LINK");
        using var file=File.Create(path);
        bytes.WriteTo(file);
    }

    // Coordinates in the actual client viewport detect both reflow and unwanted scrolling.
    Rect LoginRect(FrameworkElement field) =>
        new(field.TranslatePoint(new Point(),LayoutRoot),field.RenderSize);
    (Rect Account,Rect Password,Rect Submit) LoginGeometry() =>
        (LoginRect(Login),LoginRect(Secret),LoginRect(DemoSubmit));

    bool CheckOverlay((Rect Account,Rect Password,Rect Submit) before,string log,string context,bool live)
    {
        var after=LoginGeometry();
        var menu=LoginRect(SuggestionSurface);
        var overlap=Rect.Intersect(menu,after.Password);
        var gap=menu.Top-after.Account.Bottom;
        File.AppendAllText(log,$"{context} DIP before={before} after={after} surface={menu} overlap={overlap}\n");
        if (before!=after || after.Account.Width<=0 || after.Account.Height<=0 || after.Password.Height<=0 ||
            after.Submit.Width<=0 || after.Submit.Height<=0 || DemoSubmit.IsEnabled ||
            after.Submit.Top<after.Password.Bottom || SuggestionSurface.Visibility!=Visibility.Visible ||
            Math.Abs(menu.Left-after.Account.Left)>1 || Math.Abs(menu.Right-after.Account.Right)>1 ||
            gap < -1 || gap > 12 || overlap.IsEmpty || overlap.Height<=0 || overlap.Width<=0 ||
            Cards.Children.Count==0) return false;

        var first=(Button)Cards.Children[0];
        var row=LoginRect(first);
        if (row.Height<28 || row.Width<=0 || !menu.Contains(new Point(row.Left+1,row.Top+1)) ||
            !menu.Contains(new Point(row.Right-1,row.Bottom-1)) ||
            first.Content is FrameworkElement inner && inner.ActualWidth+1<inner.DesiredSize.Width)
            return false;
        if (!live) return true;

        // Probe the real input layer: an overlap on paper alone doesn't prove the menu won hit testing.
        bool ReceivesInput(FrameworkElement owner,Rect area)
        {
            var point=new Point(area.Left+area.Width/2,area.Top+area.Height/2);
            return LayoutRoot.InputHitTest(point) is Visual hit && (hit==owner || owner.IsAncestorOf(hit));
        }
        return new Rect(LayoutRoot.RenderSize).Contains(menu) && ReceivesInput(SuggestionSurface,overlap) &&
            ReceivesInput(first,row);
    }

    // Detached WPF tree: genuine per-visual DPI layout, never changes the user's display.
    static int RenderPreviews()
    {
        string dir=LoginPreviewDirectory("detached");
        string log=Path.Combine(dir,"layout.txt");
        File.WriteAllText(log,"");
        foreach (int dpi in new[]{96,144,192})
            for (int theme=1;theme<=3;theme++)
                if (!CheckLayout(dpi,dir,log,theme) || !CheckLayout(dpi,dir,log,theme,800,568)) return 1;
        File.AppendAllText(log,"18 layouts PASS\n");
        return 0;
    }

    static bool CheckLayout(int dpi,string dir,string log,int theme=1,int width=376,int height=650)
    {
        var sample=new Shell();
        try
        {
            sample.Theme.SelectedIndex=theme;
            sample.ArrangeShell(width);
            sample.Frame.MinHeight=height;
            var view=sample.LayoutRoot;
            sample.Content=null;
            view.Resources.MergedDictionaries.Add(sample.Resources);
            System.Windows.Documents.TextElement.SetFontFamily(view,sample.FontFamily);
            System.Windows.Documents.TextElement.SetFontSize(view,sample.FontSize);
            System.Windows.Documents.TextElement.SetForeground(view,(Brush)sample.Resources["Ink"]);
            view.UseLayoutRounding=true;
            sample.CompactSummary.Text=sample.Summary.Text="2 个演示账号";
            sample.Status.Text=SampleNotice;
            double scale=dpi/96d;
            var outer=new Decorator { Child=view };
            var size=new Size(width,height);
            void Layout()
            {
                outer.Measure(size);
                outer.Arrange(new Rect(size));
                outer.UpdateLayout();
            }
            // These two fixed fixtures have no click handler, secret, or active integration.
            sample.SuggestionHost.Text="garden.example";
            sample.Cards.Children.Add(sample.CreateCard(new Account("https://garden.example","demo-jade",""),1,2));
            sample.Cards.Children.Add(sample.CreateCard(new Account("https://garden.example","demo-luna",""),2,2));
            // Materialize the ScrollViewer template before assigning DPI to its visual subtree.
            sample.Cards.Visibility=sample.SuggestionSurface.Visibility=Visibility.Visible;
            Layout();
            VisualTreeHelper.SetRootDpi(outer,new DpiScale(scale,scale));
            static void Refresh(DependencyObject node)
            {
                if (node is UIElement ui) { ui.InvalidateMeasure(); ui.InvalidateVisual(); }
                for (int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
                    Refresh(VisualTreeHelper.GetChild(node,i));
            }
            sample.SuggestionSurface.Visibility=Visibility.Collapsed;
            Refresh(outer);
            Layout();
            var before=sample.LoginGeometry();

            sample.Cards.Visibility=sample.SuggestionSurface.Visibility=Visibility.Visible;
            sample.Feedback.Text=InteractionHint;
            Refresh(outer);
            Layout();
            var prefix=width==376 ? "narrow" : "render";
            var name=$"{prefix}-{theme}-{dpi}";
            SaveLoginPreview(outer,dpi,Path.Combine(dir,name+".png"));
            File.AppendAllText(log,$"{name} DPI card={VisualTreeHelper.GetDpi(sample.Cards.Children[0]).PixelsPerInchX} login={VisualTreeHelper.GetDpi(sample.Login).PixelsPerInchX} secret={VisualTreeHelper.GetDpi(sample.Secret).PixelsPerInchX}\n");
            return VisualTreeHelper.GetDpi(sample.Cards.Children[0]).PixelsPerInchX==dpi &&
                VisualTreeHelper.GetDpi(sample.Login).PixelsPerInchX==dpi &&
                VisualTreeHelper.GetDpi(sample.Secret).PixelsPerInchX==dpi &&
                sample.CheckOverlay(before,log,name,false);
        }
        finally { sample.Close(); }
    }
}
