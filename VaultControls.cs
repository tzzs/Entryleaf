using System;
using System.Windows;
using System.Linq;
using System.Threading.Tasks;

namespace Entryleaf;
public partial class Shell
{
    static Visibility Show(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;

    void SyncControls()
    {
        bool persistent = disk!=null;
        bool deciding = confirmAction!=null;
        bool reviewing = HasReview;
        bool editing = detail!=null;
        bool exists = storage.Exists;
        Gate.Visibility=TemporaryHint.Visibility=Show(locked && !browsing);
        Temporary.Visibility=Show(locked);
        Temporary.IsEnabled=!busy;
        DirectoryTabs.Visibility=Show(managing && !editing);
        DirectoryTabs.IsEnabled=!busy;
        Actions.Visibility=Show(!locked || browsing);
        Status.Visibility=Show(!locked);
        Commands.Visibility=Show(!locked);
        Form.Visibility=Show(!locked && batchReview==null && !managing);
        Manager.Visibility=Show(managing && (persistent || browsing));
        Manager.IsEnabled=!busy;
        Manage.Visibility=Show(persistent && !reviewing && !editing);
        Manage.IsEnabled=!busy && !deciding;
        Manage.Content=managing ? "返回登录演示" : "管理账号";
        GateHint.Text=exists ? "选择建库时使用的公开测试口令。解锁后只显示合成账号。" :
            "创建后可导入合成样本并在本机保留。测试口令公开，不能保护真实密码。";
        bool recovery=locked && !exists && storage.HasBackup;
        Access.Visibility=Show(!recovery);
        if (recovery)
        {
            Heading.Text="恢复演示库";
            GateHint.Text="找到了备份，主库缺失。请选择备份使用的测试口令。恢复会验证备份并创建主库。";
        }
        Access.Tag=exists ? "open" : "create";
        Access.Content=exists ? "解锁演示库" : "创建演示库";
        SyncSite(persistent,reviewing || deciding);
        if (managing) SyncManager();
        else if (locked && !recovery) Heading.Text="本机密码库";
        GateMessage.Text=locked ? (Status.Text + " " + cleanupWarning).Trim() : "";
        Recover.Visibility=Show(locked && !exists && storage.HasBackup);
        Choose.Visibility=Show(!persistent && !reviewing);
        BrowserActions.Visibility=Show(persistent && !reviewing);
        Reset.Visibility=Show(!locked && !persistent);
        Backup.Visibility=Show(persistent);
        Restore.Visibility=Show(persistent && storage.HasBackup && !reviewing && !deciding && !editing);
        Decision.Visibility=Show(deciding);
        Chrome.IsEnabled=Edge.IsEnabled=Backup.IsEnabled=persistent && !busy && !deciding && !reviewing && !editing;
        Gate.IsEnabled=Temporary.IsEnabled=Decision.IsEnabled=Restore.IsEnabled=!busy;
        Review.IsEnabled=!busy;
        Login.IsEnabled=Secret.IsEnabled=!locked && !busy && batchReview==null && !managing;
        Lock.IsEnabled=!locked || browsing;
        if (browsing) CompactSummary.Text=Summary.Text="示例目录";
        else if (persistent) CompactSummary.Text=Summary.Text=$"KDBX  ·  {accounts.Length} 个账号";
        ArrangeShell(Frame.ActualWidth>0 ? Frame.ActualWidth : Width);
    }

    void ReviewStorage(string command, DemoStorage.State backup)
    {
        if (locked || busy || disk==null || HasReview || detail!=null || !storage.HasBackup) return;
        HideCards();
        reviewedBackup=backup;
        confirmAction=command;
        ApplyChange.Content=command=="backup" ? "替换备份" : "确认恢复";
        var delta=command=="backup" ? BackupDelta(backup,disk) : BackupDelta(disk,backup);
        Status.Text=(command=="backup" ? "替换备份" : "恢复将替换当前库")+
            $"。新增 {delta.Added}，移除 {delta.Removed}，更新密码 {delta.Changed}，变更星标 {delta.Stars}。";
        SyncControls();
    }

    void ApplySnapshot(DemoStorage.State result,string command,int key)
    {
        sessionEpoch++;
        keyIndex=key;
        disk=result;
        if (command=="restore") recent.Clear();
        else if (command is "edit" or "delete" && detail!=null)
        {
            string previous=detail.Original.Origin[8..]+"/"+detail.Original.Username;
            int index=recent.IndexOf(previous);
            if (index>=0)
            {
                if (command=="delete") recent.RemoveAt(index);
                else recent[index]=detail.Original.Origin[8..]+"/"+EditCandidate().Username;
            }
        }
        vault.Start(result.Rows());
        favorites.Clear();
        foreach(var item in accounts)
            if ((result.Pins & (1L<<DemoStorage.IndexOf(item)))!=0)
                favorites.Add(item.Origin[8..]+"/"+item.Username);
        detail=null;
        if (!accounts.Any(a=>a.Origin==target.Origin)) SetSite(DemoSite.Garden);
        Login.Clear();
        Secret.Clear();
        Preview([],command switch {
            "create"=>"建库完成。可导入 Chrome 或 Edge 合成样本。",
            "open"=>"已解锁本机演示库。",
            "pin"=>"常用标记已保存到演示库。",
            "backup"=>"已验证加密备份。",
            "restore"=>"已恢复备份并重新读取。",
            "edit"=>"已保存更改，已核对演示库。",
            "delete"=>"已从当前演示库删除账号。",
            "merge"=>$"已新增 {pending.Length} 个，更新 {Replacements} 个密码。",
            _=>"已写入演示库并回读验证。"
        });
        Feedback.Text=LoginHint;
        SyncControls();
    }

    async Task RunStorage(string command,int pin=-1)
    {
        if (busy || CheckIdle(Environment.TickCount64)) return;
        if (command=="pin" && (!managing || !ManagementReady() || detail!=null || pin is <0 or >=60 ||
            ResultRows.SelectedItem is not DirectoryRow selectedRow || selectedRow.Sample!=pin)) return;
        if (!Ready || !Session.Foreground(this)) { ClearVault("无法确认前台或会话，请回到本机窗口重试。"); return; }
        if (locked && command is not ("create" or "open" or "restore")) return;
        if (!locked && (disk==null || command is "create" or "open")) return;
        if (command=="create" && storage.HasBackup) return;
        if (command=="restore" && (locked ? storage.Exists : confirmAction!="restore" || reviewedBackup==null)) return;
        if (command=="backup" && storage.HasBackup && (confirmAction!="backup" || reviewedBackup==null)) return;
        var backupBefore=reviewedBackup;
        if (command is "edit" or "delete")
        {
            if (detail==null || !managing || detail.Expected!=disk || detail.Epoch!=sessionEpoch ||
                detail.Deleting!=(command=="delete") || !SaveDetail.IsEnabled) return;
        }
        else if (detail!=null) return;
        int epoch=sessionEpoch;
        int key=locked ? KeyChoice.SelectedIndex : keyIndex;
        var previous=batchReview;
        bool applied=false;
        busy=true;
        HideCards();
        Status.Text="正在验证演示库…";
        SyncControls();
        try
        {
            if (locked && HelloChoice.IsChecked==true && !await VerifyWindowsUser(epoch)) return;
            if (epoch!=sessionEpoch || !Ready || !Session.Foreground(this))
            {
                if (epoch==sessionEpoch) ClearVault("窗口或会话已变化，操作已取消。");
                return;
            }
            long? mask=command switch {
                "save"=>DemoStorage.Encode([..accounts,..pending]),
                "merge"=>MergeMask(),
                "pin"=>1L<<pin,
                "edit" or "delete"=>ManagementMask(),
                _=>null
            };
            var result=await storage.Run(command,key,disk,mask,backupBefore);
            if (epoch!=sessionEpoch || CheckIdle(Environment.TickCount64)) return;
            if (!Ready || !Session.Foreground(this))
            {
                ClearVault("窗口或会话已变更，请重新解锁核对文件。");
                return;
            }
            ApplySnapshot(result,command,key);
            applied=true;
        }
        catch (Exception)
        {
            if (epoch!=sessionEpoch) return;
            ClearVault(command switch {
                "open"=>"解锁失败。请核对测试口令或检查文件是否损坏。",
                "restore"=>"无法恢复。请核对测试口令和备份，再重新打开检查。",
                "create"=>"未能确认建库结果。请检查文件和本地组件。",
                _=>"未能确认写入结果，已锁定。请重新打开检查。"
            });
        }
        finally
        {
            busy=false;
            if (IsLoaded) SyncControls();
        }
        if (applied && IsLoaded) AfterStorage(command,previous,command=="restore" && backupBefore==null);
    }
}
