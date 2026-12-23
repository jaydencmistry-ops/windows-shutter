// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Schedule format, parsing, and working out whether a block (or the change window) is active.
// A line-by-line port of MacBricker's Config.swift. schedule.conf stays byte compatible:
//   23:00-07:00          a block, every day; overnight is fine
//   fri,sat 00:00-08:00  a block on certain days (also: weekdays, weekends). An overnight
//                        block belongs to the day it starts: "fri 23:00-07:00" = Fri night
//   changes 05:00-06:00  the only time settings can be changed or PCBricker removed
//   timezone +3          pin to a UTC offset (0, +3, -6, +5:30); leave out to follow the PC
//   exempt S-1-5-21-...  never blocked, and can change settings any time (Windows: a SID; a name also works)
//   smart 14:00-10:00    smart block hours (also takes days)
//   goals quarterly report  what counts as productive, shown to the AI
//   costreport weekly    weekly estimated spend notice
//   negotiation strict   standard (no line), strict, or off
//   social youtube.com   social lock sites
//   updates off          no daily update check
//   mode soft            Windows only: soft mode (admin daily account, bypasses recorded). No line = strict.
//   taskmanager allow    Windows only: Task Manager can be opened during a block. No line = blocked.
//                        The Mac parser ignores lines it doesn't know, so the file still loads there.
// The hard blocks (plain time ranges) always win over smart hours.

using System.Globalization;
using System.Text;

namespace Shutter.Core;

/// Weekday numbers as on the Mac (Calendar): 1 = Sunday ... 7 = Saturday.
public static class Days
{
    public static readonly IReadOnlySet<int> All = new HashSet<int> { 1, 2, 3, 4, 5, 6, 7 };
    public static readonly string[] Names = { "sun", "mon", "tue", "wed", "thu", "fri", "sat" };
    /// Monday-first order for display.
    public static readonly int[] WeekOrder = { 2, 3, 4, 5, 6, 7, 1 };

    public static int FromDayOfWeek(DayOfWeek d) => (int)d + 1;

    public static bool IsAll(IReadOnlySet<int> d) => d.Count == 7 && All.All(d.Contains);

    /// "mon,tue" style list for the config file; "" means every day.
    public static string Text(IReadOnlySet<int> days) =>
        IsAll(days) ? "" : string.Join(",", WeekOrder.Where(days.Contains).Select(d => Names[d - 1]));

    /// "Every day", "Weekdays", "Weekends", or "Mon, Wed, Fri".
    public static string Summary(IReadOnlySet<int> days)
    {
        if (IsAll(days)) return "Every day";
        if (days.SetEquals(new[] { 2, 3, 4, 5, 6 })) return "Weekdays";
        if (days.SetEquals(new[] { 1, 7 })) return "Weekends";
        return string.Join(", ", WeekOrder.Where(days.Contains).Select(d => Cap(Names[d - 1])));
    }

    public static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    public static HashSet<int>? ParseWord(string w)
    {
        switch (w.ToLowerInvariant())
        {
            case "daily": case "everyday": return new HashSet<int>(All);
            case "weekdays": return new HashSet<int> { 2, 3, 4, 5, 6 };
            case "weekends": return new HashSet<int> { 1, 7 };
        }
        var key = w.ToLowerInvariant();
        if (key.Length > 3) key = key[..3];
        var i = Array.IndexOf(Names, key);
        return i < 0 ? null : new HashSet<int> { i + 1 };
    }
}

public sealed class BlockRange : IEquatable<BlockRange>
{
    public int Start { get; set; }   // minutes since midnight
    public int End { get; set; }
    public HashSet<int> Days { get; set; } = new(Core.Days.All); // days the block STARTS on

    public BlockRange() { }
    public BlockRange(int start, int end, IEnumerable<int>? days = null)
    {
        Start = start; End = end;
        Days = days == null ? new HashSet<int>(Core.Days.All) : new HashSet<int>(days);
    }

    public string Text => $"{Start / 60:00}:{Start % 60:00}-{End / 60:00}:{End % 60:00}";
    /// The same, as people read it: "22:30 to 06:30".
    public string Spoken => $"{Start / 60:00}:{Start % 60:00} to {End / 60:00}:{End % 60:00}";
    public string StartText => $"{Start / 60:00}:{Start % 60:00}";
    public int LengthMinutes => ((End - Start) % 1440 + 1440) % 1440;

