using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Entryleaf;

// These are local test surfaces. CSV, display text and window titles cannot create a target.
internal enum DemoSite { Garden, Atlas, Studio }

internal static class DemoSites
{
    internal static string Origin(DemoSite site) => site switch
    {
        DemoSite.Garden=>"https://garden.example",
        DemoSite.Atlas=>"https://atlas.example",
        DemoSite.Studio=>"https://studio.example",
        _=>throw new InvalidDataException()
    };
    internal static DemoSite FromOrigin(string origin) =>
        Enum.GetValues<DemoSite>().Single(s=>Origin(s)==origin);
    internal static string Title(DemoSite site) => site+" Demo";
    internal static string Mask(Account a)
    {
        bool alias=a.Username.EndsWith("-02",StringComparison.Ordinal);
        string user=alias ? a.Username[..^3] : a.Username;
        // Two Garden samples end in "ge". Distinguish them without exposing a third letter.
        string masked=user is "demo-edge" or "demo-sage"
            ? user[5]+"•••"+user[^1] : "•••"+(user.Length>7 ? user[^2..] : "");
        return "demo-"+masked+(alias ? "-02" : "");
    }
    internal static Geometry Icon(DemoSite site) => Geometry.Parse(site switch
    {
        DemoSite.Garden=>"F0 M2,19 C2,7 9,3 21,2 Q21,20 2,19 Z M2,19 L16,7 4,19 Z",
        DemoSite.Atlas=>"F0 M12,1 A11,11 0 1 1 11.99,1 Z M18.7,5.3 L14.6,14.6 5.3,18.7 9.4,9.4 Z M12,10.4 A1.6,1.6 0 1 1 11.99,10.4 Z",
        DemoSite.Studio=>"M11,1 Q12,10 21,11 Q12,12 11,21 Q10,12 1,11 Q10,10 11,1 Z M20,0 Q20,4 24,4 Q20,4 20,8 Q20,4 16,4 Q20,4 20,0 Z",
        _=>throw new InvalidDataException()
    });
}

public partial class Shell
{
    sealed record PreviewItem(Account Item, bool Skip, bool Changed)
    {
        public bool UseIncoming {get;set;}
    }
    sealed record BatchReview(string Source,PreviewItem[] Items,int Skipped,int Changed, bool ThenEdge=false, bool BuiltIn=false);
    BatchReview? batchReview;
    DemoSite site;

    void SetSite(DemoSite next)
    {
        HideCards();
        site=next;
        target=new Garden(this,Login,Secret,next);
    }

    void NavigateDemo(DemoSite next)
    {
        if (locked || busy || disk==null || managing || HasReview || confirmAction!=null ||
            !SiteNav.IsVisible || !Ready || !Session.Foreground(this)) return;
        if (!storage.Current(disk)) { ClearVault("文件已变更，请重新解锁。"); return; }
        // A page transition replaces the integration and revokes all old card delegates.
        SetSite(next);
        filling=true;
        try { Login.Clear(); Secret.Clear(); }
        finally { filling=false; }
        SyncControls();
        Feedback.Text=LoginHint;
    }

    void SiteArt()
    {
        SiteTile.Visibility=Show(!contrastMode && !managing);
        SiteShape.Data=locked || batchReview!=null ? (Geometry)FindResource("Mark") : DemoSites.Icon(site);
    }

