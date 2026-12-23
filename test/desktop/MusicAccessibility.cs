using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Accessibility;

namespace Entryleaf;

// Read-only second opinion for a verified CloudMusic client. Only role and state counts.
// No names, values, keyboard events, screenshots, clicks or sign-in actions.
internal static class MusicAccessibility
{
    [DllImport("oleacc.dll")]
    static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint id, ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IAccessible target);
    [DllImport("oleacc.dll")]
    static extern int AccessibleChildren(IAccessible parent, int start, int count,
        [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2, ArraySubType = UnmanagedType.Struct)] object[] children,
        out int obtained);

    internal sealed record Summary(int Nodes, int Edits, int Protected, bool Complete)
    {
        public string Status => Complete && Edits == 0 ? "当前窗口未公开登录编辑框" :
            Protected == 0 ? "未确认受保护的密码框" : "有受保护字段，尚未确认配对的登录表单";
    }

    internal static Summary? Inspect(DesktopTarget target, bool surface = false)
    {
        if (target.Kind != DesktopTarget.App.Music || !target.Available()) return null;
        var handle = surface ? target.MusicSurface() : target.Handle;
        if (handle == IntPtr.Zero) return null;
        var iid = typeof(IAccessible).GUID;
        if (AccessibleObjectFromWindow(handle, 0xFFFFFFFC, ref iid, out var client) != 0 ||
            client == null) return null;
        int nodes = 0, edits = 0, secret = 0;
        bool complete = true;
        var clock = Stopwatch.StartNew();
        bool WithinLimit() => nodes < 256 && clock.ElapsedMilliseconds < 750;
        void Count(IAccessible parent, int id, int depth)
        {
            if (!WithinLimit() || depth > 12 || !complete) { complete = false; return; }
            nodes++;
            if (parent.get_accRole(id) is not int role || parent.get_accState(id) is not int state)
            { complete = false; return; }
            if ((state & (0x8000 | 0x10000)) != 0) return; // invisible / offscreen
            if (role == 0x2A && (state & (0x40 | 1)) == 0)
            {
                edits++;
                if ((state & 0x20000000) != 0) secret++;
            }
            if (id != 0 || role == 0x2A || (state & 0x20000000) != 0) return;
            int count = parent.accChildCount;
            if (count == 0) return;
            if (count < 0 || count > 256 - nodes || !WithinLimit()) { complete = false; return; }
            object[] children = new object[count];
            if (AccessibleChildren(parent, 0, count, children, out int received) != 0 || received != count)
            { complete = false; return; }
            foreach (var item in children)
            {
                if (!complete) return;
                if (item is int child && child > 0) Count(parent, child, depth+1);
                else if (item is IAccessible next && !ReferenceEquals(next, parent)) Count(next, 0, depth+1);
                else complete = false;
            }
        }
        try { Count(client, 0, 0); }
        catch (Exception) { complete = false; }
        return target.Available() && (!surface || target.MusicSurface() == handle)
            ? new Summary(nodes, edits, secret, complete) : null;
    }
}
