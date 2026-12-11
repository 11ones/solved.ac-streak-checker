using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SolvedStreak
{
    internal static class Desktop
    {
        delegate bool WindowEnum(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(WindowEnum callback, IntPtr param);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr child, IntPtr parent);
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int index, int value);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr window, uint colorKey, byte alpha, uint flags);
        [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref Point pt);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
        [DllImport("user32.dll")] internal static extern bool SetProcessDPIAware();
        internal static bool SetOpacity(Form form, int percent)
        {
            const int extendedStyle = -20, layered = 0x80000;
            var window = form.Handle;
            int style = GetWindowLong(window, extendedStyle);
            if (percent == 100)
            {
                if ((style & layered) != 0)
                {
                    SetWindowLong(window, extendedStyle, style & ~layered);
                    form.Invalidate(true);
                }
                return (GetWindowLong(window, extendedStyle) & layered) == 0;
            }
            if ((style & layered) == 0) SetWindowLong(window, extendedStyle, style | layered);
            return SetLayeredWindowAttributes(window, 0, (byte)((percent * 255 + 50) / 100), 2);
        }
        internal static IntPtr Attach(Form form)
        {
            IntPtr host = IntPtr.Zero;
            EnumWindows(delegate(IntPtr window, IntPtr unused)
            {
                IntPtr view = FindWindowEx(window, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (view == IntPtr.Zero || FindWindowEx(view, IntPtr.Zero, "SysListView32", null) == IntPtr.Zero)
                    return true;
                host = view;
                return false;
            }, IntPtr.Zero);
            if (host == IntPtr.Zero) return host;
            var h = form.Handle;
            int style = GetWindowLong(h, -16);
            SetWindowLong(h, -16, (style & ~unchecked((int)0x80000000)) | 0x40000000);
            SetParent(h, host);
            if (GetParent(h) == host) return host;
            SetWindowLong(h, -16, style);
            return IntPtr.Zero;
        }
        internal static void Move(Form form, IntPtr host, Point location)
        {
            var p = location;
            if (host != IntPtr.Zero) ScreenToClient(host, ref p);
            SetWindowPos(form.Handle, IntPtr.Zero, p.X, p.Y, 0, 0, 0x11);
        }
    }
}
