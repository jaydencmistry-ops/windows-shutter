// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Messages between the apps and the service, over the named pipe \\.\pipe\WindowsShutter.
// One JSON object per line each way. The pipe tells the service who is calling (the client's
// Windows token), so nothing in a message is trusted about identity: no "sid" field exists.
// Every request is validated in the service (Risk: "a SYSTEM process with UI ... keep it tiny and
// validate everything").

using System.Text.Json.Nodes;

namespace Shutter.Core;

public static class Pipe
{
    public const string Name = "WindowsShutter";
    public const int MaxLine = 64 * 1024;
}

public sealed class Request
{
    public string Op { get; set; } = "";
    public JsonObject? Args { get; set; }

    public string? Str(string k, int max = 4000)
    {
        var s = Args?[k]?.GetValue<string>();
        return s == null ? null : s.Length > max ? s[..max] : s;
    }
    public bool Bool(string k) => Args?[k]?.GetValue<bool>() ?? false;
}

public sealed class Response
{
    public bool Ok { get; set; } = true;
    public string? Error { get; set; }
    public JsonNode? Data { get; set; }
    public static Response Fail(string e) => new() { Ok = false, Error = e };
    public static Response With(object? d) => new() { Data = d == null ? null : JsonNode.Parse(Json.Serialize(d)) };
}

/// Operation names. Who may call each is enforced in the service's PipeServer.
public static class Ops
{
    // Monitor (runs as the user, in their session)
    public const string MonitorTick = "monitor.tick";       // -> MonitorTickReply
    public const string Activity = "monitor.activity";      // args: activity
    public const string Appeal = "monitor.appeal";          // args: text
    public const string Dismiss = "monitor.dismiss";
    // Block screen (runs as SYSTEM in the user's session)
    public const string BlockStatus = "block.status";       // args: session -> BlockStatusReply
    public const string AppealVeto = "block.appeal";        // args: session, text
    public const string Bail = "bail";                      // test installs only
    // Setup (runs as the user; save and uninstall need an elevated admin caller)
    public const string Status = "setup.status";
    public const string Save = "setup.save";                // args: config (text), key?, variant
    public const string Update = "setup.update";            // args: msiPath
    public const string Uninstall = "setup.uninstall";
    public const string RequestFree = "setup.free";         // args: text
    public const string PlaceFree = "setup.placefree";      // args: list of free times (timeline edits)
    public const string RequestVeto = "setup.veto";         // args: text
    public const string CancelBail = "setup.cancelbail";
    public const string SetCategory = "setup.category";     // args: key, category ("" forgets)
    public const string TestKey = "setup.testkey";          // args: key
    public const string Admins = "setup.admins";
    public const string CollectLogs = "setup.collectlogs";  // zips logs to the caller's Desktop for the tester
}

public sealed class MonitorTickReply
{
    public bool NeedActivity { get; set; }
    public Smart.PanelSnapshot? Panel { get; set; }
    public Smart.Notice? Notice { get; set; }
    public PreSleepWarning? PreSleep { get; set; }
    public DateTimeOffset? SocialUntil { get; set; }
    public List<string> SocialSites { get; set; } = new();
    public bool CloseUnsupportedBrowsers { get; set; }
}

public sealed class BlockStatusReply
{
    public bool Block { get; set; }
    public bool Cooldown { get; set; }
    public int Left { get; set; }
    public int Total { get; set; }
    public string UnlockAt { get; set; } = "";
    public string Clock { get; set; } = "";
    public bool VetoOffered { get; set; }
    public string? VetoReply { get; set; }
    public bool VetoBusy { get; set; }
    public bool TestBuild { get; set; }
    /// Settings > Block Task Manager is off: let it open, above the block screen.
    public bool AllowTaskManager { get; set; }
    /// Soft mode: "Shutter was forced open at 23:14 on Tuesday" lines since the last block.
    public List<string> TamperNotes { get; set; } = new();
}

public sealed class StatusReply
{
    public bool Installed { get; set; }
    public string Version { get; set; } = "";
    public string ConfigText { get; set; } = "";
    public bool HasKey { get; set; }
    /// Whose key is installed: "claude", "openai", "subscription" or "" (never the key itself).
    public string KeyKind { get; set; } = "";
    public bool TestInstall { get; set; }
    public bool Locked { get; set; }
    public string LockedOpens { get; set; } = "";
    public string LockedWindow { get; set; } = "";
    public DateTimeOffset? BailUntil { get; set; }
    public bool Exempt { get; set; }
    public bool BlockingNow { get; set; }
    public string Status { get; set; } = "";
    public List<FreeTime> FreeTimes { get; set; } = new();
    public int FreeRemaining { get; set; }
    public List<string> Vetoes { get; set; } = new();
    public int VetoesRemaining { get; set; }
    public string VetoNote { get; set; } = "";
    public List<SavedCategory> Categories { get; set; } = new();
    public string SpendText { get; set; } = "";
    public List<string> Tamper { get; set; } = new();
    public string? TamperProblem { get; set; }
    public string SmartLogPath { get; set; } = "";
    public bool SubscriptionEnabled { get; set; }
    public SubscriptionOptions? Subscription { get; set; }
    public WindowsRelease? Latest { get; set; }
    public string UserSid { get; set; } = "";
    public bool CallerIsAdmin { get; set; }
    /// The signed-in account is in Administrators (strict mode wants a Standard account).
    public bool AccountIsAdmin { get; set; }
    public string Mode { get; set; } = "strict";
}

public sealed class AdminAccount
{
    public string Sid { get; set; } = "";
    public string Name { get; set; } = "";
}
