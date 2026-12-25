using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Entryleaf;
public partial class Shell
{
    bool reviewedAtStartup;
    bool returnToDirectory;

    void FinishReview(string message)
    {
        bool toDirectory=returnToDirectory;
        returnToDirectory=false;
        Preview([],message);
        if (toDirectory) GoToDirectory(message);
        else Feedback.Text=LoginHint;
    }

    void GoToDirectory(string message)
    {
        if (locked || busy || disk == null || HasReview || !Ready || !Session.Foreground(this)) return;
        HideCards();
        Login.Clear();
        Secret.Clear();
        managing = true;
        Preview([],message);
        Search.Focus();
    }

    // Only the two immutable sample manifests are reachable here. Never remember paths.
    void ReviewSamples(int source)
    {
        if (source is <1 or >3 || !ManagementReady() || detail != null || ToolsOpen) return;
        CloseManager();
        HideCards();
        Login.Clear();
        Secret.Clear();
        var (added,review) = SamplePlan(source,accounts);
        if (added.Length == 0 && review.Changed == 0)
        {
            if (source == 3) ReviewSamples(2);
            else FinishReview($"{review.Source}已全部存在，未写入重复账号。");
            return;
        }
        Preview(added,$"新增 {added.Length} 个账号，确认前不会写入。",review);
    }

    static (Account[] Added,BatchReview Review) SamplePlan(int source,IEnumerable<Account> before)
    {
        if (source is <1 or >3) throw new ArgumentOutOfRangeException(nameof(source));
        string browser = source == 2 ? "Edge" : "Chrome";
        var rows = Import.SyntheticSource(browser).Select(item => {
            var old = before.SingleOrDefault(a => a.Origin == item.Origin && a.Username == item.Username);
            return new PreviewItem(item,old != null,old != null && item.Password != old.Password);
        }).ToArray();
        var added = rows.Where(r => !r.Skip).Select(r => r.Item).ToArray();
        int changed = rows.Count(r => r.Changed);
        var review = new BatchReview(browser+" 合成样本",rows,rows.Length-added.Length,changed,
            ThenEdge:source == 3, BuiltIn:true);
        return (added,review);
    }

    void AfterStorage(string command,BatchReview? previous,bool recovered)
    {
        if (locked || disk == null || !Ready || !Session.Foreground(this)) return;
        if (recovered || command is "create" or "open")
        {
            lastInteraction = Environment.TickCount64;
            if (!reviewedAtStartup && prefs != null)
            {
                reviewedAtStartup = true;
                if (settings.ReviewSource != 0)
                {
                    returnToDirectory=settings.OpenDirectory;
                    ReviewSamples(settings.ReviewSource);
                    return;
                }
            }
            if (prefs != null && settings.OpenDirectory) GoToDirectory(Status.Text);
        }
        else if (command is "save" or "merge" && (previous?.BuiltIn == true || returnToDirectory))
        {
            if (previous?.ThenEdge==true) ReviewSamples(2);
            else FinishReview(Status.Text);
        }
    }

    void CancelReview()
    {
        if (busy || locked || !HasReview) return;
        FinishReview("已取消本批预览，未写入本批账号。");
    }

    ComboBox OptionList(string name,string id,string[] names,int selectedIndex,Action<int> change)
    {
        var box = new ComboBox { ItemsSource = names, SelectedIndex = selectedIndex, MinWidth = 110,
            MaxWidth = 175, MinHeight = 32, VerticalAlignment = VerticalAlignment.Center };
        box.SetResourceReference(ForegroundProperty,"Ink");
        box.SetResourceReference(BackgroundProperty,"Panel");
        AutomationProperties.SetName(box,name);
        AutomationProperties.SetAutomationId(box,id);
        box.SelectionChanged += (_,_) => {
            if (ToolsOpen && box.IsVisible && box.SelectedIndex >= 0) change(box.SelectedIndex);
        };
        return box;
    }

    void ReviewSetting(Panel body)
    {
        var sources = OptionList("启动后预览合成样本","StartupReview",
            ["关闭","Chrome","Edge","Chrome 和 Edge"],settings.ReviewSource,
            option => SavePreference(settings with { ReviewSource = option }));
        AddToolRow(body,"启动后自动预览","首次建库或解锁后检查所选样本，各批确认后才写入。",sources);
    }
}
