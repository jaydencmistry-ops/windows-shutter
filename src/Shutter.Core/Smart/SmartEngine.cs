// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Smart block's rules, ported from SmartMonitor in Smart.swift, with the UI taken out: the service
// runs one engine per signed-in user and the monitor process in that user's session only shows
// what the engine says (warning panel, notices) and reports what's on screen when asked.
// Nothing here can end a hard block.

using Shutter.Core.Ai;

namespace Shutter.Core.Smart;

public sealed class SmartState
{
    public DateTimeOffset? CooldownUntil { get; set; }
    public DateTimeOffset? WarningDeadline { get; set; }
    public string WarningReason { get; set; } = "";
    public bool WarningAsks { get; set; }
    public Allowance? Allowance { get; set; }
    public string AppealsDay { get; set; } = "";
    public int AppealsUsed { get; set; }
    public DateTimeOffset? BillingSince { get; set; }
    public string? KeyNoticeDay { get; set; }
    public string? LapsedNoticeDay { get; set; }
    public DateTimeOffset? LastCostReport { get; set; }
    public List<DateTimeOffset>? OffTask { get; set; }
    public double? WarningLeft { get; set; }
    public DateTimeOffset? WarningPausedAt { get; set; }
    public FollowUp? FollowUp { get; set; }
    public DateTimeOffset? SocialUntil { get; set; }
    public List<string>? RevokedLifts { get; set; }

    public TimeSpan? PausedWarning(DateTimeOffset now)
    {
        if (WarningLeft is not { } left || WarningPausedAt is not { } at || now - at >= Limits.WarningMemory) return null;
        var l = TimeSpan.FromSeconds(left);
        return l > Limits.MinResumed ? l : Limits.MinResumed;
    }

    public void ForgetStrikes() { OffTask = new(); WarningLeft = null; WarningPausedAt = null; }
}

public sealed record Notice(string Title, string Body, string Action = "", string Url = "");

/// What the monitor draws this second.
public sealed record PanelSnapshot(bool Visible, int Generation, bool Asks, string Reason, int LeftSeconds, int AppealsLeft,
    bool FollowUp, bool ExplainOff, string? LiftScope, string Reply, bool Busy, bool Judged = true);

public interface ISmartHost
{
    string Key { get; }
    Task<ClassifyResult> ClassifyAsync(Activity a, string goals, Allowance? allowance, string? supervised);
    Task<AppealResult> JudgeAsync(Activity a, string flagged, string explanation, string goals, Negotiation n, FollowUp? earlier);
    Task<bool> InternetWorksAsync();
    Dictionary<string, SavedCategory> LoadCategories();
    void SaveCategories(Dictionary<string, SavedCategory> all);
    (double Cost, int Calls, Dictionary<string, int> ByPurpose) UsageSummary(int days);
    void SaveState(SmartState s);
    void Log(string line);
}

public sealed class SmartEngine
{
    readonly ISmartHost host;
    readonly Func<DateTimeOffset> now;
    readonly Random rng;
    public SmartState State { get; }
    DateTimeOffset lastCheck = DateTimeOffset.MinValue;
    double nextGap;
    bool checking, appealing;
    // Final check (W21): when the countdown hits 0, one more look at the screen before the lock.
    DateTimeOffset? finalSince;  // when the countdown reached 0
    bool finalAsked;             // the service has been asked for what's on screen
    bool finalMode;              // a CheckAsync running as the final check
    bool lockWithoutCheck;       // "no real effort" appeal: lock at 0 without a final check
    public bool FinalChecking => finalSince != null;
    readonly Dictionary<string, (Verdict V, string R, DateTimeOffset At)> cache = new();
    public Activity? LastActivity { get; private set; }
    Negotiation negotiation;
    HardVeto? supervised;
    List<string> socialSites = new();
    TimeZoneInfo tz = TimeZoneInfo.Utc;
    readonly Queue<Notice> notices = new();

    // Panel state
    bool panelVisible;
    int generation;
    string reply = "";
    bool judged = true; // false: the AI never answered the last explanation, so the panel gives the text back
    public bool CheckDue { get; private set; }

