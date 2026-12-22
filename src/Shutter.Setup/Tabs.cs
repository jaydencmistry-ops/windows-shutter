// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Shutter.Core;
using Shutter.UI;

namespace Shutter.Setup;

public sealed partial class MainWindow
{
    // ================= Schedule =================

    UIElement ScheduleTab()
    {
        var s = new StackPanel();
        scheduleStatus = new StackPanel();
        FillScheduleStatus();
        s.Children.Add(scheduleStatus);
        timeline = new WeekTimeline(m, C.T) { Margin = new Thickness(0, 30, 0, 0) };
        timeline.Addable = new() { Kind.Sleep, Kind.Smart };
        if (m.SmartInstalled && m.InstalledNegotiation != Negotiation.Off) timeline.Addable.Add(Kind.Free);
        if (m.UseChangeWindow || true) timeline.Addable.Add(Kind.Change);
        s.Children.Add(timeline);
        scheduleBelow = new StackPanel();
        FillScheduleBelow();
        s.Children.Add(scheduleBelow);
        // Clicking off a bar deselects it.
        s.Background = Brushes.Transparent;
        s.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == s) { m.Selection = null; m.Touch(); } };
        return s;
    }

    void FillScheduleStatus()
    {
        if (scheduleStatus == null) return;
        scheduleStatus.Children.Clear();
        var c = m.Installed_;
        var tz = c.TimeZone;
        string title = m.S?.Status ?? "…", sub = "";
        if (m.Installed && !(m.S?.Exempt ?? false))
        {
            var now = DateTimeOffset.UtcNow;
            if (Schedule.Active(c, now, Array.Empty<HardVeto>()) is { } b)
            {
                if (m.S?.BailUntil is { } u) { title = "Paused by bail"; sub = $"The sleep block comes back at {Schedule.Hhmm(u, tz)}"; }
                else title = $"Sleep block · {Schedule.LengthText(Math.Max(b.Left / 60, 1))} left";
            }
            else if (Schedule.Upcoming(c, 7, now).FirstOrDefault(o => o.StartsAt > now) is { } next)
            {
                title = $"Free for {Schedule.LengthText(Math.Max((int)(next.StartsAt - now).TotalMinutes, 1))}";
                sub = $"Sleep block at {Schedule.Hhmm(next.StartsAt, tz)}";
                if (Schedule.SmartActive(c, now) && Rules.FreeNow(m.FreeTimes, now) == null) sub += " · smart block on";
            }
            if (m.Locked && c.ChangeWindow is { } w) sub += (sub.Length > 0 ? " · " : "") + $"settings open at {w.StartText}";
            else if (m.S?.BailUntil is { } bu && !sub.StartsWith("The sleep block")) sub += (sub.Length > 0 ? " · " : "") + $"settings unlocked until {Schedule.Hhmm(bu, tz)}";
        }
        scheduleStatus.Children.Add(C.Text(title, 44, 600));
        if (sub.Length > 0) { var t = C.Text(sub, 15, 400, C.T.T2); t.Margin = new Thickness(0, 6, 0, 0); scheduleStatus.Children.Add(t); }
    }

    void FillScheduleBelow()
    {
        if (scheduleBelow == null || timeline == null) return;
        scheduleBelow.Children.Clear();
        // The key: colours you drag onto a day.
        var legend = new WrapPanel { Margin = new Thickness(0, 20, 0, 0) };
        foreach (var k in new[] { Kind.Sleep, Kind.Smart, Kind.Free, Kind.Change })
            legend.Children.Add(Chip(k));
        var nowKey = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        nowKey.Children.Add(new Border { Width = 2, Height = 16, Background = C.B(C.T.T1), CornerRadius = new CornerRadius(1) });
        var nt = C.Text("Now", 13, 400, C.T.T2); nt.Margin = new Thickness(7, 0, 0, 0); nowKey.Children.Add(nt);
        legend.Children.Add(nowKey);
        scheduleBelow.Children.Add(legend);
        var hint = !m.Locked ? "Drag a colour onto a day to add a block. Delete removes, Ctrl+Z undoes. Right-click a day for more."
            : timeline.Addable.Contains(Kind.Free) ? "Drag Free time onto a day to ask for it." : "";
        if (hint.Length > 0) { var h = C.Text(hint, 12.5, 400, C.T.T3); h.Margin = new Thickness(0, 10, 0, 0); scheduleBelow.Children.Add(h); }
        scheduleBelow.Children.Add(new Border { Height = 1, Background = C.B(C.T.Line), Margin = new Thickness(0, 24, 0, 0) });
        if (Editor() is { } ed) { ed.Margin = new Thickness(0, 20, 0, 10); scheduleBelow.Children.Add(ed); }
    }

    FrameworkElement Chip(Kind k)
    {
        var canDrag = timeline!.Addable.Contains(k) && (!m.Locked || k == Kind.Free);
        var color = k switch { Kind.Sleep => C.T.Sleep, Kind.Smart => C.T.Smart, Kind.Free => C.T.Free, _ => C.T.Change };
        var s = new StackPanel { Orientation = Orientation.Horizontal };
        s.Children.Add(new Border { Width = 30, Height = 15, CornerRadius = new CornerRadius(6), Background = C.B(color) });
        var t = C.Text(WeekTimeline.KindName(k), 14, 500); t.Margin = new Thickness(9, 0, 0, 0); s.Children.Add(t);
        var chip = new Border
        {
            Child = s, Padding = new Thickness(14, 9, 14, 9), CornerRadius = new CornerRadius(18), Background = C.B(C.T.Track),
            BorderBrush = C.B(C.T.Line), BorderThickness = new Thickness(canDrag ? 1 : 0), Margin = new Thickness(0, 0, 10, 0),
            Cursor = canDrag ? Cursors.SizeAll : Cursors.Arrow,
            ToolTip = canDrag ? $"Drag onto a day to add {(k == Kind.Change ? "or move the change window" : "a block")}" : null,
        };
        if (!canDrag) return chip;
        Point? down = null;
        chip.MouseLeftButtonDown += (_, e) => { down = e.GetPosition(timeline); chip.CaptureMouse(); };
        chip.MouseMove += (_, e) =>
        {
            if (down == null || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(timeline);
            if ((p - down.Value).Length < 3) return;
            chip.Opacity = 0.5;
            timeline.ShowGhost(k, p);
        };
        chip.MouseLeftButtonUp += (_, e) =>
        {
            chip.ReleaseMouseCapture();
            chip.Opacity = 1;
            if (down != null && (e.GetPosition(timeline) - down.Value).Length >= 3) timeline.EndGhost(k, e.GetPosition(timeline));
            down = null;
        };
        return chip;
    }

    FrameworkElement? Editor()
    {
        if (m.Selection is not { } sel || m.RangeOf(sel) is not { } r) return null;
        var k = sel.Kind;
        var color = k switch { Kind.Sleep => C.T.Sleep, Kind.Smart => C.T.Smart, Kind.Free => C.T.Free, _ => C.T.Change };
        var len = Model.Wrap(r.B - r.A) == 0 ? 1440 : Model.Wrap(r.B - r.A);
        var s = new StackPanel();
        var top = new DockPanel();
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(new Border { Width = 26, Height = 14, CornerRadius = new CornerRadius(6), Background = C.B(color), VerticalAlignment = VerticalAlignment.Center });
        var tt = C.Text(WeekTimeline.Title(k), 22, 600); tt.Margin = new Thickness(12, 0, 0, 0); left.Children.Add(tt);
        if (m.CanRemove(sel) && !m.Locked)
        {
            var del = C.Link("Delete", () => m.Remove(sel), C.T.T3);
            del.ToolTip = "Delete (Delete key)";
            DockPanel.SetDock(del, Dock.Right); top.Children.Add(del);
        }
        top.Children.Add(left);
        s.Children.Add(top);

        var times = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        if (m.Locked) times.Children.Add(C.Text($"{Schedule.Hhmm(r.A)} to {Schedule.Hhmm(r.B)}", 16));
        else
        {
            times.Children.Add(TimeBox(sel, true, r.A));
            var to = C.Text("to", 14, 400, C.T.T2); to.Margin = new Thickness(10, 0, 10, 0); to.VerticalAlignment = VerticalAlignment.Center; times.Children.Add(to);
            times.Children.Add(TimeBox(sel, false, r.B));
        }
        var lt = C.Text($"{Schedule.LengthText(len)}{(r.B < r.A ? " overnight" : "")}", 14, 400, C.T.T3);
        lt.Margin = new Thickness(16, 0, 0, 0); lt.VerticalAlignment = VerticalAlignment.Center; times.Children.Add(lt);
        s.Children.Add(times);

        FrameworkElement below;
        if (k == Kind.Change) below = C.Text("Every day. Settings can only be saved in this window.", 13, 400, C.T.T3);
        else if (k == Kind.Free)
        {
            var f = m.FreeTimes[sel.Free];
            below = C.Text($"Once, on {TimeZoneInfo.ConvertTime(f.Start, m.Zone):dddd d MMMM}. Smart block is off.", 13, 400, C.T.T3);
        }
        else below = DayTray(sel, color);
        below.Margin = new Thickness(0, 16, 0, 0);
        s.Children.Add(below);
        return s;
    }

    /// Type "22:30", "2230" or "22"; Enter or clicking away applies it.
    FrameworkElement TimeBox(Sel sel, bool start, int value)
    {
        var tb = new TextBox
        {
            Text = Schedule.Hhmm(value), Width = 64, FontSize = 16, TextAlignment = TextAlignment.Center, Padding = new Thickness(0, 6, 0, 6),
            Background = C.B(C.T.Field), Foreground = C.B(C.T.T1), BorderThickness = new Thickness(0), CaretBrush = C.B(C.T.T1),
            ToolTip = $"Type a time, or drag the bar's {(start ? "start" : "end")}",
        };
        System.Windows.Documents.Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);
        void Apply()
        {
            if (m.RangeOf(sel) is not { } r) return;
            var v = ParseTime(tb.Text);
            if (v == null) { Model.Beep(); tb.Text = Schedule.Hhmm(start ? r.A : r.B); return; }
            int a = start ? v.Value : r.A, b = start ? r.B : v.Value;
            if ((a, b) == (r.A, r.B)) { tb.Text = Schedule.Hhmm(v.Value); return; }
            if (a == b) { Model.Beep(); tb.Text = Schedule.Hhmm(start ? r.A : r.B); return; }
            if (sel.Kind == Kind.Free)
            {
                var f = m.FreeTimes[sel.Free];
                var day = Schedule.StartOfDay(f.Start, m.Zone);
                var list = m.FreeTimes.ToList();
                list[sel.Free] = f with { Start = day.AddMinutes(a), End = day.AddMinutes(b > a ? b : b + 1440) };
                _ = m.CommitFree(list);
                return;
            }
            m.Checkpoint();
            m.SetRange(sel, a, b);
            Keyboard.ClearFocus();
            m.Edited();
        }
        tb.LostKeyboardFocus += (_, _) => Apply();
        tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Keyboard.ClearFocus(); e.Handled = true; } };
        return new Border { CornerRadius = new CornerRadius(8), Background = C.B(C.T.Field), Child = tb, ClipToBounds = true };
    }

    static int? ParseTime(string t)
    {
        var parts = new string(t.Select(ch => char.IsDigit(ch) ? ch : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int? h = null; var mm = 0;
        if (parts.Length == 1 && int.TryParse(parts[0], out var n)) { if (parts[0].Length <= 2) h = n; else { h = n / 100; mm = n % 100; } }
        else if (parts.Length == 2 && int.TryParse(parts[0], out var a) && int.TryParse(parts[1], out var b)) { h = a; mm = b; }
        if (h is not { } hh || hh is < 0 or > 24 || mm is < 0 or >= 60 || hh * 60 + mm > 1440) return null;
        return (hh * 60 + mm) % 1440;
    }

    /// Mon to Sun: click a day to put this block on it or take it off.
    FrameworkElement DayTray(Sel sel, Color color)
    {
        var ds = m.Find(sel)?.Days ?? new();
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (sel.Kind == Kind.Sleep) row.ToolTip = "A day has one sleep block: turning a day on here takes it from its other block.";
        foreach (var d in Days.WeekOrder)
        {
            var on = ds.Contains(d);
            var b = new Border
            {
                Width = 54, Height = 34, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 6, 0),
                Background = C.B(on ? color : C.T.Track), Cursor = m.Locked ? Cursors.Arrow : Cursors.Hand,
                Child = new TextBlock { Text = Days.Cap(Days.Names[d - 1]), FontSize = 13.5, FontWeight = Theme.W(on ? 600 : 400), Foreground = C.B(on ? C.T.Bg : C.T.T2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            var day = d;
            b.MouseLeftButtonUp += (_, _) =>
            {
                if (m.Locked) return;
                if (on && ds.Count == 1) { Model.Beep(); return; } // a block needs a day
                m.Checkpoint();
                var nd = new HashSet<int>(ds);
                if (on) nd.Remove(day); else nd.Add(day);
                m.SetDays(sel, nd);
                m.Edited();
            };
            row.Children.Add(b);
        }
        return row;
    }

    // ================= Smart block =================

    UIElement SmartTab()
    {
        var locked = m.Locked;
        var s = new StackPanel();
        var intro = C.Text(m.SmartRows.Count == 0 ? "Off. Add smart hours on the Schedule tab."
            : "AI checks your screen about once a minute. Off task: a 5 minute warning, then a 10 minute lock. Only Chrome, Edge and Opera can be checked; any other browser counts as off task during smart hours.", 13, 400, C.T.T2);
        var (goalsBox, _) = C.Field("e.g. A-level maths and physics", m.Goals, v => { m.Goals = v; m.Validate(); UpdateFooter(); }, multiline: true, enabled: !locked);
        var keyLabel = new DockPanel();
        var help = C.Link("How to get one", ShowKeyHelp);
        DockPanel.SetDock(help, Dock.Right); keyLabel.Children.Add(help);
        keyLabel.Children.Add(C.Text("API key", 13, 500));
        var (keyBox, _) = C.Secret(m.HasKey ? "Saved. Paste a new one to replace it." : "sk-ant-… or sk-…", v => { m.ApiKey = v; m.Validate(); UpdateFooter(); }, !locked);
        var goalsLabel = C.Text("Your goals", 13, 500);
        s.Children.Add(C.Section("Smart block", intro, Stack(6, goalsLabel, goalsBox), Stack(6, keyLabel, keyBox)));

        if (m.S?.SubscriptionEnabled == true && m.S.Subscription is { } sub) s.Children.Add(Spaced(SubscribeCard(sub), 30));

        var rules = C.Section("Rules",
            C.Row("Negotiating", m.Negotiation.Detail(), C.Segments(new[] { ("Standard", Negotiation.Standard), ("Extra strict", Negotiation.Strict), ("Off", Negotiation.Off) }, m.Negotiation, v => { m.Negotiation = v; m.Edited(); }, !locked)),
            C.Row("Social lock", $"Off task on one of these: all of them shut for {Limits.SocialLockMinutes} minutes.", C.Switch(m.SocialOn, v => { m.SocialOn = v; m.Edited(); }, !locked)));
        if (m.SocialOn)
        {
            var (sb, _) = C.Field("youtube.com, instagram.com", m.SocialText, v => { m.SocialText = v; }, multiline: true, enabled: !locked);
            sb.Margin = new Thickness(0, 10, 0, 0); rules.Children.Add(sb);
        }
        var spend = m.S?.SpendText is { Length: > 0 } st ? st : "About $1 to $3 a month.";
        rules.Children.Add(Spaced(C.Row("Weekly spend notice", spend, C.Switch(m.CostReport, v => { m.CostReport = v; m.Edited(); }, !locked)), 14));
        s.Children.Add(Spaced(rules, 30));

        s.Children.Add(Spaced(C.Section("Saved apps and sites", SavedList()), 30));
        var links = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 30, 0, 20) };
        links.Children.Add(C.Link("Open the log", m.OpenLog));
        var why = C.Text("  The log says how many strikes led to each warning, and why nothing was checked (paused, free time, an always-fine app).", 12, 400, C.T.T3);
        why.VerticalAlignment = VerticalAlignment.Center;
        links.Children.Add(why);
        s.Children.Add(links);
        return s;
    }

    FrameworkElement SavedList()
    {
        var cats = m.S?.Categories ?? new();
        if (cats.Count == 0) return C.Text("Nothing saved yet. Apps and sites the AI has judged show here, so you can correct them.", 13, 400, C.T.T2);
        var s = new StackPanel();
        foreach (var c in cats.Take(200))
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var forget = C.Link("Forget", () => _ = m.SetCategory(c.Key, ""), C.T.T3, 12.5);
            forget.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(forget, Dock.Right); row.Children.Add(forget);
            var pick = C.Segments(new[] { ("Productive", Category.Productive), ("Either", Category.Either), ("Unproductive", Category.Unproductive) }, c.Category,
                v => _ = m.SetCategory(c.Key, v.ToString().ToLowerInvariant()), !m.Locked);
            DockPanel.SetDock(pick, Dock.Right); row.Children.Add(pick);
            var name = C.Text(c.Name, 13.5); name.VerticalAlignment = VerticalAlignment.Center; name.TextTrimming = TextTrimming.CharacterEllipsis; name.TextWrapping = TextWrapping.NoWrap;
            row.Children.Add(name);
            s.Children.Add(row);
        }
        return s;
    }

    /// Dormant until subscription.json says enabled (see docs/SUBSCRIPTION.md).
    FrameworkElement SubscribeCard(SubscriptionOptions sub)
    {
        var s = new StackPanel();
        s.Children.Add(C.Text("No API key? Subscribe instead", 16, 600));
        var d = C.Text($"Standard: one PC, {sub.StandardPrice}. Multi-machine: up to 3 PCs or Macs, three times the daily checks, {sub.MultiPrice}. Cancel any time. After paying you get a key starting mbs_; paste it above.", 13, 400, C.T.T2);
        d.Margin = new Thickness(0, 6, 0, 12); s.Children.Add(d);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (SubscriptionOptions.SafeLink(sub.StandardCheckoutUrl)) row.Children.Add(C.Pill("Standard", true, () => Model.Open(sub.StandardCheckoutUrl!)));
        if (SubscriptionOptions.SafeLink(sub.MultiCheckoutUrl)) { var b = C.Pill("Multi-machine", false, () => Model.Open(sub.MultiCheckoutUrl!)); b.Margin = new Thickness(10, 0, 0, 0); row.Children.Add(b); }
        if (SubscriptionOptions.SafeLink(sub.PortalUrl)) { var b = C.Link("Manage or cancel", () => Model.Open(sub.PortalUrl!)); b.Margin = new Thickness(16, 0, 0, 0); b.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(b); }
        s.Children.Add(row);
        return C.Card(s);
    }

    void ShowKeyHelp()
    {
        var steps = new[]
        {
            ("Sign in", "Go to platform.claude.com and sign in. Your Claude account email works; it opens a separate API account."),
            ("Add credit", "Billing > add credit. About $5 lasts months here."),
            ("Set a limit", "Optional but wise: Limits > a monthly cap like $10."),
            ("Create a key", "API Keys > Create key. Name it Windows Shutter and copy it. It starts with sk-ant- and is only shown once."),
            ("Paste it here", "Then Activate or Save changes."),
        };
        var s = new StackPanel { Width = 340 };
        s.Children.Add(C.Text("Getting an API key", 14, 600));
        s.Children.Add(Spaced(C.Text("Your Claude subscription doesn't cover this. The API is pay-as-you-go, roughly $1 to $3 a month for Windows Shutter.", 11.5, 400, C.T.T2), 8));
        for (var i = 0; i < steps.Length; i++)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            row.Children.Add(new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = C.B(C.T.T1), VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = $"{i + 1}", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = C.B(C.T.Bg), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            var col = new StackPanel { Margin = new Thickness(10, 0, 0, 0), Width = 300 };
            col.Children.Add(C.Text(steps[i].Item1, 12.5, 500));
            col.Children.Add(C.Text(steps[i].Item2, 11.5, 400, C.T.T2));
            row.Children.Add(col);
            s.Children.Add(row);
        }
        s.Children.Add(Spaced(C.Text("Prefer ChatGPT? Create a key at platform.openai.com > API keys (it starts with sk-), add a little credit and paste it here instead. A ChatGPT Plus subscription doesn't cover the API either. Claude is what Windows Shutter is tuned and tested on.", 11, 400, C.T.T2), 12));
        s.Children.Add(Spaced(C.Text("Treat the key like a password: paste it only here, never send it to anyone.", 11, 400, C.T.T3), 8));
        var open = C.Pill("Open platform.claude.com", true, () => Model.Open("https://platform.claude.com"));
        open.HorizontalAlignment = HorizontalAlignment.Right;
        s.Children.Add(Spaced(open, 12));
        var popup = new Popup { Child = new Border { Background = C.B(C.T.Bg), BorderBrush = C.B(C.T.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(18), Child = s }, StaysOpen = false, Placement = PlacementMode.Mouse, AllowsTransparency = true };
        popup.IsOpen = true;
    }

    // ================= Time off =================

    UIElement TimeOffTab()
    {
        var s = new StackPanel();
        if (m.InstalledNegotiation == Negotiation.Off) { s.Children.Add(C.Text("Negotiating is off, so there's no time off.", 13, 400, C.T.T2)); return s; }
        if (m.SmartInstalled)
        {
            var sec = C.Section("Pause smart block",
                C.Text($"An hour ahead, up to {Limits.FreeTimeMaxHours} hours. {m.S?.FreeRemaining} of {Limits.FreeTimeMaxPerWindow} left this month.", 13, 400, C.T.T2),
                AskRow("I'm on a flight, free me 7pm to 9pm tomorrow", m.FreeRequest, v => m.FreeRequest = v, m.Asking, false, () => _ = m.AskFree()));
            if (m.FreeReply.Length > 0) sec.Children.Add(Spaced(C.Text(m.FreeReply, 13), 10));
            foreach (var f in m.FreeTimes)
            {
                var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
                var cancel = C.Link("Cancel", () => _ = m.CommitFree(m.FreeTimes.Where(x => x != f).ToList()), C.T.T3, 12.5);
                DockPanel.SetDock(cancel, Dock.Right); row.Children.Add(cancel);
                var l = new StackPanel { Orientation = Orientation.Horizontal };
                l.Children.Add(C.Dot(C.T.Free));
                var d = C.Text(Schedule.DescribeFreeTime(f, m.Installed_.TimeZone), 13); d.Margin = new Thickness(10, 0, 10, 0); l.Children.Add(d);
                l.Children.Add(C.Text(f.Reason, 12.5, 400, C.T.T2));
                row.Children.Add(l);
                sec.Children.Add(row);
            }
            s.Children.Add(sec);
        }
        if (m.HasKey)
        {
            var sec = C.Section("Lift one sleep block",
                C.Text($"Exceptional, one-off reasons only, an hour ahead. Or appeal from the block screen for one task. Needs an administrator's password. {m.S?.VetoesRemaining} of {Limits.VetoMaxPerWindow} left this month.", 13, 400, C.T.T2),
                AskRow("Overnight coding competition Friday, 22:00 to 06:00", m.VetoRequest, v => m.VetoRequest = v, m.AskingVeto, (m.S?.VetoNote ?? "").Length > 0, () => _ = m.AskVeto()));
            if (m.VetoReply.Length > 0) sec.Children.Add(Spaced(C.Text(m.VetoReply, 13), 10));
            foreach (var v in m.S?.Vetoes ?? new())
            {
                var l = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
                l.Children.Add(C.Dot(C.T.Sleep));
                var t = C.Text($"Lifted: {v}", 13); t.Margin = new Thickness(10, 0, 0, 0); l.Children.Add(t);
                sec.Children.Add(l);
            }
            if (m.S?.VetoNote is { Length: > 0 } vn) sec.Children.Add(Spaced(C.Text(vn, 12.5, 400, C.T.T3), 10));
            s.Children.Add(Spaced(sec, 34));
        }
        if (!m.SmartInstalled && !m.HasKey) s.Children.Add(C.Text("Time off needs smart block (an API key and smart hours).", 13, 400, C.T.T2));
        return s;
    }

    FrameworkElement AskRow(string placeholder, string value, Action<string> set, bool busy, bool blocked, Action ask)
    {
        var (box, tb) = C.Field(placeholder, value, set, enabled: !busy && !blocked);
        var b = C.Pill(busy ? "Asking…" : "Ask", true, ask);
        b.IsEnabled = !busy && !blocked;
        b.Margin = new Thickness(8, 0, 0, 0);
        tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) ask(); };
        var row = new DockPanel();
        DockPanel.SetDock(b, Dock.Right); row.Children.Add(b); row.Children.Add(box);
        return row;
    }

    // ================= Settings =================

    UIElement SettingsTab()
    {
        var locked = m.Locked;
        var s = new StackPanel();
        var safety = C.Section("Safety",
            C.Row("Protection", m.Mode == ProtectionMode.Strict
                    ? "Strict: this account is a Standard user and someone else keeps the administrator password. Nothing can be switched off."
                    : "Soft: this account can stay an administrator. Anything that forces Windows Shutter open is recorded and shown on the block screen.",
                C.Segments(new[] { ("Strict", ProtectionMode.Strict), ("Soft", ProtectionMode.Soft) }, m.Mode, v => { m.Mode = v; m.Edited(); }, !locked)));
        if (m.Mode == ProtectionMode.Strict && m.S?.AccountIsAdmin == true)
            safety.Children.Add(Spaced(C.Card(C.Text("This account is an administrator, so strict mode can't hold. In Windows Settings > Accounts > Other users, make a separate administrator account, give its password to someone else, then change this account to Standard user. Or pick Soft.", 12.5, 400, C.T.T1), 14), 12));
        safety.Children.Add(Spaced(C.Row("Change window", m.UseChangeWindow ? "Settings only save in this window. Drag it on the Schedule tab." : "Settings save any time.",
            C.Switch(m.UseChangeWindow, v => { m.Checkpoint(); m.UseChangeWindow = v; m.Edited(); }, !locked)), 14));
        if (m.UseChangeWindow)
        {
            var cw = C.Text($"{Schedule.Hhmm(m.ChangeWindow.Start)} to {Schedule.Hhmm(m.ChangeWindow.End)}  ·  {Schedule.LengthText(Model.Wrap(m.ChangeWindow.End - m.ChangeWindow.Start))} daily", 13, 400, C.T.T3);
            safety.Children.Add(Spaced(cw, 8));
        }
        var admins = new List<(string, string)> { ("None", "") };
        admins.AddRange(m.Admins.Select(a => (a.Name, a.Sid)));
        safety.Children.Add(Spaced(C.Row("Exempt account", m.Exempt.Length == 0 ? "No way out if something breaks." : "Never blocked. Someone else keeps its password.",
            C.Menu(admins, m.Exempt, v => { m.Exempt = v ?? ""; m.Edited(); }, 200, !locked)), 14));
        safety.Children.Add(Spaced(C.Row("Testing mode", m.TestMode ? $"Ctrl+Alt+Win+B pauses a block for {Limits.BailUnlockMinutes} min." : "No bail. Blocks can't be ended early.",
            C.Switch(m.TestMode, v => { m.TestMode = v; m.Edited(); }, !locked)), 14));
        safety.Children.Add(Spaced(C.Row("Block Task Manager", m.BlockTaskManager ? "Can't be opened while the block screen is up."
                : "Opens on top of the block screen. An administrator can use it to interrupt a block, and that's recorded.",
            C.Switch(m.BlockTaskManager, v => { m.BlockTaskManager = v; m.Edited(); }, !locked)), 14));
        var offsets = new List<(string, int?)> { ("Follow this PC", null) };
        offsets.AddRange(Schedule.AllOffsets.Select(o => ($"{Schedule.OffsetLabel(o)}    {DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromMinutes(o)):HH:mm}", (int?)o)));
        safety.Children.Add(Spaced(C.Row("Time zone", m.Offset == null ? "Follows the PC. Only an administrator can change the PC's time zone, and every change is recorded." : $"Fixed at UTC {Schedule.OffsetLabel(m.Offset.Value)}.",
            C.Menu(offsets, m.Offset, v => { m.Offset = v; m.Edited(); }, 200, !locked)), 14));
        s.Children.Add(safety);

        var app = C.Section("This app",
            C.Row("Appearance", "", C.Segments(new[] { ("System", "system"), ("Light", "light"), ("Dark", "dark") }, m.Appearance, v =>
            {
                m.Appearance = v; Prefs.Set("appearance", v); ApplyTheme(); builtTab = (Tab)(-1); m.Touch();
            })),
            C.Row("Check for updates", UpdateDetail(), C.Switch(m.UpdateCheck, v => { m.UpdateCheck = v; m.Edited(); }, !locked)));
        var links = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        if (m.S?.TestInstall == true)
        {
            var bail = C.Link("Bail", () => _ = m.Bail(), C.Red);
            bail.ToolTip = $"Testing mode: pauses blocks and unlocks settings for {Limits.BailUnlockMinutes} minutes.";
            left.Children.Add(bail);
        }
        var un = C.Link("Uninstall", () => Dialog("Uninstall Windows Shutter?", "Blocks stop straight away and Windows is put back as it was. Needs an administrator's password.",
            ("Cancel", null, false), ("Uninstall", async () => { var e = await m.Uninstall(); if (e != null) Dialog("Couldn't uninstall", e, ("OK", null, false)); else { m.Message = "Uninstalling. You can close this window."; m.Touch(); } }, true)), C.Red);
        un.IsEnabled = !locked; un.Opacity = locked ? 0.4 : 1; un.Margin = new Thickness(left.Children.Count > 0 ? 20 : 0, 0, 0, 0);
        left.Children.Add(un);
        var logs = C.Link("Save logs for testing", async () => { m.Message = await m.CollectLogs(); m.Touch(); });
        logs.Margin = new Thickness(20, 0, 0, 0); left.Children.Add(logs);
        DockPanel.SetDock(left, Dock.Left); links.Children.Add(left);
        var stamp = Ui.Stamp(C.B(C.T.T2), C.B(C.T.T3));
        DockPanel.SetDock(stamp, Dock.Right); links.Children.Add(stamp);
        app.Children.Add(links);
        s.Children.Add(Spaced(app, 30));

        // Tamper record: every forced stop, clock or zone change, kill, Safe Mode boot.
        var tamper = C.Section("Tamper record");
        if (m.S?.TamperProblem is { } tp) tamper.Children.Add(Spaced(C.Text(tp, 13, 600, C.Red), 10));
        var entries = m.S?.Tamper ?? new();
        tamper.Children.Add(Spaced(entries.Count == 0 ? C.Text("Nothing recorded.", 13, 400, C.T.T2) : C.Text(string.Join("\n", entries), 12.5, 400, C.T.T2), 10));
        s.Children.Add(Spaced(tamper, 30));

        var about = C.Section("About",
            C.Text($"{Updates.ProductName} v{Updates.DisplayVersion}. This is a beta testing version: expect rough edges. If something breaks, Save logs for testing and send the file to Jayden.", 13, 400, C.T.T2),
            C.Text(Legal.Notice, 11, 400, C.T.T3));
        s.Children.Add(Spaced(about, 30));
        s.Children.Add(new Border { Height = 20 });
        return s;
    }

    string UpdateDetail()
    {
        if (!m.UpdateCheck) return "Off.";
        if (m.S?.Latest is { } l && Schedule.IsNewer(l.Version, Updates.ThisVersion)) return $"Version {l.Version} is available." + (l.Notes is { Length: > 0 } n ? " " + n : "");
        if (m.S?.Latest != null) return "Up to date.";
        return "Once a day. Nothing about you is sent.";
    }

    static StackPanel Stack(double gap, params UIElement[] kids) => Ui.V(gap, kids);
    static T Spaced<T>(T e, double top) where T : FrameworkElement { e.Margin = new Thickness(e.Margin.Left, top, e.Margin.Right, e.Margin.Bottom); return e; }
}
