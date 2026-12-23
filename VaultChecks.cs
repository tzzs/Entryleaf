using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Entryleaf;

public partial class Shell
{
    // The caller starts a different process per phase, in a fresh GUID namespace.
    void StartVaultChecks(string phase,bool quoted)
    {
        ContentRendered += Begin;
        async void Begin(object? sender, EventArgs args)
        {
            ContentRendered -= Begin;
            string dir=Path.GetFullPath(quoted ? "preview/compact-vault-quoted" : "preview/compact-vault");
            Directory.CreateDirectory(dir);
            string log=Path.Combine(dir,phase+".txt");
            File.WriteAllText(log,"");
            string step="start locked";
            void Assert(bool ok)
            {
                if (!ok) throw new InvalidOperationException();
                File.AppendAllText(log,step+" PASS\n");
            }
            async Task Press(Button b)
            {
                if (!b.IsVisible || !b.IsEnabled || !Session.Foreground(this)) throw new InvalidOperationException();
                var peer = new ButtonAutomationPeer(b);
                ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
                await Task.Delay(140);
                for(int i=0;i<180 && busy;i++) await Task.Delay(100);
                if (busy) throw new TimeoutException();
                UpdateLayout();
            }
            void Render(string name)
            {
                if (Login.Text.Length!=0 || Secret.Password.Length!=0) throw new InvalidOperationException();
                var root=(FrameworkElement)Content;
                var bmp=new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth*1.5),
                    (int)Math.Ceiling(root.ActualHeight*1.5),144,144,PixelFormats.Pbgra32);
                bmp.Render(root);
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bmp));
                using var output=File.Create(Path.Combine(dir,name+".png"));
                encoder.Save(output);
            }
            try
            {
                Activate();
                await Task.Delay(400);
                for(int i=0;i<40 && !Session.Foreground(this);i++) await Task.Delay(100);
                if (!Session.Foreground(this)) {
                    File.AppendAllText(log,$"SKIP no native foreground active={IsActive} ready={Ready}\n");
                    Application.Current.Shutdown(3);
                    return;
                }
                Assert(locked && Ready && Gate.IsVisible && accounts.Length==0 && !Login.IsEnabled);
                Theme.SelectedIndex=1;
                UpdateLayout();
                string folder=Path.GetFullPath(quoted ? "samples/quoted" : "samples");
                string chrome=Path.Combine(folder,"chrome.demo.csv");
                string edge=Path.Combine(folder,"edge.demo.csv");
                if (phase=="create")
                {
                    step=quoted ? "quoted CSV test set" : "baseline CSV test set";
                    Assert(File.Exists(chrome) && File.Exists(edge));
                    step="fresh isolated store";
                    Assert(!storage.Exists && !storage.HasBackup);
                    Render("create");
                    step="create empty KDBX";
                    await Press(Access);
                    Assert(!locked && disk?.Mask==0 && storage.Exists && Chrome.IsVisible && Edge.IsVisible);
                    step="Chrome system picker";
                    await ExercisePicker(chrome,trigger:Chrome);
                    Assert(pending.Length==1 && accounts.Length==0 && Review.IsVisible);
                    step="empty vault explains confirmation before suggestions";
                    Assert(Feedback.Text.StartsWith("确认导入后") && Cards.Children.Count==0);
                    Render("preview");
                    step="cancel retains empty vault";
                    await Press(Cancel);
                    Assert(pending.Length==0 && disk?.Mask==0 && storage.Current(disk) &&
                        Feedback.Text.StartsWith("导入示例账号后"));
                    step="confirm Chrome synthetic CSV";
                    await ExercisePicker(chrome,trigger:Chrome);
                    await Press(Confirm);
                    Assert(disk?.Mask==8 && accounts.Single().Username=="demo-chrome");
                    step="fill previously imported Chrome fixture";
                    Login.Focus();
                    // Wait for the ScrollViewer to attach the rows to this visible HWND before UIA invoke.
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
                    UpdateLayout();
                    Assert(Login.IsKeyboardFocused && target.IsCurrent() && SuggestionSurface.IsVisible &&
                        Cards.Children.Count==1 && Cards.Children[0].IsVisible);
                    step="one-click Chrome pair";
                    await Press((Button)Cards.Children[0]);
                    Assert(Login.Text=="demo-chrome" && Secret.Password==accounts[0].Password);
                    step="lock clears fields and entries";
                    await Press(Lock);
                    Assert(locked && Login.Text=="" && Secret.Password=="" && accounts.Length==0 && Cards.Children.Count==0);
                    step="wrong public test key denied";
                    KeyChoice.SelectedIndex=1;
                    await Press(Access);
                    Assert(locked && accounts.Length==0 && GateMessage.Text.StartsWith("解锁失败"));
                    step="unlock with original public test key";
                    KeyChoice.SelectedIndex=0;
                    await Press(Access);
                    Assert(disk?.Mask==8);
                    step="backup one entry";
                    await Press(Backup);
                    Assert(storage.HasBackup && Status.Text.Contains("已验证") && Restore.IsVisible);
                    step="duplicate preview no write";
                    string before=disk!.Revision;
                    await ExercisePicker(chrome,trigger:Chrome);
                    Assert(!Confirm.IsEnabled && pending.Length==0 && disk.Revision==before && storage.Current(disk));
                    step="Edge system picker and preview";
                    await ExercisePicker(edge,trigger:Edge);
                    Assert(pending.Length==1 && pending[0].Username=="demo-edge" && Review.IsVisible &&
                        accounts.Length==1 && disk.Revision==before && storage.Current(disk));
                    Render("edge-preview");
                    step="confirm Edge synthetic CSV";
                    await Press(Confirm);
                    Assert(disk?.Mask==24 && accounts.Length==2 && storage.Current(disk));
                    step="Edge duplicate skipped without rewriting";
                    before=disk!.Revision;
                    await ExercisePicker(edge,trigger:Edge);
                    Assert(!Confirm.IsEnabled && pending.Length==0 && disk.Revision==before && storage.Current(disk));
                }
                else
                {
                    step="existing database on restart";
                    Assert(storage.Exists && storage.HasBackup);
                    await Press(Access);
                    if (phase=="reopen")
                    {
                        step="reopen both entries after process exit";
                        Assert(disk?.Mask==24 && accounts.Length==2);
                        Login.Focus();
                        await Task.Delay(120);
                        step="two masked suggestions after restart";
                        Assert(Cards.Children.Count==2);
                        Render("reopened");
                        step="fill previously imported Edge fixture";
                        await Press((Button)Cards.Children[1]);
                        Assert(Login.Text=="demo-edge" && Secret.Password==accounts[1].Password);
                        step="cancel restore";
                        await Press(Restore);
                        await Press(DismissChange);
                        Assert(disk?.Mask==24 && storage.Current(disk));
                        step="restore original one-entry backup";
                        await Press(Restore);
                        await Press(ApplyChange);
                        Assert(disk?.Mask==8 && accounts.Single().Username=="demo-chrome" && Secret.Password=="" && Login.Text=="");
                    }
                    else
                    {
                        step="restored data persists across second restart";
                        Assert(disk?.Mask==8 && accounts.Single().Username=="demo-chrome");
                        Login.Focus();
                        await Task.Delay(120);
                        step="one suggestion after restore";
                        Assert(Cards.Children.Count==1);
                        step="relock after restore";
                        await Press(Lock);
                        Assert(locked && accounts.Length==0 && !Login.IsEnabled);
                    }
                }
                Application.Current.Shutdown(0);
            }
            catch(Exception ex)
            {
                File.AppendAllText(log,step+" FAIL "+ex.GetType().Name+"\n");
                Application.Current.Shutdown(1);
            }
        }
    }
}
