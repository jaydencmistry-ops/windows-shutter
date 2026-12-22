// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// The service's brain. Every second, for each signed-in session that isn't exempt:
//   - works out whether a hard block or cooldown is on, and keeps the SYSTEM block screen running;
//   - keeps the user's smart monitor running and ticks their smart block engine;
//   - logs the user out if the block screen or monitor keeps dying when it must run (3 deaths in a minute);
//   - sets the lock policies during a block, and the hosts file during a social lock.
// Once a minute: time zone rights, browser policies, clock and zone change checks, spend notice.
// This replaces the Mac's launchd agent + root watchdog.sh + `--sync`.

using System.Diagnostics;
using Shutter.Core;
using Shutter.Core.Ai;
using Shutter.Core.Smart;

namespace Shutter.Service;

sealed class SessionState(int id, string sid)
{
    public int Id { get; } = id;
    public string Sid { get; } = sid;
    public Process? Blocker;
    public Process? Monitor;
    public readonly List<DateTimeOffset> BlockerDeaths = new();
    public readonly List<DateTimeOffset> MonitorDeaths = new();
    public bool PoliciesOn;
    public bool TaskMgrBlocked;
    public bool MustBlock;
    public bool Cooldown;
    public bool SmartMustRun;
    public bool NeedActivity;
    public string? VetoReply;
    public bool VetoBusy;
    public DateTimeOffset LastBlockerLaunch = DateTimeOffset.MinValue;
    public DateTimeOffset LastMonitorLaunch = DateTimeOffset.MinValue;
    public DateTimeOffset LastMonitorTick = DateTimeOffset.MinValue;
    /// An Activity or Appeal call is waiting on the AI: the monitor is quiet for a reason.
    public bool MonitorBusy;
    /// The sleep block whose 5-minute warning is already in the log (once per block).
    public string? PreSleepLogged;
}

sealed partial class Supervisor
{
    readonly Paths paths = Paths.Default;
    readonly AiClient ai = new(); // Setup's "Test key" only; real calls go through each user's own client
    readonly string? deviceId;
    readonly TamperLog tamper;
    readonly Dictionary<string, UserContext> users = new();
    readonly Dictionary<int, SessionState> sessions = new();
    Config config = new();
    string configText = "";
    int ticks;
    string zoneId = "";
    readonly Stopwatch mono = Stopwatch.StartNew();
    DateTimeOffset monoBase = DateTimeOffset.UtcNow;
    bool socialHostsOn;
    WindowsRelease? latest;
    DateTimeOffset lastUpdateCheck = DateTimeOffset.MinValue;
    public bool Stopping;

    public Supervisor()
    {
        tamper = new TamperLog(paths.Tamper, Machine.ReadAnchor, Machine.WriteAnchor);
        if (SubscriptionOptions.Load(paths).SendDeviceId) deviceId = DeviceId.Get(paths);
        Schedule.SystemZone = () => TimeZoneInfo.Local; // refreshed each minute (ClearCachedData in Machine.ZoneId)
    }

    DateTimeOffset Now => DateTimeOffset.UtcNow;
    bool TestInstall => paths.IsTestInstall();

    // MARK: Start and stop

    public void Start()
    {
        Machine.SecureRoot(paths);
        var running = Path.Combine(paths.Root, "running");
        if (tamper.CheckOnStart() is { } problem) ServiceLog.Write($"tamper record: {problem}");
        if (File.Exists(running)) Record(TamperKinds.ServiceStopped, "Windows Shutter didn't shut down cleanly: it was killed, crashed, or the PC lost power");
        File.WriteAllText(running, Now.ToString("o"));
        if (Machine.InSafeMode()) Record(TamperKinds.SafeModeBoot, "started in Safe Mode");
        Machine.RegisterSafeBoot();
        if (Machine.LockTimeZone()) ServiceLog.Write("time zone right taken from Users");
        Machine.ApplyBrowserPolicies();
        zoneId = Machine.ZoneId();
        LoadConfig(force: true);
        ServiceLog.Write($"started {Updates.ThisVersion} ({(TestInstall ? "test" : "release")}, {config.Mode.ToString().ToLowerInvariant()} mode)");
    }

    /// A clean stop (Windows shutting down, or an authorised update/uninstall).
    public void Shutdown(string why)
    {
        Stopping = true;
        ServiceLog.Write($"stopping: {why}");
        try { File.Delete(Path.Combine(paths.Root, "running")); } catch { }
    }

