// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// What's in front: the foreground window's app, title and, for Chrome, Edge and Opera, the
// address bar read through UI Automation (the Windows equivalent of the Mac's Accessibility read).
// UWP apps (Netflix, Xbox, games from the Store) all show as ApplicationFrameHost.exe, so the real
// app is found from the hosted child window. Other browsers, including renamed portable copies,
// are found by the browser engine DLLs their process loads.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using Shutter.Core;
using Activity = Shutter.Core.Activity;

namespace Shutter.Monitor;

static class ActivityReader
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int max);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, nuint extra);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc fn, IntPtr l);

    static readonly Dictionary<int, bool> engineCache = new();
    static (IntPtr Hwnd, AutomationElement? Bar) barCache;

    public static Activity? Read()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return null;
        GetWindowThreadProcessId(h, out var pid);
        if (pid == 0 || pid == Environment.ProcessId) return null;
        var title = Title(h);
        Process p;
        try { p = Process.GetProcessById(pid); } catch { return null; }
        var exe = Exe(p);

        // UWP host: find the process of the hosted app window.
        if (exe.Equals("applicationframehost.exe", StringComparison.OrdinalIgnoreCase))
        {
            var inner = 0;
            EnumChildWindows(h, (c, _) =>
            {
                GetWindowThreadProcessId(c, out var cp);
                if (cp != pid && cp != 0) { inner = cp; return false; }
                return true;
            }, IntPtr.Zero);
            if (inner != 0) try { p = Process.GetProcessById(inner); exe = Exe(p); } catch { }
        }

        var app = AppName(p, exe);
        if (AlwaysFine.Exes.Contains(exe)) return new Activity { App = app, Exe = exe, Title = title };

        if (Browsers.IsSupported(exe))
        {
            var url = AddressBar(h);
            return new Activity { App = app, Exe = exe, Title = title, Url = url ?? "", Unreadable = url == null }.Trimmed();
        }
        var unsupported = Browsers.IsKnownUnsupported(exe) || LoadsBrowserEngine(p);
        return new Activity { App = app, Exe = exe, Title = title, UnsupportedBrowser = unsupported }.Trimmed();
    }

    static string Title(IntPtr h)
    {
        var sb = new StringBuilder(512);
        GetWindowText(h, sb, sb.Capacity);
        return sb.ToString();
    }

    static string Exe(Process p)
    {
        try { return Path.GetFileName(p.MainModule?.FileName ?? p.ProcessName + ".exe").ToLowerInvariant(); }
        catch { return (p.ProcessName + ".exe").ToLowerInvariant(); } // elevated processes hide their module list
    }

    static string AppName(Process p, string exe)
    {
        try
        {
            var d = p.MainModule?.FileVersionInfo.FileDescription;
            if (!string.IsNullOrWhiteSpace(d)) return d.Trim();
        }
        catch { }
        return Path.GetFileNameWithoutExtension(exe);
    }

    /// Electron apps load libcef/chrome_elf too, but they also aren't real browsers to the user.
    /// Only a process with a browser engine AND no known app identity counts; known Electron apps
    /// (Discord, Slack, Code, Obsidian) are judged as apps by the AI like any other.
    static readonly HashSet<string> electronApps = new(StringComparer.OrdinalIgnoreCase)
        { "discord.exe", "slack.exe", "teams.exe", "ms-teams.exe", "spotify.exe", "whatsapp.exe", "steamwebhelper.exe", "steam.exe", "epicgameslauncher.exe" };

    static bool LoadsBrowserEngine(Process p)
    {
        if (electronApps.Contains(Exe(p))) return false;
        if (engineCache.TryGetValue(p.Id, out var v)) return v;
        var found = false;
        try
        {
            foreach (ProcessModule m in p.Modules)
                if (Browsers.EngineModules.Contains(m.ModuleName.ToLowerInvariant())) { found = true; break; }
            // Electron apps ship resources\app.asar next to the exe: they're apps, not browsers.
            var dir = Path.GetDirectoryName(p.MainModule?.FileName ?? "") ?? "";
            if (found && File.Exists(Path.Combine(dir, "resources", "app.asar"))) found = false;
        }
        catch { }
        if (engineCache.Count > 200) engineCache.Clear();
        return engineCache[p.Id] = found;
    }

    /// The address bar's text. Chrome, Edge and Opera all expose it as an Edit control in the
    /// toolbar. Null when it can't be read (then the service counts it as unreadable).
    static string? AddressBar(IntPtr h)
    {
        try
        {
            if (barCache.Hwnd != h || barCache.Bar == null)
            {
                var root = AutomationElement.FromHandle(h);
                var edits = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
                AutomationElement? best = null;
                foreach (AutomationElement e in edits)
                {
                    var name = e.Current.Name ?? "";
                    // "Address and search bar" (Chrome, Edge), "Address field" (Opera); fall back to the first Edit in the toolbar.
                    if (name.Contains("address", StringComparison.OrdinalIgnoreCase)) { best = e; break; }
                    best ??= e;
                }
                barCache = (h, best);
            }
            if (barCache.Bar?.TryGetCurrentPattern(ValuePattern.Pattern, out var vp) == true)
            {
                var v = ((ValuePattern)vp).Current.Value?.Trim() ?? "";
                // Chrome hides the scheme; Rules.Host adds https:// back.
                return v;
            }
        }
        catch (ElementNotAvailableException) { barCache = default; }
        catch { }
        return null;
    }

    /// Social lock: send a supported browser's tab to a blank page by typing into its address bar.
    public static bool Redirect(IntPtr h, string to)
    {
        try
        {
            if (barCache.Hwnd != h || barCache.Bar == null) AddressBar(h);
            if (barCache.Bar?.TryGetCurrentPattern(ValuePattern.Pattern, out var vp) != true) return false;
            barCache.Bar.SetFocus();
            ((ValuePattern)vp).SetValue(to);
            keybd_event(0x0D, 0, 0, 0); keybd_event(0x0D, 0, 2, 0); // Enter
            return true;
        }
        catch { return false; }
    }

    public static IntPtr Foreground => GetForegroundWindow();
}
