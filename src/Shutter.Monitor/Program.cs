// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// The monitor: started by the service as the signed-in user, in their session. Every second it
// asks the service what to show; when the service wants a check it reads the foreground window
// and sends it. If it's killed during smart hours the service notices within a second, starts it
// again, records it, and after 3 kills in a minute logs the user off.

using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Shutter.Core;
using Shutter.Core.Smart;
using Shutter.UI;

namespace Shutter.Monitor;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--version")) { Console.WriteLine(Updates.ThisVersion); return 0; }
        var preview = args.Contains("--preview-warning");
        using var single = new Mutex(true, preview ? @"Local\WindowsShutter.Monitor.Preview" : @"Local\WindowsShutter.Monitor", out var first);
        if (!first) return 0;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (preview) { app.Startup += (_, _) => WarningPanel.Preview(app.Shutdown); return app.Run(); }
        var m = new MonitorApp();
        app.Startup += (_, _) => m.Start();
        return app.Run();
    }
}

sealed class MonitorApp
{
    readonly PipeClient pipe = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    WarningPanel? warning;
    NoticePanel? notice;
    PreSleepPanel? preSleep;
    string? preSleepDismissed, preSleepToasted;
    readonly Queue<Notice> notices = new();
    bool ticking;
    DateTimeOffset lastRedirect;

    public void Start()
    {
        timer.Tick += async (_, _) => await Tick();
        timer.Start();
#if TEST_BUILD
        // Ctrl+Alt+Win+B outside a block (inside one, the block screen catches it).
        var src = new HwndSource(new HwndSourceParameters("WindowsShutter.Monitor.Hotkey") { Width = 0, Height = 0, WindowStyle = 0 });
        Win32.RegisterHotKey(src.Handle, 1, Win32.MOD_CONTROL | Win32.MOD_ALT | Win32.MOD_WIN | Win32.MOD_NOREPEAT, Win32.VK_B);
        src.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (msg == Win32.WM_HOTKEY) { handled = true; _ = pipe.Call(Ops.Bail); }
            return IntPtr.Zero;
        });
#endif
    }

    /// The theme picked in Setup, read each time so a change shows on the next warning.
    static Theme Look() { var t = Theme.Current; Ui.Install(t); return t; }

    async Task Tick()
    {
        if (ticking) return; // an appeal or a slow service: never stack ticks
        ticking = true;
        try
        {
            var r = await pipe.Get<MonitorTickReply>(Ops.MonitorTick, timeout: TimeSpan.FromSeconds(5));
            if (r == null) { CloseWarning(); return; } // the service is restarting; it starts a fresh monitor if needed
            ShowPreSleep(r.PreSleep);
            if (r.NeedActivity)
            {
                var a = ActivityReader.Read();
                await pipe.Call(Ops.Activity, new { activity = a }, timeout: TimeSpan.FromSeconds(60));
            }
            ShowPanel(r.Panel);
            if (r.Notice != null) { notices.Enqueue(r.Notice); ShowNotice(); }
            if (r.SocialUntil is { } until && until > DateTimeOffset.UtcNow) SocialLock(r.SocialSites);
        }
        finally { ticking = false; }
    }

    void ShowPanel(PanelSnapshot? s)
    {
        if (s is not { Visible: true }) { CloseWarning(); return; }
        if (warning != null && warning.Generation != s.Generation) CloseWarning();
        if (warning == null)
        {
            warning = new WarningPanel(Look(), s, text => pipe.Call(Ops.Appeal, new { text }, timeout: TimeSpan.FromSeconds(90)));
            warning.Show();
            warning.Place();
        }
        else warning.Update(s);
    }

    void CloseWarning() { warning?.Close(); warning = null; }

    /// The 5-minute sleep block warning: once per block (a dismissed one stays dismissed), gone
    /// as soon as the service stops sending it (block started, schedule changed, vetoed, bailed).
    void ShowPreSleep(PreSleepWarning? w)
    {
        if (w == null || w.Id == preSleepDismissed || w.LeftSeconds <= 0)
        {
            preSleep?.Close(); preSleep = null;
            return;
        }
        if (preSleep != null && preSleep.Id != w.Id) { preSleep.Close(); preSleep = null; }
        if (preSleep != null) return;
        preSleep = new PreSleepPanel(Look(), w);
        preSleep.Dismissed += () => { preSleepDismissed = w.Id; preSleep = null; };
        preSleep.Show();
        preSleep.PlaceTopCentre();
        if (preSleepToasted != w.Id)
        {
            preSleepToasted = w.Id;
            var mins = Math.Max(1, (int)Math.Ceiling(w.LeftSeconds / 60.0));
            Toast.Show($"Sleep block in {mins} minute{(mins == 1 ? "" : "s")}", $"Your PC locks at {w.StartsText}. Save your work and shut down now.");
        }
    }

    void ShowNotice()
    {
        if (notice != null || notices.Count == 0) return;
        notice = new NoticePanel(Look(), notices.Dequeue(), () => { notice = null; ShowNotice(); });
        notice.Show();
        notice.Place();
        if (warning != null) notice.Top = warning.Top + warning.ActualHeight;
    }

    /// Social lock on: a social site in front in a supported browser goes to a blank page.
    /// (The hosts file blocks the same sites machine-wide; this catches cached connections.)
    void SocialLock(List<string> sites)
    {
        if (DateTimeOffset.UtcNow - lastRedirect < TimeSpan.FromSeconds(2)) return;
        var a = ActivityReader.Read();
        if (a == null || !Browsers.IsSupported(a.Exe) || !Rules.IsSocial(a.Url, sites)) return;
        if (ActivityReader.Redirect(ActivityReader.Foreground, "about:blank")) lastRedirect = DateTimeOffset.UtcNow;
    }
}
