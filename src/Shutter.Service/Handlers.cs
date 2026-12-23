// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// What each caller may ask for. The rules the Mac enforced with root-owned files and the admin
// password prompt are enforced here instead (plan: "the service decides, the UI only shows").

using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using Shutter.Core;
using Shutter.Core.Ai;

namespace Shutter.Service;

sealed partial class Supervisor
{
    public const string UpgradeCode = "{D4D72DD0-4B38-428F-A73F-22D65ABA1275}";
    public Action<string>? RequestStop; // set by the service host: a clean, authorised stop

    /// The user at the screen in the caller's session. An elevated Setup may run as the keyholder
    /// admin, but the change window and exemption are about the person at the screen (as on the Mac,
    /// where install.sh checked the console user).
    string ScreenUser(Caller c) => Native.ActiveSessions().FirstOrDefault(s => s.Id == c.Session)?.Sid ?? c.Sid;

    public async Task<Response> Handle(Request r, Caller c)
    {
        var st = SessionFor(c.Session);
        switch (r.Op)
        {
            // ---------- Monitor: only the process we launched in that session ----------
            case Ops.MonitorTick:
            {
                if (st == null || st.Monitor?.Id != c.Pid) return Response.Fail("Not the monitor.");
                st.LastMonitorTick = Now;
                var u = User(st.Sid);
                var e = u.Engine;
                var pre = config.Exempt.Contains(st.Sid) ? null
                    : Schedule.PreSleep(config, Now, LiveVetoes(st.Sid, e), BailUntil(st.Sid), TimeSpan.FromMinutes(Limits.PreSleepWarningMinutes));
                if (pre != null && st.PreSleepLogged != pre.Id)
                {
                    st.PreSleepLogged = pre.Id;
                    u.Log($"sleep block starts at {pre.StartsText}: {Schedule.FormatDuration(pre.LeftSeconds)} warning shown");
                }
                var reply = new MonitorTickReply
                {
                    NeedActivity = st.NeedActivity,
                    Panel = e.Panel(),
                    Notice = e.NextNotice(),
                    PreSleep = pre,
                    SocialUntil = e.SocialUntil,
                    SocialSites = config.SocialSites,
                };
                return Response.With(reply);
            }
            case Ops.Activity:
            {
                if (st == null || st.Monitor?.Id != c.Pid) return Response.Fail("Not the monitor.");
                if (!st.NeedActivity) return Response.With(null);
                st.NeedActivity = false;
                var a = r.Args?["activity"] is JsonNode n ? Json.Deserialize<Shutter.Core.Activity>(n.ToJsonString()) : null;
                st.MonitorBusy = true;
                try { await User(st.Sid).Engine.CheckAsync(a, config); }
                finally { st.MonitorBusy = false; st.LastMonitorTick = Now; }
                return Response.With(null);
            }
            case Ops.Appeal:
            {
                if (st == null || st.Monitor?.Id != c.Pid) return Response.Fail("Not the monitor.");
                st.MonitorBusy = true;
                try { await User(st.Sid).Engine.AppealAsync(r.Str("text", 1000) ?? "", config); }
                finally { st.MonitorBusy = false; st.LastMonitorTick = Now; }
                return Response.With(null);
            }

            // ---------- Block screen: only the SYSTEM process we launched ----------
            case Ops.BlockStatus:
            {
                if (st == null || st.Blocker?.Id != c.Pid || !c.IsSystem) return Response.Fail("Not the block screen.");
                return Response.With(BlockStatus(st));
            }
            case Ops.AppealVeto:
            {
                if (st == null || st.Blocker?.Id != c.Pid || !c.IsSystem) return Response.Fail("Not the block screen.");
                if (st.VetoBusy || st.Cooldown) return Response.With(null);
                var text = (r.Str("text", 1000) ?? "").Replace('\n', ' ').Trim();
                if (text.Length == 0) return Response.With(null);
                st.VetoBusy = true;
                st.VetoReply = "Asking…";
                var (_, reply, judged) = await Veto(st.Sid, text, current: true);
                st.VetoReply = reply;
                st.VetoBusy = false;
                return Response.With(new { judged });
            }
            case Ops.Bail:
            {
                var sid = c.IsSystem && st != null ? st.Sid : c.Sid;
                var via = r.Str("via", 20) is "shortcut" or "button" ? r.Str("via", 20) : "Setup";
                if (!TestInstall)
                {
                    User(sid).Log($"bail refused ({via}): Testing mode is off on this install");
                    return Response.Fail("Testing mode is off on this install. Turn it on in Setup, then Save.");
                }
                Bail(sid);
                var u = User(sid);
                if (u.Engine.CooldownUntil != null || u.Engine.State.WarningDeadline != null) { u.Log("bailed (test build)"); u.Engine.ClearAll(); }
                u.Log($"bail ({via}): blocks paused and settings open for {Limits.BailUnlockMinutes} minutes");
                return Response.With(null);
            }

            // ---------- Setup ----------
            case Ops.Status: return Response.With(Status(c));
            case Ops.Admins: return Response.With(Native.LocalAdmins().Select(a => new AdminAccount { Sid = a.Sid, Name = a.Name }).ToList());
            case Ops.TestKey: // no key sent: the installed one, which Setup never sees
                return Response.With(await ai.TestKeyAsync(r.Str("key", 500) is { Length: > 0 } typed ? typed : Machine.LoadKey(paths)));
            case Ops.CancelBail: CancelBail(c.Sid); User(c.Sid).Log("bail cancelled"); return Response.With(null);

            case Ops.Save:
            {
                if (!c.ElevatedAdmin) return Response.Fail("Saving needs an administrator's password.");
                var screen = ScreenUser(c);
                var text = r.Str("config", 20000) ?? "";
                var variant = r.Str("variant") == "release" ? "release" : "test";
                var key = r.Str("key", 500)?.Trim() ?? "";
                var unchanged = text == configText && variant == (TestInstall ? "test" : "release") && key.Length == 0;
                // A plain re-save loosens nothing, so it may run any time (install.sh's rule).
                if (!unchanged && !Rules.CanChange(config, screen, Now, BailUntil(screen)))
                    return Response.Fail($"Settings are locked. They can only be changed {config.ChangeWindow?.Spoken} (or from the exempt account).");
                var parsed = Schedule.Parse(text);
                if (parsed.Ranges.Count == 0) return Response.Fail("Add a sleep block.");
                if (parsed.SmartRanges.Count > 0 && key.Length == 0 && Machine.LoadKey(paths).Length == 0)
                    return Response.Fail("Smart block needs an API key.");
                if (key.Length > 0 && !(key.StartsWith("sk-") || key.StartsWith("mbs_"))) return Response.Fail("That doesn't look like an API key.");
                var oldGoals = config.Goals;
                WriteConfig(Schedule.Serialize(parsed));
                File.WriteAllText(paths.Variant, variant);
                if (key.Length > 0) Machine.SaveKey(paths, key);
                var cleared = false;
                if (oldGoals != parsed.Goals && File.Exists(paths.Categories(screen))) { File.Delete(paths.Categories(screen)); cleared = true; }
                ServiceLog.Write($"saved by {c.Sid} for {screen}");
                return Response.With(new { cleared });
            }
            case Ops.Uninstall:
            {
                if (!c.ElevatedAdmin) return Response.Fail("Uninstalling needs an administrator's password.");
                var screen = ScreenUser(c);
                if (!Rules.CanChange(config, screen, Now, BailUntil(screen)))
                    return Response.Fail($"Settings are locked. Uninstall works {config.ChangeWindow?.Spoken} (or from the exempt account).");
                ServiceLog.Write($"uninstall requested by {c.Sid}");
                _ = Task.Run(async () => { await Task.Delay(500); Uninstall(); });
                return Response.With(null);
            }
            case Ops.Update:
            {
                if (!c.ElevatedAdmin) return Response.Fail("Updating needs an administrator's password.");
                var msi = r.Str("msiPath", 1000) ?? "";
                var rel = latest ?? await Updates.FetchAsync();
                // Unsigned: the only proof the MSI is ours is the hash macbricker.co.uk lists for it.
                if (rel == null || !File.Exists(msi) || !Updates.HashMatches(msi, rel.Sha256))
                    return Response.Fail("That installer doesn't match the one listed on macbricker.co.uk, so it wasn't run.");
                var copy = Path.Combine(paths.Root, "update.msi");
                File.Copy(msi, copy, true); // out of the user's reach before it's run as SYSTEM
                if (!Updates.HashMatches(copy, rel.Sha256)) return Response.Fail("The installer changed while it was being copied.");
                ServiceLog.Write($"updating to {rel.Version}");
                Process.Start(new ProcessStartInfo("msiexec.exe", $"/i \"{copy}\" /qn /norestart") { UseShellExecute = false });
                RequestStop?.Invoke("update");
                return Response.With(null);
            }

            case Ops.RequestFree:
            {
                var u = User(c.Sid);
                var key = Machine.LoadKey(paths);
                if (key.Length == 0) return Response.With(new { approved = false, judged = false, reply = "No API key is installed." });
                try
                {
                    var all = u.AllFreeTimes();
                    var (f, reply) = await Prompts.RequestFreeTimeAsync(u.Ai, key, r.Str("text", 1000) ?? "", config,
                        u.FreeTimes(Now), Rules.FreeTimesLeft(all, u.Ledger(), Now), Now);
                    var text = r.Str("text", 1000);
                    if (f == null) { u.Log($"free time refused  asked: \"{text}\"  reply: {reply}"); return Response.With(new { approved = false, judged = true, reply }); }
                    u.SaveFreeTimes(u.FreeTimes(Now).Append(f), Now);
                    u.Log($"FREE TIME BOOKED {Schedule.DescribeFreeTime(f, config.TimeZone)} ({f.Reason})  asked: \"{text}\"");
                    return Response.With(new { approved = true, judged = true, reply = $"{f.Reason}: {Schedule.DescribeFreeTime(f, config.TimeZone)}. {reply}" });
                }
                catch (AiException e) { return Response.With(new { approved = false, judged = false, reply = AiFailText(e, key) }); }
            }
            case Ops.PlaceFree:
            {
                // Timeline edits while settings are open: booked straight away, limits still apply.
                var screen = ScreenUser(c);
                if (screen != c.Sid) return Response.Fail("Only for your own account.");
                if (!Rules.CanChange(config, c.Sid, Now, BailUntil(c.Sid))) return Response.Fail("Settings are locked: ask for free time on Time off instead.");
                if (config.Negotiation == Negotiation.Off) return Response.Fail("Negotiating is off.");
                var u = User(c.Sid);
                var want = (r.Args?["list"] is JsonNode n ? Json.Deserialize<List<FreeTime>>(n.ToJsonString()) : null) ?? new();
                var started = u.FreeTimes(Now).Where(f => f.Start <= Now).ToList();
                var fresh = want.Where(f => f.Start > Now && f.Start < Now.AddDays(Limits.FreeTimeMaxDaysAhead + 1)).Take(10);
                var keep = Rules.AllowedFreeTimes(started.Concat(fresh).Distinct(), u.Ledger());
                u.SaveFreeTimes(keep, Now);
                return Response.With(u.FreeTimes(Now));
            }
            case Ops.RequestVeto:
            {
                if (!c.ElevatedAdmin) return Response.Fail("Lifting a sleep block needs an administrator's password.");
                var (ok, reply, judged) = await Veto(ScreenUser(c), r.Str("text", 1000) ?? "", current: false);
                return Response.With(new { approved = ok, judged, reply });
            }
            case Ops.SetCategory:
            {
                if (!Rules.CanChange(config, c.Sid, Now, BailUntil(c.Sid))) return Response.Fail("Settings are locked.");
                var u = User(c.Sid);
                var all = u.LoadCategories();
                var k = r.Str("key", 300) ?? "";
                var cat = r.Str("category") ?? "";
                if (!all.TryGetValue(k, out var entry)) return Response.Fail("Not on the list.");
                if (cat.Length == 0) all.Remove(k);
                else
                {
                    entry.Category = cat switch { "productive" => Category.Productive, "unproductive" => Category.Unproductive, _ => Category.Either };
                    entry.Saved = Now;
                }
                u.SaveCategories(all);
                return Response.With(null);
            }
            case Ops.CollectLogs:
            {
                var zip = Path.Combine(paths.UserDir(c.Sid), "windows-shutter-logs.zip");
                File.Delete(zip);
                using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
                {
                    foreach (var f in new[] { paths.ServiceLog, paths.Tamper, paths.VetoLog, paths.Config, paths.SmartLog(c.Sid), paths.SmartState(c.Sid) })
                        if (File.Exists(f)) z.CreateEntryFromFile(f, Path.GetFileName(f));
                    var info = z.CreateEntry("about.txt");
                    using var w = new StreamWriter(info.Open());
                    w.WriteLine($"{Brand.Name} {Updates.ThisVersion} ({(TestInstall ? "test" : "release")}), {RuntimeInformation.OSDescription}, {config.Mode} mode, {Now:o}");
                }
                return Response.With(zip);
            }
        }
        return Response.Fail("Unknown request.");
    }

