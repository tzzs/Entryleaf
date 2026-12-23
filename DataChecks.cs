using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Entryleaf;

// Detached controls, production import/commit state and real helper. No simulated focus.
public partial class Shell
{
    async Task<int> CheckData(string phase,bool quoted)
    {
        var store=storage;
        var cache=vault;
        string folder=Path.GetFullPath(quoted ? "samples/quoted" : "samples");
        string chrome=Path.Combine(folder,"chrome.demo.csv");
        string edge=Path.Combine(folder,"edge.demo.csv");
        var dir=Directory.CreateDirectory(Path.GetFullPath(quoted ? "preview/compact-vault-quoted" : "preview/compact-vault"));
        var log=Path.Combine(dir.FullName,"data-"+phase+".txt");
        File.WriteAllText(log,"");
        string step="initial locked state";
        Theme.SelectedIndex=1;
        var view=Viewport;
        LayoutRoot.Children.Remove(view);
        view.Resources.MergedDictionaries.Add(Resources);
        view.FontFamily=FontFamily;
        view.FontSize=FontSize;
        view.Foreground=(Brush)Resources["Ink"];
        view.UseLayoutRounding=true;
        void Capture(string name,int width=800)
        {
            ArrangeShell(width);
            var size=new Size(width, width==800 ? 568 : 740);
            Frame.MinHeight=size.Height;
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
            if (Login.Text.Length!=0 || Secret.Password.Length!=0) throw new InvalidOperationException();
            var image=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);
            image.Render(view);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var f=File.Create(Path.Combine(dir.FullName,"layout-"+name+".png"));
            encoder.Save(f);
        }
        void Check(bool condition)
        {
            if (!condition) throw new InvalidOperationException();
            File.AppendAllText(log,step+" PASS\n");
        }
        async Task ExpectRejection(Func<Task<DemoStorage.State>> operation)
        {
            try { await operation(); }
            catch(InvalidDataException) { Check(true); return; }
            throw new InvalidOperationException();
        }
        try
        {
            ClearVault("只接受指定的演示账号。请勿使用个人导出文件。");
            Check(cache.Locked && cache.Snapshot().Length==0 && Gate.Visibility==Visibility.Visible &&
                Form.Visibility==Visibility.Collapsed && !Login.IsEnabled);
            if (phase=="create")
            {
                step="new empty database";
                Check(!store.Exists && !store.HasBackup);
                Capture("create");
                step="create and verify empty vault";
                var empty=await store.Run("create",0);
                Check(empty.Mask==0 && store.Exists);
                ApplySnapshot(empty,"create",0);
                step="import actions enabled";
                Check(BrowserActions.Visibility==Visibility.Visible && Chrome.IsEnabled && Edge.IsEnabled);
                Capture("empty");
                step="Chrome fixture preview";
                Stage(chrome,"Chrome");
                var imported=pending;
                Check(pending.Length==1 && store.Current(empty) && Review.Visibility==Visibility.Visible && Confirm.IsEnabled);
                Capture("preview");
                step="wrong source clears pending import without writing";
                bool rejected=false;
                try { Stage(edge,"Chrome"); }
                catch (InvalidDataException) { rejected=true; }
                Check(rejected && pending.Length==0 && !Confirm.IsEnabled && store.Current(empty));
                Stage(chrome,"Chrome");
                var one=await store.Run("save",0,empty,DemoStorage.Encode(pending));
                ApplySnapshot(one,"save",0);
                step="one verified entry and backup";
                Check(cache.Snapshot().SequenceEqual(imported) && await store.Run("backup",0,one)==one && store.HasBackup);
                Lock.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                step="lock clears session";
                Check(cache.Locked && cache.Snapshot().Length==0 && disk==null && !Login.IsEnabled && !Confirm.IsEnabled);
                Capture("locked");
                step="wrong label refused";
                await ExpectRejection(()=>store.Run("open",1));
                step="unlock verified";
                var reopened=await store.Run("open",0);
                Check(reopened==one && cache.Locked);
                ApplySnapshot(reopened,"open",0);
                Stage(chrome,"Chrome");
                step="duplicate skipped";
                Check(pending.Length==0 && !Confirm.IsEnabled);
                step="Edge fixture append";
                Stage(edge,"Edge");
                var both=await store.Run("save",0,one,DemoStorage.Encode([..accounts,..pending]));
                ApplySnapshot(both,"save",0);
                Check(both.Mask==24 && store.Current(both) && !store.Current(one));
                step="stale update refused";
                await ExpectRejection(()=>store.Run("save",0,one,8));
            }
            else
            {
                step="restart reads persisted contents";
                var current=await store.Run("open",0);
                ApplySnapshot(current,"open",0);
                if (phase=="reopen")
                {
                    Check(cache.Snapshot().Select(a=>a.Username).SequenceEqual(new[]{"demo-chrome","demo-edge"}));
                    Capture("reopen");
                    Capture("narrow",376);
                    ReviewStorage("restore",await store.Run("inspect",0,current));
                    step="explicit restore confirmation";
                    Check(Decision.Visibility==Visibility.Visible && !Chrome.IsEnabled);
                    Capture("restore");
                    step="restore verified encrypted backup";
                    var restored=await store.Run("restore",0,current);
                    ApplySnapshot(restored,"restore",0);
                    Check(restored.Mask==8 && store.Current(restored) && accounts.Length==1 && Decision.Visibility==Visibility.Collapsed);
                    Capture("restored");
                }
                else
                {
                    Check(cache.Snapshot().Single().Username=="demo-chrome");
                    step="restored entry exact match";
                    Check(Import.BrowserPreview(chrome,cache.Snapshot(),"Chrome").Conflicts==1);
                }
            }
            ClearVault("已锁定。");
            return 0;
        }
        catch(Exception ex)
        {
            File.AppendAllText(log,step+" FAIL "+ex.GetType().Name+"\n");
            return 1;
        }
    }
}
