// Copyright (c) 2026 Jayden Mistry. All rights reserved.
// Smart block rules against a fake AI and a fake clock. No network.

using Shutter.Core;
using Shutter.Core.Ai;
using Shutter.Core.Smart;
using Xunit;

namespace Shutter.Core.Tests;

sealed class FakeHost : ISmartHost
{
    public string Key { get; set; } = "sk-ant-test";
    public Func<Activity, ClassifyResult> Classify = _ => new(Verdict.Productive, "", Category.Either);
    public Func<AppealResult> Judge = () => new(true, 30, "maths", "OK");
    public AiErrorKind? Fail;
    public bool Internet = true;
    public Dictionary<string, SavedCategory> Cats = new();
    public List<string> Lines = new();
    public int Calls;
    public Task<ClassifyResult> ClassifyAsync(Activity a, string goals, Allowance? al, string? sv)
    {
        Calls++;
        if (Fail is { } f) throw new AiException(f, "x");
        return Task.FromResult(Classify(a));
    }
    public Task<AppealResult> JudgeAsync(Activity a, string flagged, string ex, string goals, Negotiation n, FollowUp? e) => Task.FromResult(Judge());
    public Task<bool> InternetWorksAsync() => Task.FromResult(Internet);
    public Dictionary<string, SavedCategory> LoadCategories() => new(Cats);
    public void SaveCategories(Dictionary<string, SavedCategory> all) => Cats = new(all);
    public (double, int, Dictionary<string, int>) UsageSummary(int days) => (0.12, 10, new() { ["check"] = 10 });
    public void SaveState(SmartState s) { }
    public void Log(string line) => Lines.Add(line);
}

public class SmartEngineTests
{
    DateTimeOffset t = DateTimeOffset.Parse("2026-12-07T15:00:00Z");
    readonly Config config = new() { PinnedTimeZone = Schedule.FixedZone(0), SmartRanges = { new BlockRange(14 * 60, 22 * 60) } };
    static readonly Activity Reddit = new() { App = "Google Chrome", Exe = "chrome.exe", Title = "r/all", Url = "https://www.reddit.com/r/all" };
    static readonly Activity Game = new() { App = "Steam", Exe = "steam.exe", Title = "Library" };
    static readonly Activity Firefox = new() { App = "Firefox", Exe = "firefox.exe", Title = "anything" };
    static readonly Activity Code = new() { App = "VS Code", Exe = "Code.exe", Title = "main.cs" };

    SmartEngine Make(FakeHost h) => new(h, null, () => t, new Random(1));

    /// Runs ticks until a check is due, then the check.
    async Task Check(SmartEngine e, Activity a)
    {
        for (var i = 0; i < 200 && !e.CheckDue; i++) { t = t.AddSeconds(1); e.Tick(true, config, null); }
        Assert.True(e.CheckDue);
        await e.CheckAsync(a, config);
    }

    [Fact] public async Task TwoStrikesWarn()
    {
        var h = new FakeHost { Classify = _ => new(Verdict.Unproductive, "A game", Category.Unproductive) };
        var e = Make(h);
        await Check(e, Game);
        Assert.Null(e.State.WarningDeadline);
        Assert.Contains(h.Lines, l => l.Contains("strike 1 of 2 in 10 min, no warning yet")); // W3: logged plainly
        await Check(e, Game with { Title = "Store" });
        Assert.NotNull(e.State.WarningDeadline);
    }

    [Fact] public async Task TimeSinkWarnsOnFirstStrike()
    {
        var h = new FakeHost { Classify = _ => new(Verdict.Unproductive, "Reddit feed", Category.Either) };
        var e = Make(h);
        await Check(e, Reddit);
        Assert.NotNull(e.State.WarningDeadline);
    }

    [Fact] public async Task WarningRunsOutToCooldown()
    {
        var h = new FakeHost { Classify = _ => new(Verdict.Unproductive, "Reddit feed", Category.Either) };
        var e = Make(h);
        await Check(e, Reddit);
        t = e.State.WarningDeadline!.Value.AddSeconds(1);
        e.Tick(true, config, null);
        Assert.True(e.CheckDue); // W21: one last look first
        Assert.Null(e.CooldownUntil);
        await e.CheckAsync(Reddit, config);
        Assert.NotNull(e.CooldownUntil);
        Assert.Null(e.State.WarningDeadline);
        Assert.Empty(e.State.OffTask!); // the final check adds no strike
    }

    [Fact] public async Task W21_FinalCheckBackOnTaskPauses()
    {
        var verdict = Verdict.Unproductive;
        var h = new FakeHost { Classify = _ => new(verdict, "x", Category.Either) };
        var e = Make(h);
        await Check(e, Reddit);
        t = e.State.WarningDeadline!.Value.AddSeconds(1);
        e.Tick(true, config, null);
        Assert.True(e.CheckDue);
        Assert.True(e.Panel().Visible);
        verdict = Verdict.Productive;
        await e.CheckAsync(Code, config);
        Assert.Null(e.CooldownUntil);
        Assert.Null(e.State.WarningDeadline);
        Assert.NotNull(e.State.WarningLeft); // paused, not forgotten
        Assert.Contains(h.Lines, l => l.StartsWith("FINAL CHECK PRODUCTIVE"));
    }