    BlockStatusReply BlockStatus(SessionState st)
    {
        var u = User(st.Sid);
        var vetoes = LiveVetoes(st.Sid, u.Engine);
        var b = BailUntil(st.Sid) != null ? null : Schedule.Active(config, Now, vetoes);
        ActiveBlock? cd = u.Engine.CooldownUntil is { } until ? new ActiveBlock((int)Math.Ceiling((until - Now).TotalSeconds), (int)Limits.CooldownLength.TotalSeconds) : null;
        var active = b ?? (BailUntil(st.Sid) == null ? cd : null);
        var tz = config.TimeZone;
        var key = Machine.LoadKey(paths);
        var reply = new BlockStatusReply
        {
            Block = active != null,
            Cooldown = b == null && cd != null,
            Left = active?.Left ?? 0,
            Total = active?.Total ?? 1,
            UnlockAt = active is { } a ? Schedule.Hhmm(Now.AddSeconds(a.Left), tz) : "",
            Clock = TimeZoneInfo.ConvertTime(Now, tz).ToString("HH:mm  ·  dddd d MMMM", System.Globalization.CultureInfo.GetCultureInfo("en-GB")),
            VetoOffered = b != null && key.Length > 0 && config.Negotiation != Negotiation.Off && Rules.VetoesLeft(AllVetoes(st.Sid), Now).Left > 0,
            VetoReply = st.VetoReply,
            VetoBusy = st.VetoBusy,
            TestBuild = TestInstall,
            AllowTaskManager = !config.BlockTaskManager,
        };
        // Soft mode: say plainly what was forced open recently.
        if (config.Mode == ProtectionMode.Soft)
            reply.TamperNotes = tamper.Verify().Entries.Where(e => Now - e.At < TimeSpan.FromDays(2) && e.Kind is not TamperKinds.ZoneChanged)
                .TakeLast(3).Select(e => TamperKinds.Describe(e, tz)).ToList();
        return reply;
    }

