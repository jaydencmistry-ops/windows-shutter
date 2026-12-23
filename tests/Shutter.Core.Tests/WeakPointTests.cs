// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// One test (or more) per item in docs/WEAK_POINTS.md that can be checked without Windows.
// The rest are on the VM checklist in docs/VM_TESTS.md.

using System.Net;
using Shutter.Core;
using Shutter.Core.Ai;
using Xunit;

namespace Shutter.Core.Tests;

public class WeakPointTests
{
    static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-14T12:00:00Z");

    // W1: bail and the tamper record live in ProgramData, not the install folder, so an MSI
    // repair or reinstall can't wipe them.
    [Fact] public void W1_StateLivesOutsideTheInstallFolder()
    {
        var p = Paths.Default;
        foreach (var f in new[] { p.Bail, p.Tamper, p.Config, p.VetoLog, p.ApiKey, p.DeviceId, p.SmartState("S-1-5-21-1") })
        {
            Assert.StartsWith(p.Root, f);
            Assert.DoesNotContain("Program Files", f);
        }
    }

    // W6: stable names. Nothing that permissions or upgrades depend on contains a version.
    [Fact] public void W6_StableNames()
    {
        Assert.Equal("WindowsShutter", Pipe.Name);
        Assert.EndsWith("WindowsShutter", Paths.Default.Root);
        Assert.DoesNotMatch(@"\d+\.\d+", Paths.Default.Root);
    }

    // W8: kill route. Three kills in a minute sign the session out; closing itself (exit 0) doesn't count.
    [Fact] public void W8_ThreeKillsInAMinuteSignOut()
    {
        var deaths = new List<DateTimeOffset>();
        Assert.False(Guard.NoteDeath(deaths, T0, 1, true));
        Assert.False(Guard.NoteDeath(deaths, T0.AddSeconds(10), 0, true)); // closed itself
        Assert.False(Guard.NoteDeath(deaths, T0.AddSeconds(20), 1, true));
        Assert.True(Guard.NoteDeath(deaths, T0.AddSeconds(30), -1, true));
        Assert.Empty(deaths);
    }

    [Fact] public void W8_SlowKillsDontAddUp()
    {
        var deaths = new List<DateTimeOffset>();
        for (var i = 0; i < 5; i++) Assert.False(Guard.NoteDeath(deaths, T0.AddSeconds(40 * i), 1, true));
    }

    [Fact] public void W8_OutsideSmartHoursMonitorDeathsDontEscalate()
    {
        var deaths = new List<DateTimeOffset>();
        for (var i = 0; i < 5; i++) Assert.False(Guard.NoteDeath(deaths, T0.AddSeconds(i), 1, escalate: false));
    }

    // W9: clock route.
    [Fact] public void W9_ClockJumpsAreSpotted()
    {
        Assert.Null(Guard.ClockJump(T0.AddSeconds(30), T0));
        Assert.Equal(60, Guard.ClockJump(T0.AddHours(1), T0));
        Assert.Equal(-180, Guard.ClockJump(T0.AddHours(-3), T0));
    }

    // W9: time zone route. A pinned zone ignores the PC's zone; "follow this PC" moves with it,
    // which is why Standard users lose the right to change it.
    [Fact] public void W9_PinnedZoneIgnoresThePc()
    {
        var c = Schedule.Parse("23:00-07:00\ntimezone 0\n");
        var old = Schedule.SystemZone;
        try
        {
            Schedule.SystemZone = () => Schedule.FixedZone(-8 * 60);
            Assert.NotNull(Schedule.Active(c, DateTimeOffset.Parse("2026-12-14T23:30:00Z"), Array.Empty<HardVeto>()));
            var follow = Schedule.Parse("23:00-07:00\n");
            Assert.Null(Schedule.Active(follow, DateTimeOffset.Parse("2026-12-14T23:30:00Z"), Array.Empty<HardVeto>())); // 15:30 in UTC-8
        }
        finally { Schedule.SystemZone = old; }
    }