    [Theory]
    [InlineData(AiErrorKind.Unavailable)]
    [InlineData(AiErrorKind.Unreachable)]
    public async Task W21_FinalCheckErrorLocks(AiErrorKind kind)
    {
        var h = new FakeHost { Classify = _ => new(Verdict.Unproductive, "Reddit feed", Category.Either) };
        var e = Make(h);
        await Check(e, Reddit);
        t = e.State.WarningDeadline!.Value.AddSeconds(1);
        e.Tick(true, config, null);
        h.Fail = kind; h.Internet = false; // offline: an unknown app would normally be let through
        await e.CheckAsync(Game, config);
        Assert.NotNull(e.CooldownUntil);
    }

    [Fact] public async Task W21_FinalCheckTimesOutAndLocks()
    {
        var h = new FakeHost { Classify = _ => new(Verdict.Unproductive, "Reddit feed", Category.Either) };
        var e = Make(h);
        await Check(e, Reddit);
        t = e.State.WarningDeadline!.Value.AddSeconds(1);
        e.Tick(true, config, null);
        Assert.True(e.CheckDue);
        for (var i = 0; i < 11; i++) { t = t.AddSeconds(1); e.Tick(true, config, null); Assert.False(e.CheckDue); } // asked once only
        Assert.Null(e.CooldownUntil);
        t = t.AddSeconds(1);
        e.Tick(true, config, null);
        Assert.NotNull(e.CooldownUntil);
        // A late answer can't undo the lock or add a strike.
        await e.CheckAsync(Code, config);
        Assert.NotNull(e.CooldownUntil);
    }

    [Fact] public async Task W21_NoAppealsDuringFinalCheck()
    {
        var h = new FakeHost { Classify = _ => new(Verdict.Unproductive, "Reddit feed", Category.Either) };
        var e = Make(h);
        await Check(e, Reddit);
        t = e.State.WarningDeadline!.Value.AddSeconds(1);
        e.Tick(true, config, null);
        await e.AppealAsync("it's for work", config);
        Assert.Null(e.State.Allowance);
        Assert.Equal(Limits.AppealsPerDay, e.AppealsLeft);
    }

    [Fact] public async Task BackOnTaskPausesAndResumes()
    {
        var verdict = Verdict.Unproductive;
        var h = new FakeHost { Classify = _ => new(verdict, "x", Category.Either) };
        var e = Make(h);
        await Check(e, Reddit);
        verdict = Verdict.Productive;
        await Check(e, Reddit with { Url = "https://www.reddit.com/r/learnmath" });
        Assert.Null(e.State.WarningDeadline);
        Assert.NotNull(e.State.WarningLeft);
        verdict = Verdict.Unproductive;
        await Check(e, Game); // one strike only, but a paused warning comes straight back
        Assert.NotNull(e.State.WarningDeadline);
    }

    [Fact] public async Task UnsupportedBrowserCountsAsUnproductive()
    {
        var h = new FakeHost();
        var e = Make(h);
        await Check(e, Firefox);
        await Check(e, Firefox with { Title = "other" });
        Assert.NotNull(e.State.WarningDeadline);
        Assert.Equal(0, h.Calls); // and costs nothing
        Assert.Contains("Chrome, Edge and Opera", e.State.WarningReason);
    }

    // W4: always-fine apps cost nothing and log one line a day, so a quiet log isn't a mystery.
    [Fact] public async Task AlwaysFineCostsNothingAndLogsOnceADay()
    {
        var h = new FakeHost();
        var e = Make(h);
        await Check(e, Code);
        await Check(e, Code);
        Assert.Equal(0, h.Calls);
        Assert.Single(h.Lines);
        Assert.Contains("always fine", h.Lines[0]);
    }

    [Theory]
    [InlineData(AiErrorKind.Lapsed)]
    [InlineData(AiErrorKind.Capped)]
    [InlineData(AiErrorKind.Billing)]
    public async Task NoAiStillCountsTimeSinks(AiErrorKind kind) // W12: cancelling unlocks nothing
    {
        var h = new FakeHost { Fail = kind, Key = "mbs_test" };
        var e = Make(h);
        await Check(e, Reddit);
        Assert.NotNull(e.State.WarningDeadline);
        Assert.NotNull(e.NextNotice());
    }

    [Fact] public async Task NoAiUsesSavedList()
    {
        var h = new FakeHost { Fail = AiErrorKind.Lapsed, Key = "mbs_test" };
        h.Cats["app:steam.exe"] = new SavedCategory { Key = "app:steam.exe", Name = "Steam", Category = Category.Either, Saved = t.AddDays(-40) };
        var e = Make(h);
        await Check(e, Game); // "either" and offline: let through, and logged
        Assert.Null(e.State.WarningDeadline);
        Assert.Contains(h.Lines, l => l.StartsWith("let through (subscription lapsed"));
    }