    void Record(string kind, string detail)
    {
        ServiceLog.Write($"TAMPER {kind}: {detail}");
        try { tamper.Record(kind, detail); } catch (Exception e) { ServiceLog.Write($"tamper record failed: {e.Message}"); }
    }

    void LoadConfig(bool force = false)
    {
        string text;
        try { text = File.Exists(paths.Config) ? File.ReadAllText(paths.Config) : ""; } catch { return; }
        if (!force && text == configText) return;
        if (!force && configText.Length > 0 && !savingConfig)
            Record(TamperKinds.ConfigEdited, "schedule.conf changed without going through Windows Shutter");
        configText = text;
        // A config or variant file is only ever written by Activate, so installs from before 0.1.5
        // (which didn't keep the marker) count as activated too.
        var marked = Machine.Activated();
        var activated = marked || File.Exists(paths.Config) || File.Exists(paths.Variant);
        if (activated && !marked) Machine.SetActivated();
        if (!activated) ServiceLog.Write("not set up yet: nothing is blocked until Activate is pressed in Setup");
        config = Schedule.LoadEnforced(paths.Config, activated);
    }
    bool savingConfig;

    UserContext User(string sid)
    {
        if (!users.TryGetValue(sid, out var u)) users[sid] = u = new UserContext(paths, deviceId, sid);
        return u;
    }

    // MARK: Bail (test installs only). Kept by the service in ProgramData, so it survives a
    // reinstall or update (weak point W1) and can't be forged by a user-writable file.

    Dictionary<string, DateTimeOffset> Bails() => Json.Read<Dictionary<string, DateTimeOffset>>(paths.Bail) ?? new();

    public DateTimeOffset? BailUntil(string sid)
    {
        if (!TestInstall) return null;
        return Bails().TryGetValue(sid, out var u) && u > Now ? u : null;
    }

    void SetBail(string sid, DateTimeOffset? until)
    {
        var b = Bails().Where(kv => kv.Value > Now).ToDictionary();
        if (until is { } u) b[sid] = u; else b.Remove(sid);
        Json.Write(paths.Bail, b);
    }

    // MARK: Vetoes for a user, less any supervised lift they misused

    List<HardVeto> AllVetoes(string sid) => Json.Read<List<HardVeto>>(paths.Vetoes(sid)) ?? new();

    List<HardVeto> LiveVetoes(string sid, SmartEngine e)
    {
        var revoked = e.State.RevokedLifts ?? new();
        var all = AllVetoes(sid);
        // A misused lift ends in the veto file too, so clearing smart state later brings nothing back.
        var changed = false;
        foreach (var v in all.Where(v => v.Scope != null && revoked.Contains(v.Key) && (v.Until ?? DateTimeOffset.MinValue) > Now)) { v.Until = Now; changed = true; }
        if (changed) Json.Write(paths.Vetoes(sid), all, pretty: true);
        return all.Where(v => !revoked.Contains(v.Key)).ToList();
    }

    // MARK: The tick