    /// Time of day only, ignoring days.
    public bool Contains(int m) => Start < End ? m >= Start && m < End : m >= Start || m < End;

    /// Time of day and weekday. An overnight block's early-morning part belongs to the day before.
    public bool IsActive(int m, int weekday)
    {
        var yesterday = weekday == 1 ? 7 : weekday - 1;
        if (Start < End) return Days.Contains(weekday) && m >= Start && m < End;
        return (m >= Start && Days.Contains(weekday)) || (m < End && Days.Contains(yesterday));
    }

    public bool Overlaps(BlockRange other)
    {
        for (var i = 0; i < LengthMinutes; i++) if (other.Contains((Start + i) % 1440)) return true;
        return false;
    }

    public BlockRange Clone() => new(Start, End, Days);
    public bool Equals(BlockRange? o) => o != null && o.Start == Start && o.End == End && o.Days.SetEquals(Days);
    public override bool Equals(object? obj) => Equals(obj as BlockRange);
    public override int GetHashCode() => HashCode.Combine(Start, End, Core.Days.Text(Days));
}

public enum Negotiation { Standard, Strict, Off }

/// Windows only. Strict: daily account is Standard, someone else holds the admin password.
/// Soft: the daily account may stay admin; every bypass is recorded instead.
public enum ProtectionMode { Strict, Soft }

public static class NegotiationText
{
    public static string Raw(this Negotiation n) => n switch { Negotiation.Strict => "strict", Negotiation.Off => "off", _ => "standard" };
    public static Negotiation Parse(string s) => s.ToLowerInvariant() switch { "strict" => Negotiation.Strict, "off" => Negotiation.Off, _ => Negotiation.Standard };
    public static string Label(this Negotiation n) => n switch { Negotiation.Strict => "Extra strict", Negotiation.Off => "Off", _ => "Standard" };
    public static string Detail(this Negotiation n) => n switch
    {
        Negotiation.Strict => "Time off and explanations need specific reasons, and exceptions are shorter.",
        Negotiation.Off => "No time off or explanations.",
        _ => "Time off and explanations: reasonable reasons are accepted.",
    };
    /// Added to the free time, veto and explanation prompts.
    public static string PromptNote(this Negotiation n) => n == Negotiation.Strict
        ? "\n\nEXTRA STRICT MODE: this person chose to make you harder to talk round. Require a specific, concrete and convincing reason; vague, generic or unverifiable-sounding ones are refused. When in any doubt, refuse. If you approve, keep it as short and narrow as the reason allows."
        : "";
}

public sealed class Config
{
    public List<BlockRange> Ranges { get; set; } = new();
    public HashSet<string> Exempt { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// Pinned UTC offset in minutes; null = follow the PC. (An IANA/Windows zone id is also accepted.)
    public TimeZoneInfo? PinnedTimeZone { get; set; }
    public BlockRange? ChangeWindow { get; set; }
    public List<BlockRange> SmartRanges { get; set; } = new();
    public string Goals { get; set; } = "";
    public bool CostReport { get; set; }
    public bool UpdateCheck { get; set; } = true;
    public Negotiation Negotiation { get; set; } = Negotiation.Standard;
    public List<string> SocialSites { get; set; } = new();
    public ProtectionMode Mode { get; set; } = ProtectionMode.Strict;
    /// Windows only: Task Manager can't be opened while the block screen is up. On unless switched off.
    public bool BlockTaskManager { get; set; } = true;

    public TimeZoneInfo TimeZone => PinnedTimeZone ?? Schedule.SystemZone();

    public Config Clone() => new()
    {
        Ranges = Ranges.Select(r => r.Clone()).ToList(),
        Exempt = new HashSet<string>(Exempt, StringComparer.OrdinalIgnoreCase),
        PinnedTimeZone = PinnedTimeZone,
        ChangeWindow = ChangeWindow?.Clone(),
        SmartRanges = SmartRanges.Select(r => r.Clone()).ToList(),
        Goals = Goals, CostReport = CostReport, UpdateCheck = UpdateCheck,
        Negotiation = Negotiation, SocialSites = SocialSites.ToList(), Mode = Mode, BlockTaskManager = BlockTaskManager,
    };
}

public readonly record struct ActiveBlock(int Left, int Total)
{
    public double Progress => Total > 0 ? 1 - (double)Left / Total : 0;
}

/// Sent to the monitor each second while a sleep block is under 5 minutes away.
public sealed class PreSleepWarning
{
    public string Id { get; set; } = "";              // one per block occurrence: the panel and toast show once per Id
    public DateTimeOffset StartsAt { get; set; }      // the monitor counts down to this itself
    public int LeftSeconds { get; set; }
    public string StartsText { get; set; } = "";      // "22:30" in the schedule's time zone
    public string EndsText { get; set; } = "";        // "06:30"
}

public sealed record BlockOccurrence(string Night, BlockRange Range, DateTimeOffset StartsAt)
{
    public string Id => $"{Night} {Range.Text}";
}

public static class Schedule
{
    /// What Setup starts from on a new install. (The keyword is "changes": "change" was ignored, so
    /// installs before 0.2.0 started with no change window.)
    public const string SetupDefaults = "23:00-07:00\nchanges 07:00-08:00\n";

