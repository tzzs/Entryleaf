using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Entryleaf;

public partial class Shell
{
    // Never bind Account (which contains a password) to a visual or automation peer.
    sealed class DirectoryRow(ShowcaseEntry entry,int sample,bool pinned) : System.ComponentModel.INotifyPropertyChanged
    {
        public ShowcaseEntry Entry { get; }=entry;
        public int Sample { get; }=sample;
        public bool Pinned { get; }=pinned;
        public string Site => Entry.Site;
        public string Masked => Entry.Masked;
        public string PinHint => Pinned ? "取消常用" : "设为常用";
        public string Description => $"{Site}，{Entry.Domain}，{Masked}" + (Pinned ? "，常用" : "");
        public override string ToString() => Description;
        public bool Matches(string[] words)
        {
            const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
            foreach (var word in words)
                if (!Site.Contains(word, comparison) && !Entry.Domain.Contains(word, comparison) &&
                    !Entry.Alias.Contains(word, comparison) && !Masked.Contains(word, comparison)) return false;
            return true;
        }
        public FrameworkElement? Inline { get; private set; }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        public void Display(FrameworkElement? value)
        {
            Inline=value;
            PropertyChanged?.Invoke(this,new(nameof(Inline)));
        }
    }

    StackPanel InspectActions=new();
    DirectoryRow? expanded;
    bool recentView;
    readonly List<(string Domain, string Alias)> recent = [];
    int sort;
    void Remember(string domain,string alias)
    {
        var key=(domain,alias);
        recent.Remove(key);
        recent.Insert(0,key);
        if (recent.Count>128) recent.RemoveAt(128);
    }
    ShowcaseEntry[]? examples;
    bool browsing => examples != null;
    bool onlyPinned, singlePane, inspecting;
    readonly HashSet<(string Domain, string Alias)> favorites = [];
    DirectoryRow[] directory = [];
    static (string Domain, string Alias) IdentityKey(ShowcaseEntry item) => (item.Domain, item.Alias);