    [Fact] public async Task BlockedApiIsTamper()
    {
        var h = new FakeHost { Fail = AiErrorKind.Unreachable, Internet = true };
        var e = Make(h);
        await Check(e, Game);
        Assert.Contains(h.Lines, l => l.StartsWith("TAMPER? internet works but api.anthropic.com"));
    }

    [Fact] public async Task SavedProductiveSkipsTheApi()
    {
        var h = new FakeHost();
        h.Cats["web:docs.google.com"] = new SavedCategory { Key = "web:docs.google.com", Name = "docs.google.com", Category = Category.Productive, Saved = t };
        var e = Make(h);
        await Check(e, new Activity { App = "Chrome", Exe = "chrome.exe", Url = "https://docs.google.com/d/1" });
        Assert.Equal(0, h.Calls);
    }

    [Fact] public async Task ApprovedAppealClearsWarning()
    {
        var h = new FakeHost { Classify = _ => new(Verdict.Unproductive, "Reddit", Category.Either) };
        var e = Make(h);
        await Check(e, Reddit);
        await e.AppealAsync("r/learnmath for integration", config);
        Assert.Null(e.State.WarningDeadline);
        Assert.NotNull(e.State.Allowance);
        Assert.Equal(Limits.AppealsPerDay - 1, e.AppealsLeft);
    }

    [Fact] public void W22_SixExplanationsADay() => Assert.Equal(6, Limits.AppealsPerDay);

    [Fact] public async Task W23_ApprovedAppealMeansAFreshFiveMinutes()
    {
        var verdict = Verdict.Unproductive;
        var h = new FakeHost { Classify = _ => new(verdict, "x", Category.Either) };
        var e = Make(h);
        await Check(e, Reddit);
        t = t.AddMinutes(3); // 2:00 left
        verdict = Verdict.Productive;
        await Check(e, Code); // paused with time left
        verdict = Verdict.Unproductive;
        await Check(e, Reddit); // resumed with the 2:00
        Assert.True(e.State.WarningDeadline - t < TimeSpan.FromMinutes(3));
        await e.AppealAsync("r/learnmath for integration", config);
        Assert.Null(e.State.WarningDeadline);
        Assert.Null(e.State.WarningLeft);
        Assert.Empty(e.State.OffTask!);
        // Exception over, off task again: a brand new 5:00, not the old 2:00.
        t = e.State.Allowance!.Until.AddSeconds(1);
        await Check(e, Reddit);
        Assert.Equal(Limits.WarningLength, e.State.WarningDeadline!.Value - t);
    }

    [Fact] public async Task TrollingLocksNow()
    {
        var h = new FakeHost { Classify = _ => new(Verdict.Unproductive, "Reddit", Category.Either), Judge = () => new(false, 0, "", "That's not an explanation.", LockNow: true) };
        var e = Make(h);
        await Check(e, Reddit);
        await e.AppealAsync("idk", config);
        Assert.True(e.State.WarningDeadline <= t.AddSeconds(3));
        t = t.AddSeconds(4);
        e.Tick(true, config, null);
        Assert.NotNull(e.CooldownUntil); // no final check after "no real effort"
    }

    [Fact] public async Task MemorySurvivesPausedHours()
    {
        var h = new FakeHost { Classify = _ => new(Verdict.Unproductive, "Reddit", Category.Either) };
        var e = Make(h);
        await Check(e, Reddit);
        e.Tick(false, config, null); // free time / bail / hard block: paused, not wiped
        Assert.Null(e.State.WarningDeadline);
        Assert.NotNull(e.State.WarningLeft);
    }

    [Fact] public async Task SupervisedLiftEndsOnOffTask()
    {
        var h = new FakeHost { Classify = _ => new(Verdict.Unproductive, "Not physics", Category.Either) };
        var e = Make(h);
        var lift = new HardVeto { Night = "2026-12-07", Start = 1350, Granted = t, Until = t.AddMinutes(45), Scope = "Physics" };
        for (var i = 0; i < 200 && !e.CheckDue; i++) { t = t.AddSeconds(1); e.Tick(false, config, lift); }
        await e.CheckAsync(Game, config);
        Assert.True(e.State.WarningDeadline <= t.AddMinutes(1));
        t = e.State.WarningDeadline!.Value.AddSeconds(1);
        e.Tick(false, config, lift);
        Assert.Contains(lift.Key, e.State.RevokedLifts!);
    }

    [Fact] public void MissingStateIsLogged()
    {
        var h = new FakeHost();
        _ = new SmartEngine(h, null, () => t, null, stateFolderExisted: true);
        Assert.Contains(h.Lines, l => l.StartsWith("STATE RESET"));
    }
}