    void SyncSite(bool persistent,bool waiting)
    {
        bool batch=batchReview!=null;
        bool multiple=persistent && accounts.Any(a=>a.Origin!=DemoSites.Origin(DemoSite.Garden));
        bool showPages=multiple && !batch && !managing;
        SiteNav.Visibility=Show(showPages);
        SiteNav.IsEnabled=!waiting && !busy;
        Form.Margin=new Thickness(0,compact ? 18 : showPages ? 22 : 36,0,0);
        Footline.Margin=new Thickness(0,showPages || batch || managing ? 15 : 30,0,0);
        BatchPanel.Visibility=Show(batch);
        Heading.Text=locked ? "本地演示库" : batch ? "导入预览" : DemoSites.Title(site);
        Domain.Text=locked ? "KDBX 4.1" : batch ? $"{batchReview!.Source}  ·  {batchReview.Items.Length} 条记录" :
            DemoSites.Origin(site)["https://".Length..];
        Footer.Text=locked ? "仅限合成数据，关闭应用后需重新解锁" :
            batch ? "仅导入合成数据，确认后写入本地演示库" : "仅填入演示窗口，不会自动提交";
        AutomationProperties.SetName(Login,DemoSites.Title(site)+" 账号");
        RefreshSuggestionHelp();
        AutomationProperties.SetName(Secret,DemoSites.Title(site)+" 密码");
        SiteArt();
        if (showPages)
        {
            foreach (var (page,b) in new[] { (DemoSite.Garden,GardenPage), (DemoSite.Atlas,AtlasPage), (DemoSite.Studio,StudioPage) })
            {
                int count=accounts.Count(a=>a.Origin==DemoSites.Origin(page));
                bool here=site==page;
                b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                var row=new DockPanel {Margin=new Thickness(6,0,6,0)};
                var icon=new System.Windows.Shapes.Path {Width=15,Height=15,Stretch=Stretch.Uniform,
                    Data=DemoSites.Icon(page),Margin=new Thickness(0,0,8,0)};
                icon.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,here ? "LeafInk" : "RailInk");
                row.Children.Add(icon);
                var counter=new TextBlock {Text=count.ToString(),VerticalAlignment=VerticalAlignment.Center};
                DockPanel.SetDock(counter,Dock.Right);
                row.Children.Add(counter);
                row.Children.Add(new TextBlock {Text=page.ToString(),VerticalAlignment=VerticalAlignment.Center});
                b.Content=row;
                AutomationProperties.SetName(b,$"{page} 演示网站，{count} 个账号"+(here ? "，当前页" : ""));
                b.SetResourceReference(BackgroundProperty,here ? "Leaf" : "Rail");
                b.SetResourceReference(ForegroundProperty,here ? "LeafInk" : "RailInk");
                b.FontWeight=here ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }
        BatchRows.Children.Clear();
        BatchSummary.Text=BatchHint.Text="";
        if (batchReview is not { } review) return;
        BatchSummary.Text=$"新增 {pending.Length}    ·    重复 {review.Skipped-review.Changed}    ·    密码冲突 {review.Changed}";
        BatchHint.Text=review.Changed>0 ? "逐条选择要保留的密码。确认导入前，库中的账号不会改变。" :
            "仅在同一网站内去重。不同网站的同名账号会分别保存。";
        if (review.ThenEdge) BatchHint.Text += " 本批确认后将预览 Edge 样本，取消会结束两批预览。";
        RefreshReviewActions();
        foreach (var row in review.Items) BatchRows.Children.Add(PreviewLine(row));
    }

    Border PreviewLine(PreviewItem row)
    {
        var site=DemoSites.FromOrigin(row.Item.Origin);
        var name=DemoSites.Mask(row.Item);
        string result=row.Changed ? "密码冲突" : row.Skip ? "跳过重复" : "新增";
        var line=new Grid { MinHeight=49 };
        line.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(25)});
        line.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(0.77,GridUnitType.Star)});
        line.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
        line.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(163)});
        var icon=new System.Windows.Shapes.Path {Width=19, Height=19, Stretch=Stretch.Uniform,
            HorizontalAlignment=HorizontalAlignment.Left, Data=DemoSites.Icon(site)};
        icon.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,"Accent");
        line.Children.Add(icon);
        TextBlock Label(int column,string label,string brush)
        {
            var t=new TextBlock {Text=label,VerticalAlignment=VerticalAlignment.Center};
            t.SetResourceReference(TextBlock.ForegroundProperty,brush);
            Grid.SetColumn(t,column);
            line.Children.Add(t);
            return t;
        }
        Label(1,site.ToString(),"Ink").FontWeight=FontWeights.SemiBold;
        Label(2,name,"Muted").FontSize=13;
        if (row.Changed)
        {
            var choices=ConflictChoices(row);
            Grid.SetColumn(choices,3);
            line.Children.Add(choices);
            line.RowDefinitions.Add(new RowDefinition {Height=new GridLength(1,GridUnitType.Star),MinHeight=32});
            line.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
            line.SizeChanged+=(_,e)=>{
                if (!e.WidthChanged) return;
                bool stacked=e.NewSize.Width<404;
                line.ColumnDefinitions[3].Width=new GridLength(stacked ? 0 : 163);
                Grid.SetColumn(choices,stacked ? 1 : 3);
                Grid.SetColumnSpan(choices,stacked ? 2 : 1);
                Grid.SetRow(choices,stacked ? 1 : 0);
                choices.Margin=new Thickness(0,0,0,stacked ? 8 : 0);
            };
        }
        else
        {
            line.ColumnDefinitions[3].Width=new GridLength(82);
            var tag=Label(3,result,row.Skip ? "Muted" : "Accent");
            tag.HorizontalAlignment=HorizontalAlignment.Right;
            tag.FontWeight=row.Skip ? FontWeights.Normal : FontWeights.SemiBold;
        }
        var border=new Border {Child=line, BorderThickness=new Thickness(0,0,0,1)};
        border.SetResourceReference(BorderBrushProperty,"SoftEdge");
        AutomationProperties.SetName(border,$"{site}，{name}，{result}");
        return border;
    }
}