    public SmartEngine(ISmartHost host, SmartState? saved, Func<DateTimeOffset>? clock = null, Random? random = null, bool stateFolderExisted = false)
    {
        this.host = host;
        now = clock ?? (() => DateTimeOffset.UtcNow);
        rng = random ?? new Random();
        nextGap = Gap();
        State = saved ?? new SmartState();
        // Weak point W7: say so when state vanished, so it can't be reset silently.
        if (saved == null && stateFolderExisted) host.Log("STATE RESET: smart-state.json was missing or unreadable");
    }

    double Gap() => Limits.CheckGapSeconds.Min + rng.NextDouble() * (Limits.CheckGapSeconds.Max - Limits.CheckGapSeconds.Min);
    string Today => Schedule.DayString(now(), tz);
    public int AppealsLeft => State.AppealsDay == Today ? Math.Max(Limits.AppealsPerDay - State.AppealsUsed, 0) : Limits.AppealsPerDay;
    public DateTimeOffset? CooldownUntil => State.CooldownUntil is { } u && u > now() ? u : null;
    public DateTimeOffset? SocialUntil => State.SocialUntil is { } u && u > now() ? u : null;
    public HardVeto? Supervised => supervised;
    public bool ExplainOff => negotiation == Negotiation.Off || supervised != null;

    void Save() => host.SaveState(State);
    public Notice? NextNotice() => notices.Count > 0 ? notices.Dequeue() : null;
    public void Notify(Notice n) => notices.Enqueue(n);

    readonly HashSet<string> alwaysFineSeen = new(StringComparer.OrdinalIgnoreCase);
    string alwaysFineDay = "";

    public PanelSnapshot Panel()
    {
        var left = State.WarningDeadline is { } d ? (int)Math.Ceiling((d - now()).TotalSeconds) : 0;
        return new PanelSnapshot(panelVisible && State.WarningDeadline != null, generation, State.WarningAsks, State.WarningReason,
            Math.Max(left, 0), AppealsLeft, State.FollowUp != null, ExplainOff, supervised?.Scope, reply, appealing || finalSince != null, judged);
    }

    void ShowPanel() { if (!panelVisible) { panelVisible = true; generation++; } }
    void HidePanel() { panelVisible = false; reply = ""; }

    public void ClearAll()
    {
        State.CooldownUntil = null;
        State.WarningDeadline = null;
        State.ForgetStrikes();
        HidePanel();
        Save();
    }

    /// Every second. `watching` = smart hours on and no hard block, cooldown, free time or bail.
    /// `lift`: a supervised lift running now, which is watched whatever the hours.
    public void Tick(bool watching, Config config, HardVeto? lift)
    {
        tz = config.TimeZone;
        socialSites = config.SocialSites;
        if (State.SocialUntil is { } su && su <= now()) { State.SocialUntil = null; Save(); host.Log("social lock ended"); }
        if (lift?.Key != supervised?.Key)
        {
            supervised = lift;
            cache.Clear();
            HidePanel();
            if (lift != null)
            {
                State.WarningDeadline = null;
                State.ForgetStrikes();
                lastCheck = DateTimeOffset.MinValue;
                host.Log($"SUPERVISED LIFT until {(lift.Until is { } u ? Schedule.Hhmm(u, tz) : "?")}: {lift.Scope}");
            }
        }
        var active = watching || supervised != null;
        if (config.Negotiation != negotiation) { negotiation = config.Negotiation; if (panelVisible) { HidePanel(); ShowPanel(); } }
        if (State.Allowance is { } al && al.Until <= now())
        {
            State.Allowance = null;
            cache.Clear();
            host.Log($"exception ended: {al.Scope}");
            Save();
        }
        CheckDue = false;
        if (!active)
        {
            // Memory is kept here: free time, bail or a hard block can't be used to reset it.
            if (State.WarningDeadline != null && CooldownUntil == null) { PauseWarning(); Save(); }
            HidePanel();
            return;
        }
        if (State.WarningDeadline is not { } deadline || deadline > now()) { finalSince = null; finalAsked = false; }
        if (State.WarningDeadline is { } dl)
        {
            if (dl <= now())
            {
                if (supervised != null) { EndLift(); return; }
                if (lockWithoutCheck) { StartCooldown(); return; }
                // W21: one last check before locking. A check already running finishes first.
                finalSince ??= now();
                if (now() - finalSince >= Limits.FinalCheckTimeout)
                {
                    host.Log($"final check got no answer in {(int)Limits.FinalCheckTimeout.TotalSeconds} s: locking");
                    StartCooldown();
                    return;
                }
                if (!finalAsked && !checking && !appealing)
                {
                    finalAsked = true;
                    CheckDue = true;
                    reply = "Time's up. Checking what's on screen before locking…";
                    host.Log("FINAL CHECK: countdown at 0, one last look before locking");
                }
                ShowPanel();
                return;
            }
            ShowPanel();
        }
        if ((now() - lastCheck).TotalSeconds >= nextGap && !checking && !appealing)
        {
            lastCheck = now();
            nextGap = Gap();
            CheckDue = true; // the service asks the monitor what's on screen, then calls CheckAsync
        }
    }

