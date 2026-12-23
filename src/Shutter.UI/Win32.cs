// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Shutter.UI;

public static class Win32
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; public int W => Right - Left; public int H => Bottom - Top; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }
    delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, ref RECT rc, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMon, ref MONITORINFO mi);

    public sealed record Monitor(RECT Bounds, RECT Work, bool Primary);

    /// Every display, in physical pixels.
    public static List<Monitor> Monitors()
    {
        var list = new List<Monitor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(h, ref mi)) list.Add(new Monitor(mi.rcMonitor, mi.rcWork, (mi.dwFlags & 1) != 0));
            return true;
        }, IntPtr.Zero);
        return list.OrderByDescending(m => m.Primary).ToList();
    }

    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public const uint SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_NOMOVE = 0x2, SWP_NOSIZE = 0x1;
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
    public const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 0x8;

    public static IntPtr Handle(Window w) => new WindowInteropHelper(w).EnsureHandle();

    /// Covers `r` exactly, above everything that isn't also topmost-and-newer.
    public static void Cover(Window w, RECT r) =>
        SetWindowPos(Handle(w), HWND_TOPMOST, r.Left, r.Top, r.W, r.H, SWP_SHOWWINDOW);

    /// The same, but directly below `above` (which must be topmost, or we'd stop being topmost too),
    /// or on top if it's zero. Never takes the focus.
    public static void CoverBelow(Window w, RECT r, IntPtr above) =>
        SetWindowPos(Handle(w), above == IntPtr.Zero ? HWND_TOPMOST : above, r.Left, r.Top, r.W, r.H, SWP_SHOWWINDOW | SWP_NOACTIVATE);

    // MARK: Task Manager over the block screen (only when Settings > Block Task Manager is off)

    delegate bool EnumWindowsProc(IntPtr h, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc proc, IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    static readonly IntPtr HWND_NOTOPMOST = new(-2);
    const uint GW_OWNER = 4, SWP_ASYNCWINDOWPOS = 0x4000;

    /// Windows' own Task Manager's main window, if it's open and not minimised. Matched by full path:
    /// a copy of something else named Taskmgr.exe doesn't count.
    public static IntPtr TaskManagerWindow()
    {
        var real = System.IO.Path.Combine(Environment.SystemDirectory, "Taskmgr.exe");
        var pids = new HashSet<int>();
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("Taskmgr"))
            using (p)
            {
                try { if (string.Equals(p.MainModule?.FileName, real, StringComparison.OrdinalIgnoreCase)) pids.Add(p.Id); } catch { }
            }
        var found = IntPtr.Zero;
        if (pids.Count == 0) return found;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h) || GetWindow(h, GW_OWNER) != IntPtr.Zero) return true;
            GetWindowThreadProcessId(h, out var pid);
            if (!pids.Contains(pid)) return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    public static bool IsTopmost(IntPtr h) => (GetWindowLong(h, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;

    /// Async, so a hung window can't hang the block screen.
    public static void SetTopmost(IntPtr h, bool on) =>
        SetWindowPos(h, on ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);

    /// Whether the window in front belongs to the same process as `h` (its dialogs count).
    public static bool InFront(IntPtr h)
    {
        GetWindowThreadProcessId(h, out var a);
        GetWindowThreadProcessId(GetForegroundWindow(), out var b);
        return a != 0 && a == b;
    }

    /// No taskbar button and not in Alt+Tab.
    public static void ToolWindow(Window w, bool noActivate = false)
    {
        var h = Handle(w);
        var ex = GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TOOLWINDOW;
        if (noActivate) ex |= WS_EX_NOACTIVATE;
        SetWindowLong(h, GWL_EXSTYLE, ex);
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);

    /// The title bar in the app's own colours (Windows 11; ignored where it isn't supported).
    public static void TitleBar(Window w, Theme t)
    {
        static int Ref(System.Windows.Media.Color c) => c.R | c.G << 8 | c.B << 16;
        int dark = t.Dark ? 1 : 0, bg = Ref(t.Bg), fg = Ref(t.T1);
        var h = Handle(w);
        try
        {
            _ = DwmSetWindowAttribute(h, 20, ref dark, 4); // dark buttons
            _ = DwmSetWindowAttribute(h, 35, ref bg, 4);   // caption
            _ = DwmSetWindowAttribute(h, 36, ref fg, 4);   // title
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }

    // Hot key (test builds' Bail)
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    public const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_WIN = 8, MOD_NOREPEAT = 0x4000, VK_B = 0x42;
    public const int WM_HOTKEY = 0x0312;
}
