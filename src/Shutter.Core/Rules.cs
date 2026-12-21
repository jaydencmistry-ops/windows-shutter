// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Free time, vetoes, social lock, saved categories, usage: the records and the limits on them.
// Ported from MacBricker's Config.swift. The limits are enforced here, in code, never left to a model.

using System.Text.Json.Serialization;

namespace Shutter.Core;

public static class Limits
{
    // Bail (test builds only)
    public const int BailUnlockMinutes = 30;
    // Windows only: warn this long before a sleep block starts, so the PC can be shut down first
    public const int PreSleepWarningMinutes = 5;
    // Free time: pauses smart block only; hard blocks still apply
    public const int FreeTimeLeadMinutes = 60;
    public const int FreeTimeMaxHours = 12;
    public const int FreeTimeMaxDaysAhead = 7;
    public const int FreeTimeMaxBooked = 3;
    public const int FreeTimeWindowDays = 30;
    public const int FreeTimeMaxPerWindow = 6;
    // Vetoes: the AI can lift ONE sleep block for a very good reason
    public const int VetoLeadMinutes = 60;
    public const int VetoMaxDaysAhead = 7;
    public const int VetoWindowDays = 30;
    public const int VetoMaxPerWindow = 3;
    public const int VetoRequestsPerDay = 3;
    // Social lock
    public const int SocialLockMinutes = 30;
    // Smart block explanations a day; a free follow-up answer does not count
    public const int AppealsPerDay = 6; // was 4 (raised 14 Dec 2026)
    // Smart block timing (Smart.swift)
    public static readonly (double Min, double Max) CheckGapSeconds = (40, 80);
    public const int StrikesToWarn = 2;                      // unproductive checks within StrikeWindow before a warning
    public static readonly TimeSpan StrikeWindow = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan WarningMemory = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan MinResumed = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan WarningLength = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan CooldownLength = TimeSpan.FromMinutes(10);
    // At 0:00 one last look at the screen decides: back on task pauses the warning, anything else locks.
    // If that look takes longer than this (AI slow, monitor not answering), it locks as before.
    public static readonly TimeSpan FinalCheckTimeout = TimeSpan.FromSeconds(12);
    public static readonly TimeSpan CategoryRefresh = TimeSpan.FromDays(30);
    // Watchdog: a block screen or monitor that keeps dying during a block logs the user out
    public const int MaxMisses = 3;
}

public sealed record FreeTime(DateTimeOffset Start, DateTimeOffset End, string Reason)
{
    [JsonPropertyName("start")] public DateTimeOffset Start { get; init; } = Start;
    [JsonPropertyName("end")] public DateTimeOffset End { get; init; } = End;
    [JsonPropertyName("reason")] public string Reason { get; init; } = Reason;
}

public sealed class HardVeto
{
    [JsonPropertyName("night")] public string Night { get; set; } = "";   // yyyy-MM-dd the block starts on
    [JsonPropertyName("start")] public int Start { get; set; }            // the block's start, minutes since midnight
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
    [JsonPropertyName("granted")] public DateTimeOffset Granted { get; set; }
    // A block-screen appeal lifts the block only until a time, for one task, watched by smart block.
    [JsonPropertyName("until")] public DateTimeOffset? Until { get; set; }
    [JsonPropertyName("scope")] public string? Scope { get; set; }
    /// One per grant: a re-appeal is a new lift.
    [JsonIgnore] public string Key => $"{Night} {Start} {Granted.ToUnixTimeSeconds()}";
}

public sealed class Allowance
{
    [JsonPropertyName("scope")] public string Scope { get; set; } = "";
    [JsonPropertyName("until")] public DateTimeOffset Until { get; set; }
}

public sealed class FollowUp
{
    [JsonPropertyName("explanation")] public string Explanation { get; set; } = "";
    [JsonPropertyName("reply")] public string Reply { get; set; } = "";
}

[JsonConverter(typeof(JsonStringEnumConverter<Category>))]
public enum Category
{
    [JsonStringEnumMemberName("productive")] Productive,
    [JsonStringEnumMemberName("either")] Either,
    [JsonStringEnumMemberName("unproductive")] Unproductive,
}

public sealed class SavedCategory
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";        // "app:<exe>" or "web:<host>"
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("category")] public Category Category { get; set; }
    [JsonPropertyName("saved")] public DateTimeOffset Saved { get; set; }
}

public sealed class UsageDay
{
    [JsonPropertyName("day")] public string Day { get; set; } = "";
    [JsonPropertyName("purpose")] public string Purpose { get; set; } = ""; // check, appeal, free, veto
    [JsonPropertyName("calls")] public int Calls { get; set; }
    [JsonPropertyName("cost")] public double Cost { get; set; }
}

public static class Rules
{
    public static readonly string[] DefaultSocialSites =
        { "youtube.com", "instagram.com", "reddit.com", "pinterest.com", "tiktok.com", "x.com",
          "twitter.com", "facebook.com", "snapchat.com", "threads.net", "tumblr.com", "twitch.tv" };

    /// Sites that are almost always a time sink: one unproductive check warns straight away,
    /// and they still count when the AI can't be reached.
    public static readonly string[] TimeSinkHosts = { "reddit.com", "youtube.com", "x.com", "twitter.com", "tiktok.com", "instagram.com" };