    /// Judged is false when the AI never answered, so the typed text can be given back.
    async Task<(bool Ok, string Reply, bool Judged)> Veto(string sid, string text, bool current)
    {
        var u = User(sid);
        var key = Machine.LoadKey(paths);
        if (key.Length == 0) return (false, "No API key is installed.", false);
        var today = Schedule.DayString(Now, config.TimeZone);
        var asked = (File.Exists(paths.VetoLog) ? File.ReadAllLines(paths.VetoLog) : Array.Empty<string>())
            .Count(l => l.Contains($" {sid} ") && l.Contains("asked:") && l.Contains($"day={today}"));
        if (asked >= Limits.VetoRequestsPerDay) return (false, "That's 3 veto requests today. Try again tomorrow.", false);
        void Audit(string line) => TextLog.Append(paths.VetoLog, $"{sid} day={today} {line}");
        try
        {
            var past = AllVetoes(sid);
            var (v, reply) = await Prompts.RequestVetoAsync(u.Ai, key, text, config, past, Now, current);
            if (v == null) { Audit($"veto refused{(current ? " (from block screen)" : "")}  asked: \"{text}\"  reply: {reply}"); return (false, reply, true); }
            Json.Write(paths.Vetoes(sid), past.Append(v).ToList(), pretty: true);
            Audit($"VETO GRANTED{(v.Until is { } until ? $" (from block screen, supervised until {Schedule.Hhmm(until, config.TimeZone)}: {v.Scope})" : "")} {Schedule.DescribeVeto(v, config)} ({v.Reason})  asked: \"{text}\"  reply: {reply}");
            return (true, reply.Length > 0 ? reply : v.Until is { } u2 ? $"Lifted until {Schedule.Hhmm(u2, config.TimeZone)} for {v.Scope}." : $"Sleep block lifted for {Schedule.DescribeVeto(v, config)}: {v.Reason}.", true);
        }
        catch (AiException e) { return (false, AiFailText(e, key), false); }
    }

