// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// The tamper record (soft mode's whole point, and kept in strict mode too). Every bypass the
// service can see goes here: service stopped or killed, block screen killed, policies removed,
// clock or zone changed, hosts entries removed. An admin can delete or edit the file, but each
// line carries a hash of the one before and the last hash is mirrored in the registry, so a
// missing, edited or rewound log is itself recorded on the next start.

using System.Security.Cryptography;
using System.Text;

namespace Shutter.Core;

public sealed record TamperEntry(DateTimeOffset At, string Kind, string Detail);

public sealed class TamperLog(string path, Func<string?> readAnchor, Action<string> writeAnchor)
{
    public static Func<DateTimeOffset> Now = () => DateTimeOffset.UtcNow;
    const string Genesis = "0000000000000000";

    static string Hash(string prev, string body) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(prev + "|" + body)))[..16].ToLowerInvariant();

    /// Reads and checks the chain. Returns entries and a problem, if the file was edited, cut or deleted.
    public (List<TamperEntry> Entries, string? Problem) Verify()
    {
        var anchor = readAnchor();
        if (!File.Exists(path))
            return (new(), anchor is null or Genesis ? null : "the tamper record was deleted");
        var entries = new List<TamperEntry>();
        var prev = Genesis;
        foreach (var line in File.ReadAllLines(path).Where(l => l.Length > 0))
        {
            // <hash>\t<iso time>\t<kind>\t<detail>
            var p = line.Split('\t', 4);
            if (p.Length != 4 || Hash(prev, string.Join('\t', p[1..])) != p[0]) return (entries, "the tamper record was edited");
            if (DateTimeOffset.TryParse(p[1], out var at)) entries.Add(new TamperEntry(at, p[2], p[3]));
            prev = p[0];
        }
        if (anchor != null && anchor != prev) return (entries, "the tamper record was cut short or replaced");
        return (entries, null);
    }

    public void Record(string kind, string detail)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var prev = Genesis;
        if (File.Exists(path))
        {
            var last = File.ReadLines(path).LastOrDefault(l => l.Length > 0);
            if (last != null) prev = last.Split('\t', 2)[0];
        }
        var body = $"{Now():yyyy-MM-dd'T'HH:mm:ss'Z'}\t{Clean(kind)}\t{Clean(detail)}";
        var h = Hash(prev, body);
        File.AppendAllText(path, $"{h}\t{body}\n");
        writeAnchor(h);
    }

    /// On start: a broken chain is recorded (and the file restarted from a fresh chain, so it stays usable).
    public string? CheckOnStart()
    {
        var (entries, problem) = Verify();
        if (problem == null) return null;
        var kept = path + $".broken-{Now():yyyyMMddHHmmss}";
        try { if (File.Exists(path)) File.Move(path, kept); } catch { }
        writeAnchor(Genesis);
        Record("record-tampered", problem + (File.Exists(kept) ? $" (old copy kept as {Path.GetFileName(kept)})" : ""));
        return problem;
    }

    static string Clean(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
}

/// Kinds, so Setup and the block screen can word them.
public static class TamperKinds
{
    public const string ServiceStopped = "service-stopped";      // stopped or killed without a clean shutdown
    public const string BlockerKilled = "blocker-killed";
    public const string MonitorKilled = "monitor-killed";
    public const string LoggedOut = "logged-out";                // the watchdog logged someone out
    public const string ClockChanged = "clock-changed";
    public const string ZoneChanged = "zone-changed";
    public const string PolicyRemoved = "policy-removed";
    public const string HostsEdited = "hosts-edited";
    public const string PrivilegeRestored = "tz-privilege-restored";
    public const string ConfigEdited = "config-edited";           // schedule.conf changed other than through the service
    public const string RecordTampered = "record-tampered";
    public const string SafeModeBoot = "safe-mode";

    public static string Describe(TamperEntry e, TimeZoneInfo tz)
    {
        var when = TimeZoneInfo.ConvertTime(e.At, tz).ToString("HH:mm 'on' dddd", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));
        return e.Kind switch
        {
            ServiceStopped => $"Windows Shutter was stopped at {when}",
            BlockerKilled => $"The block screen was forced closed at {when}",
            MonitorKilled => $"Smart block was forced closed at {when}",
            LoggedOut => $"Signed out for closing the block screen at {when}",
            ClockChanged => $"The clock was changed at {when}",
            ZoneChanged => $"The time zone was changed at {when}",
            PolicyRemoved => $"A lock setting was removed at {when}",
            HostsEdited => $"The social lock's block list was edited at {when}",
            PrivilegeRestored => $"Time zone changes were re-allowed at {when}",
            ConfigEdited => $"The schedule file was edited by hand at {when}",
            RecordTampered => $"This record was tampered with ({e.Detail}), noticed at {when}",
            SafeModeBoot => $"Started in Safe Mode at {when}",
            _ => $"{e.Kind} at {when}",
        };
    }
}
