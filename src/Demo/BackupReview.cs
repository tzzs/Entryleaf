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
            var summary=ToolText($"当前库 {original.Rows().Length} 个账号  ·  已验证的备份 {backup.Rows().Length} 个账号",13.5,false,"Muted");
            summary.Margin=new Thickness(4,0,0,12);
            body.Children.Add(summary);

            var metrics=new System.Windows.Controls.Primitives.UniformGrid { Columns=2, Margin=new Thickness(-4,0,-4,8) };
            void Metric(string label,int value,string hint,string tone="Ink")
            {
                var stack=new StackPanel();
                var num=ToolText(value.ToString(),24,true,tone);
                num.FontFamily=new System.Windows.Media.FontFamily("Segoe UI Variable Display, Segoe UI");
                stack.Children.Add(num);
                var title=ToolText(label,13.5,true);
                title.Margin=new Thickness(0,2,0,0);
                stack.Children.Add(title);
                if (hint.Length>0)
                {
                    var sub=ToolText(hint,12,false,"Muted");
                    sub.Margin=new Thickness(0,2,0,0);
                    stack.Children.Add(sub);
                }
                var card=new Border { Child=stack, CornerRadius=new CornerRadius(12), BorderThickness=new Thickness(1),
                    Padding=new Thickness(14,12,14,12), Margin=new Thickness(4) };
                card.SetResourceReference(Border.BackgroundProperty,"Card");
                card.SetResourceReference(Border.BorderBrushProperty,"SoftEdge");
                metrics.Children.Add(card);
            }
            Metric("新增账号",added,"将写入库中的记录",added>0 ? "Accent" : "Ink");
            Metric("移除账号",removed,"改名按移除旧名计",removed>0 ? "Danger" : "Ink");
            Metric("密码变更",changed,"同站同名的账号");
            Metric("星标变更",stars,"同站同名的账号");
            body.Children.Add(metrics);

            body.Children.Add(ToolBanner(restore ? "确认后，备份以来的新增、编辑和删除都会被撤销。" :
                "仅保留这一份备份。确认后，原备份将被替换。",
                restore ? "Danger" : "Muted", restore ? "DangerSoft" : "Card", restore ? "DangerBorder" : "SoftEdge"));

            var actions=new WrapPanel { Margin=new Thickness(0,16,0,0) };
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
