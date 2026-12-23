using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Entryleaf;

public partial class Shell
{
    // Detached, non-interactive visual regression over the two independently verified fixture snapshots.
    // Never activate a window, fabricate focus, trigger a control or render a filled field.
    void RenderSnapshotChecks(DemoStorage.State original,DemoStorage.State backup,string folder)
    {
        void Guard()
        {
            using var password=Secret.SecurePassword;
            if (IsLoaded || IsVisible || IsActive || hwnd!=IntPtr.Zero || allowWindowsPrompt ||
                disk!=original || !storage.Current(original) || !storage.Current(backup,true) ||
                Login.Text.Length!=0 || password.Length!=0 || Search.Text.Length!=0 ||
                !managing || Cards.Children.Count!=0 || ResultRows.Items.Count!=9)
                throw new InvalidOperationException("SNAPSHOT_GUARD");
        }
        Guard();
        var root=LayoutRoot;
        Content=null;
        root.IsHitTestVisible=false;
        root.Resources.MergedDictionaries.Add(Resources);
        TextElement.SetFontFamily(root,FontFamily);
        TextElement.SetFontSize(root,FontSize);
        TextElement.SetForeground(root,(Brush)Resources["Ink"]);
        root.UseLayoutRounding=true;
        VisualTreeHelper.SetRootDpi(root,new DpiScale(1,1));
        void Layout(int width)
        {
            var size=new Size(width,720);
            ArrangeShell(width);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
        }

        void Save(string name,int width)
        {
            Layout(width);
            if (Math.Abs(root.ActualWidth-width)>1 || Math.Abs(root.ActualHeight-720)>1)
                throw new InvalidOperationException("SNAPSHOT_BOUNDS");
            SaveLoginPreview(root,96,Path.Combine(folder,"layout-"+name+".png"),Guard);
        }

        Layout(1060);
        if (ResultRows.SelectedItem is not DirectoryRow { Pinned:true } ||
            Search.Background!=Resources["Panel"] || Search.Foreground!=Resources["Ink"])
            throw new InvalidOperationException("SNAPSHOT_PALETTE");
        inspecting=true;
        Save("stars",1060);
        if (InspectActions.Children.Count!=3 || expanded==null ||
            !InspectActions.Children.OfType<Button>().All(b=>b.ActualWidth>30 && b.ActualHeight>=28))
            throw new InvalidOperationException("SNAPSHOT_ACTIONS");
        inspecting=false;
        foreach(int width in new[]{392,420})
        {
            Layout(width);
            var identities=Elements<TextBlock>(ResultRows).Where(t=>t.Name=="RowIdentity").ToArray();
            if (identities.Length!=accounts.Length) throw new InvalidOperationException("SNAPSHOT_COUNT");
            foreach(var text in identities)
            {
                var measure=new TextBlock { FontFamily=text.FontFamily, FontSize=text.FontSize,
                    FontWeight=text.FontWeight, Text="demo-s•••e-02" };
                measure.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                if (text.ActualWidth+0.5<measure.DesiredSize.Width)
                    throw new InvalidOperationException("SNAPSHOT_MASK");
            }
        }
        Save("narrow",420);
        if (Viewport.ScrollableWidth>0 || ListPane.ActualWidth<310 || !compact)
            throw new InvalidOperationException("SNAPSHOT_NARROW");
        PresentBackupReview("restore",original,backup);
        Save("restore",1060);
        Save("restore-narrow",420);
        if (Elements<ScrollViewer>(ToolPanel).Any(s=>s.ScrollableWidth>0) ||
            !Elements<Button>(ToolPanel).Any(b=>b.Content as string=="确认恢复备份" && b.ActualWidth>80))
            throw new InvalidOperationException("SNAPSHOT_BACKUP");
        CloseTools();
        Guard();
    }
}
