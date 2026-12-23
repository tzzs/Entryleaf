using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Entryleaf;

public partial class Shell
{
    sealed record DetailRequest(Account Original,bool Deleting,DemoStorage.State Expected,int Epoch);
    DetailRequest? detail;
    bool managing;
    bool aliasChoice;
    bool alternateChoice;
    int listVersion;
    Account[] filtered=[];

    void ConnectManagement()
    {
        ConnectDirectory();
        Manage.Click+=(_,_)=>{
            if (detail!=null || !ManagementReady()) return;
            if (managing)
            {
                CloseManager();
                Preview([],"已返回登录演示。");
                Feedback.Text=LoginHint;
                return;
            }
            managing=true;
            HideCards();
            Login.Clear();
            Secret.Clear();
            Preview([],"搜索、编辑或删除本地演示账号。");
            Search.Focus();
        };
        Search.TextChanged+=(_,_)=> {
            if (managing && detail==null && (disk!=null || browsing)) RenderResults();
        };
        ClearSearch.Click+=(_,_)=> { Search.Clear(); Search.Focus(); };
        NameBase.Click+=(_,_)=>SetEdit(false,alternateChoice);
        NameAlt.Click+=(_,_)=>SetEdit(true,alternateChoice);
        PasswordBase.Click+=(_,_)=>SetEdit(aliasChoice,false);
        PasswordAlt.Click+=(_,_)=>SetEdit(aliasChoice,true);
        CancelDetail.Click+=(_,_)=>{
            if (!ManagementReady() || !managing || detail==null) return;
            detail=null;
            Preview([],"已取消，演示库未更改。");
            Search.Focus();
        };
        SaveDetail.Click+=async (_,_)=>{
            if (!managing || !ManagementReady() || detail==null || !SaveDetail.IsEnabled) return;
            await RunStorage(detail.Deleting ? "delete" : "edit");
        };
    }

    bool ManagementReady()
    {
        if (busy || locked || disk==null || HasReview || confirmAction!=null || CheckIdle(Environment.TickCount64) ||
            !Ready || !Session.Foreground(this)) return false;
        if (storage.Current(disk)) return true;
        ClearVault("文件已变更，请重新解锁。");
        return false;
    }

    void CloseManager()
    {
        managing=false;
        detail=null;
        listVersion++;
        aliasChoice=alternateChoice=false;
        Search.Clear();
        filtered=[];
        ResultRows.ItemsSource=null;
        onlyPinned=inspecting=recentView=false;
        sort=settings.DirectorySort;
        examples=null;
        directory=[];
        InspectSelection();
        AllTabCount.Text=FavTabCount.Text="";
        MatchCount.Text=SearchEmpty.Text=DetailIdentity.Text=DetailHint.Text="";
        NameBase.Content=NameAlt.Content=null;
    }

    void SyncManager()
    {
        Heading.Text=detail==null ? "账号管理" : detail.Deleting ? "删除账号" : "编辑账号";
        Domain.Text=detail==null ? $"{accounts.Length} 个账号  ·  {accounts.Select(a=>a.Origin).Distinct().Count()} 个网站"
            : detail.Original.Origin[8..];
        AccountList.Visibility=Show(detail==null);
        AccountDetail.Visibility=Show(detail!=null);
        Footer.Text="仅限演示账号，不接受真实凭据";
        if (detail==null)
        {
            NameBase.Content=NameAlt.Content=null;
            DetailIdentity.Text=DetailHint.Text="";
            RenderResults();
            return;
        }
        var item=detail.Original;
        DetailIdentity.Text=$"{DemoSites.Title(DemoSites.FromOrigin(item.Origin))}    ·    {DemoSites.Mask(item)}";
        EditFields.Visibility=Show(!detail.Deleting);
        SaveDetail.SetResourceReference(BackgroundProperty,detail.Deleting ? "Danger" : "Accent");
        SaveDetail.SetResourceReference(ForegroundProperty,detail.Deleting ? "DangerText" : "AccentText");
        SaveDetail.Content=detail.Deleting ? "确认删除" : "保存更改";
        if (detail.Deleting)
        {
            SaveDetail.IsEnabled=true;
            DetailHint.Text="确认从当前演示库删除这个账号？删除后，登录页将不再显示它。其他网站的同名账号和已有备份不受影响。";
            return;
        }
        int origin=DemoStorage.IndexOf(item)%15;
        NameBase.Content=DemoSites.Mask(DemoStorage.Sample(origin));
        NameAlt.Content=DemoSites.Mask(DemoStorage.Sample(origin+30));
        UpdateEdit();
    }

    Account EditCandidate()
    {
        if (detail==null || detail.Deleting) throw new InvalidOperationException();
        int id=DemoStorage.IndexOf(detail.Original);
        if (id<0) throw new InvalidDataException();
        return DemoStorage.Sample(id%15+(aliasChoice ? 30 : 0)+(alternateChoice ? 15 : 0));
    }

    void SetEdit(bool alias,bool alternate)
    {
        if (detail is not {Deleting:false} || !managing || !ManagementReady()) return;
        aliasChoice=alias;
        alternateChoice=alternate;
        UpdateEdit();
    }

    void UpdateEdit()
    {
        if (detail==null || detail.Deleting) return;
        MarkChoice(NameBase,!aliasChoice);
        MarkChoice(NameAlt,aliasChoice);
        MarkChoice(PasswordBase,!alternateChoice);
        MarkChoice(PasswordAlt,alternateChoice);
        var candidate=EditCandidate();
        bool collision=accounts.Any(a=>a!=detail.Original && a.Origin==candidate.Origin && a.Username==candidate.Username);
        SaveDetail.IsEnabled=!collision && candidate!=detail.Original;
        DetailHint.Text=collision ? "本站已有同名账号，请选用另一个用户名。" :
            "只能选择预设的演示值。修改仅影响当前网站的这条记录。";
    }

    long ManagementMask()
    {
        if (detail==null || detail.Expected!=disk || detail.Epoch!=sessionEpoch ||
            !accounts.Contains(detail.Original)) throw new InvalidDataException();
        var remaining=accounts.Where(a=>a!=detail.Original).ToList();
        if (!detail.Deleting) remaining.Add(EditCandidate());
        return DemoStorage.Encode(remaining.ToArray());
    }
}
