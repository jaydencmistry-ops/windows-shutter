// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Setup's state: the schedule being edited, what the service reports, undo/redo. Mirrors the
// Mac Setup's Model. The app never writes ProgramData itself: every change goes through the
// service, which checks the change window (MacBricker weak point: settings had to stay locked
// outside the window whatever the app did).

using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;
using Shutter.Core;

namespace Shutter.Setup;

public enum Tab { Schedule, Smart, TimeOff, Settings }
public enum Kind { Sleep, Smart, Free, Change }

/// A sleep block or smart hours row being edited. The id keeps a selection across undo and drags.
public sealed class Row
{
    public Guid Id = Guid.NewGuid();
    public int Start, End;
    public HashSet<int> Days = new(Core.Days.All);
    public Row Clone() => new() { Id = Id, Start = Start, End = End, Days = new(Days) };
    public BlockRange Range => new(Start, End, Days);
    public static Row From(BlockRange r) => new() { Start = r.Start, End = r.End, Days = new(r.Days) };
}

/// What's selected on the timeline: a row by id, the change window, or a free time by index.
public sealed record Sel(Kind Kind, Guid Id = default, int Free = -1);

public sealed class Model
{
    public event Action? Changed;
    public void Touch() => Changed?.Invoke();

    public readonly PipeClient Pipe = new();
    public StatusReply? S;
    /// Stands in for the service when taking pictures of the screens (tools/Shutter.Snapshots).
    public Func<StatusReply?>? Demo;

    // Being edited
    public List<Row> Rows = new();
    public List<Row> SmartRows = new();
    public bool UseChangeWindow;
    public Row ChangeWindow = new() { Start = 17 * 60, End = 21 * 60 };
    public List<FreeTime> FreeTimes = new();
    public string Goals = "", ApiKey = "", SocialText = "";
    public bool SocialOn, CostReport, UpdateCheck = true, TestMode = true, BlockTaskManager = true;
    public Negotiation Negotiation = Negotiation.Standard;
    public ProtectionMode Mode = ProtectionMode.Strict;
    public string Exempt = "";          // a SID, or ""
    public int? Offset;                  // pinned UTC offset in minutes
    public string Appearance = Prefs.Get("appearance", "system");

    public Tab Tab = Tab.Schedule;
    public Sel? Selection;
    public bool Onboarding;
    public int ObStep;
    public string? Message, Problem;
    public string FreeRequest = "", FreeReply = "", VetoRequest = "", VetoReply = "";
    public bool Asking, AskingVeto, Busy;
    public List<AdminAccount> Admins = new();

    public bool Installed => S?.Installed ?? false;
    public bool Locked => S?.Locked ?? false;
    public string LockedOpens => S?.LockedOpens ?? "";
    public bool HasKey => S?.HasKey ?? false;
    public Config Installed_ = new();
    public bool SmartInstalled => Installed_.SmartRanges.Count > 0;
    public Negotiation InstalledNegotiation => Installed_.Negotiation;
    public TimeZoneInfo Zone => Offset is { } m ? Schedule.FixedZone(m) : Schedule.SystemZone();

    // ---------- Loading ----------

    public async Task Refresh(bool reloadEdits)
    {
        var s = Demo != null ? Demo() : await Pipe.Get<StatusReply>(Ops.Status);
        S = s;
        if (s == null) { Problem = "The Windows Shutter service isn't running. Reinstall, or restart the PC."; Touch(); return; }
        Problem = null;
        Installed_ = Schedule.Parse(s.ConfigText);
        if (reloadEdits) Load(s.Installed ? Installed_ : Defaults(), s);
        FreeTimes = s.FreeTimes.ToList();
        Validate();
        Touch();
    }

    public static Config Defaults() => Schedule.Parse("23:00-07:00\nchange 17:00-21:00\n");

    void Load(Config c, StatusReply s)
    {
        Rows = c.Ranges.Select(Row.From).ToList();
        SmartRows = c.SmartRanges.Select(Row.From).ToList();
        UseChangeWindow = c.ChangeWindow != null;
        ChangeWindow = c.ChangeWindow is { } w ? Row.From(w) : new Row { Start = 17 * 60, End = 21 * 60 };
        Goals = c.Goals; CostReport = c.CostReport; UpdateCheck = c.UpdateCheck;
        Negotiation = c.Negotiation; Mode = c.Mode; BlockTaskManager = c.BlockTaskManager;
        SocialOn = c.SocialSites.Count > 0;
        SocialText = string.Join(", ", c.SocialSites.Count > 0 ? c.SocialSites : Rules.DefaultSocialSites.ToList());
        Exempt = c.Exempt.FirstOrDefault() ?? "";
        Offset = c.PinnedTimeZone is { } z ? (int)z.BaseUtcOffset.TotalMinutes : null;
        TestMode = !s.Installed || s.TestInstall;
        undo.Clear(); redo.Clear();
        Selection = null;
    }