    /// A supervised lift used for something else: the sleep block comes back on the next tick.
    void EndLift()
    {
        if (supervised is not { } l) return;
        host.Log($"LIFT ENDED, not used for \"{l.Scope}\": {State.WarningReason}");
        State.RevokedLifts = (State.RevokedLifts ?? new()).Append(l.Key).TakeLast(20).ToList();
        State.WarningDeadline = null;
        State.ForgetStrikes();
        supervised = null;
        HidePanel();
        Save();
    }

    void StartSocialLock(Activity a, string reason)
    {
        var until = now().AddMinutes(Limits.SocialLockMinutes);
        State.SocialUntil = until;
        State.ForgetStrikes();
        host.Log($"SOCIAL LOCK until {Schedule.Hhmm(until, tz)}: {a.Summary}  {reason}");
        Save();
        notices.Enqueue(new Notice($"Social media is off until {Schedule.Hhmm(until, tz)}", reason));
    }

    void StartCooldown()
    {
        finalSince = null; finalAsked = false; lockWithoutCheck = false;
        host.Log($"COOLDOWN 10 min ({State.WarningReason})");
        State.WarningDeadline = null;
        State.CooldownUntil = now() + Limits.CooldownLength;
        State.FollowUp = null;
        State.ForgetStrikes(); // the lock was the penalty; start clean after it
        HidePanel();
        Save();
    }

    string AiNow => Keys.AiName(host.Key);
    string ConsoleNow => Keys.Console(host.Key);

    /// Called with what's on screen once a check is due. `a` null: nothing in front (desktop).
    public async Task CheckAsync(Activity? a, Config config)
    {
        var final = finalAsked && State.WarningDeadline is { } fd && fd <= now();
        finalMode = final;
        try { await CheckCoreAsync(a, config); }
        finally { finalMode = false; }
        // Final check: anything but "back on task" (off task, unsure, nothing in front, an error,
        // a let-through while offline) locks, exactly as it did before the final check existed.
        if (final && finalAsked && State.WarningDeadline is { } d2 && d2 <= now())
        {
            host.Log($"final check: not back on task ({(a == null ? "nothing in front" : a.Trimmed().Summary)}): locking");
            StartCooldown();
        }
    }

