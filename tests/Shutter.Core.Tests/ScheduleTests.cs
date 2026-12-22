// Copyright (c) 2026 Jayden Mistry. All rights reserved.
// The same checks as MacBricker's Tests/main.swift, plus Windows Shutter's own. Pure functions only.

using Shutter.Core;
using Xunit;

namespace Shutter.Core.Tests;

public class ScheduleTests
{
    static DateTimeOffset At(string s) => DateTimeOffset.Parse(s + ":00Z");
    static readonly TimeZoneInfo Utc = Schedule.FixedZone(0);
    static readonly List<HardVeto> None = new();

    // 2026-12-07 is a Monday (weekday 2).
    static Config MonNight() => new() { PinnedTimeZone = Utc, Ranges = { new BlockRange(22 * 60 + 30, 6 * 60 + 30, new[] { 2 }) } };

    [Fact] public void OvernightBelongsToNightBefore()
    {
        var c = MonNight();
        Assert.NotNull(Schedule.Active(c, At("2026-12-07T23:00"), None));
        Assert.NotNull(Schedule.Active(c, At("2026-12-08T01:00"), None));
        Assert.Null(Schedule.Active(c, At("2026-12-08T07:00"), None));
        Assert.Null(Schedule.Active(c, At("2026-12-08T23:00"), None));
        Assert.Null(Schedule.Active(c, At("2026-12-06T23:00"), None));
        Assert.Equal(5 * 3600 + 30 * 60, Schedule.Active(c, At("2026-12-08T01:00"), None)!.Value.Left);
    }

    [Fact] public void WeekWraps()
    {
        var w = new Config { PinnedTimeZone = Utc, Ranges = { new BlockRange(23 * 60, 7 * 60, new[] { 7 }), new BlockRange(23 * 60, 7 * 60, new[] { 1 }) } };
        Assert.NotNull(Schedule.Active(w, At("2026-12-13T03:00"), None));
        Assert.NotNull(Schedule.Active(w, At("2026-12-14T03:00"), None));
        Assert.Null(Schedule.Active(w, At("2026-12-15T03:00"), None));
    }

    static HardVeto Booked() => new() { Night = "2026-12-07", Start = 22 * 60 + 30, Reason = "Competition", Granted = At("2026-12-06T12:00") };

    [Fact] public void BookedVetoLiftsWholeNight()
    {
        var c = MonNight();
        Assert.Null(Schedule.Active(c, At("2026-12-08T01:00"), new[] { Booked() }));
        Assert.Null(Schedule.Active(c, At("2026-12-07T23:00"), new[] { Booked() }));
        var wrong = Booked(); wrong.Night = "2026-12-08";
        Assert.NotNull(Schedule.Active(c, At("2026-12-08T01:00"), new[] { wrong }));
    }

    [Fact] public void W24_VetoedSleepCountsAsSmartHours()
    {
        var c = MonNight(); // no smart hours at all
        Assert.False(Schedule.SmartHours(c, At("2026-12-08T01:00"), None));          // block on: the block covers it
        Assert.True(Schedule.SmartHours(c, At("2026-12-08T01:00"), new[] { Booked() })); // vetoed: smart rules apply
        Assert.True(Schedule.SmartHours(c, At("2026-12-07T22:45"), new[] { Booked() }));
        Assert.False(Schedule.SmartHours(c, At("2026-12-08T07:00"), new[] { Booked() })); // after the block's end: free as usual
        Assert.False(Schedule.SmartHours(c, At("2026-12-07T21:00"), new[] { Booked() })); // before its start too
        var lift = new HardVeto { Night = "2026-12-07", Start = 22 * 60 + 30, Granted = At("2026-12-07T23:00"), Until = At("2026-12-07T23:45"), Scope = "Physics" };
        Assert.False(Schedule.VetoedSleep(c, At("2026-12-07T23:30"), new[] { lift })); // a supervised lift has its own watch
    }

    static readonly TimeSpan Five = TimeSpan.FromMinutes(Limits.PreSleepWarningMinutes);

