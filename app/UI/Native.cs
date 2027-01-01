using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace BoonOverlay
{
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, uint f);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint key);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);

        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);

        public static Point Cursor() => GetCursorPos(out var p) ? new Point(p.X, p.Y) : Point.Empty;

        public static Rectangle ClientArea(IntPtr h)
        {
            var p = new POINT();
            if (!GetClientRect(h, out var r) || !ClientToScreen(h, ref p)) return Rectangle.Empty;
            return new Rectangle(p.X, p.Y, r.R, r.B);
        }
    }
}