    async Task CheckCoreAsync(Activity? a, Config config)
    {
        if (a == null) return;
        a = a.Trimmed();
        LastActivity = a;
        if (AlwaysFine.Exes.Contains(a.Exe))
        {
            // W4: on the Mac these logged nothing, which read as "smart block isn't working".
            // Now: one line per app per day, never an API call.
            var day = Schedule.DayString(now(), tz);
            if (alwaysFineDay != day) { alwaysFineDay = day; alwaysFineSeen.Clear(); }
            if (alwaysFineSeen.Add(a.Exe)) host.Log($"not checked, always fine: {a.App} ({a.Exe}). Logged once a day.");
            Record(Verdict.Productive, "", a, false);
            return;
        }
        if (!Browsers.IsSupported(a.Exe) && (a.UnsupportedBrowser || Browsers.IsKnownUnsupported(a.Exe)))
        {
            // Decided 14 Dec: any other browser counts as unproductive during smart hours.
            Record(Verdict.Unproductive, Browsers.UnsupportedReason, a, false);
            return;
        }
        if (a.Unreadable)
        {
            Record(Verdict.Unsure, $"{Brand.Name} can't read the address bar in {a.App}. Explain what you're doing, or switch tab and back.", a, false);
            return;
        }
        foreach (var k in cache.Where(kv => now() - kv.Value.At >= TimeSpan.FromMinutes(10)).Select(kv => kv.Key).ToList()) cache.Remove(k);
        if (cache.TryGetValue(a.Key, out var hit)) { Record(hit.V, hit.R, a, false); return; }
        // A saved label settles clear cases with no API call. Under an exception an "unproductive"
        // site is still asked, since the exception may cover it.
        if (supervised == null && SavedCategoryOf(a) is { } s && now() - s.Saved < Limits.CategoryRefresh)
        {
            if (s.Category == Category.Productive) { Record(Verdict.Productive, "", a, false); return; }
            if (s.Category == Category.Unproductive && State.Allowance == null) { Record(Verdict.Unproductive, UnproductiveReason(s), a, false); return; }
        }
        checking = true;
        try
        {
            var r = await host.ClassifyAsync(a, config.Goals, State.Allowance, supervised?.Scope);
            if (State.BillingSince != null) { State.BillingSince = null; host.Log("credit OK again"); Save(); }
            if (r.Category is { } cat && supervised == null) SaveCategory(cat, a);
            cache[a.Key] = (r.Verdict, r.Reason, now());
            Record(r.Verdict, r.Reason, a, true);
        }
        catch (AiException e)
        {
            switch (e.Kind)
            {
                case AiErrorKind.Billing: BillingProblem(e.Message, a); break;
                case AiErrorKind.NoKey: Record(Verdict.Unproductive, "Smart block has no API key. Only the change window can fix that.", a, false); break;
                case AiErrorKind.Rejected:
                    host.Log($"API key rejected: {e.Message}");
                    if (State.KeyNoticeDay != Today)
                    {
                        State.KeyNoticeDay = Today; Save();
                        notices.Enqueue(new Notice($"{AiNow} rejected {Brand.Name}'s API key",
                            $"Smart block counts this as off-task until it's fixed. Check the key at {ConsoleNow}, then paste a new one into {Brand.Name} during the change window. ({e.Message})",
                            "Open Console", $"https://{ConsoleNow}"));
                    }
                    Record(Verdict.Unproductive, $"{AiNow} rejected {Brand.Name}'s API key ({e.Message}).", a, false);
                    break;
                case AiErrorKind.Lapsed or AiErrorKind.Capped:
                    // Weak point W12: a lapsed or capped subscription never unlocks anything.
                    if (State.LapsedNoticeDay != Today)
                    {
                        State.LapsedNoticeDay = Today; Save();
                        notices.Enqueue(e.Kind == AiErrorKind.Lapsed
                            ? new Notice("Your subscription isn't active", "Smart block goes by your saved list until it's renewed. Apps and sites saved as unproductive still count.")
                            : new Notice("Today's smart block checks are used up", "Smart block goes by your saved list until midnight UTC."));
                    }
                    UseSaved(a, e.Kind == AiErrorKind.Lapsed ? "subscription lapsed" : "daily cap");
                    break;
                case AiErrorKind.Unreachable:
                    if (await host.InternetWorksAsync())
                    {
                        var h = Keys.ApiHost(host.Key);
                        host.Log($"TAMPER? internet works but {h} doesn't: {e.Message}");
                        Record(Verdict.Unproductive, $"The internet works but {AiNow} can't be reached. Has {h} been blocked?", a, false);
                    }
                    else UseSaved(a, "offline");
                    break;
                default: UseSaved(a, $"check failed: {e.Kind} {e.Message}"); break;
            }
        }
        finally { checking = false; }
    }

    SavedCategory? SavedCategoryOf(Activity a) =>
        a.CategoryKey is { } k && host.LoadCategories().TryGetValue(k, out var s) ? s : null;

    static string UnproductiveReason(SavedCategory s) => $"{s.Name} is on your saved list as unproductive. If it's for work, explain.";

    void SaveCategory(Category c, Activity a)
    {
        if (a.CategoryKey is not { } key) return;
        var all = host.LoadCategories();
        var old = all.TryGetValue(key, out var o) ? o.Category : (Category?)null;
        all[key] = new SavedCategory { Key = key, Name = a.CategoryName, Category = c, Saved = now() };
        host.SaveCategories(all);
        if (old != c) host.Log($"SAVED {a.CategoryName} as {c.ToString().ToLowerInvariant()}{(old is { } x ? $" (was {x.ToString().ToLowerInvariant()})" : "")}");
    }