    void ConnectDirectory()
    {
        Viewport.ScrollChanged += (_,e) => {
            if (e.OriginalSource==Viewport && e.ViewportHeightChange!=0) ArrangeDirectory();
        };
        ListPane.SizeChanged += (_,_)=>UpdateColumns();
        SearchHost.SizeChanged += (_,_)=>FindShortcut.Visibility=Show(Search.Text.Length==0 && SearchHost.ActualWidth>=294);
        sort=settings.DirectorySort;
        QuickBrowse.Click += (_,_) => OpenExamples();
        SettingsButton.Click+=(_,_)=>OpenTools("settings");
        BackupTools.Click+=(_,_)=>OpenTools("backup");
        EmptySources.Click+=(_,_)=>OpenTools("import");
        ImportTools.Click+=(_,_)=>OpenTools("import");
        NewEntry.Click+=(_,_)=>OpenTools("add");
        Recents.Click+=(_,_)=>FilterDirectory(false,true);
        MobileMenu.Click+=(_,_)=>OpenMenu(MobileMenu,["全部账号","常用","最近使用","导入账号","备份与恢复","设置","登录演示"],choice=>{
            switch(choice)
            {
                case 0: case 1: case 2: FilterDirectory(choice==1,choice==2); break;
                case 3: OpenTools("import"); break;
                case 4: OpenTools("backup"); break;
                case 5: OpenTools("settings"); break;
                case 6: (browsing ? Temporary : Manage).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); break;
            }
        });
        SortButton.Click+=(_,_)=>OpenMenu(SortButton,["默认顺序","常用优先","网站名称","最近使用"],choice=>{
            if (choice is <0 or >3 || !managing || busy || detail!=null || ToolsOpen ||
                CheckIdle(Environment.TickCount64) || !(browsing ? Ready && Session.Foreground(this) : ManagementReady())) return;
            sort=choice;
            if (!browsing) SavePreference(settings with { DirectorySort=choice });
            RenderResults();
        },sort);
        AllTab.Click += (_,_) => FilterDirectory(false);
        FavTab.Click += (_,_) => FilterDirectory(true);
        ListBack.Click += (_,_) => BackToList();
        Favorite.Click += (_,_) => ToggleFavorite();
        Search.GotKeyboardFocus+=(_,_)=> {
            if (!managing || !inspecting) return;
            inspecting=false;
            ArrangeDirectory();
        };
        ResultRows.SelectionChanged += (_,_) => InspectSelection();
        ResultRows.AddHandler(Button.ClickEvent,new RoutedEventHandler((_,e)=>{
            if (e.OriginalSource is not Button {DataContext: DirectoryRow row, Tag:string tag} ||
                tag is not ("pin" or "details") || !ResultRows.Items.Contains(row)) return;
            bool close=inspecting && ReferenceEquals(row,ResultRows.SelectedItem);
            ResultRows.SelectedItem=row;
            if (tag=="pin") ToggleFavorite();
            else if (close) BackToList();
            else OpenInspection();
            e.Handled=true;
        }));
        ResultRows.PreviewKeyDown += (_,e) => {
            if (e.Key==Key.Enter && e.OriginalSource is not Button && ResultRows.SelectedItem!=null)
            {
                OpenInspection();
                e.Handled=true;
            }
        };
        Rail.SizeChanged += (_,_)=> { if (managing) ArrangeDirectory(); };
        ResultRows.PreviewMouseLeftButtonUp += (_,e) => {
            if (e.OriginalSource is not System.Windows.Media.Visual element ||
                ItemsControl.ContainerFromElement(ResultRows,element) is not ListBoxItem { IsSelected:true } item) return;
            // Let the star, more menu and edit/delete controls handle their own clicks.
            for (DependencyObject? node=element; node!=null && node!=item; node=System.Windows.Media.VisualTreeHelper.GetParent(node))
                if (node is Button) return;
            OpenInspection();
        };
        PreviewKeyDown += (_,e) => {
            if (ToolsOpen || !managing || detail!=null || busy || !Manager.IsVisible) return;
            if (e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control)
            {
                inspecting=false;
                ArrangeDirectory();
                Search.Focus();
                Search.SelectAll();
            }
            else if (e.Key==Key.Escape && inspecting) BackToList();
            else if (e.Key==Key.Escape && Search.Text.Length!=0) { Search.Clear(); Search.Focus(); }
            else if (Search.IsKeyboardFocused && e.Key is Key.Down or Key.Enter && ResultRows.Items.Count>0)
                FocusSelection();
            else return;
            e.Handled=true;
        };
    }

    static void OpenMenu(Button anchor,string[] choices,Action<int> execute,int current=-1)
    {
        var menu=new ContextMenu { PlacementTarget=anchor, Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom };
        for(int i=0;i<choices.Length;i++)
        {
            int index=i;
            var item=new MenuItem{Header=choices[i],IsChecked=i==current};
            item.Click+=(_,_)=>execute(index);
            menu.Items.Add(item);
        }
        menu.IsOpen=true;
    }

    void OpenExamples()
    {
        // The real vault remains locked. No storage operation or login target receives these rows.
        if (busy || !locked || !Ready || !Session.Foreground(this) || managing) return;
        lastInteraction=Environment.TickCount64;
        examples=ShowcaseCatalog.Create();
        foreach (var item in examples.Where(x=>x.Favorite)) favorites.Add(IdentityKey(item));
        managing=true;
        SyncControls();
        Search.Focus();
    }

    void FilterDirectory(bool favoritesOnly,bool recentOnly=false)
    {
        if (!managing || detail!=null || busy) return;
        recentView=recentOnly;
        onlyPinned=favoritesOnly;
        inspecting=false;
        RenderResults();
        Search.Focus();
    }

    void FocusSelection()
    {
        if (ResultRows.SelectedItem is not DirectoryRow selectedRow) return;
        ResultRows.ScrollIntoView(selectedRow);
        ResultRows.UpdateLayout();
        (ResultRows.ItemContainerGenerator.ContainerFromItem(selectedRow) as ListBoxItem)?.Focus();
    }

    void BackToList()
    {
        inspecting=false;
        ArrangeDirectory();
        FocusSelection();
    }

    void OpenInspection()
    {
        if (ResultRows.SelectedItem is not DirectoryRow row) return;
        Remember(row.Entry.Domain,row.Entry.Alias);
        inspecting=true;
        ArrangeDirectory();
        ResultRows.ScrollIntoView(row);
        if (singlePane) Favorite.Focus();
    }

    void ArrangeDirectory()
    {
        bool list=managing && detail==null;
        ActionDivider.Visibility=Show(!browsing && !list);
        LockText.Text=browsing ? "退出预览" : "锁定";
        AutomationProperties.SetName(Lock,LockText.Text);
        bool fullLock=list && compact;
        Grid.SetColumn(Lock,fullLock ? 0 : 2);
        Grid.SetColumnSpan(Lock,fullLock ? 3 : 1);
        VaultBadge.Text=browsing ? "示例库" : "本地库";
        VaultBadgeRow.Visibility=VaultBadge.Visibility=SettingsLinks.Visibility=Show(list && !compact);
        DirectoryTabs.Visibility=Show(list && !compact);
        MobileMenu.Visibility=Show(list && compact);
        if (!managing) return;
        if (detail!=null) { Manager.Height=double.NaN; return; }
        bool showDetail=inspecting && ResultRows.SelectedItem!=null && singlePane;
        Temporary.Visibility=Show(browsing && !compact);
        Manage.Visibility=Show(!browsing && !compact);
        Commands.Visibility=Status.Visibility=Restore.Visibility=Backup.Visibility=Visibility.Collapsed;
        DirectoryMessage.Text=Status.Text;
        DirectoryHeader.Visibility=Show(!showDetail);
        ListPane.Visibility=Show(!showDetail);
        InspectPane.Visibility=ListBack.Visibility=Show(showDetail);
        ListBack.Content="←  返回列表";
        ListCol.Width=showDetail ? new GridLength(0) : new GridLength(1,GridUnitType.Star);
        InspectCol.Width=showDetail ? new GridLength(1,GridUnitType.Star) : new GridLength(0);
        InspectPane.Padding=showDetail ? new Thickness(16,14,10,14) : new Thickness(20,18,14,18);
        InspectPane.Margin=showDetail ? new Thickness(0,0,0,8) : new Thickness(16,0,0,0);
        InspectPane.BorderThickness=new Thickness(1);
        Manager.Height=Math.Max(198,Viewport.ViewportHeight-(compact ? Rail.ActualHeight+16 : browsing ? 44 : 74));
        FindShortcut.Visibility=Show(Search.Text.Length==0 && SearchHost.ActualWidth>=294);
        UpdateColumns();
        UpdateExpansion();
    }

    void UpdateColumns() => ResultRows.Tag=ListPane.ActualWidth<600 ? "small" : "full";

    void UpdateExpansion()
    {
        var next=inspecting ? ResultRows.SelectedItem as DirectoryRow : null;
        if (expanded==next && (next==null || singlePane==(NarrowActions.Child!=null))) return;
        expanded?.Display(null);
        expanded=next;
        NarrowActions.Child=null;
        InspectActions=new StackPanel { Orientation=Orientation.Horizontal };
        if(next==null) return;
        if(!browsing)
        {
            InspectActions.Children.Add(LoginAction(next,listVersion));
            InspectActions.Children.Add(EntryAction(next,listVersion,false));
            InspectActions.Children.Add(EntryAction(next,listVersion,true));
        }
        if(singlePane)
        {
            NarrowActions.Child=InspectActions;
            return;
        }
        var inline=new DockPanel { Margin=new Thickness(48,0,4,10), MinHeight=34 };
        DockPanel.SetDock(InspectActions,Dock.Right);
        inline.Children.Add(InspectActions);
        var meta=new StackPanel { Orientation=Orientation.Horizontal, VerticalAlignment=VerticalAlignment.Center };
        var tag=new Border { CornerRadius=new CornerRadius(6), Padding=new Thickness(7,2,7,2), Margin=new Thickness(0,0,10,0),
            BorderThickness=new Thickness(1), VerticalAlignment=VerticalAlignment.Center };
        tag.SetResourceReference(Border.BackgroundProperty,"Panel");
        tag.SetResourceReference(Border.BorderBrushProperty,"AccentBorder");
        var tagText=new TextBlock { Text=browsing ? "示例目录" : "本机 KDBX", FontSize=11.5, FontWeight=FontWeights.SemiBold };
        tagText.SetResourceReference(TextBlock.ForegroundProperty,"Accent");
        tag.Child=tagText;
        meta.Children.Add(tag);
        var intro=new TextBlock { VerticalAlignment=VerticalAlignment.Center, FontSize=12.5, TextTrimming=TextTrimming.CharacterEllipsis,
            Text=browsing ? "无密码数据 · 退出预览后清空" : "密码  ••••••••••" };
        intro.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        meta.Children.Add(intro);
        inline.Children.Add(meta);
        var wrap=new StackPanel();
        var rule=new Border { Height=1, Margin=new Thickness(48,0,6,8), Opacity=0.65 };
        rule.SetResourceReference(Border.BackgroundProperty,"AccentBorder");
        wrap.Children.Add(rule);
        wrap.Children.Add(inline);
        next.Display(wrap);
    }

    Button LoginAction(DirectoryRow row,int version)
    {
        var action=new Button { Content="本站演示",Padding=new Thickness(11,4,11,4),MinHeight=30,FontSize=12.5,
            FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,6,0),BorderThickness=new Thickness(1) };
        action.SetResourceReference(ForegroundProperty,"Accent");
        action.SetResourceReference(BackgroundProperty,"Panel");
        action.SetResourceReference(BorderBrushProperty,"AccentBorder");
        AutomationProperties.SetAutomationId(action,"OpenDemo"+row.Sample);
        AutomationProperties.SetName(action,"打开 "+row.Site+" 登录演示，不自动填入");
        action.Click+=(_,_)=>{
            if (!managing || browsing || detail!=null || !inspecting || !action.IsVisible ||
                version!=listVersion || !ReferenceEquals(ResultRows.SelectedItem,row) || !ManagementReady()) return;
            var item=DemoStorage.Sample(row.Sample);
            if (!accounts.Contains(item)) return;
            CloseManager();
            SetSite(DemoSites.FromOrigin(item.Origin));
            Login.Clear();
            Secret.Clear();
            Preview([],"仅当前站点的演示账号可用。");
            Feedback.Text=LoginHint;
            Login.Focus();
        };
        return action;
    }

    async void ToggleFavorite()
    {
        if (!managing || detail!=null || busy || ResultRows.SelectedItem is not DirectoryRow row ||
            !(browsing ? Ready && Session.Foreground(this) : ManagementReady())) return;
        if (onlyPinned) inspecting=false;
        if (browsing)
        {
            var key=IdentityKey(row.Entry);
            if (!favorites.Remove(key)) favorites.Add(key);
            RenderResults();
        }
        else
        {
            await RunStorage("pin",row.Sample);
            if (!managing || locked || !IsLoaded) return;
        }
        if (InspectPane.IsVisible) Favorite.Focus(); else Search.Focus();
    }

    DirectoryRow DisplayRow(ShowcaseEntry entry,int sample=-1) => new(entry,sample,favorites.Contains(IdentityKey(entry)));

    DirectoryRow[] MatchDirectory(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int order = recentView ? 3 : sort;
        var ranks = order == 3
            ? recent.Select((key, index) => (key, index)).ToDictionary(pair => pair.key, pair => pair.index)
            : null;
        var found = directory.Where(row => (!onlyPinned || row.Pinned) &&
            (!recentView || ranks!.ContainsKey(IdentityKey(row.Entry))) && row.Matches(words));
        return (order switch
        {
            1 => found.OrderByDescending(row => row.Pinned),
            2 => found.OrderBy(row => row.Site, StringComparer.OrdinalIgnoreCase),
            3 => found.OrderBy(row => ranks!.GetValueOrDefault(IdentityKey(row.Entry), int.MaxValue)),
            _ => found
        }).ToArray();
    }

    void RenderResults()
    {
        ++listVersion;
        var previous=ResultRows.SelectedItem as DirectoryRow;
        string query=Search.Text.Trim();
        SearchPrompt.Visibility=Show(Search.Text.Length==0);
        ClearSearch.Visibility=Show(Search.Text.Length!=0);
        directory=examples!=null ? examples.Select(x=>DisplayRow(x)).ToArray()
            : accounts.OrderBy(a=>DemoSites.FromOrigin(a.Origin)).ThenBy(a=>a.Username,StringComparer.Ordinal)
                .Select(a=>DisplayRow(new ShowcaseEntry(DemoSites.FromOrigin(a.Origin).ToString(),a.Origin[8..],
                            a.Username,DemoSites.Mask(a),false),DemoStorage.IndexOf(a))).ToArray();
        var matches=MatchDirectory(query);
        AllTabCount.Text=directory.Length.ToString();
        FavTabCount.Text=directory.Count(x=>x.Pinned).ToString();
        Recents.Tag=recentView ? "current" : null;
        AllTab.Tag=onlyPinned || recentView ? null : "current";
        SortButton.Visibility=Show(!recentView);
        FavTab.Tag=onlyPinned ? "current" : null;
        AutomationProperties.SetItemStatus(Recents,recentView ? "当前页" : "");
        AutomationProperties.SetItemStatus(SortButton,sort switch {
            1=>"常用优先",2=>"网站名称",3=>"最近使用",_=>"默认顺序" });
        AutomationProperties.SetItemStatus(AllTab,onlyPinned || recentView ? "" : "当前页");
        AutomationProperties.SetItemStatus(FavTab,onlyPinned ? "当前页" : "");
        Heading.Text=ListTitle.Text=recentView ? "最近使用" : onlyPinned ? "常用账号" : "全部账号";
        Domain.Text=$"{directory.Select(r=>r.Entry.Domain).Distinct().Count()} 个网站  ·  "+(browsing ? "仅预览合成数据" : "本地演示库");
        MatchCount.Text=query.Length!=0 ? $"找到 {matches.Length} 个账号" : $"{matches.Length} 个账号";
        SearchEmpty.Visibility=Show(matches.Length==0);
        EmptySources.Visibility=Show(!browsing && directory.Length==0 && query.Length==0 && !onlyPinned && !recentView);
        SearchEmpty.Text=directory.Length==0 ? "演示库中还没有账号。导入样本或新增一个演示账号。" :
            recentView && query.Length==0 ? "本次会话中还没有打开过账号。" :
            onlyPinned && query.Length==0 ? "在账号详情中点星标，将账号加到这里。" : "没有匹配的账号，请换一个搜索词。";
        var selected=previous==null ? null : matches.FirstOrDefault(x=>x.Entry==previous.Entry);
        if(selected==null) inspecting=false;
        ResultRows.ItemsSource=matches;
        ResultRows.SelectedItem=selected ?? matches.FirstOrDefault();
        if (ResultRows.SelectedItem!=null) ResultRows.ScrollIntoView(ResultRows.SelectedItem);
        else inspecting=false;
        ArrangeDirectory();
    }

    void InspectSelection()
    {
        UpdateExpansion();
        Related.Children.Clear();
        SelectedSite.Text=SelectedUser.Text=SelectedDomain.Text=SelectedSource.Text=RelatedTitle.Text="";
        if (ResultRows.SelectedItem is not DirectoryRow row) return;
        SelectedSite.Text=row.Site;
        SelectedDomain.Text=row.Entry.Domain;
        SelectedUser.Text=row.Masked;
        SelectedSource.Text=browsing ? "内存示例 · 无密码数据" : "本机 KDBX · 合成样本";
        FavoriteLabel.Text=row.Pinned ? "已设为常用" : "设为常用";
        Favorite.ToolTip=browsing ? "退出预览后清空" : "常用标记随演示库保存和恢复";
        FavoriteIcon.Text=row.Pinned ? "\uE735" : "\uE734";
        AutomationProperties.SetName(Favorite,row.Pinned ? "取消常用" : "设为常用");
        int version=listVersion;
        foreach (var other in directory.Where(r=>r.Entry.Domain==row.Entry.Domain && r!=row))
        {
            var content=new DockPanel();
            var arrow=new TextBlock {Text="\uE76C", FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize=11, VerticalAlignment=VerticalAlignment.Center};
            arrow.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            DockPanel.SetDock(arrow,Dock.Right);
            content.Children.Add(arrow);
            var label=new TextBlock {Text=other.Site,Width=88,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center};
            label.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
            content.Children.Add(label);
            var suffix=new TextBlock {Text=other.Masked,FontFamily=new FontFamily("Cascadia Mono, Consolas"),
                FontSize=13,VerticalAlignment=VerticalAlignment.Center};
            suffix.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            content.Children.Add(suffix);
            var button=new Button {Content=content,HorizontalContentAlignment=HorizontalAlignment.Stretch,
                MinHeight=38,Padding=new Thickness(12,4,12,4),Margin=new Thickness(0,0,0,6),BorderThickness=new Thickness(1)};
            button.SetResourceReference(BackgroundProperty,"Panel");
            button.SetResourceReference(BorderBrushProperty,"SoftEdge");
            button.SetResourceReference(ForegroundProperty,"Ink");
            AutomationProperties.SetName(button,"查看 "+other.Description);
            button.Click+=(_,_)=>{
                if (!managing || detail!=null || version!=listVersion || !ReferenceEquals(ResultRows.SelectedItem,row) || busy) return;
                if (!ResultRows.Items.Contains(other))
                {
                    onlyPinned=recentView=false;
                    if (Search.Text.Length==0) RenderResults();
                    else Search.Clear();
                }
                ResultRows.SelectedItem=directory.Single(r=>r.Entry==other.Entry);
                ResultRows.ScrollIntoView(ResultRows.SelectedItem);
                OpenInspection();
            };
            Related.Children.Add(button);
        }
        if (Related.Children.Count>0) RelatedTitle.Text="本站其他账号";
    }

    Button EntryAction(DirectoryRow row,int version,bool deleting)
    {
        string caption=deleting ? "删除" : "编辑";
        int index=row.Sample;
        var b=new Button {Content=caption,Padding=new Thickness(11,4,11,4),MinHeight=30,FontSize=12.5,
            FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,6,0),BorderThickness=new Thickness(1)};
        b.SetResourceReference(ForegroundProperty,deleting ? "Danger" : "Ink");
        b.SetResourceReference(BackgroundProperty,deleting ? "DangerSoft" : "Panel");
        b.SetResourceReference(BorderBrushProperty,deleting ? "DangerBorder" : "Edge");
        AutomationProperties.SetAutomationId(b,(deleting ? "Delete" : "Edit")+index);
        AutomationProperties.SetName(b,$"{caption} {row.Site} {row.Masked}");
        b.Click+=(_,_)=>{
            if (!managing || detail!=null || !b.IsVisible || listVersion!=version || !ReferenceEquals(ResultRows.SelectedItem,row) ||
                !ManagementReady() || disk==null) return;
            var item=DemoStorage.Sample(index);
            if (!accounts.Contains(item)) return;
            aliasChoice=index>=30;
            alternateChoice=(index/15)%2==1;
            detail=new DetailRequest(item,deleting,disk,sessionEpoch);
            Status.Text=deleting ? "确认前不会删除任何账号。" : "可分别更换用户名和测试密码。";
            SyncControls();
            CancelDetail.Focus();
        };
        return b;
    }
}