    public static string? Host(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var u = url.Contains("://") ? url : "https://" + url; // UI Automation often drops the scheme
        return Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? uri.Host.ToLowerInvariant() : null;
    }

    public static bool IsSocial(string url, IEnumerable<string> sites)
    {
        var host = Host(url);
        return host != null && sites.Any(s => host == s || host.EndsWith("." + s));
    }

    public static bool IsTimeSink(string url) => IsSocial(url, TimeSinkHosts);

    /// "www.reddit.com" and "old.reddit.com" share reddit.com's label; other subdomains are kept apart.
    public static string? CategoryHost(string url)
    {
        var host = Host(url);
        if (host == null) return null;
        foreach (var p in new[] { "www.", "m.", "old.", "mobile." }) if (host.StartsWith(p)) return host[p.Length..];
        return host;
    }

    // MARK: Change window and bail

    /// Whether the user with `sid` may change settings now. `bailUntil` is the service's own record
    /// (never a file the user can write), and only counts on a test install.
    public static bool CanChange(Config c, string sid, DateTimeOffset now, DateTimeOffset? bailUntil)
    {
        if (c.Exempt.Contains(sid)) return true;
        if (bailUntil != null && bailUntil > now) return true;
        if (c.ChangeWindow == null) return true;
        return c.ChangeWindow.Contains(Schedule.LocalTime(c.TimeZone, now).Seconds / 60);
    }

    // MARK: Free time

    /// Free times in `list` that keep to the booking limits, counting the ledger (started ones the
    /// service recorded). Anything else was written by hand and is ignored.
    public static List<FreeTime> AllowedFreeTimes(IEnumerable<FreeTime> list, IReadOnlyList<FreeTime> ledger)
    {
        var window = TimeSpan.FromDays(Limits.FreeTimeWindowDays);
        var counted = ledger.Select(f => f.Start).ToList();
        var outList = new List<FreeTime>();
        foreach (var f in list.OrderBy(f => f.Start))
        {
            if (f.End <= f.Start || f.End - f.Start > TimeSpan.FromHours(Limits.FreeTimeMaxHours)) continue;
            if (ledger.Contains(f)) { outList.Add(f); continue; }
            if (counted.Count(s => (f.Start - s).Duration() < window) >= Limits.FreeTimeMaxPerWindow) continue;
            counted.Add(f.Start);
            outList.Add(f);
        }
        return outList;
    }

    public static (int Left, DateTimeOffset? NextFree) FreeTimesLeft(IReadOnlyList<FreeTime> all, IReadOnlyList<FreeTime> ledger, DateTimeOffset now)
    {
        var window = TimeSpan.FromDays(Limits.FreeTimeWindowDays);
        var counted = all.Select(f => f.Start).Concat(ledger.Select(f => f.Start)).Distinct()
            .Where(s => now - s < window).OrderBy(s => s).ToList();
        var left = Math.Max(Limits.FreeTimeMaxPerWindow - counted.Count, 0);
        DateTimeOffset? next = left == 0 ? counted.SkipLast(Limits.FreeTimeMaxPerWindow - 1).LastOrDefault() + window : null;
        return (left, next);
    }

    public static FreeTime? FreeNow(IEnumerable<FreeTime> list, DateTimeOffset now) => list.FirstOrDefault(f => f.Start <= now && now < f.End);

    // MARK: Vetoes

    public static (int Left, DateTimeOffset? NextFree) VetoesLeft(IReadOnlyList<HardVeto> vetoes, DateTimeOffset now)
    {
        var window = TimeSpan.FromDays(Limits.VetoWindowDays);
        var recent = vetoes.Select(v => v.Granted).Where(g => now - g < window).OrderBy(g => g).ToList();
        var left = Math.Max(Limits.VetoMaxPerWindow - recent.Count, 0);
        DateTimeOffset? next = left == 0 ? recent.SkipLast(Limits.VetoMaxPerWindow - 1).LastOrDefault() + window : null;
        return (left, next);
    }

    // MARK: Spend

    /// USD per million tokens (input, output), first-party prices. Same table as the Mac app.
    public static readonly Dictionary<string, (double In, double Out)> ModelPrices = new()
    {
        ["claude-haiku-5-5"] = (0.10, 0.50),
        ["claude-sonnet-5-6"] = (2.00, 10.00),
        ["claude-sonnet-5-5"] = (2.00, 10.00),
        ["claude-sonnet-5"] = (2.00, 10.00),
        ["claude-opus-5-6"] = (4.00, 20.00),
        ["claude-opus-5-5"] = (4.00, 20.00),
        ["claude-opus-5"] = (5.00, 25.00),
        ["claude-opus-4-8"] = (5.00, 25.00),
        ["gpt-6-luna"] = (0.10, 0.50),
        ["gpt-6.2-sol"] = (2.00, 10.00),
        ["gpt-6.3-astra"] = (8.00, 40.00),
    };

    public static double Cost(string model, long input, long output)
    {
        var price = ModelPrices.TryGetValue(model, out var p) ? p
            : ModelPrices.FirstOrDefault(kv => model.StartsWith(kv.Key)).Value is var q && q != default ? q : (5, 25);
        return (input * price.In + output * price.Out) / 1_000_000;
    }

    public static string Dollars(double x) => x is > 0 and < 0.01 ? "under $0.01" : $"${x:0.00}";
}