    [Fact] public void W26_PreSleepWarningFiveMinutesBefore()
    {
        var c = MonNight(); // 22:30 Monday
        Assert.Null(Schedule.PreSleep(c, At("2026-12-07T22:24"), None, null, Five));            // 6 min out: not yet
        var w = Schedule.PreSleep(c, At("2026-12-07T22:25"), None, null, Five);
        Assert.NotNull(w);
        Assert.Equal(300, w!.LeftSeconds);
        Assert.Equal("22:30", w.StartsText);
        Assert.Equal("06:30", w.EndsText);
        Assert.Equal(At("2026-12-07T22:30"), w.StartsAt);
        // Starting the app (or waking the PC) inside the window: the time actually left.
        Assert.Equal(90, Schedule.PreSleep(c, DateTimeOffset.Parse("2026-12-07T22:28:30Z"), None, null, Five)!.LeftSeconds);
        // Same block, same Id, so the panel and toast show once.
        Assert.Equal(w.Id, Schedule.PreSleep(c, At("2026-12-07T22:29"), None, null, Five)!.Id);
        // Block already on (app started mid-block, PC woke after the start): no warning.
        Assert.Null(Schedule.PreSleep(c, At("2026-12-07T22:30"), None, null, Five));
        Assert.Null(Schedule.PreSleep(c, At("2026-12-08T01:00"), None, null, Five));
        // Not on other nights.
        Assert.Null(Schedule.PreSleep(c, At("2026-12-08T22:27"), None, null, Five));
    }

    [Fact] public void W26_PreSleepWarningSkipsVetoesAndLongBails()
    {
        var c = MonNight();
        Assert.Null(Schedule.PreSleep(c, At("2026-12-07T22:27"), new[] { Booked() }, null, Five));             // vetoed night
        Assert.Null(Schedule.PreSleep(c, At("2026-12-07T22:27"), None, At("2026-12-07T22:45"), Five));         // bail runs past the start
        Assert.NotNull(Schedule.PreSleep(c, At("2026-12-07T22:27"), None, At("2026-12-07T22:28"), Five));      // bail ends first: block will come
        // A schedule change is picked up at once: move the block to 23:00 and the warning goes.
        c.Ranges[0] = new BlockRange(23 * 60, 6 * 60 + 30, new[] { 2 });
        Assert.Null(Schedule.PreSleep(c, At("2026-12-07T22:27"), None, null, Five));
        Assert.Equal("23:00", Schedule.PreSleep(c, At("2026-12-07T22:57"), None, null, Five)!.StartsText);
    }

    [Fact] public void W27_TaskManagerIsBlockedUnlessSwitchedOff()
    {
        Assert.True(Schedule.Parse("23:00-07:00\n").BlockTaskManager);              // older configs: as before
        Assert.True(Schedule.Parse("taskmanager\n").BlockTaskManager);              // a broken line stays blocked
        Assert.True(Schedule.Parse("taskmanager alow\n").BlockTaskManager);
        var c = Schedule.Parse("23:00-07:00\ntaskmanager allow\n");
        Assert.False(c.BlockTaskManager);
        Assert.Single(c.Ranges);
        Assert.False(c.Clone().BlockTaskManager);
        Assert.False(Schedule.Parse(Schedule.Serialize(c)).BlockTaskManager);
        Assert.DoesNotContain("taskmanager", Schedule.Serialize(new Config()));
    }

    [Fact] public void SupervisedLift()
    {
        var c = MonNight();
        var lift = new HardVeto { Night = "2026-12-07", Start = 22 * 60 + 30, Reason = "Test tomorrow", Granted = At("2026-12-07T23:00"), Until = At("2026-12-07T23:45"), Scope = "Physics revision" };
        Assert.Null(Schedule.Active(c, At("2026-12-07T23:30"), new[] { lift }));
        Assert.Equal("Physics revision", Schedule.SupervisedLift(c, At("2026-12-07T23:30"), new[] { lift })?.Scope);
        Assert.NotNull(Schedule.Active(c, At("2026-12-07T23:50"), new[] { lift }));
        Assert.Null(Schedule.SupervisedLift(c, At("2026-12-07T23:50"), new[] { lift }));
        Assert.Null(Schedule.SupervisedLift(c, At("2026-12-07T23:30"), new[] { lift, Booked() }));
        var again = new HardVeto { Night = lift.Night, Start = lift.Start, Granted = At("2026-12-08T00:10") };
        Assert.NotEqual(lift.Key, again.Key);
    }

    [Fact] public void RunningBlockIsListed() =>
        Assert.Equal("2026-12-07", Schedule.Upcoming(MonNight(), 7, At("2026-12-08T01:00")).First().Night);

    static FreeTime Free(string s, double hours) => new(At(s), At(s).AddHours(hours), "x");

    [Fact] public void FreeTimeLimits()
    {
        Assert.Empty(Rules.AllowedFreeTimes(new[] { Free("2026-12-10T10:00", 24 * 365) }, new List<FreeTime>()));
        Assert.Single(Rules.AllowedFreeTimes(new[] { Free("2026-12-10T10:00", 2) }, new List<FreeTime>()));
        var seven = Enumerable.Range(1, 7).Select(d => Free($"2026-12-0{d}T10:00", 1));
        Assert.Equal(Limits.FreeTimeMaxPerWindow, Rules.AllowedFreeTimes(seven, new List<FreeTime>()).Count);
        var history = Enumerable.Range(1, 6).Select(d => Free($"2026-11-2{d}T10:00", 1)).ToList();
        Assert.Empty(Rules.AllowedFreeTimes(new[] { Free("2026-12-01T10:00", 1) }, history));
        Assert.Equal(6, Rules.AllowedFreeTimes(history, history).Count);
    }

