// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// One signed-in user's smart block: their engine, files and AI calls, all held by the service.

using Shutter.Core;
using Shutter.Core.Ai;
using Shutter.Core.Smart;

namespace Shutter.Service;

sealed class UserContext : ISmartHost
{
    readonly Paths paths;
    readonly AiClient ai;
    public AiClient Ai => ai;
    public string Sid { get; }
    public SmartEngine Engine { get; }

    public UserContext(Paths paths, string? deviceId, string sid)
    {
        this.paths = paths;
        // One client per user, so each call's cost lands in that user's own spend ledger.
        ai = new AiClient { DeviceId = deviceId };
        ai.OnUsage = (model, purpose, i, o) => RecordUsage(model, purpose, i, o, root: false);
        Sid = sid;
        var existed = Directory.Exists(paths.UserDir(sid));
        Machine.SecureUserDir(paths, sid);
        Engine = new SmartEngine(this, Json.Read<SmartState>(paths.SmartState(sid)), stateFolderExisted: existed);
    }

    public string Key => Machine.LoadKey(paths);

    public Task<ClassifyResult> ClassifyAsync(Activity a, string goals, Allowance? al, string? supervised) =>
        Prompts.ClassifyAsync(ai, Key, a, goals, al, supervised, Schedule.Load(paths.Config).TimeZone);

    public Task<AppealResult> JudgeAsync(Activity a, string flagged, string explanation, string goals, Negotiation n, FollowUp? earlier) =>
        Prompts.JudgeAppealAsync(ai, Key, a, flagged, explanation, goals, n, earlier);

    public Task<bool> InternetWorksAsync() => ai.InternetWorksAsync();

    public Dictionary<string, SavedCategory> LoadCategories() =>
        (Json.Read<List<SavedCategory>>(paths.Categories(Sid)) ?? new())
            .GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.Saved).First());

    public void SaveCategories(Dictionary<string, SavedCategory> all) =>
        Json.Write(paths.Categories(Sid), all.Values.OrderBy(c => c.Key, StringComparer.Ordinal).ToList(), pretty: true);

    public (double Cost, int Calls, Dictionary<string, int> ByPurpose) UsageSummary(int days)
    {
        var cutoff = Schedule.DayString(DateTimeOffset.Now.AddDays(-(days - 1)), TimeZoneInfo.Local);
        var all = (Json.Read<List<UsageDay>>(paths.Usage(Sid)) ?? new()).Concat(Json.Read<List<UsageDay>>(paths.RootUsage) ?? new());
        double cost = 0; var calls = 0; var by = new Dictionary<string, int>();
        foreach (var u in all.Where(u => string.CompareOrdinal(u.Day, cutoff) >= 0))
        {
            cost += u.Cost; calls += u.Calls; by[u.Purpose] = by.GetValueOrDefault(u.Purpose) + u.Calls;
        }
        return (cost, calls, by);
    }

    public void RecordUsage(string model, string purpose, long input, long output, bool root)
    {
        var path = root ? paths.RootUsage : paths.Usage(Sid);
        var today = Schedule.DayString(DateTimeOffset.Now, TimeZoneInfo.Local);
        var cutoff = Schedule.DayString(DateTimeOffset.Now.AddDays(-60), TimeZoneInfo.Local);
        var list = (Json.Read<List<UsageDay>>(path) ?? new()).Where(u => string.CompareOrdinal(u.Day, cutoff) >= 0).ToList();
        var row = list.FirstOrDefault(u => u.Day == today && u.Purpose == purpose);
        if (row == null) list.Add(row = new UsageDay { Day = today, Purpose = purpose });
        row.Calls++;
        row.Cost += Rules.Cost(model, input, output);
        Json.Write(path, list);
    }

    public void SaveState(SmartState s) => Json.Write(paths.SmartState(Sid), s);
    public void Log(string line) => TextLog.Append(paths.SmartLog(Sid), line);

    // Free times live here too, written only by the service.
    public List<FreeTime> AllFreeTimes() =>
        Rules.AllowedFreeTimes(Json.Read<List<FreeTime>>(paths.FreeTimes(Sid)) ?? new(), Ledger());

    public List<FreeTime> Ledger() => Json.Read<List<FreeTime>>(paths.FreeLedger(Sid)) ?? new();

    /// Free times that have started go in the ledger (the Mac watchdog's --sync step).
    public void SyncLedger(DateTimeOffset now)
    {
        var ledger = Ledger();
        var started = AllFreeTimes().Where(f => f.Start <= now && !ledger.Contains(f)).ToList();
        var kept = ledger.Where(f => now - f.Start < TimeSpan.FromDays(Limits.FreeTimeWindowDays)).ToList();
        if (started.Count > 0 || kept.Count != ledger.Count) Json.Write(paths.FreeLedger(Sid), kept.Concat(started).ToList());
    }

    public List<FreeTime> FreeTimes(DateTimeOffset now) => AllFreeTimes().Where(f => f.End > now).ToList();

    public void SaveFreeTimes(IEnumerable<FreeTime> upcoming, DateTimeOffset now)
    {
        var window = TimeSpan.FromDays(Limits.FreeTimeWindowDays);
        var used = AllFreeTimes().Where(f => f.End <= now && now - f.Start < window);
        Json.Write(paths.FreeTimes(Sid), used.Concat(upcoming.Where(f => f.End > now)).OrderBy(f => f.Start).ToList());
    }
}
