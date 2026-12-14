// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Where everything lives. Unlike the Mac version, smart block state, free times, categories and
// usage live in ProgramData and are written only by the service (README "Known holes": on the Mac
// they sit in user-owned files that deleting resets). Users get read access to their own folder.
//
// C:\ProgramData\WindowsShutter\            SYSTEM + Administrators: full. Users: read.
//   schedule.conf  variant  usage-root.json  bail.json
//   apikey.dat     (DPAPI machine scope; ACL SYSTEM only)
//   tamper.log     (hash chained, see TamperLog)
//   veto.log       service.log
//   users\<SID>\   SYSTEM + Administrators: full. That user: read.
//     smart-state.json  vetoes.json  categories.json  free-times.json  free-ledger.json  usage.json  smart.log

namespace Shutter.Core;

public sealed class Paths(string root)
{
    public static Paths Default => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "WindowsShutter"));

    public string Root { get; } = root;
    public string Config => Path.Combine(Root, "schedule.conf");
    public string Variant => Path.Combine(Root, "variant");
    public string ApiKey => Path.Combine(Root, "apikey.dat");
    public string RootUsage => Path.Combine(Root, "usage-root.json");
    public string Bail => Path.Combine(Root, "bail.json");
    public string Tamper => Path.Combine(Root, "tamper.log");
    public string VetoLog => Path.Combine(Root, "veto.log");
    public string ServiceLog => Path.Combine(Root, "service.log");
    public string DeviceId => Path.Combine(Root, "device-id");
    public string Subscription => Path.Combine(Root, "subscription.json");
    public string Hosts => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");

    public string UserDir(string sid) => Path.Combine(Root, "users", Sanitize(sid));
    public string SmartState(string sid) => Path.Combine(UserDir(sid), "smart-state.json");
    public string Categories(string sid) => Path.Combine(UserDir(sid), "categories.json");
    public string FreeTimes(string sid) => Path.Combine(UserDir(sid), "free-times.json");
    /// Free times that have started: kept so deleting old ones can't reset the monthly limit.
    public string FreeLedger(string sid) => Path.Combine(UserDir(sid), "free-ledger.json");
    public string Usage(string sid) => Path.Combine(UserDir(sid), "usage.json");
    /// Vetoes are per user here (the Mac has one user per install). An appeal by one account never lifts another's block.
    public string Vetoes(string sid) => Path.Combine(UserDir(sid), "vetoes.json");
    public string SmartLog(string sid) => Path.Combine(UserDir(sid), "smart.log");

    /// SIDs are S-1-5-21-...; anything else is refused so a crafted "SID" can't walk out of the folder.
    public static string Sanitize(string sid) =>
        sid.Length is > 4 and < 200 && sid.StartsWith("S-1-") && sid.All(c => char.IsAsciiDigit(c) || c == '-' || c == 'S')
            ? sid : throw new ArgumentException("Not a SID", nameof(sid));

    public bool IsTestInstall() =>
        (File.Exists(Variant) ? File.ReadAllText(Variant).Trim() : "") == "test";
}

/// Text logs kept under about 1 MB each: the previous one becomes *.old.log.
public static class TextLog
{
    public static Func<DateTimeOffset> Now = () => DateTimeOffset.Now;

    public static void Append(string path, string line)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var fi = new FileInfo(path);
            if (fi.Exists && fi.Length > 1_000_000)
            {
                var old = Path.ChangeExtension(path, ".old.log");
                File.Delete(old);
                File.Move(path, old);
            }
            File.AppendAllText(path, $"{Now():yyyy-MM-dd HH:mm:ss}  {line}\n");
        }
        catch { /* logging must never take the service down */ }
    }
}
