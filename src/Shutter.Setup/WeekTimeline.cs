// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// The week: Monday to Sunday, 00:00 to 24:00, one bar per block, as on the Mac.
// Drag a bar to move it (up or down takes that day to another day), drag an end to resize,
// snapping to 10 minutes. Overnight blocks wrap onto the next morning. Sleep draws last and
// cuts what it covers ("sleep always wins"). Delete removes, Ctrl+Z / Ctrl+Y undo and redo.
// Right-click for what can be done to what's under the pointer: a block, or an empty spot.
// Colours are dragged on from the key below (Tabs.cs). With the keyboard: Tab here, arrow keys go
// from block to block, Delete removes, the menu key (or Shift+F10) opens the same menu.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Shutter.Core;
using Shutter.UI;

namespace Shutter.Setup;

public sealed class WeekTimeline : FrameworkElement
{
    readonly Model model;
    Theme T;
    public HashSet<Kind> Addable = new();
    const double LabelWidth = 50, RowHeight = 46, HeaderHeight = 20, BarHeight = 19, BarRadius = 8, JoinRadius = 1.5;

    /// A piece of a block on one row. Day is the weekday the block starts on: an overnight one's morning is on the next row.
    record Seg(int Row, int A, int B, Kind Kind, Sel Sel, int Day, bool StartEdge, bool EndEdge);
    enum Mode { Start, End, Move }
    sealed class Drag
    {
        public required Sel Sel; public required Kind Kind; public required Mode Mode; public int A0, B0;
        public FreeTime? F0; public bool Changed; public int Row0, Wd0, DRow; public object? Snap0; public Sel? Orig;
        public Guid SplitId = Guid.NewGuid(); public Point Start;
    }
    Drag? drag;
    bool freeTap;
    (Kind Kind, Point At)? ghost;
    string? marker; Point markerAt;

    public WeekTimeline(Model m, Theme t)
    {
        model = m; T = t;
        Height = HeaderHeight + RowHeight * 7 + 4;
        Focusable = true;
        FocusVisualStyle = Ui.Focus(t, 10);
        Uid = "timeline";
        Cursor = Cursors.Arrow;
    }

    public void SetTheme(Theme t) { T = t; FocusVisualStyle = Ui.Focus(t, 10); InvalidateVisual(); }

    double TrackX => LabelWidth;
    double TrackW => Math.Max(ActualWidth - LabelWidth, 1);
    double X(int m) => TrackX + TrackW * m / 1440.0;
    double RowY(int row) => HeaderHeight + row * RowHeight;

