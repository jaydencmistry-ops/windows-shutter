// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// The block screen: one window per display, topmost, re-asserted every second. Runs as SYSTEM
// in the user's session (Task Manager can't end it for a standard user; if an admin does, the
// service starts it again and logs the user off after 3 kills in a minute).
// It asks the service every second whether to stay. If the service can't be reached it does NOT
// unlock: it works the block out from schedule.conf itself and tries to start the service
// (MacBricker weak point: a crashed helper must never mean "unlocked").

using System.ServiceProcess;
using System.Windows;
using System.Windows.Threading;
using Shutter.Core;

namespace Shutter.Blocker;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var session = -1;
        for (var i = 0; i < args.Length - 1; i++) if (args[i] == "--session") int.TryParse(args[i + 1], out session);
        if (args.Contains("--version")) { Console.WriteLine(Updates.ThisVersion); return 0; }

        // One block screen per session.
        using var single = new Mutex(true, $@"Global\WindowsShutter.Blocker.{session}", out var first);
        if (!first) return 0;

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        UI.Ui.Install(UI.Theme.Ember);
        var screen = new BlockScreen(session, preview: args.Contains("--preview"));
        app.Startup += (_, _) => screen.Start();
        return app.Run();
    }
}

public sealed class BlockScreen
{
    readonly int session;
    readonly bool preview;
    readonly PipeClient pipe = new();
    readonly List<CoverWindow> windows = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    KeyboardHook? hook;
    int misses;
    int screens;
    bool asking;

    public BlockScreen(int session, bool preview) { this.session = session; this.preview = preview; }

    public void Start()
    {
        if (!preview) hook = new KeyboardHook(OnBail); // a preview leaves the keyboard alone
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Application.Current.Dispatcher.BeginInvoke(Rebuild);
        Rebuild();
        timer.Tick += async (_, _) => await Tick();
        timer.Start();
        _ = Tick();
    }

    void Rebuild()
    {
        foreach (var w in windows) w.CloseForReal();
        windows.Clear();
        var mons = UI.Win32.Monitors();
        screens = mons.Count;
        foreach (var m in mons)
        {
            var w = new CoverWindow(m, primary: m == mons[0], this);
            windows.Add(w);
            w.Show();
            UI.Win32.Cover(w, m.Bounds);
        }
    }

    async Task Tick()
    {
        BlockStatusReply? s = null;
        if (preview) s = PreviewStatus();
        else
        {
            var r = await pipe.Call(Ops.BlockStatus, new { session }, timeout: TimeSpan.FromSeconds(3));
            if (r is { Ok: true, Data: { } d }) { s = Json.Deserialize<BlockStatusReply>(d.ToJsonString()); misses = 0; }
            else s = Fallback();
        }
        if (s == null) return;
        if (!s.Block) { Finish(); return; }

        if (UI.Win32.Monitors().Count != screens) Rebuild();
        AllowTaskManager = s.AllowTaskManager;
        if (hook != null) hook.AllowTaskManager = s.AllowTaskManager;
        foreach (var w in windows) w.Show(s);
        if (AllowTaskManager && ArrangeWithTaskManager()) return;
        foreach (var w in windows) UI.Win32.Cover(w, w.Display.Bounds); // back on top of anything that tried to cover us
        if (!asking && windows.FirstOrDefault(w => w.Primary) is { } p) UI.Win32.SetForegroundWindow(UI.Win32.Handle(p));
    }

    /// Settings > Block Task Manager is off.
    public bool AllowTaskManager { get; private set; }
    IntPtr raised; // a Task Manager window we made topmost, put back when the block ends

    /// Task Manager is open and allowed: keep it just above the covers, and the covers above
    /// everything else. False if it isn't open (the usual rules apply).
    public bool ArrangeWithTaskManager()
    {
        var tm = UI.Win32.TaskManagerWindow();
        if (tm == IntPtr.Zero) return false;
        var top = UI.Win32.IsTopmost(tm);
        if (top) UI.Win32.SetTopmost(tm, true); // above any newer topmost window, before we go below it
        foreach (var w in windows) UI.Win32.CoverBelow(w, w.Display.Bounds, top ? tm : IntPtr.Zero);
        if (!top) { UI.Win32.SetTopmost(tm, true); raised = tm; }
        // Typing goes to Task Manager or to us, never to an app hidden behind the covers.
        if (!UI.Win32.InFront(tm) && !asking && windows.FirstOrDefault(w => w.Primary) is { } p) UI.Win32.SetForegroundWindow(UI.Win32.Handle(p));
        return true;
    }