    public void Tick()
    {
        if (Stopping) return;
        ticks++;
        var now = Now;
        if (ticks % 5 == 0) LoadConfig();
        if (ticks % 60 == 1) EveryMinute();

        var live = Native.ActiveSessions();
        foreach (var gone in sessions.Keys.Except(live.Select(s => s.Id)).ToList()) sessions.Remove(gone);
        var anyBlock = false;
        var socialSites = new HashSet<string>();

        foreach (var s in live)
        {
            if (!sessions.TryGetValue(s.Id, out var st) || st.Sid != s.Sid) sessions[s.Id] = st = new SessionState(s.Id, s.Sid);
            if (config.Exempt.Contains(s.Sid))
            {
                st.MustBlock = st.SmartMustRun = false;
                Stop(ref st.Blocker); Stop(ref st.Monitor);
                if (st.PoliciesOn) { Machine.SetBlockPolicies(s.Sid, false, true); st.PoliciesOn = false; }
                continue;
            }
            var u = User(s.Sid);
            var e = u.Engine;
            var vetoes = LiveVetoes(s.Sid, e);
            var bail = BailUntil(s.Sid) != null;
            var hard = !bail && Schedule.Active(config, now, vetoes) != null;
            st.Cooldown = !hard && !bail && e.CooldownUntil != null;
            st.MustBlock = hard || st.Cooldown;
            var free = Rules.FreeNow(u.FreeTimes(now), now);
            var watch = !st.MustBlock && !bail && Schedule.SmartHours(config, now, vetoes) && free == null;
            var lift = !st.MustBlock && !bail ? Schedule.SupervisedLift(config, now, vetoes) : null;
            LogWatchChange(u, st, watch, hard, bail, free, vetoes);
            e.Tick(watch, config, lift);
            if (e.CheckDue) st.NeedActivity = true;
            st.SmartMustRun = watch || lift != null || st.Cooldown;
            if (e.SocialUntil != null && !bail) socialSites.UnionWith(config.SocialSites);
            anyBlock |= st.MustBlock;

            // Block screen: SYSTEM, in this session.
            if (st.MustBlock)
            {
                if (Machine.SetBlockPolicies(s.Sid, true, st.PoliciesOn, config.BlockTaskManager, st.TaskMgrBlocked)) Record(TamperKinds.PolicyRemoved, $"lock policy removed during a block ({s.Sid})");
                st.PoliciesOn = true;
                st.TaskMgrBlocked = config.BlockTaskManager;
                Keep(st, ref st.Blocker, st.BlockerDeaths, "Shutter.Blocker.exe", $"--session {s.Id}", asSystem: true, TamperKinds.BlockerKilled);
            }
            else
            {
                if (st.PoliciesOn) { Machine.SetBlockPolicies(s.Sid, false, true); st.PoliciesOn = false; }
                // The block screen exits by itself when its status says the block is over; make sure.
                if (st.Blocker is { HasExited: false } b && Now - st.LastBlockerLaunch > TimeSpan.FromSeconds(10) && ticks % 5 == 0) Stop(ref st.Blocker);
                st.BlockerDeaths.Clear();
            }
            // Monitor: as the user, always (it shows notices too); only its deaths during smart hours escalate.
            // A suspended or hung monitor (the Mac's `kill -STOP` route) is alive but silent: kill it,
            // count it as a death, and start a fresh one.
            if (st.SmartMustRun && !st.MonitorBusy && st.Monitor is { HasExited: false } mon && Guard.Stalled(st.LastMonitorTick, st.LastMonitorLaunch, Now))
            {
                Record(TamperKinds.MonitorKilled, $"monitor stopped answering (suspended or hung), session {st.Id}");
                try { mon.Kill(); mon.WaitForExit(2000); } catch { }
                st.MonitorDeaths.Add(Now);
                mon.Dispose(); st.Monitor = null;
            }
            var hadMonitor = st.Monitor is { HasExited: false };
            Keep(st, ref st.Monitor, st.MonitorDeaths, "Shutter.Monitor.exe", "", asSystem: false, TamperKinds.MonitorKilled, escalate: st.SmartMustRun);
            if (!hadMonitor && st.Monitor != null) st.LastMonitorLaunch = Now;

            if (ticks % 60 == 30)
            {
                u.SyncLedger(now);
                if (!st.MustBlock) e.MaybeCostReport(config, Machine.LoadKey(paths).Length > 0);
            }
        }

        Machine.SetFastUserSwitching(anyBlock);
        var wantSocial = socialSites.Count > 0;
        if (wantSocial || socialHostsOn)
        {
            if (Machine.SetHosts(paths, wantSocial ? socialSites : Array.Empty<string>(), expectBlock: wantSocial && socialHostsOn))
                Record(TamperKinds.HostsEdited, "the social lock's hosts entries were removed during a lock");
            socialHostsOn = wantSocial;
        }
    }

    readonly Dictionary<string, string> lastWatch = new();
    void LogWatchChange(UserContext u, SessionState st, bool watch, bool hard, bool bail, FreeTime? free, IReadOnlyList<HardVeto> vetoes)
    {
        // Weak point W4: say why smart block isn't watching, so a quiet log is never a mystery.
        var why = watch ? (Schedule.SmartActive(config, Now) ? "watching" : "watching: sleep block vetoed, so its hours count as smart hours")
            : !Schedule.SmartHours(config, Now, vetoes) ? "outside smart hours"
            : hard || st.Cooldown ? "hard block or cooldown"
            : free != null ? $"free time until {Schedule.Hhmm(free.End, config.TimeZone)}"
            : bail ? $"bail until {Schedule.Hhmm(BailUntil(u.Sid)!.Value, config.TimeZone)}" : "paused";
        if (lastWatch.GetValueOrDefault(u.Sid) == why) return;
        lastWatch[u.Sid] = why;
        u.Log(watch ? $"smart block {why}" : $"smart block paused: {why}");
    }