    // W10: freeze route (the Mac's kill -STOP). A silent monitor is caught after 20 s.
    [Fact] public void W10_FrozenMonitorIsCaught()
    {
        Assert.False(Guard.Stalled(DateTimeOffset.MinValue, T0, T0.AddSeconds(10)));   // still starting
        Assert.True(Guard.Stalled(DateTimeOffset.MinValue, T0, T0.AddSeconds(25)));    // never ticked
        Assert.False(Guard.Stalled(T0.AddSeconds(20), T0, T0.AddSeconds(30)));         // ticking
        Assert.True(Guard.Stalled(T0.AddSeconds(20), T0, T0.AddSeconds(45)));          // stopped
    }

    // W13: a broken or missing config fails closed (23:00-07:00), which is what the block
    // screen falls back on when the service can't be reached.
    [Fact] public void W13_MissingConfigFailsClosed()
    {
        var c = Schedule.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".conf"));
        Assert.Contains(c.Ranges, r => r.Start == 23 * 60 && r.End == 7 * 60);
    }

    // W28: a fresh install blocked 23:00-07:00 before anyone had pressed Activate (tester, 22 Dec 2026).
    [Fact] public void W28_NothingIsBlockedBeforeTheFirstActivate()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".conf");
        var night = DateTimeOffset.Parse("2026-12-22T01:00:00Z");
        Config At(bool activated) { var c = Schedule.LoadEnforced(path, activated); c.PinnedTimeZone = Schedule.FixedZone(0); return c; }

        var fresh = At(false);
        Assert.Null(Schedule.Active(fresh, night, Array.Empty<HardVeto>()));
        Assert.False(Schedule.SmartHours(fresh, night, Array.Empty<HardVeto>()));
        Assert.Null(Schedule.PreSleep(fresh, DateTimeOffset.Parse("2026-12-21T22:57:00Z"), Array.Empty<HardVeto>(), null, TimeSpan.FromMinutes(5)));
        Assert.True(Rules.CanChange(fresh, "S-1-5-21-1", night, null)); // so Activate can save

        // Deleting the schedule afterwards opens nothing.
        Assert.NotNull(Schedule.Active(At(true), night, Array.Empty<HardVeto>()));
        try
        {
            File.WriteAllText(path, ""); // a broken file fails closed even without the marker
            Assert.NotNull(Schedule.Active(At(false), night, Array.Empty<HardVeto>()));
            File.WriteAllText(path, "13:00-14:00\n");
            Assert.Equal(13 * 60, Assert.Single(At(true).Ranges).Start);
        }
        finally { File.Delete(path); }
    }

    // What Setup starts from on a fresh install: only the night block, and settings that open in the
    // hour after it. (Up to 0.1.5 the word was "change", which the parser ignored: no window at all.)
    [Fact] public void SetupDefaultsOnlyBlockTheNight()
    {
        var c = Schedule.Parse(Schedule.SetupDefaults);
        Assert.Equal(23 * 60, Assert.Single(c.Ranges).Start);
        Assert.Equal("07:00 to 08:00", c.ChangeWindow!.Spoken);
    }

    // T2/T3 (MacBricker TODO, done here first): models per job.
    [Fact] public async Task T2_AppealsGoToHaikuAtHighEffort()
    {
        var h = new Canned(HttpStatusCode.OK, """{"model":"claude-haiku-5-5","stop_reason":"end_turn","usage":{"input_tokens":1,"output_tokens":1},"content":[{"type":"text","text":"{\"approved\":false,\"minutes\":0,\"scope\":\"\",\"reply\":\"No.\",\"follow_up\":false,\"lock_now\":true}"}]}""");
        await Prompts.JudgeAppealAsync(new AiClient(h), "sk-ant-x", new Activity { App = "Chrome", Exe = "chrome.exe", Url = "https://youtube.com" }, "YouTube", "idk", "maths", Negotiation.Standard, null);
        Assert.Contains("claude-haiku-5-5", h.LastBody);
        Assert.Contains("\"effort\":\"high\"", h.LastBody);
    }

    [Fact] public void T6_OpenAIModelsArePickedPerJob()
    {
        Assert.Equal("gpt-6-luna", Models.OpenAIFor(new AiRequest(Models.Haiku, "appeal", "", "", new(), "high")));
        Assert.Equal("gpt-6.2-sol", Models.OpenAIFor(new AiRequest(Models.Sonnet, "veto", "", "", new(), "high")));
        Assert.Equal("gpt-6-luna", Models.OpenAIFor(new AiRequest(Models.Haiku, "check", "", "", new(), "low")));
    }
}