    /// The AI can't be asked: go by the saved list. Big time sinks still count when unknown, so
    /// cutting the internet, the credit or the subscription doesn't free them.
    void UseSaved(Activity a, string why)
    {
        var s = SavedCategoryOf(a);
        if (s?.Category == Category.Productive) Record(Verdict.Productive, "", a, false);
        else if (s is { Category: Category.Unproductive }) Record(Verdict.Unproductive, UnproductiveReason(s), a, false);
        else if (Rules.IsTimeSink(a.Url)) Record(Verdict.Unproductive, $"{a.CategoryName} counts as off task while {AiNow} can't check it.", a, false);
        else host.Log($"let through ({why}, {(s != null ? $"saved as {s.Category.ToString().ToLowerInvariant()}" : "not on the saved list")}): {a.Summary}");
    }

    void Record(Verdict v, string reason, Activity a, bool apiCall)
    {
        var t = now();
        if (finalMode && v != Verdict.Productive)
        {
            // The final check only decides lock or pause: no strikes, social lock or new warning.
            host.Log($"FINAL CHECK {v.ToString().ToUpperInvariant()}  {a.Summary}  {reason}");
            return;
        }
        if (finalMode) host.Log($"FINAL CHECK PRODUCTIVE  {a.Summary}  {reason}");
        switch (v)
        {
            case Verdict.Productive:
                if (apiCall) host.Log($"PRODUCTIVE  {a.Summary}  {reason}");
                if (State.WarningDeadline != null)
                {
                    PauseWarning();
                    host.Log($"warning paused: back on track, {Schedule.FormatDuration((int)(State.WarningLeft ?? 0))} left if off task again within 30 min");
                    HidePanel();
                    Save();
                }
                break;
            case Verdict.Unsure when negotiation == Negotiation.Off || supervised != null:
                Record(Verdict.Unproductive, reason, a, false); // nobody to explain to: counts as a strike
                break;
            case Verdict.Unsure:
                host.Log($"UNSURE  {a.Summary}  {reason}");
                if (State.WarningDeadline == null) Warn(reason, asks: true);
                break;
            case Verdict.Unproductive when supervised != null:
                host.Log($"UNPRODUCTIVE (supervised lift)  {a.Summary}  {reason}");
                // Under a supervised lift there are no strikes: one minute to get back to the task.
                if (State.WarningDeadline == null) Warn(reason, asks: false, length: TimeSpan.FromMinutes(1));
                else State.WarningReason = reason;
                Save();
                break;
            case Verdict.Unproductive when socialSites.Count > 0 && Rules.IsSocial(a.Url, socialSites):
                host.Log($"UNPRODUCTIVE  {a.Summary}  {reason}");
                StartSocialLock(a, reason);
                break;
            case Verdict.Unproductive:
                State.OffTask = (State.OffTask ?? new()).Append(t).Where(x => t - x < Limits.StrikeWindow).ToList();
                var n = State.OffTask.Count;
                // Weak point W3: always say where the strike count stands, so "no popup" is never a mystery.
                string why;
                if (State.WarningDeadline != null) { State.WarningReason = reason; why = "warning already showing"; }
                else if (State.PausedWarning(t) != null) { Warn(reason, asks: false); why = "paused warning resumed"; }
                else if (n >= Limits.StrikesToWarn) { Warn(reason, asks: false); why = $"strike {n} of {Limits.StrikesToWarn}: warning"; }
                else if (Rules.IsTimeSink(a.Url)) { Warn(reason, asks: false); why = "known time sink: warning on first strike"; }
                else why = $"strike {n} of {Limits.StrikesToWarn} in 10 min, no warning yet";
                host.Log($"UNPRODUCTIVE  {a.Summary}  {reason}  [{why}]");
                Save();
                break;
        }
    }

    void PauseWarning()
    {
        if (State.WarningDeadline is not { } d) return;
        State.WarningLeft = Math.Max((d - now()).TotalSeconds, 0);
        State.WarningPausedAt = now();
        State.WarningDeadline = null;
    }

    void Warn(string reason, bool asks, TimeSpan? length = null)
    {
        var resumed = supervised == null ? State.PausedWarning(now()) : null;
        host.Log($"WARNING ({(asks ? "asked to explain" : "unproductive")}{(resumed is { } r ? $", resumed with {Schedule.FormatDuration((int)r.TotalSeconds)} left" : "")}): {reason}");
        State.WarningDeadline = now() + (resumed ?? length ?? Limits.WarningLength);
        State.FollowUp = null;
        State.WarningLeft = null;
        State.WarningPausedAt = null;
        State.WarningReason = reason;
        State.WarningAsks = asks;
        Save();
        HidePanel();
        ShowPanel(); // fresh panel with the new text
    }