    static string AiFailText(AiException e, string key) => e.Kind switch
    {
        AiErrorKind.NoKey => "No API key is installed.",
        AiErrorKind.Rejected => $"{Keys.AiName(key)} rejected the API key: {e.Message}",
        AiErrorKind.Billing => $"Out of {Keys.AiName(key)} API credit (or over your spend limit). Top up at {Keys.Console(key)}.",
        AiErrorKind.Lapsed => "Your subscription isn't active.",
        AiErrorKind.Capped => "Today's subscription checks are used up. Try again after midnight UTC.",
        _ => $"Couldn't reach {Keys.AiName(key)}. Try again in a minute.",
    };

    StatusReply Status(Caller c)
    {
        var sid = c.Sid;
        var u = User(sid);
        var tz = config.TimeZone;
        var installed = File.Exists(paths.Config);
        var key = Machine.LoadKey(paths);
        var bail = BailUntil(sid);
        var locked = installed && !Rules.CanChange(config, sid, Now, bail);
        var all = u.AllFreeTimes();
        var vetoes = AllVetoes(sid);
        var upcoming = Schedule.Upcoming(config, Limits.VetoMaxDaysAhead, Now);
        var vq = Rules.VetoesLeft(vetoes, Now);
        var week = u.UsageSummary(7); var month = u.UsageSummary(30);
        var (entries, problem) = tamper.Verify();
        var exempt = config.Exempt.Contains(sid);
        var block = Schedule.Active(config, Now, LiveVetoes(sid, u.Engine));
        var sub = SubscriptionOptions.Load(paths);
        string status;
        if (!installed) status = "Not active";
        else if (exempt) status = "Active · you're exempt";
        else if (block is { } b) status = bail is { } p ? $"Paused by bail · {Math.Max(1, (int)(p - Now).TotalMinutes)} min" : $"Blocking · {Schedule.FormatDuration(b.Left)} left";
        else status = locked ? $"Locked · opens {config.ChangeWindow!.StartText}" : bail is { } bu ? $"Unlocked by bail · {Math.Max(1, (int)(bu - Now).TotalMinutes)} min" : "Active · free now";
        return new StatusReply
        {
            Installed = installed,
            Version = Updates.ThisVersion,
            ConfigText = configText,
            HasKey = key.Length > 0,
            KeyKind = Keys.Kind(key),
            TestInstall = TestInstall,
            Locked = locked,
            LockedOpens = config.ChangeWindow?.StartText ?? "",
            LockedWindow = config.ChangeWindow is { } w ? $"{w.Spoken} ({Schedule.DescribeZone(config)})" : "",
            BailUntil = bail,
            Exempt = exempt,
            BlockingNow = block != null && bail == null && !exempt,
            Status = status,
            FreeTimes = u.FreeTimes(Now),
            FreeRemaining = Rules.FreeTimesLeft(all, u.Ledger(), Now).Left,
            Vetoes = vetoes.Where(v => upcoming.Any(o => o.Night == v.Night && o.Range.Start == v.Start)).Select(v => $"{Schedule.DescribeVeto(v, config)}  ·  {v.Reason}").ToList(),
            VetoesRemaining = vq.Left,
            VetoNote = vq.Left == 0 ? $"All {Limits.VetoMaxPerWindow} used. The next frees up on {(vq.NextFree is { } nf ? TimeZoneInfo.ConvertTime(nf, tz).ToString("d MMMM", System.Globalization.CultureInfo.GetCultureInfo("en-GB")) : "?")}." : "",
            Categories = u.LoadCategories().Values.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            SpendText = month.Calls == 0 ? "" : $"So far: {Rules.Dollars(week.Cost)} this week, {Rules.Dollars(month.Cost)} in 30 days.",
            Tamper = entries.TakeLast(20).Select(e => TamperKinds.Describe(e, tz)).Reverse().ToList(),
            TamperProblem = problem,
            SmartLogPath = paths.SmartLog(sid),
            SubscriptionEnabled = sub.Enabled,
            Subscription = sub.Enabled ? sub : null,
            Latest = latest,
            UserSid = sid,
            CallerIsAdmin = c.ElevatedAdmin,
            AccountIsAdmin = SafeIsAdmin(sid),
            Mode = config.Mode.ToString().ToLowerInvariant(),
        };
    }