    [Fact] public void SiteMatching()
    {
        Assert.True(Rules.IsSocial("https://m.youtube.com/watch", Rules.DefaultSocialSites));
        Assert.False(Rules.IsSocial("https://notyoutube.com/", Rules.DefaultSocialSites));
        // UI Automation gives the address bar without a scheme.
        Assert.True(Rules.IsSocial("www.reddit.com/r/all", Rules.DefaultSocialSites));
        Assert.Equal("reddit.com", Rules.CategoryHost("old.reddit.com/r/x"));
    }

    [Fact] public void ConfigRoundTripsAndMatchesMacFormat()
    {
        var text = "timezone +5:30\nchanges 05:00-06:00\nexempt S-1-5-21-1-2-3-1001\nmon,tue 22:30-06:30\n23:00-07:00\ngoals A-level maths # comment\nnegotiation strict\nsocial youtube.com reddit.com\nmode soft\nsmart weekdays 14:00-22:00\nunknown line kept harmless\n";
        var c = Schedule.Parse(text);
        Assert.Equal(330, Schedule.OffsetMinutes(c.PinnedTimeZone!, DateTimeOffset.UtcNow));
        Assert.Equal(2, c.Ranges.Count);
        Assert.Equal(ProtectionMode.Soft, c.Mode);
        Assert.Equal(Negotiation.Strict, c.Negotiation);
        Assert.Equal("A-level maths", c.Goals);
        Assert.Contains("S-1-5-21-1-2-3-1001", c.Exempt);
        var again = Schedule.Parse(Schedule.Serialize(c));
        Assert.Equal(Schedule.Serialize(c), Schedule.Serialize(again));
        Assert.Contains("mon,tue 22:30-06:30", Schedule.Serialize(c));
        Assert.Contains("smart weekdays 14:00-22:00".Replace("weekdays", "mon,tue,wed,thu,fri"), Schedule.Serialize(c));
    }

    [Fact] public void BrokenConfigFailsClosed()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "garbage\n25:00-26:00\n");
        var c = Schedule.Load(path);
        Assert.Single(c.Ranges);
        Assert.Equal(23 * 60, c.Ranges[0].Start);
        Assert.Single(Schedule.Load(path + ".missing").Ranges);
    }

    [Fact] public void ChangeWindowAndBail()
    {
        var c = MonNight(); c.ChangeWindow = new BlockRange(5 * 60, 6 * 60);
        Assert.True(Rules.CanChange(c, "S-1-5-21-9", At("2026-12-08T05:30"), null));
        Assert.False(Rules.CanChange(c, "S-1-5-21-9", At("2026-12-08T09:00"), null));
        Assert.True(Rules.CanChange(c, "S-1-5-21-9", At("2026-12-08T09:00"), At("2026-12-08T09:20")));
        Assert.False(Rules.CanChange(c, "S-1-5-21-9", At("2026-12-08T09:00"), At("2026-12-08T08:59")));
        c.Exempt.Add("S-1-5-21-9");
        Assert.True(Rules.CanChange(c, "S-1-5-21-9", At("2026-12-08T09:00"), null));
    }

    [Fact] public void Offsets()
    {
        Assert.Equal(330, Schedule.ParseOffset("+5:30"));
        Assert.Equal(-360, Schedule.ParseOffset("-6"));
        Assert.Null(Schedule.ParseOffset("+5:3"));
        Assert.Null(Schedule.ParseOffset("+15"));
        Assert.Equal("+5:30", Schedule.OffsetLabel(330));
    }

    [Fact] public void VersionsCompareNumerically()
    {
        Assert.True(Schedule.IsNewer("2.12", "2.2"));
        Assert.True(Schedule.IsNewer("3", "2.12"));
        Assert.False(Schedule.IsNewer("2.2", "2.2.0"));
    }

    [Fact] public void SidsAreSanitised()
    {
        Assert.Equal("S-1-5-21-1-2-3-1001", Paths.Sanitize("S-1-5-21-1-2-3-1001"));
        Assert.Throws<ArgumentException>(() => Paths.Sanitize("..\\..\\Windows"));
        Assert.Throws<ArgumentException>(() => Paths.Sanitize("S-1-5-21-1\\..\\x"));
    }
}