    /// The PC's time zone. The service swaps this for one that re-reads the system setting
    /// (TimeZoneInfo.Local is cached for the life of a process). Never reads a TZ variable.
    public static Func<TimeZoneInfo> SystemZone = () => TimeZoneInfo.Local;

    // MARK: UTC offsets

    public static readonly int[] AllOffsets = Enumerable.Range(-12, 27).Select(h => h * 60)
        .Concat(new[] { -570, -210, 210, 270, 330, 345, 390, 525, 570, 630, 765 }).OrderBy(x => x).ToArray();

    public static string OffsetLabel(int minutes)
    {
        if (minutes == 0) return "0";
        var sign = minutes > 0 ? "+" : "-";
        var a = Math.Abs(minutes);
        return a % 60 == 0 ? $"{sign}{a / 60}" : $"{sign}{a / 60}:{a % 60:00}";
    }

    public static int? ParseOffset(string s)
    {
        var t = s.Trim();
        var sign = 1;
        if (t.StartsWith('+')) t = t[1..]; else if (t.StartsWith('-')) { sign = -1; t = t[1..]; }
        var p = t.Split(':');
        if (p.Length is < 1 or > 2 || !int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out var h) || h is < 0 or > 14) return null;
        var m = 0;
        if (p.Length == 2 && (p[1].Length != 2 || !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out m) || m is < 0 or > 59)) return null;
        return sign * (h * 60 + m);
    }

    public static TimeZoneInfo FixedZone(int minutes) =>
        TimeZoneInfo.CreateCustomTimeZone($"UTC{OffsetLabel(minutes)}", TimeSpan.FromMinutes(minutes), $"UTC {OffsetLabel(minutes)}", $"UTC {OffsetLabel(minutes)}");

    public static int OffsetMinutes(TimeZoneInfo tz, DateTimeOffset now) => (int)tz.GetUtcOffset(now).TotalMinutes;

    public static string DescribeZone(Config c)
    {
        var label = OffsetLabel(OffsetMinutes(c.TimeZone, DateTimeOffset.UtcNow));
        return c.PinnedTimeZone == null ? $"this PC's time (UTC {label})" : $"UTC {label}";
    }

    // MARK: Parsing

    public static int? ParseHM(string s)
    {
        var p = s.Trim().Split(':');
        if (p.Length != 2 || !int.TryParse(p[0], out var h) || !int.TryParse(p[1], out var m) || h is < 0 or > 23 || m is < 0 or > 59) return null;
        return h * 60 + m;
    }

    public static BlockRange? ParseRange(string s)
    {
        var parts = s.Split('-');
        if (parts.Length != 2) return null;
        var a = ParseHM(parts[0]); var b = ParseHM(parts[1]);
        if (a == null || b == null || a == b) return null;
        return new BlockRange(a.Value, b.Value);
    }

    public static BlockRange? ParseDaysAndRange(IReadOnlyList<string> w)
    {
        if (w.Count == 0) return null;
        var days = new HashSet<int>();
        var i = 0;
        while (i < w.Count - 1 && Days.ParseWord(w[i]) is { } d) { days.UnionWith(d); i++; }
        if (i != w.Count - 1) return null;
        var r = ParseRange(w[i]);
        if (r == null) return null;
        r.Days = days.Count == 0 ? new HashSet<int>(Days.All) : days;
        return r;
    }

    /// Parses as written: no fallback, so Setup shows exactly what's in the file.
    public static Config Parse(string text)
    {
        var c = new Config();
        foreach (var raw in text.Split('\n', '\r'))
        {
            var line = raw.Split('#', 2)[0].Trim();
            if (line.Length == 0) continue;
            var words = line.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) continue;
            switch (words[0].ToLowerInvariant())
            {
                case "exempt":
                    foreach (var e in words.Skip(1)) c.Exempt.Add(e);
                    break;
                case "timezone":
                    if (words.Length > 1)
                    {
                        if (ParseOffset(words[1]) is { } m) c.PinnedTimeZone = FixedZone(m);
                        else if (TryZone(words[1]) is { } tz) c.PinnedTimeZone = tz;
                    }
                    break;
                case "changes":
                    if (words.Length > 1) c.ChangeWindow = ParseRange(words[1]);
                    break;
                case "smart":
                    if (ParseDaysAndRange(words.Skip(1).ToList()) is { } sr) c.SmartRanges.Add(sr);
                    break;
                case "negotiation":
                    c.Negotiation = words.Length > 1 ? NegotiationText.Parse(words[1]) : Negotiation.Standard;
                    break;
                case "updates":
                    c.UpdateCheck = !(words.Length > 1 && words[1].Equals("off", StringComparison.OrdinalIgnoreCase));
                    break;
                case "costreport":
                    c.CostReport = words.Length > 1 && words[1].Equals("weekly", StringComparison.OrdinalIgnoreCase);
                    break;
                case "social":
                    c.SocialSites = words.Skip(1).Select(w => w.ToLowerInvariant()).ToList();
                    break;
                case "goals":
                    c.Goals = line[5..].Trim();
                    break;
                case "taskmanager": // only the exact word opens it: a typo keeps it blocked
                    c.BlockTaskManager = !(words.Length > 1 && words[1].Equals("allow", StringComparison.OrdinalIgnoreCase));
                    break;
                case "mode":
                    c.Mode = words.Length > 1 && words[1].Equals("soft", StringComparison.OrdinalIgnoreCase) ? ProtectionMode.Soft : ProtectionMode.Strict;
                    break;
                default:
                    if (ParseDaysAndRange(words) is { } r) c.Ranges.Add(r);
                    break;
            }
        }
        return c;
    }

    static TimeZoneInfo? TryZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { return null; }
    }

    /// What the service enforces: a missing or broken config fails closed (23:00-07:00), not open.
    public static Config Load(string path)
    {
        string text;
        try { text = File.ReadAllText(path); } catch { text = ""; }
        var c = Parse(text);
        if (c.Ranges.Count == 0) c.Ranges.Add(new BlockRange(23 * 60, 7 * 60));
        return c;
    }

    /// What the service enforces. Before the first Activate there's no schedule, so nothing is blocked:
    /// a fresh install must never lock anyone out of its own setup (weak point W28). Once activated,
    /// a missing file means someone removed it, so that still fails closed.
    public static Config LoadEnforced(string path, bool activated) =>
        !activated && !File.Exists(path) ? new Config() : Load(path);

    public static string Serialize(Config c)
    {
        var s = new StringBuilder();
        s.Append($"# {Brand.Name} schedule, written by the app. Same format as MacBricker.\n");
        s.Append("# Blocks: [days] HH:MM-HH:MM (no days = every day). 'changes' = when settings can be changed.\n");
        s.Append("# No 'timezone' line = follow the PC's time zone.\n");
        if (c.PinnedTimeZone != null) s.Append($"timezone {OffsetLabel(OffsetMinutes(c.PinnedTimeZone, DateTimeOffset.UtcNow))}\n");
        if (c.ChangeWindow != null) s.Append($"changes {c.ChangeWindow.Text}\n");
        foreach (var e in c.Exempt.OrderBy(x => x, StringComparer.Ordinal)) s.Append($"exempt {e}\n");
        foreach (var r in c.Ranges)
        {
            var d = Days.Text(r.Days);
            s.Append(d.Length == 0 ? "" : d + " ").Append(r.Text).Append('\n');
        }
        // '#' would start a comment, and the goals must stay on one line.
        var goals = string.Join(" ", c.Goals.Replace("#", "").Split('\n', '\r').Where(x => x.Length > 0)).Trim();
        if (goals.Length > 0) s.Append($"goals {goals}\n");
        if (c.CostReport) s.Append("costreport weekly\n");
        if (!c.UpdateCheck) s.Append("updates off\n");
        if (c.Negotiation != Negotiation.Standard) s.Append($"negotiation {c.Negotiation.Raw()}\n");
        if (c.SocialSites.Count > 0) s.Append($"social {string.Join(" ", c.SocialSites)}\n");
        if (c.Mode == ProtectionMode.Soft) s.Append("mode soft\n");
        if (!c.BlockTaskManager) s.Append("taskmanager allow\n");
        foreach (var r in c.SmartRanges)
        {
            var d = Days.Text(r.Days);
            s.Append("smart ").Append(d.Length == 0 ? "" : d + " ").Append(r.Text).Append('\n');
        }
        return s.ToString();
    }

    // MARK: Time

    /// Seconds since local midnight and the weekday (1 = Sunday) in `tz`.
    public static (int Seconds, int Weekday) LocalTime(TimeZoneInfo tz, DateTimeOffset now)
    {
        var l = TimeZoneInfo.ConvertTime(now, tz);
        return (l.Hour * 3600 + l.Minute * 60 + l.Second, Days.FromDayOfWeek(l.DayOfWeek));
    }

    public static string DayString(DateTimeOffset d, TimeZoneInfo tz) =>
        TimeZoneInfo.ConvertTime(d, tz).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// The instant of local midnight on the local day containing `d`.
    public static DateTimeOffset StartOfDay(DateTimeOffset d, TimeZoneInfo tz)
    {
        var l = TimeZoneInfo.ConvertTime(d, tz);
        return AtLocal(l.Date, tz);
    }

    /// A wall-clock time in `tz` as an instant. A time skipped by a DST change moves forward an hour.
    public static DateTimeOffset AtLocal(DateTime local, TimeZoneInfo tz)
    {
        var u = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (tz.IsInvalidTime(u)) u = u.AddHours(1);
        return new DateTimeOffset(u, tz.GetUtcOffset(u));
    }

    public static ActiveBlock? Active(Config c, DateTimeOffset now, IReadOnlyList<HardVeto> vetoes)
    {
        var (nowSec, weekday) = LocalTime(c.TimeZone, now);
        ActiveBlock? best = null;
        foreach (var r in c.Ranges)
        {
            if (!r.IsActive(nowSec / 60, weekday)) continue;
            var started = r.Start < r.End || nowSec / 60 >= r.Start ? now : now.AddDays(-1);
            var night = DayString(started, c.TimeZone);
            if (vetoes.Any(v => v.Night == night && v.Start == r.Start && (v.Until == null || now < v.Until))) continue;
            var left = ((r.End * 60 - nowSec) % 86400 + 86400) % 86400;
            if (left > (best?.Left ?? -1)) best = new ActiveBlock(left, r.LengthMinutes * 60);
        }
        return best;
    }

    public static bool SmartActive(Config c, DateTimeOffset now)
    {
        var (sec, weekday) = LocalTime(c.TimeZone, now);
        return c.SmartRanges.Any(r => r.IsActive(sec / 60, weekday));
    }

    /// A sleep block would be on now but a whole-night veto lifted it. Those hours count as smart
    /// hours (decided 14 Dec 2026): the veto frees the PC from the sleep block, not from smart block.
    /// A supervised lift (a block-screen appeal) isn't this: it has its own, stricter watch.
    public static bool VetoedSleep(Config c, DateTimeOffset now, IReadOnlyList<HardVeto> vetoes) =>
        Active(c, now, Array.Empty<HardVeto>()) != null
        && Active(c, now, vetoes.Where(v => v.Scope == null).ToList()) == null;

    /// Smart block should watch now: smart hours, or a sleep block lifted by a whole-night veto.
    public static bool SmartHours(Config c, DateTimeOffset now, IReadOnlyList<HardVeto> vetoes) =>
        SmartActive(c, now) || VetoedSleep(c, now, vetoes);

    /// The supervised lift running now, if any: a block-screen appeal that holds off a block for one task.
    public static HardVeto? SupervisedLift(Config c, DateTimeOffset now, IReadOnlyList<HardVeto> vetoes)
    {
        var live = vetoes.Where(v => v.Scope != null && (v.Until ?? DateTimeOffset.MinValue) > now).ToList();
        if (live.Count == 0 || Active(c, now, vetoes.Where(v => v.Scope == null).ToList()) == null) return null;
        var (nowSec, weekday) = LocalTime(c.TimeZone, now);
        foreach (var r in c.Ranges)
        {
            if (!r.IsActive(nowSec / 60, weekday)) continue;
            var started = r.Start < r.End || nowSec / 60 >= r.Start ? now : now.AddDays(-1);
            var night = DayString(started, c.TimeZone);
            var v = live.FirstOrDefault(x => x.Night == night && x.Start == r.Start);
            if (v != null) return v;
        }
        return null;
    }

    /// The 5-minute warning before a sleep block (Windows only, 20 Dec 2026): the next block
    /// starting within `lead`, with the seconds left. None while a block is already on (including the
    /// app starting mid-block or the PC waking after the start), when that night's block was vetoed,
    /// or when a bail runs past the start (no block will appear then). Worked out from the schedule
    /// every second, so schedule, clock and time zone changes are picked up straight away.
    public static PreSleepWarning? PreSleep(Config c, DateTimeOffset now, IReadOnlyList<HardVeto> vetoes, DateTimeOffset? bailUntil, TimeSpan lead)
    {
        if (Active(c, now, vetoes) != null) return null;
        var next = Upcoming(c, 1, now).FirstOrDefault(o => o.StartsAt > now && o.StartsAt <= now + lead
            && !vetoes.Any(v => v.Scope == null && v.Night == o.Night && v.Start == o.Range.Start && (v.Until == null || v.Until > o.StartsAt)));
        if (next == null) return null;
        if (bailUntil is { } b && b > next.StartsAt) return null;
        return new PreSleepWarning
        {
            Id = next.Id,
            StartsAt = next.StartsAt,
            LeftSeconds = (int)Math.Ceiling((next.StartsAt - now).TotalSeconds),
            StartsText = Hhmm(next.StartsAt, c.TimeZone),
            EndsText = Hhmm(next.StartsAt.AddMinutes(next.Range.LengthMinutes), c.TimeZone),
        };
    }

    /// Sleep blocks starting in the next `days` days (and the one running now, if any).
    public static List<BlockOccurrence> Upcoming(Config c, int days, DateTimeOffset now)
    {
        var tz = c.TimeZone;
        var today = TimeZoneInfo.ConvertTime(now, tz).Date;
        var outList = new List<BlockOccurrence>();
        for (var offset = -1; offset <= days; offset++)
        {
            var day = today.AddDays(offset);
            var midnight = AtLocal(day, tz);
            var weekday = Days.FromDayOfWeek(day.DayOfWeek);
            foreach (var r in c.Ranges.Where(r => r.Days.Contains(weekday)))
            {
                var starts = midnight.AddMinutes(r.Start);
                var ends = starts.AddMinutes(r.LengthMinutes);
                if (ends > now) outList.Add(new BlockOccurrence(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), r, starts));
            }
        }
        return outList.OrderBy(o => o.StartsAt).ToList();
    }

    public static string FormatDuration(int s) => s >= 3600
        ? $"{s / 3600}:{s % 3600 / 60:00}:{s % 60:00}"
        : $"{s / 60:00}:{s % 60:00}";

    public static string Hhmm(int m) { var w = ((m % 1440) + 1440) % 1440; return $"{w / 60:00}:{w % 60:00}"; }

    public static string Hhmm(DateTimeOffset d, TimeZoneInfo tz) => TimeZoneInfo.ConvertTime(d, tz).ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string LengthText(int mins)
    {
        int h = mins / 60, m = mins % 60;
        if (h == 0) return $"{m}m";
        return m == 0 ? $"{h}h" : $"{h}h {m}m";
    }

    /// "Tue 9 Dec 19:00-21:00" in the schedule's time zone.
    public static string DescribeFreeTime(FreeTime f, TimeZoneInfo tz) =>
        TimeZoneInfo.ConvertTime(f.Start, tz).ToString("ddd d MMM HH:mm", CultureInfo.GetCultureInfo("en-GB"))
        + "-" + TimeZoneInfo.ConvertTime(f.End, tz).ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string DescribeVeto(HardVeto v, Config c)
    {
        var day = DateTime.TryParseExact(v.Night, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToString("ddd d MMM", CultureInfo.GetCultureInfo("en-GB")) : v.Night;
        var r = c.Ranges.FirstOrDefault(x => x.Start == v.Start);
        return $"{day} {r?.Text ?? Hhmm(v.Start)}";
    }

    /// Numeric, part by part: 2.12 is newer than 2.2 and 2.1, 3 is newer than 2.12.
    public static bool IsNewer(string a, string b)
    {
        int[] P(string s) => s.Split('.').Select(x => int.TryParse(x, out var n) ? n : 0).ToArray();
        var x = P(a); var y = P(b);
        for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var p = i < x.Length ? x[i] : 0; var q = i < y.Length ? y[i] : 0;
            if (p != q) return p > q;
        }
        return false;
    }
}