    /// Service unreachable: keep blocking on our own reading of the schedule. Never unlock on a miss.
    BlockStatusReply? Fallback()
    {
        misses++;
        if (misses % 5 == 1) TryStartService();
        var cfg = Schedule.Load(Paths.Default.Config);
        var now = DateTimeOffset.UtcNow;
        var b = Schedule.Active(cfg, now, Array.Empty<HardVeto>());
        // Out of the schedule but the service is down: stay up for a minute so a killed service
        // can't be used to end a cooldown early, then let go (the service brings us back if needed).
        if (b == null && misses < 60) return new BlockStatusReply { AllowTaskManager = !cfg.BlockTaskManager, Block = true, Left = 60 - misses, Total = 60, Clock = Clock(cfg, now), UnlockAt = "", Cooldown = true };
        if (b is not { } blk) return new BlockStatusReply { Block = false };
        return new BlockStatusReply { AllowTaskManager = !cfg.BlockTaskManager, Block = true, Left = blk.Left, Total = blk.Total, UnlockAt = Schedule.Hhmm(now.AddSeconds(blk.Left), cfg.TimeZone), Clock = Clock(cfg, now) };
    }

    static string Clock(Config cfg, DateTimeOffset now) =>
        TimeZoneInfo.ConvertTime(now, cfg.TimeZone).ToString("HH:mm  ·  dddd d MMMM", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));

    static void TryStartService()
    {
        try
        {
            using var sc = new ServiceController("WindowsShutter");
            if (sc.Status is ServiceControllerStatus.Stopped) sc.Start();
        }
        catch { }
    }

    int previewLeft = 15; // Setup's Preview: 15 seconds, then it closes
    BlockStatusReply PreviewStatus() => new()
    {
        Block = previewLeft-- > 0, Left = previewLeft, Total = 15, UnlockAt = DateTime.Now.AddSeconds(previewLeft).ToString("HH:mm"),
        Clock = DateTime.Now.ToString("HH:mm  ·  dddd d MMMM"), VetoOffered = true,
#if TEST_BUILD
        TestBuild = true,
#endif
    };

    /// True if the AI judged it. False (no internet, no credit): the block screen gives the text back.
    public async Task<bool> Appeal(string text)
    {
        if (preview) return false;
        var r = await pipe.Call(Ops.AppealVeto, new { session, text }, timeout: TimeSpan.FromSeconds(120));
        return r?.Data?["judged"]?.GetValue<bool>() ?? false;
    }

    public void Asking(bool on) => asking = on;
    public void Escape() { if (preview) Finish(); }

    void OnBail() => Bail("shortcut");

#if TEST_BUILD
    bool bailing;
#endif
    /// Test builds: the shortcut (from the hook thread) or the on-screen Bail button. Says what is
    /// happening on every cover, and why if the service says no, so a press is never silent (W25).
    public void Bail(string via)
    {
#if TEST_BUILD
        _ = Application.Current.Dispatcher.InvokeAsync(async () =>
        {
            if (preview) { Finish(); return; }
            if (bailing) return;
            bailing = true;
            try
            {
                foreach (var w in windows) w.BailNote("Bailing…");
                var r = await pipe.Call(Ops.Bail, new { via });
                var msg = r == null ? $"Bail failed: the {Brand.Name} service didn't answer. Try again in a few seconds."
                    : !r.Ok ? $"Bail refused: {r.Error}" : null;
                foreach (var w in windows) w.BailNote(msg);
                await Tick();
            }
            finally { bailing = false; }
        });
#endif
    }

    void Finish()
    {
        timer.Stop();
        hook?.Dispose();
        if (raised != IntPtr.Zero) UI.Win32.SetTopmost(raised, false);
        foreach (var w in windows) w.CloseForReal();
        Application.Current.Shutdown(0);
    }
}