    public Config Build() => new()
    {
        Ranges = Rows.Where(r => r.Start != r.End && r.Days.Count > 0).Select(r => r.Range).ToList(),
        SmartRanges = SmartRows.Where(r => r.Start != r.End && r.Days.Count > 0).Select(r => r.Range).ToList(),
        ChangeWindow = UseChangeWindow ? new BlockRange(ChangeWindow.Start, ChangeWindow.End) : null,
        Goals = Goals.Trim(), CostReport = CostReport, UpdateCheck = UpdateCheck,
        Negotiation = Negotiation, Mode = Mode, BlockTaskManager = BlockTaskManager,
        SocialSites = SocialOn ? SocialText.Split(',', ' ', '\n').Select(x => x.Trim().ToLowerInvariant()).Where(x => x.Contains('.')).Distinct().ToList() : new(),
        Exempt = Exempt.Length > 0 ? new(new[] { Exempt }, StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase),
        PinnedTimeZone = Offset is { } m ? Schedule.FixedZone(m) : null,
    };

    /// Same checks as the Mac's `problem`: Save stays off while any is true.
    public void Validate()
    {
        if (S == null) return;
        Problem = Rows.Count == 0 ? "Add a sleep block."
            : SmartRows.Count > 0 && !HasKey && ApiKey.Trim().Length == 0 ? "Smart block needs an API key (Smart block tab)."
            : ApiKey.Trim().Length > 0 && !(ApiKey.Trim().StartsWith("sk-") || ApiKey.Trim().StartsWith("mbs_")) ? "That doesn't look like an API key."
            : UseChangeWindow && ChangeWindow.Start == ChangeWindow.End ? "The change window needs a length."
            : !UseChangeWindow && !TestMode && Exempt.Length == 0 ? "With no change window, no testing mode and no exempt account there's no way to change anything. Add one."
            : null;
    }

    public bool BlockOnNow => Schedule.Active(Build(), DateTimeOffset.UtcNow, Array.Empty<HardVeto>()) != null;

    // ---------- Undo ----------

    sealed record Snap(List<Row> Rows, List<Row> Smart, bool UseCW, Row CW);
    readonly Stack<Snap> undo = new(), redo = new();
    Snap Take() => new(Rows.Select(r => r.Clone()).ToList(), SmartRows.Select(r => r.Clone()).ToList(), UseChangeWindow, ChangeWindow.Clone());
    void Put(Snap s)
    {
        Rows = s.Rows.Select(r => r.Clone()).ToList(); SmartRows = s.Smart.Select(r => r.Clone()).ToList();
        UseChangeWindow = s.UseCW; ChangeWindow = s.CW.Clone();
        if (Selection is { } sel && sel.Kind is Kind.Sleep or Kind.Smart && Find(sel) == null) Selection = null;
        if (Selection?.Kind == Kind.Free) Selection = null;
    }
    public void Checkpoint() { undo.Push(Take()); if (undo.Count > 100) { var keep = undo.Take(100).Reverse().ToList(); undo.Clear(); foreach (var k in keep) undo.Push(k); } redo.Clear(); }
    public void Undo() { if (Locked || undo.Count == 0) { Beep(); return; } redo.Push(Take()); Put(undo.Pop()); Edited(); }
    public void Redo() { if (Locked || redo.Count == 0) { Beep(); return; } undo.Push(Take()); Put(redo.Pop()); Edited(); }
    public object Snapshot() => Take();
    public void Restore(object s) => Put((Snap)s);
    public static void Beep() => System.Media.SystemSounds.Beep.Play();
    public void Edited() { Message = null; Validate(); Touch(); }

    // ---------- Timeline edits (the Mac's rules) ----------

    public const int Snap10 = 10;
    public static int Wrap(int m) => ((m % 1440) + 1440) % 1440;
    public static int DefaultLength(Kind k) => k switch { Kind.Sleep => 8 * 60, Kind.Change => 4 * 60, _ => 2 * 60 };

    public Row? Find(Sel s) => s.Kind switch
    {
        Kind.Sleep => Rows.FirstOrDefault(r => r.Id == s.Id),
        Kind.Smart => SmartRows.FirstOrDefault(r => r.Id == s.Id),
        Kind.Change => ChangeWindow,
        _ => null,
    };

