using System;
using System.Collections.Generic;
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
    static readonly Dictionary<string, DemoSite> Sites = Enum.GetValues<DemoSite>().ToDictionary(Origin);
    internal static DemoSite FromOrigin(string origin) =>
        Sites.TryGetValue(origin, out var site) ? site : throw new InvalidDataException();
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
    static readonly Dictionary<DemoSite, Geometry> Icons = Enum.GetValues<DemoSite>().ToDictionary(site => site, CreateIcon);
    internal static Geometry Icon(DemoSite site) => Icons[site];

    static Geometry CreateIcon(DemoSite site)
    {
        var icon = Geometry.Parse(site switch
        {
            DemoSite.Garden=>"F0 M2,19 C2,7 9,3 21,2 Q21,20 2,19 Z M2,19 L16,7 4,19 Z",
            DemoSite.Atlas=>"F0 M12,1 A11,11 0 1 1 11.99,1 Z M18.7,5.3 L14.6,14.6 5.3,18.7 9.4,9.4 Z M12,10.4 A1.6,1.6 0 1 1 11.99,10.4 Z",
            DemoSite.Studio=>"M11,1 Q12,10 21,11 Q12,12 11,21 Q10,12 1,11 Q10,10 11,1 Z M20,0 Q20,4 24,4 Q20,4 20,8 Q20,4 16,4 Q20,4 20,0 Z",
            _=>throw new InvalidDataException()
        });
        icon.Freeze();
        return icon;
    }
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
        Domain.Text=locked ? "Entryleaf" : batch ? $"{batchReview!.Source}  ·  {batchReview.Items.Length} 条记录" :
            DemoSites.Origin(site)["https://".Length..];
        Footer.Text=locked ? "个人密码与演示账号分开保存" :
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
                var icon=new System.Windows.Shapes.Path {Width=14,Height=14,Stretch=Stretch.Uniform,
                    Data=DemoSites.Icon(page),Margin=new Thickness(0,0,9,0)};
                icon.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,here ? "Accent" : "Muted");
                row.Children.Add(icon);
                var countPill=new Border { CornerRadius=new CornerRadius(7), Padding=new Thickness(7,1,7,1), VerticalAlignment=VerticalAlignment.Center };
                countPill.SetResourceReference(Border.BackgroundProperty,here ? "Soft" : "Rail");
                var counter=new TextBlock {Text=count.ToString(),FontSize=11.5,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center};
                counter.SetResourceReference(TextBlock.ForegroundProperty,here ? "Accent" : "Muted");
                countPill.Child=counter;
                DockPanel.SetDock(countPill,Dock.Right);
                row.Children.Add(countPill);
                row.Children.Add(new TextBlock {Text=page.ToString(),VerticalAlignment=VerticalAlignment.Center});
                b.Content=row;
                AutomationProperties.SetName(b,$"{page} 演示网站，{count} 个账号"+(here ? "，当前页" : ""));
                b.SetResourceReference(BackgroundProperty,here ? "Panel" : "Canvas");
                b.SetResourceReference(BorderBrushProperty,here ? "SoftEdge" : "Canvas");
                b.SetResourceReference(ForegroundProperty,here ? "Ink" : "RailInk");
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
        for (int i = 0; i < review.Items.Length; i++) BatchRows.Children.Add(PreviewLine(review.Items[i], i == review.Items.Length - 1));
    }

    Border PreviewLine(PreviewItem row, bool last = false)
    {
        var site=DemoSites.FromOrigin(row.Item.Origin);
        var name=DemoSites.Mask(row.Item);
        string result=row.Changed ? "密码冲突" : row.Skip ? "跳过重复" : "新增";
        var line=new Grid { MinHeight=52 };
        line.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(42)});
        line.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(0.75,GridUnitType.Star)});
        line.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
        line.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(172)});
        var tile=new Border { Width=30, Height=30, CornerRadius=new CornerRadius(8), BorderThickness=new Thickness(1),
            HorizontalAlignment=HorizontalAlignment.Left, VerticalAlignment=VerticalAlignment.Center };
        tile.SetResourceReference(Border.BackgroundProperty,"Panel");
        tile.SetResourceReference(Border.BorderBrushProperty,"SoftEdge");
        var icon=new System.Windows.Shapes.Path {Width=15, Height=15, Stretch=Stretch.Uniform,
            HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center, Data=DemoSites.Icon(site)};
        icon.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,"Accent");
        tile.Child=icon;
        line.Children.Add(tile);
        TextBlock Label(int column,string label,string brush)
        {
            var t=new TextBlock {Text=label,VerticalAlignment=VerticalAlignment.Center};
            t.SetResourceReference(TextBlock.ForegroundProperty,brush);
            Grid.SetColumn(t,column);
            line.Children.Add(t);
            return t;
        }
        Label(1,site.ToString(),"Ink").FontWeight=FontWeights.SemiBold;
        var maskLabel=Label(2,name,"Muted");
        maskLabel.FontFamily=new FontFamily("Cascadia Mono, Consolas");
        maskLabel.FontSize=13;
        if (row.Changed)
        {
            var choices=ConflictChoices(row);
            Grid.SetColumn(choices,3);
            line.Children.Add(choices);
            line.RowDefinitions.Add(new RowDefinition {Height=new GridLength(1,GridUnitType.Star),MinHeight=36});
            line.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
            line.SizeChanged+=(_,e)=>{
                if (!e.WidthChanged) return;
                bool stacked=e.NewSize.Width<414;
                line.ColumnDefinitions[3].Width=new GridLength(stacked ? 0 : 172);
                Grid.SetColumn(choices,stacked ? 1 : 3);
                Grid.SetColumnSpan(choices,stacked ? 2 : 1);
                Grid.SetRow(choices,stacked ? 1 : 0);
                choices.Margin=new Thickness(0,0,0,stacked ? 8 : 0);
            };
        }
        else
        {
            line.ColumnDefinitions[3].Width=new GridLength(90);
            var pill=new Border { CornerRadius=new CornerRadius(7), Padding=new Thickness(9,3,9,3),
                HorizontalAlignment=HorizontalAlignment.Right, VerticalAlignment=VerticalAlignment.Center,
                BorderThickness=new Thickness(1) };
            pill.SetResourceReference(Border.BackgroundProperty,row.Skip ? "Panel" : "AccentSoft");
            pill.SetResourceReference(Border.BorderBrushProperty,row.Skip ? "SoftEdge" : "AccentBorder");
            var tag=new TextBlock { Text=result, FontSize=12, FontWeight=row.Skip ? FontWeights.Normal : FontWeights.SemiBold };
            tag.SetResourceReference(TextBlock.ForegroundProperty,row.Skip ? "Muted" : "Accent");
            pill.Child=tag;
            Grid.SetColumn(pill,3);
            line.Children.Add(pill);
        }
        var border=new Border {Child=line, BorderThickness=new Thickness(0,0,0,last ? 0 : 1)};
        border.SetResourceReference(BorderBrushProperty,"SoftEdge");
        AutomationProperties.SetName(border,$"{site}，{name}，{result}");
        return border;
    }
}
