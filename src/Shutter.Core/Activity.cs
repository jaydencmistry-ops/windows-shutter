// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// What's on screen. Windows keys apps by exe name (lower case, with .exe) where the Mac used bundle IDs.

namespace Shutter.Core;

public sealed record Activity
{
    public string App { get; init; } = "";       // friendly name (file description, or the exe)
    public string Exe { get; init; } = "";       // "chrome.exe"
    public string Title { get; init; } = "";
    public string Url { get; init; } = "";
    /// A supported browser whose address bar couldn't be read.
    public bool Unreadable { get; init; }
    /// Any other browser, including a renamed portable copy (found by the engine DLLs it loads).
    public bool UnsupportedBrowser { get; init; }

    public string Key => $"{Exe}|{Url}|{Title}";

    /// Where its saved category lives: the website for a browser, else the app. null for a blank tab.
    public string? CategoryKey => Browsers.IsSupported(Exe)
        ? (Rules.CategoryHost(Url) is { } h ? "web:" + h : null)
        : "app:" + Exe.ToLowerInvariant();
    public string CategoryName => Rules.CategoryHost(Url) ?? App;

    public string Summary
    {
        get
        {
            var s = App;
            if (Title.Length > 0) s += " · " + Title;
            if (Url.Length > 0) s += " · " + Url;
            return s;
        }
    }

    public Activity Trimmed() => this with
    {
        Title = Title.Length > 200 ? Title[..200] : Title,
        Url = Url.Length > 300 ? Url[..300] : Url,
    };
}

public static class Browsers
{
    /// Decided 14 Dec 2026: Chrome, Edge and Opera are supported. Every other browser counts as
    /// unproductive during smart hours ("use Chrome, Edge or Opera during smart hours").
    public static readonly HashSet<string> Supported = new(StringComparer.OrdinalIgnoreCase)
        { "chrome.exe", "msedge.exe", "opera.exe" };

    /// Known other browsers by exe. A renamed portable copy is caught by engine detection in the
    /// monitor (a window whose process loads a browser engine DLL), so this list is only the fast path.
    public static readonly HashSet<string> Unsupported = new(StringComparer.OrdinalIgnoreCase)
    {
        "firefox.exe", "brave.exe", "vivaldi.exe", "librewolf.exe", "waterfox.exe", "floorp.exe", "zen.exe",
        "iexplore.exe", "chromium.exe", "yandex.exe", "browser.exe", "arc.exe", "thorium.exe", "tor.exe",
        "palemoon.exe", "seamonkey.exe", "maxthon.exe", "duckduckgo.exe", "operagx.exe",
    };

    /// DLLs that mean "this process is a web browser", whatever the exe is called.
    public static readonly string[] EngineModules = { "chrome.dll", "chrome_elf.dll", "msedge.dll", "xul.dll", "mozglue.dll", "libcef.dll" };

    public static bool IsSupported(string exe) => Supported.Contains(exe);
    public static bool IsKnownUnsupported(string exe) => Unsupported.Contains(exe);

    public const string UnsupportedReason = "Only Chrome, Edge and Opera can be checked. Use one of them during smart hours.";
}

public static class AlwaysFine
{
    /// Apps that are always fine, so they never cost an API call. Windows equivalents of the Mac list.
    /// (Electron apps with a generic exe name are matched by product name in the monitor.)
    public static readonly HashSet<string> Exes = new(StringComparer.OrdinalIgnoreCase)
    {
        // Code and terminals
        "code.exe", "devenv.exe", "rider64.exe", "idea64.exe", "pycharm64.exe", "cursor.exe",
        "windowsterminal.exe", "wt.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "conhost.exe",
        // Notes and documents
        "obsidian.exe", "notion.exe", "onenote.exe", "onenoteim.exe", "winword.exe", "excel.exe", "powerpnt.exe",
        "notepad.exe", "wordpad.exe", "acrord32.exe", "acrobat.exe", "sumatrapdf.exe", "anki.exe", "goodnotes.exe",
        // Mail, calendar, admin
        "olk.exe", "outlook.exe", "hxoutlook.exe", "thunderbird.exe",
        "calculatorapp.exe", "calc.exe", "systemsettings.exe", "explorer.exe", "taskmgr.exe",
        // Its window title is just "Claude", so there is nothing to judge
        "claude.exe",
        // Windows Shutter itself, and Windows surfaces that appear in front briefly
        "shutter.setup.exe", "shutter.monitor.exe", "shutter.blocker.exe",
        "lockapp.exe", "logonui.exe", "searchhost.exe", "startmenuexperiencehost.exe", "shellexperiencehost.exe",
        // Not applicationframehost.exe: UWP apps (Netflix, games) run inside it. The monitor resolves the real app.
    };
}
