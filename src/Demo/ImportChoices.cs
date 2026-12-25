using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Entryleaf;

public partial class Shell
{
    bool HasReview => pending.Length>0 || batchReview!=null;
    int Replacements => batchReview?.Items.Count(r=>r.Changed && r.UseIncoming) ?? 0;

    static void MarkChoice(Button button,bool active)
    {
        button.SetResourceReference(BackgroundProperty,active ? "Accent" : "Panel");
        button.SetResourceReference(ForegroundProperty,active ? "AccentText" : "Ink");
        button.SetResourceReference(BorderBrushProperty,active ? "Accent" : "Edge");
        button.FontWeight=active ? FontWeights.SemiBold : FontWeights.Normal;
        AutomationProperties.SetItemStatus(button,active ? "已选中" : "未选中");
    }

    void RefreshReviewActions()
    {
        bool visible=!locked && HasReview;
        Confirm.IsEnabled=visible && (pending.Length>0 || Replacements>0 || batchReview?.ThenEdge==true);
        Cancel.IsEnabled=visible;
        Review.Visibility=Show(visible);
        Choose.Visibility=Show(!visible && disk==null);
        Cancel.Content=Confirm.IsEnabled ? "取消" : "关闭";
        Confirm.Content=pending.Length==0 && batchReview!=null ? "应用选择" : "确认导入";
        if (batchReview?.ThenEdge==true)
            Confirm.Content=pending.Length==0 && Replacements==0 ? "保留并继续" : "导入并继续";
        if (batchReview is not {Changed:>0} review || busy) return;
        Status.Text=pending.Length==0 && Replacements==0
            ? $"{review.Source} 新增 0，跳过重复 {review.Skipped}。可逐条选择更新。"
            : $"新增 {pending.Length} 个账号，更新 {Replacements} 个密码。";
    }

    UniformGrid ConflictChoices(PreviewItem row)
    {
        var box=new UniformGrid {Columns=2,VerticalAlignment=VerticalAlignment.Center};
        var review=batchReview;
        string label=DemoSites.FromOrigin(row.Item.Origin)+" "+DemoSites.Mask(row.Item);
        var old=Choice("保留原密码",false);
        var next=Choice("使用新密码",true);
        box.Children.Add(old);
        box.Children.Add(next);
        return box;

        Button Choice(string title,bool incoming)
        {
            var b=new Button {Content=title,FontSize=12,Padding=new Thickness(4,3,4,3),
                MinHeight=32,Margin=new Thickness(3,0,0,0)};
            AutomationProperties.SetName(b,label+" "+title);
            AutomationProperties.SetAutomationId(b,(incoming ? "UseNew" : "KeepOld")+DemoStorage.IndexOf(row.Item));
            MarkChoice(b,row.UseIncoming==incoming);
            b.Click+=(_,_)=>{
                if (busy || locked || review==null || !ReferenceEquals(review,batchReview) ||
                    !b.IsVisible || !Ready || !Session.Foreground(this)) return;
                row.UseIncoming=incoming;
                foreach (Button candidate in box.Children)
                    MarkChoice(candidate,ReferenceEquals(candidate,b));
                RefreshReviewActions();
            };
            return b;
        }
    }

    long MergeMask()
    {
        if (batchReview==null || Replacements==0) throw new InvalidDataException();
        return MergeMask(accounts,pending,batchReview);
    }

    static long MergeMask(IEnumerable<Account> existing, Account[] added, BatchReview review)
    {
        var rows=existing.ToList();
        foreach (var decision in review.Items.Where(i=>i.UseIncoming))
        {
            var item=decision.Item;
            int index=rows.FindIndex(a=>a.Origin==item.Origin && a.Username==item.Username);
            if (!decision.Changed || !decision.Skip || index<0 || rows[index].Password==item.Password)
                throw new InvalidDataException();
            rows[index]=item;
        }
        return DemoStorage.Encode([..rows,..added]);
    }
}
