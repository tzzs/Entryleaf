using System;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Entryleaf;

public partial class Shell
{
    string? PickBackup(bool save)
    {
        FileDialog dialog = save
            ? new SaveFileDialog { Title = "将加密备份保存为新文件", OverwritePrompt = true,
                FileName = $"Entryleaf-{DateTime.Now:yyyyMMdd-HHmmss}.elbackup" }
            : new OpenFileDialog { Title = "选择个人库加密备份", CheckFileExists = true, Multiselect = false };
        dialog.Filter = "Entryleaf 加密备份|*.elbackup";
        dialog.DefaultExt = ".elbackup";
        dialog.AddToRecent = false;
        dialog.DereferenceLinks = false;
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    sealed partial class PersonalPage
    {
        void BackupPage()
        {
            string? file;
            try { file = pickBackup(true); }
            catch (Exception) { if (Current) Message("无法选择备份位置。", true); return; }
            if (file == null || !Active) return;
            ConfirmWithMaster(file);
        }

        void ChangeMasterPage() => ConfirmWithMaster(null);

        void ConfirmWithMaster(string? backupFile)
        {
            bool change = backupFile == null;
            if (change)
            {
                ShowPage("更改主密码", "请输入当前主密码和新的独立主密码（12–256 个字符）。更改成功后将锁定个人库。");
                content.Children.Add(ToolText("只更改本机当前库。旧备份、其他副本和已打开的其他会话不会被撤销，请另行处理。", 14, false, "Muted"));
            }
            else
            {
                ShowPage("创建加密备份", "使用与主密码不同的强口令（16–256 个字符）。任何拿到备份和口令的人都可以恢复全部账号。忘记备份口令将无法恢复。");
                content.Children.Add(ToolText("请保存到本机固定磁盘上的新文件，再把加密文件复制到另一台设备或离线介质。口令请分开保管。", 14, false, "Muted"));
            }
            var form = new StackPanel();
            content.Children.Add(form);
            var master = PasswordField(form, "当前主密码", "ConfirmCurrentMaster");
            var password = PasswordField(form, change ? "新主密码" : "备份口令", change ? "NewMaster" : "BackupKey");
            var repeat = PasswordField(form, change ? "确认新主密码" : "确认备份口令", change ? "RepeatNewMaster" : "RepeatBackupKey");
            var buttons = new WrapPanel();
            buttons.Children.Add(ActionButton(change ? "更改并锁定" : "确认并加密备份",
                change ? "SaveNewMaster" : "SavePersonalBackup", Save, true));
            buttons.Children.Add(ActionButton("取消", change ? "CancelChangeMaster" : "CancelBackup", () => Home()));
            form.Children.Add(buttons);

            async void Save()
            {
                byte[] key = [], confirmation = [], authorization = [];
                try
                {
                    using var current = master.SecurePassword;
                    using var first = password.SecurePassword;
                    using var second = repeat.SecurePassword;
                    if (current.Length is < 12 or > 256) { Message("请输入当前主密码。", true); return; }
                    if (first.Length < (change ? 12 : 16) || first.Length > 256)
                    {
                        Message(change ? "新主密码需要 12–256 个字符。" : "备份口令需要 16–256 个字符。", true);
                        return;
                    }
                    key = PasswordBytes(first);
                    confirmation = PasswordBytes(second);
                    if (!CryptographicOperations.FixedTimeEquals(key, confirmation))
                    {
                        repeat.Clear();
                        Message("两次输入不一致，请重新确认。", true);
                        return;
                    }
                    authorization = PasswordBytes(current);
                    working = true;
                    form.IsEnabled = false;
                    master.Clear();
                    password.Clear();
                    repeat.Clear();
                    var target = store!;
                    if (backupFile == null)
                    {
                        Message("正在更改主密码并核对个人库…");
                        await Task.Run(() => target.ChangeMaster(authorization, key));
                        if (Current) owner.ClearVault("主密码已更改，请使用新主密码重新解锁个人库。");
                        return;
                    }
                    Message("正在加密并回读核对备份…");
                    await Task.Run(() => target.Backup(backupFile, key, authorization));
                    if (!Current) return;
                    if (!foreground()) { owner.ClearVault("窗口已切换，请核对备份结果。"); return; }
                    Home("加密备份已保存并回读核对。请将文件另存到离线介质，并在独立账户演练恢复。");
                }
                catch (PersonalVaultChangedException)
                {
                    if (Current) owner.ClearVault("个人库已更改，请重新解锁后核对。");
                }
                catch (Exception)
                {
                    if (Current) Message(change
                        ? "更改失败。请核对当前主密码，确保新密码不同，并检查存储权限和可用空间。"
                        : "备份失败。请核对当前主密码，使用独立备份口令，并检查新文件位置和可用空间。", true);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(key);
                    CryptographicOperations.ZeroMemory(confirmation);
                    CryptographicOperations.ZeroMemory(authorization);
                    working = false;
                    form.IsEnabled = true;
                }
            }
        }
    }
}
