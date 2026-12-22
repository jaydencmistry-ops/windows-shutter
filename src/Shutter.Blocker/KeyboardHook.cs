// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Swallows the keys that switch away from the block screen: Win, Alt+Tab, Alt+Esc, Ctrl+Esc,
// Alt+F4, Ctrl+Shift+Esc. Ctrl+Alt+Del can't be blocked by any app (Windows' secure attention
// sequence); the service's DisableTaskMgr/DisableLockWorkstation policies cover what it offers.
// Test builds: Ctrl+Alt+Win+B is caught here, because Win itself is swallowed.
//
// Weak point W25 (bail shortcut missed by a beta tester, 18 Dec 2026). The hook runs on its own
// thread with its own message loop, so work on the block screen's UI thread can never make it
// late: Windows silently removes a low-level hook that misses its time limit, after which no key
// is swallowed and the shortcut is never seen. It is also put back every 15 seconds in case
// Windows dropped it anyway. Ctrl and Alt count as held if either this hook saw them go down or
// Windows says they are down; Win is tracked here only, because swallowing it hides it from Windows.

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Shutter.Blocker;

sealed class KeyboardHook : IDisposable
{
    const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104, WM_TIMER = 0x113, WM_QUIT = 0x12;
    const int VK_TAB = 0x09, VK_ESCAPE = 0x1B, VK_F4 = 0x73, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_B = 0x42;
    const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12;
    const int VK_LCONTROL = 0xA2, VK_RCONTROL = 0xA3, VK_LMENU = 0xA4, VK_RMENU = 0xA5;
    const int LLKHF_ALTDOWN = 0x20;
    const uint RehookMs = 15_000;

    [StructLayout(LayoutKind.Sequential)] struct KBDLLHOOKSTRUCT { public int vkCode, scanCode, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
    delegate IntPtr Proc(int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, Proc fn, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern UIntPtr SetTimer(IntPtr hwnd, UIntPtr id, uint ms, IntPtr fn);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string? name);

    readonly Proc proc; // kept alive: the GC must not collect the delegate Windows calls
    readonly Action onBail;
    readonly Thread thread;
    readonly ManualResetEventSlim ready = new();
    IntPtr handle;
    uint threadId;
    bool winDown, ctrlDown, altDown;

    /// Settings > Block Task Manager is off: Ctrl+Shift+Esc goes through.
    public volatile bool AllowTaskManager;

    /// False if Windows refused the hook. The block screen still works (it re-covers every second)
    /// and shows its on-screen Bail button in test builds, which doesn't need the keyboard.
    public bool Installed { get; private set; }

    public KeyboardHook(Action onBail)
    {
        this.onBail = onBail;
        proc = Hook;
        thread = new Thread(Loop) { IsBackground = true, Name = "keyboard hook", Priority = ThreadPriority.Highest };
        thread.Start();
        ready.Wait(TimeSpan.FromSeconds(3));
    }

    void Loop()
    {
        threadId = GetCurrentThreadId();
        Install();
        SetTimer(IntPtr.Zero, UIntPtr.Zero, RehookMs, IntPtr.Zero);
        ready.Set();
        while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0)
            if (m.message == WM_TIMER) Install(); // put ourselves back at the front of the chain
        if (handle != IntPtr.Zero) UnhookWindowsHookEx(handle);
    }

    void Install()
    {
        var old = handle;
        using var m = Process.GetCurrentProcess().MainModule!;
        var h = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(m.ModuleName), 0);
        if (h == IntPtr.Zero) h = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(null), 0);
        if (h != IntPtr.Zero)
        {
            handle = h;
            if (old != IntPtr.Zero) UnhookWindowsHookEx(old);
        }
        Installed = handle != IntPtr.Zero;
    }

    static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    /// Pure: whether this key press is the bail shortcut, given the modifiers held.
    public static bool IsBail(int vk, bool down, bool ctrl, bool alt, bool win) => down && vk == VK_B && ctrl && alt && win;

    IntPtr Hook(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(l);
            var down = (int)w is WM_KEYDOWN or WM_SYSKEYDOWN;
            switch (k.vkCode)
            {
                case VK_LWIN or VK_RWIN: winDown = down; return 1;
                case VK_LCONTROL or VK_RCONTROL or VK_CONTROL: ctrlDown = down; break;
                case VK_LMENU or VK_RMENU or VK_MENU: altDown = down; break;
            }
            var alt = altDown || (k.flags & LLKHF_ALTDOWN) != 0 || Down(VK_MENU);
            var ctrl = ctrlDown || Down(VK_CONTROL);
#if TEST_BUILD
            if (IsBail(k.vkCode, down, ctrl, alt, winDown)) { onBail(); return 1; }
#endif
            if (winDown) return 1;                                         // any Win+ shortcut
            if (alt && k.vkCode is VK_TAB or VK_ESCAPE or VK_F4) return 1;  // Alt+Tab, Alt+Esc, Alt+F4
            if (AllowTaskManager && ctrl && k.vkCode == VK_ESCAPE && Down(VK_SHIFT)) return CallNextHookEx(handle, code, w, l);
            if (ctrl && k.vkCode == VK_ESCAPE) return 1;                    // Ctrl+Esc (Start), Ctrl+Shift+Esc (Task Manager)
        }
        return CallNextHookEx(handle, code, w, l);
    }

    public void Dispose() { if (threadId != 0) PostThreadMessage(threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero); }
}