    public (int A, int B)? RangeOf(Sel s)
    {
        if (s.Kind == Kind.Free)
        {
            if (s.Free < 0 || s.Free >= FreeTimes.Count) return null;
            var f = FreeTimes[s.Free];
            var a = TimeZoneInfo.ConvertTime(f.Start, Zone); var b = TimeZoneInfo.ConvertTime(f.End, Zone);
            return (a.Hour * 60 + a.Minute, b.Hour * 60 + b.Minute);
        }
        return Find(s) is { } r ? (r.Start, r.End) : null;
    }

    public void SetRange(Sel s, int a, int b)
    {
        if (Find(s) is { } r) { r.Start = Wrap(a); r.End = Wrap(b); }
    }

    /// A day has one sleep block: giving one to this block takes it from the others.
    public void SetDays(Sel s, HashSet<int> days)
    {
        if (s.Kind == Kind.Sleep)
        {
            foreach (var r in Rows.Where(r => r.Id != s.Id)) r.Days.ExceptWith(days);
            Rows.RemoveAll(r => r.Id != s.Id && r.Days.Count == 0);
        }
        if (Find(s) is { } me && s.Kind != Kind.Change) me.Days = new(days);
    }

    /// One day of a block dragged to another day: a block on several days leaves the others.
    public Sel? MoveDay(Sel s, int from, int to, Guid newId)
    {
        if (s.Kind is not (Kind.Sleep or Kind.Smart) || Find(s) is not { } r || !r.Days.Contains(from)) return null;
        if (r.Days.Count == 1) { SetDays(s, new() { to }); return s; }
        r.Days.Remove(from);
        var copy = r.Clone(); copy.Id = newId; copy.Days = new() { to };
        (s.Kind == Kind.Sleep ? Rows : SmartRows).Add(copy);
        var ns = s with { Id = newId };
        SetDays(ns, new() { to });
        return ns;
    }

    public void AddBlock(Kind k, int weekday, int m)
    {
        var end = Wrap(m + DefaultLength(k));
        switch (k)
        {
            case Kind.Sleep:
            {
                var r = new Row { Start = m, End = end, Days = new() { weekday } };
                Rows.Add(r); var s = new Sel(Kind.Sleep, r.Id); SetDays(s, new() { weekday }); Selection = s; break;
            }
            case Kind.Smart:
            {
                var r = new Row { Start = m, End = end, Days = new() { weekday } };
                SmartRows.Add(r); Selection = new Sel(Kind.Smart, r.Id); break;
            }
            case Kind.Change:
            {
                var len = UseChangeWindow ? Wrap(ChangeWindow.End - ChangeWindow.Start) : DefaultLength(k);
                UseChangeWindow = true; ChangeWindow.Start = m; ChangeWindow.End = Wrap(m + len);
                Selection = new Sel(Kind.Change); break;
            }
            case Kind.Free:
                FreeRequest = $"Free me {Days.Cap(Days.Names[weekday - 1])} {Schedule.Hhmm(m)} to {Schedule.Hhmm(end)}: ";
                Tab = Tab.TimeOff; break;
        }
    }

    public bool CanRemove(Sel s) => s.Kind != Kind.Change;

    public async void Remove(Sel s)
    {
        if (!CanRemove(s) || Locked) return;
        if (s.Kind == Kind.Free) { if (s.Free >= 0 && s.Free < FreeTimes.Count) { var l = FreeTimes.ToList(); l.RemoveAt(s.Free); await CommitFree(l); } Selection = null; Touch(); return; }
        Checkpoint();
        Rows.RemoveAll(r => s.Kind == Kind.Sleep && r.Id == s.Id);
        SmartRows.RemoveAll(r => s.Kind == Kind.Smart && r.Id == s.Id);
        Selection = null;
        Edited();
    }

    /// Free time placed on the timeline while settings are open: booked by the service straight away.
    public async Task CommitFree(List<FreeTime> list)
    {
        var r = await Pipe.Call(Ops.PlaceFree, new { list });
        if (r is { Ok: true, Data: { } d }) FreeTimes = Json.Deserialize<List<FreeTime>>(d.ToJsonString()) ?? FreeTimes;
        else Message = r?.Error ?? "Couldn't reach the service.";
        await Refresh(false);
    }

    // ---------- Actions ----------

