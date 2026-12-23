using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Entryleaf;

public partial class Shell
{
    DemoStorage.State? reviewedBackup;

    // Backups are validated by the same fixture helper. No paths or entry contents are shown.
    static (int Added,int Removed,int Changed,int Stars) BackupDelta(DemoStorage.State from,DemoStorage.State to)
    {
        static (string,string) Key(Account a) => (a.Origin,a.Username);
        static bool Pinned(DemoStorage.State snapshot,Account a) =>
            (snapshot.Pins & (1L<<DemoStorage.IndexOf(a)))!=0;
        var original=from.Rows().ToDictionary(Key);
        var next=to.Rows().ToDictionary(Key);
        int overlap=0,changed=0,stars=0;
        foreach (var (key,item) in next)
        {
            if (!original.TryGetValue(key,out var before)) continue;
            ++overlap;
            if (before!=item) ++changed;
            if (Pinned(from,before)!=Pinned(to,item)) ++stars;
        }
        return (next.Count-overlap,original.Count-overlap,changed,stars);
    }

    async Task BeginBackup(string command)
    {
        if (!ManagementReady() || detail!=null || disk==null || ToolsOpen) return;
        if (!storage.HasBackup)
        {
            if (command=="backup") await RunStorage(command);
            else Preview([],"未找到备份，当前库未更改。");
            return;
        }

        int epoch=sessionEpoch;
        var original=disk;
        busy=true;
        HideCards();
        Login.Clear();
        Secret.Clear();
        Status.Text="正在核验本地备份…";
        SyncControls();
        try
        {
            var snapshot=await storage.Run("inspect",keyIndex,original);
            if (sessionEpoch!=epoch || CheckIdle(Environment.TickCount64)) return;
            if (!Ready || !IsActive || !Session.Foreground(this) || original!=disk)
            {
                ClearVault("窗口或会话已变化，请重新解锁。");
                return;
            }
            if (managing) PresentBackupReview(command,original,snapshot);
            else ReviewStorage(command,snapshot);
        }
        catch(Exception)
        {
            if (sessionEpoch==epoch) ClearVault("无法验证备份或主库。已停止操作，未替换文件。");
        }
        finally
        {
            busy=false;
            if (IsLoaded) SyncControls();
        }
    }

    void PresentBackupReview(string command,DemoStorage.State original,DemoStorage.State backup)
    {
        bool restore=command=="restore";
        var (added,removed,changed,stars)=restore ? BackupDelta(original,backup) : BackupDelta(backup,original);
        var guard=GuardTools();
        string verb=restore ? "恢复备份" : "替换备份";
        Status.Text="已核验备份，尚未替换文件。";
        MountTools(verb,body=>{
            ToolHeading(body,restore ? "用备份替换本地演示库" : "用本地演示库替换上次备份");
            body.Children.Add(ToolText($"当前库 {original.Rows().Length} 个账号    ·    已验证的备份 {backup.Rows().Length} 个账号",14,false,"Muted"));
            AddToolRow(body,"新增账号","",ToolText(added.ToString(),15,true));
            AddToolRow(body,"移除账号","改名按移除旧名、增加新名计算。",ToolText(removed.ToString(),15,true,removed>0 ? "Danger":"Ink"));
            AddToolRow(body,"密码变更","同站同名的账号",ToolText(changed.ToString(),15,true));
            AddToolRow(body,"星标变更","同站同名的账号",ToolText(stars.ToString(),15,true));
            var notice=ToolText(restore ? "确认后，备份以来的新增、编辑和删除都会被撤销。" :
                "仅保留这一份备份。确认后，原备份将被替换。",13,false,"Muted");
            notice.Margin=new Thickness(0,15,0,18);
            body.Children.Add(notice);
            var actions=new WrapPanel();
            var apply=ToolAction("确认"+verb,"CommitBackup",async ()=>{
                if (guard.Epoch!=sessionEpoch || guard.Snapshot!=disk || !ManagementReady()) return;
                CloseTools();
                reviewedBackup=backup;
                confirmAction=command;
                await RunStorage(command);
            },true);
            actions.Children.Add(apply);
            var cancel=ToolAction("取消","CancelBackup",CloseTools);
            cancel.Margin=new Thickness(8,0,0,0);
            actions.Children.Add(cancel);
            body.Children.Add(actions);
        });
    }
}