    void Keep(SessionState st, ref Process? p, List<DateTimeOffset> deaths, string exe, string args, bool asSystem, string tamperKind, bool escalate = true)
    {
        if (p is { HasExited: false }) return;
        int? code = null;
        if (p != null)
        {
            code = SafeExitCode(p);
            p.Dispose();
            p = null;
            // Exit code 0 = it closed itself (block over). Anything else = killed or crashed.
            if (code != 0 && escalate) Record(tamperKind, $"session {st.Id}, exit code {code}");
        }
        if (Guard.NoteDeath(deaths, Now, code, escalate))
        {
            Record(TamperKinds.LoggedOut, $"{exe} kept dying; signing out session {st.Id}");
            Native.WTSLogoffSession(IntPtr.Zero, st.Id, false);
            return;
        }
        p = asSystem ? SessionLauncher.StartAsSystem(st.Id, exe, args) : SessionLauncher.StartAsUser(st.Id, exe, args);
        if (asSystem) st.LastBlockerLaunch = Now;
    }

    static int SafeExitCode(Process p) { try { return p.ExitCode; } catch { return -1; } }

    static void Stop(ref Process? p)
    {
        if (p == null) return;
        try { if (!p.HasExited) p.Kill(); } catch { }
        p.Dispose();
        p = null;
    }

    void EveryMinute()
    {
        // Clock: wall time should move with the monotonic clock. A jump of over 2 minutes is a change.
        if (Guard.ClockJump(Now, monoBase + mono.Elapsed) is { } jump)
            Record(TamperKinds.ClockChanged, $"clock moved by {jump:0} minutes");
        monoBase = Now; mono.Restart();
        var z = Machine.ZoneId();
        if (z != zoneId) { Record(TamperKinds.ZoneChanged, $"{zoneId} to {z}{(config.PinnedTimeZone != null ? " (schedule is pinned, blocks didn't move)" : "")}"); zoneId = z; }
        if (Machine.LockTimeZone() && ticks > 60) Record(TamperKinds.PrivilegeRestored, "Users had been given the time zone right back, or automatic time zone was turned on");
        Machine.ApplyBrowserPolicies();
        if (config.UpdateCheck && Now - lastUpdateCheck > TimeSpan.FromDays(1)) _ = CheckForUpdate();
    }

    async Task CheckForUpdate()
    {
        lastUpdateCheck = Now;
        var r = await Updates.FetchAsync();
        if (r == null) { lastUpdateCheck = Now - TimeSpan.FromDays(1) + TimeSpan.FromMinutes(5); return; }
        var announce = latest?.Version != r.Version && Schedule.IsNewer(r.Version, Updates.ThisVersion);
        latest = r;
        if (!announce) return;
        ServiceLog.Write($"update available: {r.Version}");
        foreach (var u in users.Values)
            u.Engine.Notify(new Notice($"Windows Shutter {r.Version} is available",
                (r.Notes is { } n ? n.TrimEnd('.') + ". " : "") + "Open Windows Shutter and click Update. Your schedule and settings carry over."));
    }

    public SessionState? SessionFor(int id) => sessions.GetValueOrDefault(id);
    public Config Config => config;
    public Paths Paths => paths;
    public AiClient Ai => ai;
    public UserContext UserFor(string sid) => User(sid);
    public TamperLog Tamper => tamper;
    public WindowsRelease? Latest => latest;
    public void RecordTamper(string kind, string detail) => Record(kind, detail);
    public void Bail(string sid) => SetBail(sid, Now.AddMinutes(Limits.BailUnlockMinutes));
    public void CancelBail(string sid) => SetBail(sid, null);
    public List<HardVeto> VetoesOf(string sid) => AllVetoes(sid);

    public void WriteConfig(string text)
    {
        savingConfig = true;
        try { Json.WriteText(paths.Config, text); configText = ""; LoadConfig(force: true); }
        finally { savingConfig = false; }
    }
}
