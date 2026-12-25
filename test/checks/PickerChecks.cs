using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Entryleaf;

public partial class Shell
{
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);

    // Only the enabled modal popup owned by this exact WPF test window.
    bool IsPicker(IntPtr handle)
    {
        if (handle == IntPtr.Zero || handle == hwnd || GetWindow(handle,4) != hwnd) return false;
        GetWindowThreadProcessId(handle,out uint pid);
        if (pid != Environment.ProcessId) return false;
        var buffer = new StringBuilder(128);
        return GetClassName(handle,buffer,128)>0 && buffer.ToString()=="#32770" &&
            GetWindowText(handle,buffer,128)>0 && buffer.ToString()==PickerTitle;
    }

    async Task ExercisePicker(string? sample, bool loseFocus=false, Button? trigger=null)
    {
        if (!IsActive || !Session.Foreground(this)) throw new InvalidOperationException("Inactive");
        Login.Focus();
        ShowCards();
        if (Cards.Children.Count==0 && accounts.Length!=0) throw new InvalidOperationException("Missing suggestions");
        var stale=Cards.Children.Count==0 ? null : (Button)Cards.Children[0];
        var owner=hwnd;
        bool dismissed=false;
        Window? sibling=null;
        using var stop = new CancellationTokenSource();
        var watchdog=Task.Run(async () => {
            await Task.Delay(12000,stop.Token);
            var h=GetWindow(owner,6);
            if (IsPicker(h)) PostMessage(h,0x10,0,0);
        });
        var automation=Task.Run(async () => {
            IntPtr dialog=0;
            try
            {
                for(int i=0;i<70;i++)
                {
                    dialog=GetWindow(owner,6);
                    if (IsPicker(dialog)) break;
                    await Task.Delay(100);
                }
                if (!IsPicker(dialog)) throw new InvalidOperationException("Ownership");
                await Task.Delay(350);
                await Dispatcher.InvokeAsync(() => {
                    dismissed=!IsActive && Cards.Children.Count==0;
                    stale?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    dismissed &= Secret.Password.Length==0 && Login.Text.Length==0;
                    if (loseFocus)
                    {
                        sibling=new Window { Title="Entryleaf · 焦点检查",Width=250,Height=100, Content=new TextBox() };
                        sibling.Show();
                        dismissed &= sibling.IsActive;
                        sibling.Close();
                    }
                });
                var root=AutomationElement.FromHandle(dialog);
                AutomationElement Find(AutomationElement parent,string id) =>
                    parent.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,id))
                    ?? throw new InvalidOperationException("Control "+id);
                if (sample!=null)
                {
                    var combo=Find(root,"1148");
                    var field=combo.FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit)) ?? combo;
                    if(!IsPicker(dialog)) throw new InvalidOperationException("Expired");
                    ((ValuePattern)field.GetCurrentPattern(ValuePattern.Pattern)).SetValue(sample);
                }
                var button=root.FindFirst(TreeScope.Descendants,new AndCondition(
                    new PropertyCondition(AutomationElement.AutomationIdProperty,sample==null ? "2":"1"),
                    new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button)))
                    ?? throw new InvalidOperationException("Button");
                if(!IsPicker(dialog) || button.Current.ControlType!=ControlType.Button) throw new InvalidOperationException("Button");
                ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            }
            catch
            {
                if(IsPicker(dialog)) PostMessage(dialog,0x10,0,0);
                throw;
            }
        });
        checkingPicker=true;
        expectedSample=sample;
        try { (trigger ?? Choose).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
        finally { stop.Cancel(); checkingPicker=false; expectedSample=null; }
        await automation.WaitAsync(TimeSpan.FromSeconds(3));
        await Task.Delay(120);
        if (!dismissed) throw new InvalidOperationException("Focus");
    }
}
