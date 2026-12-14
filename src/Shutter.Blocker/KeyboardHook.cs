// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Swallows the keys that switch away from the block screen: Win, Alt+Tab, Alt+Esc, Ctrl+Esc,
// Alt+F4, Ctrl+Shift+Esc. Ctrl+Alt+Del can't be blocked by any app (Windows' secure attention
// sequence); the service's DisableTaskMgr/DisableLockWorkstation policies cover what it offers.
// Test builds: Ctrl+Alt+Win+B is caught here, because Win itself is swallowed.

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Shutter.Blocker;

sealed class KeyboardHook : IDisposable
{
    const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
    const int VK_TAB = 0x09, VK_ESCAPE = 0x1B, VK_F4 = 0x73, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_B = 0x42;
    const int VK_CONTROL = 0x11, VK_SHIFT = 0x10, VK_MENU = 0x12;
    const int LLKHF_ALTDOWN = 0x20;

    [StructLayout(LayoutKind.Sequential)] struct KBDLLHOOKSTRUCT { public int vkCode, scanCode, flags, time; public IntPtr extra; }
    delegate IntPtr Proc(int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, Proc fn, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string? name);

    readonly Proc proc; // kept alive: the GC must not collect the delegate Windows calls
    readonly IntPtr handle;
    readonly Action onBail;
    bool winDown;

    public KeyboardHook(Action onBail)
    {
        this.onBail = onBail;
        proc = Hook;
        using var m = Process.GetCurrentProcess().MainModule!;
        handle = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(m.ModuleName), 0);
    }

    static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    IntPtr Hook(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(l);
            var down = (int)w is WM_KEYDOWN or WM_SYSKEYDOWN;
            if (k.vkCode is VK_LWIN or VK_RWIN) { winDown = down; return 1; }
            var alt = (k.flags & LLKHF_ALTDOWN) != 0;
            var ctrl = Down(VK_CONTROL);
#if TEST_BUILD
            if (down && k.vkCode == VK_B && ctrl && Down(VK_MENU) && winDown) { onBail(); return 1; }
#endif
            if (winDown) return 1;                                         // any Win+ shortcut
            if (alt && k.vkCode is VK_TAB or VK_ESCAPE or VK_F4) return 1;  // Alt+Tab, Alt+Esc, Alt+F4
            if (ctrl && k.vkCode == VK_ESCAPE) return 1;                    // Ctrl+Esc (Start), Ctrl+Shift+Esc (Task Manager)
        }
        return CallNextHookEx(handle, code, w, l);
    }

    public void Dispose() { if (handle != IntPtr.Zero) UnhookWindowsHookEx(handle); }
}