    static bool SafeIsAdmin(string sid)
    {
        try { return Native.LocalAdmins().Any(a => string.Equals(a.Sid, sid, StringComparison.OrdinalIgnoreCase)); } catch { return false; }
    }

    /// Authorised uninstall: put Windows back, then remove the MSI as SYSTEM.
    void Uninstall()
    {
        try
        {
            foreach (var st in sessions.Values)
            {
                Machine.SetBlockPolicies(st.Sid, false, false);
                try { st.Blocker?.Kill(); st.Monitor?.Kill(); } catch { }
            }
            Machine.SetFastUserSwitching(false);
            Machine.SetHosts(paths, Array.Empty<string>(), false);
            Machine.UnlockTimeZone();
            Machine.UnregisterSafeBoot();
            Machine.RemoveBrowserPolicies();
            Machine.DeleteAnchor();
            var code = ProductCode();
            Shutdown("uninstall");
            if (code != null) Process.Start(new ProcessStartInfo("msiexec.exe", $"/x {code} /qn /norestart") { UseShellExecute = false });
            // ProgramData goes too, as on the Mac. (An update keeps it: bail and state survive.)
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c timeout /t 20 /nobreak >nul & rmdir /s /q \"{paths.Root}\"") { UseShellExecute = false, CreateNoWindow = true });
        }
        catch (Exception e) { ServiceLog.Write($"uninstall: {e}"); }
        RequestStop?.Invoke("uninstall");
    }

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    static extern uint MsiEnumRelatedProducts(string upgradeCode, int reserved, int index, StringBuilder productCode);

    static string? ProductCode()
    {
        var sb = new StringBuilder(39);
        return MsiEnumRelatedProducts(UpgradeCode, 0, 0, sb) == 0 ? sb.ToString() : null;
    }
}