    (int Row, int Min) Now()
    {
        var n = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, model.Zone);
        var wd = Days.FromDayOfWeek(n.DayOfWeek);
        return (Array.IndexOf(Days.WeekOrder, wd), n.Hour * 60 + n.Minute);
    }

    static Color KindColor(Theme t, Kind k) => k switch { Kind.Sleep => t.Sleep, Kind.Smart => t.Smart, _ => t.Free };
    public static string KindName(Kind k) => k switch { Kind.Sleep => "Sleep", Kind.Smart => "Smart", _ => "Free time" };
    public static string Title(Kind k) => k switch { Kind.Sleep => "Sleep block", Kind.Smart => "Smart hours", _ => "Free time" };

    List<Seg> Segments()
    {
        var o = new List<Seg>();
        void Add(Row r, Kind k, Sel s)
        {
            if (r.Start == r.End) return;
            for (var i = 0; i < 7; i++)
            {
                var day = Days.WeekOrder[i];
                if (!r.Days.Contains(day)) continue;
                if (r.End > r.Start) o.Add(new(i, r.Start, r.End, k, s, day, true, true));
                else { o.Add(new(i, r.Start, 1440, k, s, day, true, false)); o.Add(new((i + 1) % 7, 0, r.End, k, s, day, false, true)); }
            }
        }
        foreach (var r in model.SmartRows) Add(r, Kind.Smart, new Sel(Kind.Smart, r.Id));
        // Booked free time in the coming week.
        var tz = model.Zone;
        var today = Schedule.StartOfDay(DateTimeOffset.UtcNow, tz);
        var horizon = today.AddDays(7);
        for (var fi = 0; fi < model.FreeTimes.Count; fi++)
        {
            var f = model.FreeTimes[fi];
            if (f.End <= DateTimeOffset.UtcNow || f.Start >= horizon) continue;
            var s = TimeZoneInfo.ConvertTime(f.Start, tz); var e = TimeZoneInfo.ConvertTime(f.End < horizon ? f.End : horizon, tz);
            var a = s.Hour * 60 + s.Minute; var b = e.Hour * 60 + e.Minute;
            var same = s.Date == e.Date && b > a;
            if (!same) b = 1440;
            var wd = Days.FromDayOfWeek(s.DayOfWeek);
            o.Add(new(Array.IndexOf(Days.WeekOrder, wd), a, b, Kind.Free, new Sel(Kind.Free, default, fi), wd, true, same && f.End < horizon));
        }
        foreach (var r in model.Rows) Add(r, Kind.Sleep, new Sel(Kind.Sleep, r.Id)); // last: sleep always wins
        // Cut each bar where a later one covers it.
        var shown = new List<Seg>();
        for (var k = 0; k < o.Count; k++)
        {
            var pieces = new List<(int, int)> { (o[k].A, o[k].B) };
            foreach (var t in o.Skip(k + 1).Where(t => t.Row == o[k].Row))
                pieces = pieces.SelectMany(p => t.A < p.Item2 && p.Item1 < t.B
                    ? new[] { (p.Item1, t.A), (t.B, p.Item2) }.Where(q => q.Item2 - q.Item1 >= 10)
                    : new[] { p }).ToList();
            foreach (var p in pieces) shown.Add(o[k] with { A = p.Item1, B = p.Item2, StartEdge = o[k].StartEdge && p.Item1 == o[k].A, EndEdge = o[k].EndEdge && p.Item2 == o[k].B });
        }
        return shown;
    }

    // ---------- Drawing ----------

    static Typeface Face(int w) => new(Theme.Font, FontStyles.Normal, Theme.W(w), FontStretches.Normal);
    FormattedText Txt(string s, double size, Brush b, int w = 400) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face(w), size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    internal static Geometry Bar(Rect r, double l, double rr)
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        l = Math.Min(l, r.Height / 2); rr = Math.Min(rr, r.Height / 2);
        c.BeginFigure(new Point(r.Left + l, r.Top), true, true);
        c.LineTo(new Point(r.Right - rr, r.Top), true, false);
        c.ArcTo(new Point(r.Right, r.Top + rr), new Size(rr, rr), 0, false, SweepDirection.Clockwise, true, false);
        c.LineTo(new Point(r.Right, r.Bottom - rr), true, false);
        c.ArcTo(new Point(r.Right - rr, r.Bottom), new Size(rr, rr), 0, false, SweepDirection.Clockwise, true, false);
        c.LineTo(new Point(r.Left + l, r.Bottom), true, false);
        c.ArcTo(new Point(r.Left, r.Bottom - l), new Size(l, l), 0, false, SweepDirection.Clockwise, true, false);
        c.LineTo(new Point(r.Left, r.Top + l), true, false);
        c.ArcTo(new Point(r.Left + l, r.Top), new Size(l, l), 0, false, SweepDirection.Clockwise, true, false);
        g.Freeze();
        return g;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight)); // hit testing everywhere
        foreach (var h in new[] { 0, 6, 12, 18, 24 })
        {
            var t = Txt($"{h:00}:00", 11, Theme.B(T.T3));
            var x = Math.Clamp(X(h * 60) - t.Width / 2, TrackX, ActualWidth - t.Width);
            dc.DrawText(t, new Point(x, 0));
        }
        var segs = Segments();
        var now = Now();
        for (var i = 0; i < 7; i++)
        {
            var y = RowY(i) + (RowHeight - BarHeight) / 2;
            var label = Txt(Days.Cap(Days.Names[Days.WeekOrder[i] - 1]), 13, Theme.B(i == now.Row ? T.T1 : T.T3), i == now.Row ? 600 : 400);
            dc.DrawText(label, new Point(0, y + (BarHeight - label.Height) / 2));
            dc.DrawGeometry(Theme.B(T.Track), null, Bar(new Rect(TrackX, y, TrackW, BarHeight), BarRadius, BarRadius));
            foreach (var s in segs.Where(s => s.Row == i))
            {
                var on = s.Sel == model.Selection;
                var l = segs.Any(o => o.Row == i && o.B == s.A) || (!s.StartEdge && s.A == 0) ? JoinRadius : BarRadius;
                var r = segs.Any(o => o.Row == i && o.A == s.B) || (!s.EndEdge && s.B == 1440) ? JoinRadius : BarRadius;
                var w = Math.Max(X(s.B) - X(s.A), 4);
                var rect = new Rect(X(s.A), y, w, BarHeight);
                if (on)
                {
                    dc.DrawGeometry(Theme.B(T.T1), null, Bar(Rect.Inflate(rect, 3, 3), l + 3, r + 3));
                    dc.DrawGeometry(Theme.B(T.Bg), null, Bar(Rect.Inflate(rect, 1, 1), l + 1, r + 1));
                    rect = Rect.Inflate(rect, -1, -1);
                }
                var shape = Bar(rect, l, r);
                dc.DrawGeometry(Theme.B(KindColor(T, s.Kind)), null, shape);
                if (s.Kind == Kind.Free) Symbols.Hatch(dc, shape, rect, T.Bg);
                if (w > 30) Symbols.Draw(dc, s.Kind, rect.Left + 11.5, y + BarHeight / 2, Theme.B(T.Bg));
            }
            if (i == now.Row)
            {
                var x = X(now.Min);
                dc.DrawRoundedRectangle(Theme.B(T.T1), null, new Rect(x - 1, y + BarHeight / 2 - 16, 2, 32), 1, 1);
                var t = Txt("Now", 11, Theme.B(T.Bg), 700);
                var tag = new Rect(Math.Min(x - t.Width / 2 - 5, ActualWidth - t.Width - 10), y + BarHeight / 2 - 28, t.Width + 10, 16);
                dc.DrawRoundedRectangle(Theme.B(T.T1), null, tag, 8, 8);
                dc.DrawText(t, new Point(tag.X + 5, tag.Y + 8 - t.Height / 2));
            }
        }
        if (ghost is { } g)
        {
            if (DropAt(g.At) is { } d)
            {
                var len = Model.DefaultLength(g.Kind);
                var y = RowY(d.Row) + (RowHeight - BarHeight) / 2;
                var w = Math.Min(len, 1440 - d.Min) / 1440.0 * TrackW;
                dc.DrawGeometry(Theme.B(KindColor(T, g.Kind), 0.75), null, Bar(new Rect(X(d.Min), y, Math.Max(w, 8), BarHeight), BarRadius, BarRadius));
                Tag($"{Days.Cap(Days.Names[Days.WeekOrder[d.Row] - 1])} {Schedule.Hhmm(d.Min)} to {Schedule.Hhmm(d.Min + len)}", new Point(X(d.Min) + 40, y - 14));
            }
            else dc.DrawGeometry(Theme.B(KindColor(T, g.Kind)), null, Bar(new Rect(g.At.X - 22, g.At.Y - BarHeight / 2, 44, BarHeight), BarRadius, BarRadius));
        }
        if (marker != null) Tag(marker, markerAt);

        void Tag(string text, Point at)
        {
            var t = Txt(text, 11.5, Theme.B(T.Bg), 600);
            var r = new Rect(Math.Clamp(at.X - t.Width / 2 - 7, 0, Math.Max(0, ActualWidth - t.Width - 14)), Math.Max(0, at.Y - t.Height / 2 - 3), t.Width + 14, t.Height + 6);
            dc.DrawRoundedRectangle(Theme.B(T.T1), null, r, r.Height / 2, r.Height / 2);
            dc.DrawText(t, new Point(r.X + 7, r.Y + 3));
        }
    }

    // ---------- Hit testing and drags ----------

    (Seg Seg, Mode Mode)? Hit(List<Seg> segs, int row, double x)
    {
        foreach (var s in Enumerable.Reverse(segs).Where(s => s.Row == row))
        {
            double x0 = X(s.A), x1 = X(s.B);
            if (x < x0 - 4 || x > x1 + 4) continue;
            var room = x1 - x0 > 30;
            if (s.StartEdge && Math.Abs(x - x0) < 9 && (room || x < (x0 + x1) / 2)) return (s, Mode.Start);
            if (s.EndEdge && Math.Abs(x - x1) < 9) return (s, Mode.End);
            return (s, Mode.Move);
        }
        return null;
    }

    int RowAt(double y) => Math.Clamp((int)Math.Floor((y - HeaderHeight) / RowHeight), 0, 6);

    public (int Row, int Min)? DropAt(Point p)
    {
        if (p.X < TrackX - 10 || p.X > ActualWidth + 10 || p.Y < HeaderHeight || p.Y >= HeaderHeight + RowHeight * 7) return null;
        var m = (int)Math.Round(Math.Clamp(p.X - TrackX, 0, TrackW) / TrackW * 1440 / Model.Snap10) * Model.Snap10;
        return (RowAt(p.Y), Model.Wrap(m));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        if (drag == null)
        {
            if (p.Y < HeaderHeight) { Cursor = Cursors.Arrow; return; }
            var h = Hit(Segments(), RowAt(p.Y), p.X);
            Cursor = h == null ? Cursors.Arrow : model.Locked ? Cursors.Hand : h.Value.Mode == Mode.Move ? Cursors.SizeAll : Cursors.SizeWE;
            return;
        }
        if (e.LeftButton != MouseButtonState.Pressed) { EndDrag(); return; }
        DragTo(p);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        var p = e.GetPosition(this);
        if (p.Y < HeaderHeight) return;
        var row = RowAt(p.Y);
        var hit = Hit(Segments(), row, p.X);
        if (hit is not { } h) { model.Selection = null; model.Touch(); return; }
        if (h.Seg.Kind == Kind.Free && model.Locked) { freeTap = true; return; } // locked: ask on Time off instead
        var sel = h.Seg.Sel;
        if (model.RangeOf(sel) is not { } r) return;
        model.Selection = sel;
        if (!model.Locked)
        {
            drag = new Drag
            {
                Sel = sel, Kind = h.Seg.Kind, Mode = h.Mode, A0 = r.A, B0 = r.B, Row0 = row, Start = p,
                F0 = sel.Kind == Kind.Free ? model.FreeTimes[sel.Free] : null,
                Wd0 = h.Seg.Day,
                Snap0 = model.Snapshot(), Orig = sel,
            };
            CaptureMouse();
        }
        model.Touch();
    }

    void DragTo(Point p)
    {
        var d = drag!;
        var dm = (int)Math.Round((p.X - d.Start.X) / TrackW * 1440 / Model.Snap10) * Model.Snap10;
        var dRow = d.Mode == Mode.Move ? RowAt(p.Y) - d.Row0 : 0;
        if ((dm != 0 || dRow != 0) && !d.Changed) { model.Checkpoint(); d.Changed = true; }
        if (d.Sel.Kind == Kind.Free && d.F0 is { } f0)
        {
            if (d.Sel.Free >= model.FreeTimes.Count) return;
            var dt = TimeSpan.FromMinutes(dm);
            var len = f0.End - f0.Start;
            var f = d.Mode switch
            {
                Mode.Move => f0 with { Start = f0.Start + dt + TimeSpan.FromDays(dRow), End = f0.Start + dt + TimeSpan.FromDays(dRow) + len },
                Mode.Start => f0 with { Start = Min(Max(f0.Start + dt, f0.End - TimeSpan.FromDays(1)), f0.End - TimeSpan.FromMinutes(Model.Snap10)) },
                _ => f0 with { End = Max(Min(f0.End + dt, f0.Start + TimeSpan.FromDays(1)), f0.Start + TimeSpan.FromMinutes(Model.Snap10)) },
            };
            model.FreeTimes[d.Sel.Free] = f;
        }
        else
        {
            if (dRow != d.DRow && d.Snap0 != null && d.Orig != null)
            {
                model.Restore(d.Snap0);
                var to = Days.WeekOrder[((Array.IndexOf(Days.WeekOrder, d.Wd0) + dRow) % 7 + 7) % 7];
                d.Sel = dRow == 0 ? d.Orig : model.MoveDay(d.Orig, d.Wd0, to, d.SplitId) ?? d.Orig;
                d.DRow = dRow;
                model.Selection = d.Sel;
            }
            var raw = Model.Wrap(d.B0 - d.A0); var len0 = raw == 0 ? 1440 : raw;
            switch (d.Mode)
            {
                case Mode.Move: model.SetRange(d.Sel, d.A0 + dm, d.B0 + dm); break;
                case Mode.Start: { var len = Math.Clamp(len0 - dm, Model.Snap10, 1440 - Model.Snap10); model.SetRange(d.Sel, d.B0 - len, d.B0); break; }
                case Mode.End: { var len = Math.Clamp(len0 + dm, Model.Snap10, 1440 - Model.Snap10); model.SetRange(d.Sel, d.A0, d.A0 + len); break; }
            }
        }
        if (d.Changed && model.RangeOf(d.Sel) is { } r)
        {
            marker = d.Mode == Mode.Start ? Schedule.Hhmm(r.A) : d.Mode == Mode.End ? Schedule.Hhmm(r.B) : $"{Schedule.Hhmm(r.A)} to {Schedule.Hhmm(r.B)}";
            markerAt = new Point(Math.Clamp(p.X, TrackX, ActualWidth), RowY(Math.Clamp(d.Row0 + d.DRow, 0, 6)) + 4);
        }
        model.Edited();
    }

    static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
    static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (freeTap) { freeTap = false; model.Tab = Tab.TimeOff; model.Touch(); return; }
        EndDrag();
    }

    async void EndDrag()
    {
        var d = drag;
        drag = null; marker = null;
        ReleaseMouseCapture();
        if (d is { Changed: true } && d.Sel.Kind == Kind.Free) await model.CommitFree(model.FreeTimes.ToList());
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        e.Handled = true;
        if (e.Key is Key.Delete or Key.Back && model.Selection is { } s && !model.Locked) model.Remove(s);
        else if (ctrl && e.Key == Key.Z) { if (shift) model.Redo(); else model.Undo(); }
        else if (ctrl && e.Key == Key.Y) model.Redo();
        else if (e.Key is Key.Right or Key.Down) Step(1);
        else if (e.Key is Key.Left or Key.Up) Step(-1);
        else if (e.Key == Key.Apps || e.Key == Key.F10 && shift || e.Key == Key.System && e.SystemKey == Key.F10 && shift) KeyboardMenu();
        else e.Handled = false;
    }

    /// Selects the next or previous block, in reading order.
    void Step(int by)
    {
        var all = Segments().OrderBy(s => s.Row).ThenBy(s => s.A).Select(s => s.Sel).Distinct().ToList();
        if (all.Count == 0) return;
        var i = model.Selection is { } now ? all.IndexOf(now) : -1;
        model.Selection = all[i < 0 ? (by > 0 ? 0 : all.Count - 1) : ((i + by) % all.Count + all.Count) % all.Count];
        model.Touch();
    }

    // ---------- Right-click ----------

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        var p = e.GetPosition(this);
        if (p.Y < HeaderHeight || p.Y >= HeaderHeight + RowHeight * 7 || drag != null) return;
        e.Handled = true;
        var row = RowAt(p.Y);
        Show(MenuFor(Hit(Segments(), row, p.X)?.Seg, row, DropAt(p)?.Min));
    }

    /// The same menu for the selected block, opened under it.
    void KeyboardMenu()
    {
        if (Segments().Where(s => s.Sel == model.Selection).OrderBy(s => s.Row).ThenBy(s => s.A).FirstOrDefault() is not { } seg) { Model.Beep(); return; }
        var menu = MenuFor(seg, seg.Row, seg.A);
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.RelativePoint;
        menu.HorizontalOffset = X(seg.A) - Ui.Shadow;
        menu.VerticalOffset = RowY(seg.Row) + RowHeight / 2 + BarHeight / 2 + 4 - Ui.Shadow;
        Show(menu);
    }

    void Show(ContextMenu menu) { if (menu.Items.Count == 0) return; menu.PlacementTarget = this; menu.IsOpen = true; }

    /// Only what makes sense where it was opened: a block offers what can be done to it, an empty
    /// spot offers what can be added there. Null time: opened left of the day, on its name.
    ContextMenu MenuFor(Seg? on, int row, int? at)
    {
        var menu = new ContextMenu();
        void Add(string label, Action? run, string key = "") => menu.Items.Add(Ui.Item(label, run, key));
        var weekday = Days.WeekOrder[row];
        var day = Days.Cap(Days.Names[weekday - 1]);
        if (on != null) { model.Selection = on.Sel; model.Touch(); }
        var canFree = at != null && Addable.Contains(Kind.Free) && on?.Kind is null or Kind.Smart;
        if (model.Locked)
        {
            if (canFree) Add($"Ask for free time {day} {Schedule.Hhmm(at!.Value)}", () => Place(Kind.Free, row, at.Value));
            else Add($"Locked until {model.LockedOpens}", null);
            return menu;
        }
        if (canFree && on != null) { Add($"Add free time {day} {Schedule.Hhmm(at!.Value)}", () => Place(Kind.Free, row, at.Value)); menu.Items.Add(new Separator()); }
        if (on != null)
        {
            Add(on.Kind switch { Kind.Sleep => "Delete this sleep block", Kind.Smart => "Delete these smart hours", _ => "Cancel this free time" }, () => model.Remove(on.Sel), "Delete");
            // Overnight, the bar on Tuesday morning belongs to Monday: "night" says which one goes.
            if (model.Find(on.Sel) is { Days.Count: > 1 } r)
                Add($"Remove {Days.Cap(Days.Names[on.Day - 1])}{(r.End < r.Start ? " night" : "")} only", () => model.RemoveDay(on.Sel, on.Day));
            return menu;
        }
        if (at is not { } m) return menu;
        // A day has one sleep block, so adding another replaces it: say so.
        var hasSleep = model.Rows.Any(r => r.Days.Contains(weekday));
        Add(hasSleep ? $"Replace {day}'s sleep block, from {Schedule.Hhmm(m)}" : $"Add sleep block {day} {Schedule.Hhmm(m)}", () => Place(Kind.Sleep, row, m));
        Add($"Add smart hours {day} {Schedule.Hhmm(m)}", () => Place(Kind.Smart, row, m));
        if (canFree) Add($"Add free time {day} {Schedule.Hhmm(m)}", () => Place(Kind.Free, row, m));
        return menu;
    }

    /// A colour dropped (or picked from the menu) on a day.
    public async void Place(Kind k, int row, int m)
    {
        if (k == Kind.Free && !model.Locked)
        {
            // Booked straight away for the next time that day comes round.
            if (model.S is { FreeRemaining: 0 }) { model.Message = $"That's all {Limits.FreeTimeMaxPerWindow} free times for the last {Limits.FreeTimeWindowDays} days. Cancelling an unused one gives it back."; model.Touch(); return; }
            var tz = model.Zone;
            var now = Now();
            var dayStart = Schedule.StartOfDay(DateTimeOffset.UtcNow, tz).AddDays(((row - now.Row) % 7 + 7) % 7);
            var start = dayStart.AddMinutes(m);
            var len = TimeSpan.FromMinutes(Model.DefaultLength(Kind.Free));
            if (start + len <= DateTimeOffset.UtcNow) start = start.AddDays(7);
            await model.CommitFree(model.FreeTimes.Append(new FreeTime(start, start + len, "Placed on the schedule")).ToList());
            return;
        }
        if (k != Kind.Free) model.Checkpoint();
        model.AddBlock(k, Days.WeekOrder[row], m);
        model.Edited();
    }

    public void ShowGhost(Kind k, Point p) { ghost = (k, p); InvalidateVisual(); }
    public void EndGhost(Kind k, Point p)
    {
        ghost = null;
        InvalidateVisual();
        if (DropAt(p) is { } d) Place(k, d.Row, d.Min);
    }
    public void CancelGhost() { ghost = null; InvalidateVisual(); }
}