    /// Activate or Save changes. Needs an administrator: Setup relaunches itself elevated for this call only.
    public async Task<string?> Save()
    {
        Validate();
        if (Problem != null) return Problem;
        Busy = true; Touch();
        try
        {
            var r = await Elevated.Call(Ops.Save, new { config = Schedule.Serialize(Build()), key = ApiKey.Trim(), variant = TestMode ? "test" : "release" });
            if (r == null) return "Cancelled. Saving needs an administrator's password.";
            if (!r.Ok) return r.Error ?? "Couldn't save.";
            var cleared = r.Data?["cleared"]?.GetValue<bool>() ?? false;
            ApiKey = "";
            await Refresh(true);
            Message = Installed ? (cleared ? "Saved. Your goals changed, so the saved apps and sites list was cleared." : "Saved.") : "Activated.";
            return null;
        }
        finally { Busy = false; Touch(); }
    }

    public async Task<string?> Uninstall()
    {
        var r = await Elevated.Call(Ops.Uninstall, null);
        return r == null ? "Cancelled." : r.Ok ? null : r.Error;
    }

    public async Task AskFree()
    {
        if (FreeRequest.Trim().Length == 0 || Asking) return;
        Asking = true; FreeReply = ""; Touch();
        var r = await Pipe.Call(Ops.RequestFree, new { text = FreeRequest.Trim() }, timeout: TimeSpan.FromSeconds(90));
        Asking = false;
        FreeReply = r is { Ok: true, Data: { } d } ? d["reply"]?.GetValue<string>() ?? "" : r?.Error ?? "Couldn't reach the service.";
        if (r?.Data?["approved"]?.GetValue<bool>() == true) FreeRequest = "";
        await Refresh(false);
    }

    public async Task AskVeto()
    {
        if (VetoRequest.Trim().Length == 0 || AskingVeto) return;
        AskingVeto = true; VetoReply = ""; Touch();
        var r = await Elevated.Call(Ops.RequestVeto, new { text = VetoRequest.Trim() }, TimeSpan.FromSeconds(120));
        AskingVeto = false;
        VetoReply = r == null ? "Cancelled. Lifting a sleep block needs an administrator's password."
            : r is { Ok: true, Data: { } d } ? d["reply"]?.GetValue<string>() ?? "" : r.Error ?? "";
        if (r?.Data?["approved"]?.GetValue<bool>() == true) VetoRequest = "";
        await Refresh(false);
    }

    public async Task Bail() { await Pipe.Call(Ops.Bail); await Refresh(false); }
    public async Task CancelBail() { await Pipe.Call(Ops.CancelBail); await Refresh(false); }
    public async Task SetCategory(string key, string cat) { var r = await Pipe.Call(Ops.SetCategory, new { key, category = cat }); if (r is { Ok: false }) Message = r.Error; await Refresh(false); }
    public async Task LoadAdmins() { if (Demo != null) { Admins = new() { new() { Sid = "S-1", Name = "Mum" }, new() { Sid = "S-2", Name = "Backup administrator with a very long account name" } }; Touch(); return; } Admins = await Pipe.Get<List<AdminAccount>>(Ops.Admins) ?? new(); Touch(); }

    /// The service zips the logs (no API key in them); Setup copies the zip to the Desktop.
    public async Task<string> CollectLogs()
    {
        var r = await Pipe.Call(Ops.CollectLogs);
        if (r is not { Ok: true, Data: { } d }) return r?.Error ?? "Couldn't reach the service.";
        try
        {
            var to = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "windows-shutter-logs.zip");
            File.Copy(d.GetValue<string>(), to, true);
            return "Logs saved to your Desktop as windows-shutter-logs.zip. Send it to whoever's testing with you.";
        }
        catch (Exception e) { return "Couldn't copy the logs: " + e.Message; }
    }

    public void OpenLog()
    {
        if (S?.SmartLogPath is { Length: > 0 } p && File.Exists(p)) Process.Start(new ProcessStartInfo("notepad.exe", $"\"{p}\"") { UseShellExecute = true });
        else Message = "No smart block log yet.";
        Touch();
    }

    public static void Open(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }
}

/// Setup's own preferences (appearance, onboarding done). Not part of the schedule.
public static class Prefs
{
    static readonly string Path_ = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowsShutter", "setup.json");
    static Dictionary<string, string> Read() { try { return Json.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path_)) ?? new(); } catch { return new(); } }
    public static string Get(string k, string fallback) => Read().TryGetValue(k, out var v) ? v : fallback;
    public static void Set(string k, string v)
    {
        var d = Read(); d[k] = v;
        Directory.CreateDirectory(Path.GetDirectoryName(Path_)!);
        File.WriteAllText(Path_, Json.Serialize(d));
    }
}
