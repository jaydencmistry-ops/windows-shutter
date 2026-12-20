// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// A Windows notification (shown as a toast on Windows 11) from a short-lived tray icon. Plain
// Shell_NotifyIcon, so it needs no app ID or Start menu shortcut, which an unsigned MSI can't rely
// on. If Do not disturb hides it, the on-screen panel is still there.

using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Shutter.Monitor;

static class Toast
{
    const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    const uint NIF_ICON = 0x2, NIF_TIP = 0x4, NIF_INFO = 0x10;
    const uint NIIF_WARNING = 0x2;
    const int IDI_WARNING = 32515;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID, uFlags, uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIcon(uint msg, ref NOTIFYICONDATA data);
    [DllImport("user32.dll")] static extern IntPtr LoadIcon(IntPtr inst, IntPtr name);

    static HwndSource? window;
    static uint nextId = 100;

    public static void Show(string title, string text)
    {
        try
        {
            window ??= new HwndSource(new HwndSourceParameters("WindowsShutter.Monitor.Toast") { Width = 0, Height = 0, WindowStyle = 0 });
            var d = new NOTIFYICONDATA
            {
                cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
                hWnd = window.Handle,
                uID = nextId++,
                uFlags = NIF_ICON | NIF_TIP | NIF_INFO,
                hIcon = LoadIcon(IntPtr.Zero, IDI_WARNING),
                szTip = "Windows Shutter",
                szInfo = text.Length > 255 ? text[..255] : text,
                szInfoTitle = title.Length > 63 ? title[..63] : title,
                dwInfoFlags = NIIF_WARNING,
            };
            if (!Shell_NotifyIcon(NIM_ADD, ref d)) return;
            // Take the tray icon away again once the toast has had its moment.
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            t.Tick += (_, _) => { t.Stop(); Shell_NotifyIcon(NIM_DELETE, ref d); };
            t.Start();
        }
        catch { } // the panel is the warning that matters
    }
}
