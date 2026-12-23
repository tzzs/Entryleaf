using System;
using System.Runtime.InteropServices;
using System.Windows;
using Accessibility;

namespace Entryleaf;

// A second, read-only compatibility check. Only inspect the verified QQ client.
// No field text, keystrokes, clicks, focus changes or desktop-wide searches.
internal static class QqAccessibility
{
    [DllImport("oleacc.dll")]
    static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint id, ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IAccessible target);

    internal static int Check(QqLogin login, Action<string> note)
    {
        var form = login.Read();
        if (form == null) { note("skipped | " + login.State); return 3; }
        const uint client = 0xFFFFFFFC;
        var iid = typeof(IAccessible).GUID;
        if (AccessibleObjectFromWindow(login.Handle, client, ref iid, out var target) != 0 || target == null)
        {
            note("No MSAA client");
            return 4;
        }
        string account = Roles(target, form.Field);
        string password = Roles(target, form.PasswordArea);
        var current = login.Read();
        if (current == null || current.Key != form.Key || current.Field != form.Field ||
            current.PasswordArea != form.PasswordArea || current.Focused != form.Focused)
        {
            note("skipped | changed");
            return 5;
        }
        note("UIA account | Edit | ValuePattern | readOnly=" +
            ((System.Windows.Automation.ValuePattern)current.Account.GetCurrentPattern(
                System.Windows.Automation.ValuePattern.Pattern)).Current.IsReadOnly);
        note("UIA password area | Group | no ValuePattern | focused=" + current.ProtectedGroup.Current.HasKeyboardFocus);
        note("MSAA account | " + account);
        note("MSAA password area | " + password);
        note("Metadata only | no write | no submit");
        return 0;
    }

    static string Roles(IAccessible parent, Rect bounds)
    {
        int x = (int)(bounds.Left + bounds.Width / 2), y = (int)(bounds.Top + bounds.Height / 2);
        for (int level = 0; level < 24; level++)
        {
            object? match = parent.accHitTest(x, y);
            if (match is IAccessible next && !ReferenceEquals(next, parent)) { parent = next; continue; }
            if (match == null) return "unknown";
            int child = match is int index ? index : 0;
            if (parent.get_accRole(child) is not int role || parent.get_accState(child) is not int state)
                return "unreported";
            parent.accLocation(out int left, out int top, out int w, out int h, child);
            if (w < 1 || h < 1 || x < left || x >= left + w || y < top || y >= top + h) return "location mismatch";
            string type = role switch { 0x2A => "text", 0x14 => "group", 0x29 => "static", _ => "other" };
            return $"{type} | protected={(state & 0x20000000) != 0} | focused={(state & 4) != 0} | " +
                $"readOnly={(state & 0x40) != 0} | fieldSize={Math.Abs(w - bounds.Width) <= 2 && Math.Abs(h - bounds.Height) <= 2}";
        }
        return "unresolved";
    }
}