    /// An explanation typed into the warning panel.
    public async Task AppealAsync(string text, Config config)
    {
        var explanation = text.Trim();
        var earlier = State.FollowUp;
        if (explanation.Length == 0 || (AppealsLeft == 0 && earlier == null) || appealing || negotiation == Negotiation.Off || supervised != null) return;
        if (finalSince != null) return; // time's up: the final check decides now
        explanation = AiText.Tidy(explanation);
        if (LastActivity is not { } a) return;
        appealing = true;
        judged = true;
        reply = "";
        try
        {
            var r = await host.JudgeAsync(a, State.WarningReason, explanation, config.Goals, config.Negotiation, earlier);
            if (earlier == null)
            {
                if (State.AppealsDay != Today) { State.AppealsDay = Today; State.AppealsUsed = 0; }
                State.AppealsUsed++;
            }
            State.FollowUp = r.FollowUp ? new FollowUp { Explanation = explanation, Reply = r.Reply } : null;
            host.Log($"APPEAL{(earlier == null ? "" : " FOLLOW-UP")} {(r.Approved ? $"APPROVED {r.Minutes} min" : r.LockNow ? "LOCKED NOW (no real effort)" : r.FollowUp ? "ASKED FOR MORE" : "REFUSED")}  on: {a.Summary}  said: \"{explanation}\"  reply: {r.Reply}");
            if (r.Approved)
            {
                // An approved explanation ends this warning for good: strikes and the paused time
                // left are wiped, so the next warning (if any) starts a fresh 5:00.
                State.Allowance = new Allowance { Scope = r.Scope, Until = now().AddMinutes(r.Minutes) };
                State.WarningDeadline = null;
                State.ForgetStrikes();
                cache.Clear();
                lastCheck = now(); // next check against the new exception
                HidePanel();
            }
            else if (r.LockNow && State.WarningDeadline != null)
            {
                reply = r.Reply;
                State.WarningReason = "No real explanation given";
                State.WarningDeadline = now().AddSeconds(3);
                lockWithoutCheck = true;
            }
            else reply = r.Reply;
            Save();
        }
        catch (AiException e) when (e.Kind == AiErrorKind.Billing)
        {
            judged = false;
            reply = $"Out of {AiNow} API credit, so explanations can't be checked. Top up at {ConsoleNow}. That didn't count.";
        }
        catch (Exception e)
        {
            host.Log($"appeal failed: {e.Message}");
            judged = false;
            reply = $"Couldn't reach {AiNow}, so that didn't count. Try again.";
        }
        finally { appealing = false; }
    }

    void BillingProblem(string msg, Activity a)
    {
        if (State.BillingSince == null)
        {
            State.BillingSince = now();
            Save();
            host.Log($"OUT OF CREDIT / SPEND LIMIT: {msg}");
            notices.Enqueue(new Notice($"{AiNow} API credit has run out",
                $"Or you've hit the spend limit set in the Console. Until you top up at {ConsoleNow}, smart block goes by your saved list: apps and sites saved as unproductive still count, and explanations can't be checked.",
                "Open Console", $"https://{ConsoleNow}"));
        }
        UseSaved(a, "out of credit");
    }

    /// Weekly estimated spend, if on. Called about once a minute while nothing is blocking.
    public void MaybeCostReport(Config config, bool hasKey)
    {
        if (!config.CostReport || !hasKey) return;
        if (State.LastCostReport is not { } last) { State.LastCostReport = now(); Save(); return; }
        if (now() - last < TimeSpan.FromDays(7)) return;
        State.LastCostReport = now();
        Save();
        var u = host.UsageSummary(7);
        int N(string k) => u.ByPurpose.TryGetValue(k, out var x) ? x : 0;
        host.Log($"weekly spend summary: {Rules.Dollars(u.Cost)} over {u.Calls} calls");
        notices.Enqueue(new Notice($"This week's {AiNow} spend: about {Rules.Dollars(u.Cost)}",
            $"{N("check")} checks, {N("appeal")} explanations, {N("free")} free time requests, {N("veto")} veto requests. Estimated from token counts; your real balance is at {ConsoleNow}.",
            "Open Console", $"https://{ConsoleNow}"));
    }
}
