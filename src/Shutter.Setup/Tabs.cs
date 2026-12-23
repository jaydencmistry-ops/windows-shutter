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
        timeline = new WeekTimeline(m, C.T);
        FillAddable();
        s.Children.Add(timeline);
        scheduleBelow = new StackPanel();
        FillScheduleBelow();
        s.Children.Add(scheduleBelow);
        return s;
    }

    void FillAddable()
    {
        if (timeline == null) return;
        timeline.Addable = new() { Kind.Sleep, Kind.Smart };
        if (m.SmartInstalled && m.InstalledNegotiation != Negotiation.Off) timeline.Addable.Add(Kind.Free);
    }

    void FillScheduleStatus()
    {
        if (scheduleStatus == null) return;
        scheduleStatus.Children.Clear();
        if (!m.Installed) return; // the banner above says it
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
        scheduleStatus.Children.Add(new Border { Height = 26 });
    }

    void FillScheduleBelow()
    {
        if (scheduleBelow == null || timeline == null) return;
        if (chipDown) return; // a colour is being dragged: leave it under the pointer
        scheduleBelow.Children.Clear();
        // The key: colours you drag onto a day.
        var legend = new WrapPanel { Margin = new Thickness(0, 18, 0, 0) };
        foreach (var k in new[] { Kind.Sleep, Kind.Smart, Kind.Free }) legend.Children.Add(Chip(k));
        var nowKey = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        nowKey.Children.Add(new Border { Width = 2, Height = 16, Background = C.B(C.T.T1), CornerRadius = new CornerRadius(1) });
        var nt = C.Text("Now", 13, 400, C.T.T2); nt.Margin = new Thickness(7, 0, 0, 0); nowKey.Children.Add(nt);
        legend.Children.Add(nowKey);
        scheduleBelow.Children.Add(legend);
        var line = new WrapPanel { Margin = new Thickness(0, 10, 0, 6) };
        var hint = !m.Locked ? "Drag a colour onto a day to add a block. Right-click for more. Delete removes, Ctrl+Z undoes."
            : timeline.Addable.Contains(Kind.Free) ? "Drag Free time onto a day to ask for it." : "";
        if (hint.Length > 0) { var h = C.Text(hint, 12.5, 400, C.T.T3); h.Margin = new Thickness(0, 0, 12, 0); line.Children.Add(h); }
        var how = C.Link("Watch how", ShowHowTo, C.T.T1, 12.5); how.FontWeight = Theme.W(500); how.Uid = "watch";
        line.Children.Add(how);
        scheduleBelow.Children.Add(line);
    }

    bool chipDown;

    FrameworkElement Chip(Kind k)
    {
        var canDrag = timeline!.Addable.Contains(k) && (!m.Locked || k == Kind.Free); // locked: free time goes to a request
        var s = new StackPanel { Orientation = Orientation.Horizontal };
        s.Children.Add(new Swatch(k, 30, 15, symbol: true));
        var t = C.Text(WeekTimeline.KindName(k), 14, 500); t.Margin = new Thickness(9, 0, 0, 0); s.Children.Add(t);
        var chip = new Border
        {
            Child = s, Padding = new Thickness(13, 8, 13, 9), CornerRadius = new CornerRadius(18), Background = C.B(C.T.Track),
            BorderBrush = canDrag ? C.B(C.T.Line) : Brushes.Transparent, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 10, 0),
            Cursor = canDrag ? Cursors.SizeAll : Cursors.Arrow, Opacity = canDrag ? 1 : 0.75,
            ToolTip = canDrag ? "Drag onto a day" : k == Kind.Free && !m.Locked ? "Free time can be added once smart block is on" : null,
        };
        if (!canDrag) return chip;
        Point? down = null;
        chip.MouseLeftButtonDown += (_, e) => { down = e.GetPosition(timeline); chipDown = true; chip.CaptureMouse(); e.Handled = true; };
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
            var from = down; down = null; chipDown = false;
            chip.ReleaseMouseCapture();
            chip.Opacity = 1;
            if (from != null && (e.GetPosition(timeline) - from.Value).Length >= 3) timeline.EndGhost(k, e.GetPosition(timeline));
        };
        chip.LostMouseCapture += (_, _) => { if (down == null) return; down = null; chipDown = false; chip.Opacity = 1; timeline.CancelGhost(); };
        return chip;
    }

    /// The selected block's times and days, in a bar that stays in sight above the footer.
    FrameworkElement? Editor()
    {
        if (m.Selection is not { } sel || m.RangeOf(sel) is not { } r) return null;
        var k = sel.Kind;
        var len = Model.Wrap(r.B - r.A) == 0 ? 1440 : Model.Wrap(r.B - r.A);
        var s = new StackPanel();
        var top = new DockPanel { LastChildFill = false };
        void Left(FrameworkElement e, double gap) { e.Margin = new Thickness(gap, 0, 0, 0); e.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(e, Dock.Left); top.Children.Add(e); }
        Left(new Swatch(k, 26, 14, symbol: false), 0);
        Left(C.Text(WeekTimeline.Title(k), 18, 600), 10);
        if (m.Locked) Left(C.Text($"{Schedule.Hhmm(r.A)} to {Schedule.Hhmm(r.B)}", 16), 20);
        else
        {
            Left(BlockTime(sel, true), 20);
            Left(C.Text("to", 14, 400, C.T.T2), 10);
            Left(BlockTime(sel, false), 10);
        }
        Left(C.Text($"{Schedule.LengthText(len)}{(r.B < r.A ? " overnight" : "")}", 14, 400, C.T.T3), 16);
        if (!m.Locked)
        {
            var bin = new Border { Background = Brushes.Transparent, Padding = new Thickness(6), Child = Symbols.BinIcon(C.B(C.T.T3), 17), ToolTip = "Delete (Delete key)", VerticalAlignment = VerticalAlignment.Center };
            C.Press(bin, "delete", () => m.Remove(sel), 6);
            DockPanel.SetDock(bin, Dock.Right); top.Children.Add(bin);
        }
        s.Children.Add(top);
        FrameworkElement below = k == Kind.Free
            ? C.Text($"Once, on {TimeZoneInfo.ConvertTime(m.FreeTimes[sel.Free].Start, m.Zone).ToString("dddd d MMMM", System.Globalization.CultureInfo.GetCultureInfo("en-GB"))}. Smart block is off.", 13, 400, C.T.T3)
            : DayTray(sel, C.KindColor(k));
        below.Margin = new Thickness(0, 12, 0, 0);
        s.Children.Add(below);
        return new Border { Margin = new Thickness(44, 0, 44, 0), MaxWidth = Wide, BorderBrush = C.B(C.T.Line), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 14, 0, 4), Child = s };
    }

    FrameworkElement BlockTime(Sel sel, bool start) => C.TimeBox(start ? "start" : "end",
        () => m.RangeOf(sel) is { } r ? start ? r.A : r.B : 0,
        v =>
        {
            if (m.RangeOf(sel) is not { } r) return false;
            int a = start ? v : r.A, b = start ? r.B : v;
            if (a == b) return false;
            if (sel.Kind == Kind.Free)
            {
                var f = m.FreeTimes[sel.Free];
                var day = Schedule.StartOfDay(f.Start, m.Zone);
                var list = m.FreeTimes.ToList();
                list[sel.Free] = f with { Start = day.AddMinutes(a), End = day.AddMinutes(b > a ? b : b + 1440) };
                _ = m.CommitFree(list);
                return true;
            }
            m.Checkpoint();
            m.SetRange(sel, a, b);
            m.Edited();
            return true;
        }, $"Type a time, or drag the bar's {(start ? "start" : "end")}");

    /// Mon to Sun: click a day to put this block on it or take it off. On days take the block's colour.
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
                Width = 54, Height = 34, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 6, 0), Background = C.B(on ? color : C.T.Track),
                Child = new TextBlock { Text = Days.Cap(Days.Names[d - 1]), FontSize = 13.5, FontWeight = Theme.W(on ? 600 : 400), Foreground = C.B(on ? C.T.Bg : C.T.T2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            var day = d;
            if (!m.Locked) C.Press(b, "day" + d, () =>
            {
                if (on && ds.Count == 1) { Model.Beep(); return; } // a block needs a day
                m.Checkpoint();
                var nd = new HashSet<int>(ds);
                if (on) nd.Remove(day); else nd.Add(day);
                m.SetDays(sel, nd);
                m.Edited();
            }, 10);
            row.Children.Add(b);
        }
        return row;
    }

    /// The schedule film in a card over the window.
    void ShowHowTo()
    {
        var wide = Math.Min(860, ActualWidth - 130);
        wide = Math.Min(wide, Math.Max(320, (ActualHeight - 260) * 16 / 9));
        var s = new StackPanel { Width = wide };
        s.Children.Add(C.Text("Using the schedule", 24, 600));
        var done = C.Pill("Done", true, CloseOverlay);
        done.IsCancel = true; done.IsDefault = true;
        var film = new FilmBox(C.T, done) { Margin = new Thickness(0, 16, 0, 0) };
        s.Children.Add(film);
        ShowOverlay(s, done);
    }

    // ================= Smart block =================

    /// The one-line answer to "is smart block on?", with its hours.
    (bool On, string Title, string Detail) SmartState()
    {
        var hours = string.Join(" · ", m.SmartRows.Select(r => $"{Days.Summary(r.Days)} {r.Range.Spoken}"));
        if (m.SmartRows.Count == 0) return m.SmartInstalled ? (true, "Turns off when you save", "") : (false, "Off", "Add smart hours on the Schedule tab.");
        if (!m.HasKey && m.ApiKey.Trim().Length == 0) return (false, "Off", "Needs a Claude or ChatGPT API key.");
        if (!m.Installed) return (false, "Turns on when you Activate", hours);
        return m.SmartInstalled ? (true, "On", hours) : (false, "Turns on when you save", hours);
    }

    UIElement SmartTab()
    {
        var locked = m.Locked;
        var s = new StackPanel();
        var (on, title, detail) = SmartState();
        var state = new DockPanel();
        var icon = new SymbolIcon(Kind.Smart, C.B(on ? C.T.Smart : C.T.T3)) { Margin = new Thickness(0, 5, 8, 0), VerticalAlignment = VerticalAlignment.Top };
        var name = C.Text(title, 14.5, 500); name.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(name, Dock.Left);
        state.Children.Add(icon); state.Children.Add(name);
        var hours = C.Text(detail, 13, 400, C.T.T2); hours.Margin = new Thickness(0, 1, 0, 0); state.Children.Add(hours);
        var what = C.Text("AI checks your screen about once a minute. Off task: a 5 minute warning, then a 10 minute lock. Use Chrome, Edge or Opera: any other browser counts as off task.", 12.5, 400, C.T.T3);
        var (goals, _) = C.Field("goals", "e.g. Quarterly report, learning Spanish", m.Goals, v => { m.Goals = v; m.Validate(); UpdateFooter(); }, !locked);
        s.Children.Add(C.Section("Smart block", Stack(5, state, what), Stack(7, C.Text("Your goals", 13, 500, C.T.T2), goals)));

        s.Children.Add(Spaced(C.Section("Powered by", PoweredBy()), 30));

        var rules = C.Section("Rules",
            C.Row("Negotiating", m.Negotiation.Detail(), C.Menu("negotiating", new[] { ("Standard", Negotiation.Standard), ("Extra strict", Negotiation.Strict), ("Off", Negotiation.Off) }, m.Negotiation, v => { m.Negotiation = v; m.Edited(); }, 150, !locked)),
            C.Row("Social lock", $"Off task on a social site: they all shut for {Limits.SocialLockMinutes} minutes.", C.Switch("social", m.SocialOn, v => { m.SocialOn = v; m.Edited(); }, !locked)));
        if (m.SocialOn)
            rules.Children.Add(Spaced(C.Field("sites", "youtube.com, instagram.com", m.SocialText, v => { m.SocialText = v; m.Validate(); UpdateFooter(); }, !locked).Item1, 10));
        if (m.S?.KeyKind != "subscription") // a subscription's price is fixed, so there's no spend to report
            rules.Children.Add(Spaced(C.Row("Weekly spend notice", m.S?.SpendText is { Length: > 0 } st ? st : "About $1 to $3 a month.",
                C.Switch("spend", m.CostReport, v => { m.CostReport = v; m.Edited(); }, !locked)), 16));
        rules.Children.Add(Spaced(SavedList(), 16));
        s.Children.Add(Spaced(rules, 30));

        var links = Ui.H(20, C.Link("Preview the warning", PreviewWarning), C.Link("Open the log", m.OpenLog));
        links.Margin = new Thickness(0, 30, 0, 10);
        s.Children.Add(links);
        return s;
    }

    /// Everything about what smart block runs on, showing only what fits the state it's in. The
    /// subscription goes in here when it comes to Windows.
    bool replacingKey;
    UIElement[] PoweredBy()
    {
        var o = new List<UIElement>();
        var typed = m.ApiKey.Trim().Length > 0;
        var open = !m.HasKey || replacingKey || typed;
        if (m.HasKey)
            o.Add(m.S?.KeyKind switch
            {
                "subscription" => C.Row("Your subscription key", "The price is fixed, whatever it uses.", null),
                "openai" => C.Row("Your own OpenAI API key", "You pay OpenAI for what it uses.", null),
                _ => C.Row("Your own Claude API key", "You pay Anthropic for what it uses.", null),
            });
        if (m.HasKey || typed)
        {
            var links = new StackPanel { Orientation = Orientation.Horizontal };
            if (m.HasKey && !m.Locked && !typed) links.Children.Add(C.Link(replacingKey ? "Keep this key" : "Replace key", () => { replacingKey = !replacingKey; m.Touch(); }));
            var test = C.Link(typed ? "Test new key" : "Test key", () => _ = m.TestKey());
            test.IsEnabled = m.KeyCheck != "testing";
            test.Margin = new Thickness(links.Children.Count > 0 ? 20 : 0, 0, 0, 0);
            links.Children.Add(test);
            o.Add(links);
        }
        if (!m.Over18 || open)
        {
            o.Add(Stack(5, C.Check("age", "I'm 18 or over", m.Over18, m.ConfirmAge),
                C.Text("Smart block and time off are only for people aged 18 or over. The sleep block works without them.", 12.5, 400, C.T.T3)));
        }
        if (open)
        {
            var label = new DockPanel();
            var help = C.Link("How to get one", ShowKeyHelp, null, 12.5);
            DockPanel.SetDock(help, Dock.Right); label.Children.Add(help);
            label.Children.Add(C.Text(m.HasKey ? "New API key" : "API key", 13, 500, C.T.T2));
            var (box, field) = C.Secret("key", "sk-ant-… or sk-…", v => { m.ApiKey = v; m.KeyCheck = ""; m.Validate(); UpdateFooter(); }, !m.Locked && m.Over18);
            field.Password = m.ApiKey;
            field.LostKeyboardFocus += (_, _) => m.Touch(); // "Test new key" appears
            o.Add(Stack(7, label, box));
        }
        if (m.KeyCheck.Length > 0) o.Add(C.Text(m.KeyCheck == "ok" ? "That key works." : m.KeyCheck == "testing" ? "Testing…" : m.KeyCheck, 12.5, 400, C.T.T2));
        if (m.S?.SubscriptionEnabled == true && m.S.Subscription is { } sub) o.Add(SubscribeCard(sub));
        return o.ToArray();
    }

    bool showSaved;
    FrameworkElement SavedList()
    {
        var cats = m.S?.Categories ?? new();
        int N(Category c) => cats.Count(x => x.Category == c);
        var s = new StackPanel();
        s.Children.Add(C.Row("Saved apps and sites", cats.Count == 0 ? "None yet. What the AI decides about an app or site is kept here, so you can correct it."
                : $"{N(Category.Productive)} productive · {N(Category.Either)} either · {N(Category.Unproductive)} unproductive",
            cats.Count == 0 ? null : C.Link(showSaved ? "Hide" : $"Show {cats.Count}", () => { showSaved = !showSaved; m.Touch(); }, null, 13)));
        if (!showSaved) return s;
        foreach (var c in cats.Take(200))
        {
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var forget = C.Link("Forget", () => _ = m.SetCategory(c.Key, ""), null, 12.5);
            forget.ToolTip = "The AI labels it again next time";
            forget.Margin = new Thickness(14, 0, 0, 0); forget.VerticalAlignment = VerticalAlignment.Center; forget.IsEnabled = !m.Locked;
            DockPanel.SetDock(forget, Dock.Right); row.Children.Add(forget);
            var pick = C.Menu("saved:" + c.Key, new[] { ("Productive", Category.Productive), ("Either", Category.Either), ("Unproductive", Category.Unproductive) }, c.Category,
                v => _ = m.SetCategory(c.Key, v.ToString().ToLowerInvariant()), 150, !m.Locked);
            DockPanel.SetDock(pick, Dock.Right); row.Children.Add(pick);
            var name = C.Text(c.Name, 13.5); name.VerticalAlignment = VerticalAlignment.Center; name.TextTrimming = TextTrimming.CharacterEllipsis; name.TextWrapping = TextWrapping.NoWrap; name.Margin = new Thickness(0, 0, 12, 0);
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
            ("Create a key", $"API Keys > Create key. Name it {Brand.Name} and copy it. It starts with sk-ant- and is only shown once."),
            ("Paste it here", "Then Activate or Save changes."),
        };
        var s = new StackPanel { Width = 380 };
        s.Children.Add(C.Text("Getting an API key", 24, 600));
        s.Children.Add(Spaced(C.Text($"Your Claude subscription doesn't cover this. The API is pay-as-you-go, roughly $1 to $3 a month for {Brand.Name}.", 12.5, 400, C.T.T2), 8));
        for (var i = 0; i < steps.Length; i++)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            row.Children.Add(new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = C.B(C.T.T1), VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = $"{i + 1}", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = C.B(C.T.Bg), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            var col = new StackPanel { Margin = new Thickness(10, 0, 0, 0), Width = 340 };
            col.Children.Add(C.Text(steps[i].Item1, 13.5, 500));
            col.Children.Add(C.Text(steps[i].Item2, 12.5, 400, C.T.T2));
            row.Children.Add(col);
            s.Children.Add(row);
        }
        s.Children.Add(Spaced(C.Text($"Prefer ChatGPT? Create a key at platform.openai.com > API keys (it starts with sk-), add a little credit and paste it here instead. A ChatGPT Plus subscription doesn't cover the API either. Claude is what {Brand.Name} is tuned and tested on.", 12, 400, C.T.T2), 12));
        s.Children.Add(Spaced(C.Text("Treat the key like a password: paste it only here, never send it to anyone.", 12, 400, C.T.T3), 8));
        var close = C.Pill("Done", false, CloseOverlay); close.IsCancel = true;
        var open = C.Pill("Open platform.claude.com", true, () => Model.Open("https://platform.claude.com"));
        var buttons = Ui.H(10, close, open);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        s.Children.Add(Spaced(buttons, 20));
        ShowOverlay(new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, MaxHeight = Math.Max(240, ActualHeight - 150) }, open);
    }

    // ================= Time off =================

    UIElement TimeOffTab()
    {
        var s = new StackPanel();
        if (!m.HasKey)
        {
            s.Children.Add(C.Text($"Time off needs smart block, as the AI decides each request. Set it up, then press {(m.Installed ? "Save changes" : "Activate")}.", 13, 400, C.T.T2));
            return s;
        }
        if (m.InstalledNegotiation == Negotiation.Off) { s.Children.Add(C.Text("Negotiating is off, so there's no time off.", 13, 400, C.T.T2)); return s; }
        if (m.SmartInstalled)
        {
            var sec = C.Section("Pause smart block",
                C.Text($"An hour ahead, up to {Limits.FreeTimeMaxHours} hours. {m.S?.FreeRemaining} of {Limits.FreeTimeMaxPerWindow} left this month.", 13, 400, C.T.T2),
                AskRow("free", "I'm on a flight, free me 7pm to 9pm tomorrow", m.FreeRequest, v => m.FreeRequest = v, m.Asking, false, () => _ = m.AskFree()));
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
                C.Text($"Exceptional, one-off reasons only, an hour ahead. Or appeal from the block screen for one task. It needs the administrator password. {m.S?.VetoesRemaining} of {Limits.VetoMaxPerWindow} left this month.", 13, 400, C.T.T2),
                AskRow("veto", "Overnight coding competition Friday, 22:00 to 06:00", m.VetoRequest, v => m.VetoRequest = v, m.AskingVeto, (m.S?.VetoNote ?? "").Length > 0, () => _ = m.AskVeto()));
            if (m.VetoReply.Length > 0) sec.Children.Add(Spaced(C.Text(m.VetoReply, 13), 10));
            foreach (var v in m.S?.Vetoes ?? new())
            {
                var l = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
                l.Children.Add(C.Dot(C.T.Sleep));
                var t = C.Text($"Lifted: {v}", 13); t.Margin = new Thickness(10, 0, 0, 0); l.Children.Add(t);
                sec.Children.Add(l);
            }
            if (m.S?.VetoNote is { Length: > 0 } vn) sec.Children.Add(Spaced(C.Text(vn, 12.5, 400, C.T.T3), 10));
            s.Children.Add(Spaced(sec, m.SmartInstalled ? 34 : 0));
        }
        return s;
    }

    FrameworkElement AskRow(string id, string placeholder, string value, Action<string> set, bool busy, bool blocked, Action ask)
    {
        Button? b = null;
        void Send() { if (!busy && !blocked) { Keyboard.ClearFocus(); ask(); } }
        var (box, _) = C.Field(id, placeholder, value, v => { set(v); if (b != null) b.IsEnabled = !busy && !blocked && v.Trim().Length > 0; }, !busy && !blocked, Send);
        b = C.Pill(busy ? "Asking…" : "Ask", true, Send);
        b.IsEnabled = !busy && !blocked && value.Trim().Length > 0;
        b.Margin = new Thickness(8, 0, 0, 0);
        b.VerticalAlignment = VerticalAlignment.Bottom;
        var row = new DockPanel();
        DockPanel.SetDock(b, Dock.Right); row.Children.Add(b); row.Children.Add(box);
        return row;
    }

    // ================= Settings =================

    // Strict and Soft were names for a fact about the PC: who knows the administrator password. So
    // the setting asks that, and both answers say what they mean. (It's still saved as strict or soft.)
    const string PasswordQuestion = "Who has the administrator password?";

    FrameworkElement PasswordChoice(bool locked)
    {
        void Pick(ProtectionMode p) { m.Mode = p; m.Edited(); }
        var s = new StackPanel();
        s.Children.Add(C.Choice("someone", "Someone else", "Strongest. Nobody can get past a block without them. This account has to be a Standard Windows account.", m.Mode == ProtectionMode.Strict, () => Pick(ProtectionMode.Strict), !locked));
        s.Children.Add(Spaced(C.Choice("me", "Me", "You could force your way past a block. It's recorded, and shown on the block screen.", m.Mode == ProtectionMode.Soft, () => Pick(ProtectionMode.Soft), !locked), 8));
        if (m.Mode == ProtectionMode.Strict && m.S?.AccountIsAdmin == true)
        {
            var w = new StackPanel();
            w.Children.Add(C.Text("This account is an administrator, so you could still get past a block. To fix that:", 13, 500));
            var n = 1;
            foreach (var step in new[] { "Open Windows Settings > Accounts > Other users.", "Add a new account and make it an administrator. Let someone else choose its password.", "Change this account to Standard user." })
                w.Children.Add(Spaced(C.Text($"{n++}.  {step}", 13, 400, C.T.T2), 6));
            s.Children.Add(Spaced(C.Card(w, 16), 8));
        }
        return s;
    }

    bool moreOptions;

    UIElement SettingsTab()
    {
        var locked = m.Locked;
        var s = new StackPanel();
        var safety = C.Section("Protection", Stack(10, C.Text(PasswordQuestion, 14.5), PasswordChoice(locked)));
        safety.Children.Add(Spaced(C.Row("Change window", m.UseChangeWindow ? "Settings can only be changed in this window, so you can't switch a block off in the moment." : "Settings can be changed at any time.",
            C.Switch("window", m.UseChangeWindow, v => { m.Checkpoint(); m.UseChangeWindow = v; m.Edited(); }, !locked)), 22));
        if (m.UseChangeWindow)
        {
            FrameworkElement Time(bool start) => C.TimeBox(start ? "opens" : "closes", () => start ? m.ChangeWindow.Start : m.ChangeWindow.End, v =>
            {
                if (v == (start ? m.ChangeWindow.End : m.ChangeWindow.Start)) return false;
                m.Checkpoint();
                if (start) m.ChangeWindow.Start = v; else m.ChangeWindow.End = v;
                m.Edited();
                return true;
            }, start ? "When settings open" : "When settings lock", !locked);
            var to = C.Text("to", 13, 400, C.T.T3); to.VerticalAlignment = VerticalAlignment.Center;
            var len = C.Text($"{Schedule.LengthText(Model.Wrap(m.ChangeWindow.End - m.ChangeWindow.Start))} daily", 12.5, 400, C.T.T3); len.VerticalAlignment = VerticalAlignment.Center;
            safety.Children.Add(Spaced(Ui.H(10, Time(true), to, Time(false), len), 10));
        }
        safety.Children.Add(Spaced(C.Row("Testing mode", m.TestMode ? $"Ctrl+Alt+Win+B pauses a block for {Limits.BailUnlockMinutes} minutes. Turn this off once you trust it." : "Off. Blocks can't be ended early.",
            C.Switch("testing", m.TestMode, v => { m.TestMode = v; m.Edited(); }, !locked)), 16));

        var more = C.Link(moreOptions ? "Fewer options" : "More options", () => { moreOptions = !moreOptions; m.Touch(); }, C.T.T1);
        more.Uid = "more"; more.FontWeight = Theme.W(500); more.HorizontalAlignment = HorizontalAlignment.Left;
        safety.Children.Add(Spaced(more, 18));
        if (moreOptions)
        {
            var admins = new List<(string, string)> { ("None", "") };
            admins.AddRange(m.Admins.Select(a => (a.Name, a.Sid)));
            safety.Children.Add(Spaced(C.Row("Account that's never blocked", m.Exempt.Length == 0 ? "A spare way in if something breaks. Someone else should keep its password." : "Never blocked. Someone else should keep its password.",
                C.Menu("exempt", admins, m.Exempt, v => { m.Exempt = v ?? ""; m.Edited(); }, 200, !locked)), 16));
            safety.Children.Add(Spaced(C.Row("Block Task Manager", m.BlockTaskManager ? "It can't be opened during a block."
                    : "It opens on top of a block. An administrator could use it to interrupt the block, and that's recorded.",
                C.Switch("taskmanager", m.BlockTaskManager, v => { m.BlockTaskManager = v; m.Edited(); }, !locked)), 16));
            var offsets = new List<(string, int?)> { ("Follow this PC", null) };
            offsets.AddRange(Schedule.AllOffsets.Select(o => ($"{Schedule.OffsetLabel(o)}    {DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromMinutes(o)):HH:mm}", (int?)o)));
            safety.Children.Add(Spaced(C.Row("Time zone", m.Offset == null ? "Follows the PC. Only an administrator can change it, and every change is recorded." : $"Fixed at UTC {Schedule.OffsetLabel(m.Offset.Value)}.",
                C.Menu("zone", offsets, m.Offset, v => { m.Offset = v; m.Edited(); }, 200, !locked)), 16));
        }
        s.Children.Add(safety);

        var app = C.Section("This app",
            C.Row("Appearance", "", C.Segments("look", new[] { ("System", "system"), ("Light", "light"), ("Dark", "dark") }, m.Appearance, v =>
            {
                m.Appearance = v; Prefs.Set("appearance", v); ApplyTheme(); m.Touch();
            })),
            C.Row("Check for updates", UpdateDetail(), C.Switch("updates", m.UpdateCheck, v => { m.UpdateCheck = v; m.Edited(); }, !locked)));
        var links = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
        void Link(Button b) { b.Margin = new Thickness(links.Children.Count > 0 ? 20 : 0, 0, 0, 0); links.Children.Add(b); }
        Link(C.Link("Save logs for testing", async () => { m.Message = await m.CollectLogs(); m.Touch(); }));
        if (m.S?.TestInstall == true) Link(BailLink());
        if (m.Installed)
        {
            var un = C.Link("Uninstall", () => Dialog($"Uninstall {Brand.Name}?", "Blocks stop straight away and Windows is put back as it was. It needs the administrator password.",
                ("Cancel", null, false), ("Uninstall", async () => { var e = await m.Uninstall(); if (e != null) Dialog("Couldn't uninstall", e, ("OK", null, false)); else { m.Message = "Uninstalling. You can close this window."; m.Touch(); } }, true)), C.Red);
            un.IsEnabled = !locked;
            Link(un);
        }
        app.Children.Add(links);
        s.Children.Add(Spaced(app, 32));

        // Every forced stop, clock or zone change, kill, Safe Mode boot.
        var record = C.Section("Record");
        if (m.S?.TamperProblem is { } tp) record.Children.Add(Spaced(C.Text(tp, 13, 600, C.Red), 10));
        var entries = m.S?.Tamper ?? new();
        record.Children.Add(Spaced(C.Text(entries.Count == 0 ? "Nothing yet. If a block is interrupted or the clock is changed, it shows here." : string.Join("\n", entries), 13, 400, C.T.T2), 12));
        s.Children.Add(Spaced(record, 32));

        s.Children.Add(Spaced(C.Section("About",
            C.Text($"{Updates.ProductName} v{Updates.DisplayVersion}. This is a beta: expect rough edges. If something breaks, press Save logs for testing and send the file to Jayden.", 13, 400, C.T.T2),
            C.Text(Legal.Notice, 11, 400, C.T.T3)), 32));
        s.Children.Add(new Border { Height = 10 });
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
