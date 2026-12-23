// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// "Draw your week": 20 seconds showing how the schedule works, in onboarding and behind "Watch how".
// The same film as the Mac's, but drawn live by the app instead of played from a video file, so it
// needs no codec (some Windows editions ship without one), adds nothing to the download, is sharp at
// any scaling, and shows Windows' own pointer, keys and menu in the theme you picked. It's a small
// model of the schedule driven by a list of timed actions: add, resize, repeat, move, type, right-click,
// delete, undo, save. With animations turned off in Windows it shows a still, and Play.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Shutter.Core;
using Shutter.UI;

namespace Shutter.Setup;

sealed class ScheduleFilm : FrameworkElement
{
    // The pretend window, in its own units, and where the timeline sits in it.
    const double W = 1200, H = 858, X0 = 94, TW = W - 44 - X0, Top = 254.5, RowH = 46, Tray = 754, EditY = 709.5;
    const double End = 16.1, Speed = End / 20; // the script's seconds; the film runs for 20
    static readonly string[] Names = { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };

    sealed class Block { public string Id = ""; public Kind Kind; public int A, B; public List<int> Days = new(); public string? Moved; }
    sealed class Shown { public double A, B, Y, Alpha; }
    record Seg(string Id, Kind Kind, string Key, int Row, int A, int B, bool Start, bool Stop);
    sealed class Drag { public string Id = ""; public char Mode; public int A0, B0, Row, Row0; public double X0; public bool Changed, Split; }
    record Move(double From, double To, double X, double Y, double Arc);
    record Caption(double From, double To, string Text, string? Key = null, double Press = 0);

    readonly Theme T;
    readonly DrawingVisual picture = new();
    readonly List<Move> moves = new();
    readonly List<(double At, Action Do)> actions = new();
    readonly List<Caption> captions = new();
    readonly Dictionary<Kind, (double X, double W)> chips = new();
    readonly double nowKeyX, startBoxX, endBoxX;

    // What's on screen at the current moment
    List<Block> blocks = new();
    List<Seg> segs = new();
    readonly Dictionary<string, Shown> shown = new();
    string? sel, typing;
    Drag? drag;
    bool chipDrag, down, pressSave;
    (Point At, int Row, int Min)? ghost;
    (string Text, double X, int Row)? marker;
    (double X, double Y, double At, int Hot)? menu;
    double typedAt, ripple, last, time;
    int next;
    Point cur;

    TimeSpan? stamp;
    public bool Playing { get; private set; }
    public bool Ended => time >= End;
    public event Action? Changed;

    public ScheduleFilm(Theme t)
    {
        T = t;
        AddVisualChild(picture);
        AutomationProperties.SetName(this, "Animation: drag a colour onto a day to add a block, drag either end to resize it, click days to repeat it, drag it to move it, type an exact time, right-click for more, Delete to remove, Ctrl+Z to undo, then save.");
        var x = 44.0;
        foreach (var k in new[] { Kind.Sleep, Kind.Smart, Kind.Free }) { var w = 28 + 30 + 9 + Wide(WeekTimeline.KindName(k), 14, 500); chips[k] = (x, w); x += w + 10; }
        nowKeyX = x + 6;
        startBoxX = 80 + Wide("Smart hours", 18, 600) + 20;
        endBoxX = startBoxX + 61 + 10 + Wide("to", 14) + 10;
        Script();
        Seek(0);
        IsVisibleChanged += (_, _) => { if (!IsVisible) Pause(); };
        Unloaded += (_, _) => Pause();
        SizeChanged += (_, _) => Draw();
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => picture;
    protected override Size MeasureOverride(Size s)
    {
        var w = double.IsInfinity(s.Width) ? 640 : s.Width;
        if (!double.IsInfinity(s.Height)) w = Math.Min(w, s.Height * 16 / 9);
        return new Size(w, w * 9 / 16);
    }

    // ---------- Playing ----------

    public void Play()
    {
        if (Playing) return;
        if (Ended) Seek(0);
        Playing = true; stamp = null;
        CompositionTarget.Rendering += Tick;
        Changed?.Invoke();
    }

    public void Pause()
    {
        if (!Playing) return;
        Playing = false;
        CompositionTarget.Rendering -= Tick;
        Changed?.Invoke();
    }

    void Tick(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (stamp == now) return; // WPF can raise this twice for one frame
        // A stall (the window was being dragged) holds the film rather than skipping some of it.
        var dt = stamp is { } was ? Math.Min((now - was).TotalSeconds, 0.1) : 0;
        stamp = now;
        Step(Math.Min(time + dt * Speed, End));
        Draw();
        if (Ended) Pause();
    }

    /// Jumps to a moment (in seconds of film) and draws it.
    public void Seek(double seconds)
    {
        blocks = new() { new() { Id = "sleep", Kind = Kind.Sleep, A = 1360, B = 390, Days = { 0, 1, 2, 3, 4, 5, 6 } } };
        shown.Clear();
        sel = typing = null; drag = null; ghost = null; marker = null; menu = null;
        chipDrag = down = pressSave = false;
        typedAt = last = time = 0; ripple = -9; next = 0;
        for (var i = 0; i <= seconds * 60; i++) Step(Math.Min(i / 60.0 * Speed, End));
        Draw();
    }

    // ---------- The script ----------

    static double X(double min) => X0 + TW * min / 1440;
    static double RowY(int row) => Top + RowH * row + RowH / 2;
    static double DayX(int i) => 44 + 60 * i + 27;
    static double Ease(double x) { x = Math.Clamp(x, 0, 1); return x * x * x * (x * (x * 6 - 15) + 10); }
    static double Ease(double t, double a, double b) => Ease((t - a) / (b - a));
    static double Lerp(double a, double b, double k) => a + (b - a) * k;
    static int Snap(double m) => (int)Math.Round(m / 10) * 10;
    Block B(string id) => blocks.First(b => b.Id == id);

    void Script()
    {
        void Go(double a, double b, double x, double y, double arc = 0) => moves.Add(new(a, b, x, y, arc));
        void Do(double t, Action f) => actions.Add((t, f));
        void Say(double a, double b, string s, string? key = null, double press = 0) => captions.Add(new(a, b, s, key, press));
        void Click(double t) { down = true; ripple = t; }
        void Grab(string id, char mode, int a, int b, double x, int row) { down = true; drag = new() { Id = id, Mode = mode, A0 = a, B0 = b, X0 = x, Row = row, Row0 = row }; }
        void Drop() { down = false; drag = null; marker = null; }

        // Add
        Go(.35, 1.0, chips[Kind.Smart].X + 29, 614, -20);
        Do(1.08, () => { down = true; chipDrag = true; });
        Go(1.14, 2.0, X(960), RowY(0), 30);
        Do(2.12, () => { down = chipDrag = false; ghost = null; blocks.Add(new() { Id = "smart", Kind = Kind.Smart, A = 960, B = 1080, Days = { 0 } }); sel = "smart"; });
        Say(.95, 2.42, "Drag a colour onto a day");
        // Resize
        Go(2.25, 2.62, X(1080) - 1, RowY(0));
        Do(2.7, () => Grab("smart", 'e', 960, 1080, X(1080) - 1, 0));
        Go(2.75, 3.4, X(1200) - 1, RowY(0) + 1);
        Do(3.52, Drop);
        Say(2.5, 3.72, "Drag either end to resize");
        // Repeat on more days
        Go(3.6, 4.2, DayX(1), Tray, -60);
        for (var i = 0; i < 4; i++)
        {
            var d = i + 1; var t = 4.28 + i * .27;
            Do(t, () => { Click(t); B("smart").Days.Add(d); });
            Do(t + .08, () => down = false);
            if (i < 3) Go(t + .09, t + .25, DayX(d + 1), Tray);
        }
        Say(3.8, 5.42, "Click days to repeat it");
        // Move every day
        Go(5.25, 5.85, X(1060), RowY(0) + 1, 40);
        Do(5.95, () => Grab("smart", 'm', 960, 1200, X(1060), 0));
        Go(6.0, 6.5, X(1170), RowY(0) + 2); Go(6.52, 6.95, X(1120), RowY(0) + 1);
        Do(7.08, Drop);
        Say(5.55, 7.2, "Drag a bar to move every day at once");
        // Move one day
        Go(7.12, 7.6, X(1150), RowY(4) - 3, -20);
        Do(7.7, () => Grab("smart", 'm', 1020, 1260, X(1150), 4));
        Go(7.78, 8.35, X(1150), RowY(5) + 8);
        Do(8.5, Drop);
        Say(7.32, 8.68, "Drag up or down to move one day");
        // Type a time
        Go(8.58, 9.12, startBoxX + 48, EditY + 2, -60);
        Do(9.2, () => { Click(9.2); typing = "17:00"; typedAt = 9.2; });
        Do(9.28, () => down = false);
        for (var i = 1; i <= 5; i++) { var n = i; Do(9.36 + n * .055, () => { typing = "17:00"[..(5 - n)]; typedAt = 9.36 + n * .055; }); }
        Do(9.86, () => { typing = "1"; typedAt = 9.86; });
        Do(10.0, () => { typing = "14"; typedAt = 10; });
        Do(10.32, () => { typing = null; B("sat").A = 840; });
        Say(8.8, 10.75, "Type an exact time", "Enter", 10.2);
        // Right-click
        Go(10.4, 10.95, X(1020), RowY(5) + 1, 30);
        Do(11.05, () => { ripple = 11.05; menu = (X(1020), RowY(5) + 1, 11.05, -1); });
        Go(11.25, 11.75, X(1020) + 80, RowY(5) + 1 + 21);
        Do(11.92, () => Click(11.92));
        Do(12.0, () => { down = false; menu = null; blocks.Add(Free()); sel = "free"; shown.Clear(); });
        Say(10.8, 12.3, "Right-click to add or remove");
        // Delete, undo
        Go(12.15, 12.6, X(1020) + 150, RowY(6) + 34);
        Do(12.85, () => { blocks.RemoveAll(b => b.Id == "free"); sel = null; shown.Clear(); });
        Say(12.36, 13.38, "Delete it", "Delete", 12.8);
        Do(13.85, () => { blocks.Add(Free()); shown.Clear(); });
        Say(13.44, 14.5, "Undo it", "Ctrl+Z", 13.8);
        // Save
        Go(14.1, 14.95, W - 44 - 65, H - 41.5, 40);
        Do(15.08, () => { Click(15.08); pressSave = true; });
        Do(15.24, () => down = pressSave = false);
        Say(14.56, 99, "Save changes");
        moves.Sort((a, b) => a.From.CompareTo(b.From));
        actions.Sort((a, b) => a.At.CompareTo(b.At));

        static Block Free() => new() { Id = "free", Kind = Kind.Free, A = 1020, B = 1140, Days = { 5 } };
    }

    Point Pointer(double t)
    {
        var p = new Point(760, 560);
        foreach (var m in moves)
        {
            if (t < m.From) break;
            if (t >= m.To) { p = new Point(m.X, m.Y); continue; }
            var k = Ease(t, m.From, m.To);
            var n = new Point(Lerp(p.X, m.X, k), Lerp(p.Y, m.Y, k));
            var d = new Vector(m.X - p.X, m.Y - p.Y);
            if (m.Arc != 0 && d.Length > 0) { var s = Math.Sin(Math.PI * k) * m.Arc / d.Length; n += new Vector(-d.Y * s, d.X * s); }
            return n;
        }
        return p;
    }

    // ---------- One moment to the next ----------

    /// The same order and cutting as the real timeline: smart, free, then sleep on top.
    List<Seg> Segments()
    {
        var all = new List<Seg>();
        foreach (var b in blocks.OrderBy(b => b.Kind switch { Kind.Smart => 0, Kind.Free => 1, _ => 2 }))
            foreach (var d in b.Days)
            {
                var key = $"{b.Id}-{b.Moved ?? d.ToString()}";
                if (b.B > b.A) all.Add(new(b.Id, b.Kind, key, d, b.A, b.B, true, true));
                else { all.Add(new(b.Id, b.Kind, key + "e", d, b.A, 1440, true, false)); all.Add(new(b.Id, b.Kind, key + "m", (d + 1) % 7, 0, b.B, false, true)); }
            }
        var o = new List<Seg>();
        for (var k = 0; k < all.Count; k++)
        {
            var s = all[k];
            var pieces = new List<(int A, int B)> { (s.A, s.B) };
            foreach (var t in all.Skip(k + 1).Where(t => t.Row == s.Row))
                pieces = pieces.SelectMany(p => t.A < p.B && p.A < t.B ? new[] { (p.A, t.A), (t.B, p.B) }.Where(q => q.Item2 - q.Item1 >= 10) : new[] { p }).ToList();
            for (var i = 0; i < pieces.Count; i++)
                o.Add(s with { Key = i > 0 ? $"{s.Key}_{i}" : s.Key, A = pieces[i].A, B = pieces[i].B, Start = s.Start && pieces[i].A == s.A, Stop = s.Stop && pieces[i].B == s.B });
        }
        return o;
    }

    void Step(double t)
    {
        while (next < actions.Count && actions[next].At <= t + 1e-6) actions[next++].Do();
        cur = Pointer(t);
        var dt = t - last; last = time = t;
        if (chipDrag)
        {
            var over = cur.X >= X0 - 10 && cur.X <= X0 + TW + 10 && cur.Y >= Top && cur.Y < Top + 7 * RowH;
            ghost = (cur - new Point(chips[Kind.Smart].X + 29, 614)).Length > 3
                ? (cur, over ? (int)((cur.Y - Top) / RowH) : -1, Snap(Math.Clamp(cur.X - X0, 0, TW) / TW * 1440)) : null;
        }
        else if (drag is { } d)
        {
            var dm = Snap((cur.X - d.X0) / TW * 1440);
            if (d.Mode == 'e') B(d.Id).B = d.B0 + dm;
            else
            {
                var row = Math.Clamp((int)Math.Floor((cur.Y - Top) / RowH), 0, 6);
                if (row != d.Row0 && !d.Split && d.Row0 == 4)
                {
                    B(d.Id).Days.Remove(4);
                    blocks.Add(new() { Id = "sat", Kind = Kind.Smart, Days = { row }, Moved = "moved" });
                    if (shown.Remove("smart-4", out var v)) shown["sat-moved"] = v; // the same bar, still under the pointer
                    d.Id = sel = "sat"; d.Split = true;
                }
                B(d.Id).A = d.A0 + dm; B(d.Id).B = d.B0 + dm; d.Row = row;
            }
            if (dm != 0 || d.Changed || d.Split)
            {
                d.Changed = true;
                var b = B(d.Id);
                marker = (d.Mode == 'e' ? Schedule.Hhmm(b.B) : $"{Schedule.Hhmm(b.A)} to {Schedule.Hhmm(b.B)}", cur.X, d.Mode == 'e' ? 0 : d.Row);
            }
        }
        // Bars ease onto their snapped places.
        var k = 1 - Math.Exp(-dt / .035);
        segs = Segments();
        foreach (var s in segs)
        {
            if (!shown.TryGetValue(s.Key, out var v))
                v = shown[s.Key] = new() { A = s.A, B = s.B, Y = RowY(s.Row), Alpha = t < 5.6 && s.Id == "smart" && s.Row > 0 ? 0 : 1 };
            v.A = Lerp(v.A, s.A, k); v.B = Lerp(v.B, s.B, k); v.Y = Lerp(v.Y, RowY(s.Row), k); v.Alpha = Math.Min(1, v.Alpha + dt / .12);
        }
        foreach (var gone in shown.Keys.Except(segs.Select(s => s.Key)).ToList()) shown.Remove(gone);
        if (menu is { } m) menu = m with { Hot = t > m.At + .2 && cur.Y > m.Y + 5 && cur.Y < m.Y + 5 + ItemH ? 0 : -1 };
    }

    // ---------- Drawing ----------

    readonly Dictionary<(string, double, int, Color, double), FormattedText> texts = new();
    FormattedText Get(string s, double size, int weight, Color c, double alpha = 1)
    {
        var key = (s, size, weight, c, alpha);
        if (texts.TryGetValue(key, out var f)) return f;
        if (texts.Count > 400) texts.Clear();
        return texts[key] = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(size >= 20 ? Theme.Display : Theme.Font, FontStyles.Normal, Theme.W(weight), FontStretches.Normal), size, Theme.B(c, alpha), 2);
    }
    double Wide(string s, double size, int weight = 400) => Get(s, size, weight, T.T1).WidthIncludingTrailingWhitespace;

    /// Text by its baseline: from the left, or centred with middle.
    double Text(DrawingContext dc, string s, double x, double y, double size, Color c, int weight = 400, bool middle = false, double alpha = 1)
    {
        var f = Get(s, size, weight, c, alpha);
        dc.DrawText(f, new Point(middle ? x - f.Width / 2 : x, y - f.Baseline));
        return f.WidthIncludingTrailingWhitespace;
    }

    static void Round(DrawingContext dc, Brush b, double x, double y, double w, double h, double r) => dc.DrawRoundedRectangle(b, null, new Rect(x, y, w, h), r, r);

    /// A soft shadow from a few faint outlines, since a drawing can't blur.
    static void Shade(DrawingContext dc, double x, double y, double w, double h, double r, double blur, double drop, double alpha)
    {
        const int n = 10;
        for (var i = n; i >= 1; i--) { var g = blur * i / n; Round(dc, Theme.B(Colors.Black, alpha / n), x - g, y - g + drop, w + 2 * g, h + 2 * g, r + g); }
    }

    Color Of(Kind k) => k switch { Kind.Sleep => T.Sleep, Kind.Smart => T.Smart, _ => T.Free };

    static readonly Color DarkDesk = Color.FromRgb(0x0d, 0x0b, 0x0a), LightDesk = Color.FromRgb(0xdd, 0xd4, 0xc3);

    void Draw()
    {
        using var dc = picture.RenderOpen();
        var scale = ActualWidth / 1920;
        if (scale <= 0) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), 14, 14));
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawRectangle(Theme.B(T.Dark ? DarkDesk : LightDesk), null, new Rect(0, 0, 1920, 1081));
        // The camera: the whole window, in to the timeline and editor, and out again to save.
        const double far = 1.09, near = 1.6;
        var k = Ease(time, .45, 1.75) * (1 - Ease(time, 13.95, 14.95));
        var z = Math.Exp(Lerp(Math.Log(far), Math.Log(near), k));
        double ox = 960 - W / 2 * z, oy = Lerp(26, -215 * near, (z - far) / (near - far));
        dc.PushTransform(new MatrixTransform(z, 0, 0, z, ox, oy));
        Window(dc);
        dc.Pop();
        Captions(dc);
        Pointer(dc, ox + cur.X * z, oy + cur.Y * z, Lerp(1.45, 1.95, k));
        dc.Pop(); dc.Pop();
    }

    void Window(DrawingContext dc)
    {
        Color t1 = T.T1, t2 = T.T2, t3 = T.T3;
        Shade(dc, 0, 0, W, H, 8, 34, 14, T.Dark ? .6 : .22);
        dc.DrawRoundedRectangle(Theme.B(T.Bg), new Pen(T.Ink(.13), 1), new Rect(-.5, -.5, W + 1, H + 1), 8.5, 8.5);
        // Windows' title bar. The app's name isn't in the film.
        var line = new Pen(Theme.B(t1), 1);
        dc.DrawLine(line, new Point(W - 119, 16.5), new Point(W - 109, 16.5));
        dc.DrawRoundedRectangle(null, line, new Rect(W - 73, 11.5, 9.5, 9.5), 1.5, 1.5);
        dc.DrawLine(line, new Point(W - 28, 11.5), new Point(W - 18, 21.5)); dc.DrawLine(line, new Point(W - 18, 11.5), new Point(W - 28, 21.5));

        var x = W - 44;
        foreach (var n in new[] { "Settings", "Time off", "Smart block", "Schedule" })
        {
            var on = n == "Schedule";
            var w = Wide(n, 15, on ? 500 : 400); x -= w;
            Text(dc, n, x, 89, 15, on ? t1 : t3, on ? 500 : 400);
            if (on) dc.DrawRectangle(Theme.B(t1), null, new Rect(x, 97, w, 1.5));
            x -= 26;
        }
        Text(dc, "Free for 8h 10m", 44, 171.3, 44, t1, 600);
        Text(dc, "Sleep block at 22:40", 44, 201.2, 15, t2);
        foreach (var h in new[] { 0, 6, 12, 18, 24 }) Text(dc, $"{h:00}:00", X0 + Math.Clamp(TW * h / 24, 16, TW - 16), 245.4, 11, t3, middle: true);
        for (var i = 0; i < 7; i++)
        {
            Text(dc, Names[i], 44, RowY(i) + 4.6, 13, i == 1 ? t1 : t3, i == 1 ? 600 : 400);
            Round(dc, Theme.B(T.Track), X0, RowY(i) - 9.5, TW, 19, 8);
        }
        foreach (var s in segs)
        {
            var v = shown[s.Key];
            var l = segs.Any(q => q.Row == s.Row && q.B == s.A) || (!s.Start && s.A == 0) ? 1.5 : 8;
            var r = segs.Any(q => q.Row == s.Row && q.A == s.B) || (!s.Stop && s.B == 1440) ? 1.5 : 8;
            var rect = new Rect(X(v.A), v.Y - 9.5, Math.Max(TW * (v.B - v.A) / 1440, 4), 19);
            dc.PushOpacity(v.Alpha);
            if (s.Id == sel)
            {
                dc.DrawGeometry(Theme.B(t1), null, WeekTimeline.Bar(Rect.Inflate(rect, 3, 3), l + 3, r + 3));
                dc.DrawGeometry(Theme.B(T.Bg), null, WeekTimeline.Bar(Rect.Inflate(rect, 1, 1), l + 1, r + 1));
                rect = Rect.Inflate(rect, -1, -1);
            }
            var shape = WeekTimeline.Bar(rect, l, r);
            dc.DrawGeometry(Theme.B(Of(s.Kind)), null, shape);
            if (s.Kind == Kind.Free) Symbols.Hatch(dc, shape, rect, T.Bg);
            if (rect.Width > 30) Symbols.Draw(dc, s.Kind, rect.Left + 11.5, v.Y, Theme.B(T.Bg));
            dc.Pop();
        }
        double nx = X(870), nw = Wide("Now", 11, 700) + 10;
        Round(dc, Theme.B(t1), nx - 1, RowY(1) - 16, 2, 32, 1);
        Round(dc, Theme.B(t1), nx - nw / 2, RowY(1) - 28, nw, 16, 8);
        Text(dc, "Now", nx, RowY(1) - 16.1, 11, T.Bg, 700, middle: true);

        // The key
        foreach (var (kind, (cx, w)) in chips)
        {
            dc.PushOpacity(ghost != null && kind == Kind.Smart ? .5 : 1);
            dc.DrawRoundedRectangle(Theme.B(T.Track), new Pen(Theme.B(T.Line), 1), new Rect(cx + .5, 597, w - 1, 34), 17, 17);
            var r = new Rect(cx + 14, 606.5, 30, 15); var g = new RectangleGeometry(r, 6, 6);
            dc.DrawGeometry(Theme.B(Of(kind)), null, g);
            if (kind == Kind.Free) Symbols.Hatch(dc, g, r, T.Bg);
            Symbols.Draw(dc, kind, cx + 29, 614, Theme.B(T.Bg));
            Text(dc, WeekTimeline.KindName(kind), cx + 53, 619, 14, t1, 500);
            dc.Pop();
        }
        Round(dc, Theme.B(t1), nowKeyX, 606, 2, 16, 1);
        Text(dc, "Now", nowKeyX + 9, 618.6, 13, t2);
        var hint = Text(dc, "Drag a colour onto a day to add a block. Right-click for more. Delete removes, Ctrl+Z undoes.", 44, 653.3, 12.5, t3);
        Text(dc, "Watch how", 44 + hint + 12, 653.3, 12.5, t1, 500);

        dc.DrawRectangle(Theme.B(T.Line), null, new Rect(44, 680.5, W - 88, 1));
        if (sel != null) Editor(dc);
        double sw = Wide("Save changes", 13.5, 500) + 40, pw = Wide("Preview", 13.5, 500) + 40;
        Round(dc, T.Ink(pressSave ? .75 : 1), W - 44 - sw, H - 59, sw, 35, 16);
        Text(dc, "Save changes", W - 44 - sw / 2, H - 36.8, 13.5, T.Bg, 500, middle: true);
        Round(dc, T.Ink(.08), W - 54 - sw - pw, H - 59, pw, 35, 16);
        Text(dc, "Preview", W - 54 - sw - pw / 2, H - 36.8, 13.5, t1, 500, middle: true);

        if (ghost is { } gh)
        {
            if (gh.Row >= 0)
            {
                Round(dc, Theme.B(T.Smart, .75), X(gh.Min), RowY(gh.Row) - 9.5, TW * 120 / 1440, 19, 8);
                Label(dc, $"{Names[gh.Row]} {Schedule.Hhmm(gh.Min)} to {Schedule.Hhmm(gh.Min + 120)}", X(gh.Min) + 40, RowY(gh.Row) - 22);
            }
            else Round(dc, Theme.B(T.Smart), gh.At.X - 22, gh.At.Y - 9.5, 44, 19, 8);
        }
        if (marker is { } mk) Label(dc, mk.Text, mk.X, Top + mk.Row * RowH + 2);
        if (menu is { } mn) Menu(dc, mn);
    }

    void Label(DrawingContext dc, string s, double x, double y)
    {
        var w = Wide(s, 11.5, 600) + 14;
        Round(dc, Theme.B(T.T1), x - w / 2, y - 10, w, 20, 10);
        Text(dc, s, x, y + 4.1, 11.5, T.Bg, 600, middle: true);
    }

    void Editor(DrawingContext dc)
    {
        var b = B(sel!);
        var r = new Rect(44, EditY - 7, 26, 14); var g = new RectangleGeometry(r, 6, 6);
        dc.DrawGeometry(Theme.B(Of(b.Kind)), null, g);
        if (b.Kind == Kind.Free) Symbols.Hatch(dc, g, r, T.Bg);
        Text(dc, WeekTimeline.Title(b.Kind), 80, EditY + 6.2, 18, T.T1, 600);
        Round(dc, Theme.B(T.Field), startBoxX, EditY - 16, 61, 32, 8);
        var st = typing ?? Schedule.Hhmm(b.A);
        var w = Text(dc, st, startBoxX + 30.5, EditY + 5.6, 16, T.T1, middle: true);
        if (typing != null && (time - typedAt) % 1 < .6) dc.DrawRectangle(Theme.B(T.T1), null, new Rect(startBoxX + 30.5 + w / 2 + .6, EditY - 9, 1.3, 18));
        Text(dc, "to", startBoxX + 71, EditY + 5, 14, T.T2);
        Round(dc, Theme.B(T.Field), endBoxX, EditY - 16, 61, 32, 8);
        Text(dc, Schedule.Hhmm(b.B), endBoxX + 30.5, EditY + 5.6, 16, T.T1, middle: true);
        Text(dc, Schedule.LengthText(b.B - b.A), endBoxX + 77, EditY + 5, 14, T.T3);
        if (typing == null) Symbols.DrawBin(dc, W - 44 - 20, EditY - 9, 17, Theme.B(T.T3));
        if (b.Kind == Kind.Free)
        {
            var sat = DateTime.Today.AddDays(((int)DayOfWeek.Saturday - (int)DateTime.Today.DayOfWeek + 7) % 7);
            Text(dc, $"Once, on {sat.ToString("dddd d MMMM", CultureInfo.GetCultureInfo("en-GB"))}. Smart block is off.", 44, Tray, 13, T.T3);
            return;
        }
        for (var i = 0; i < 7; i++)
        {
            var on = b.Days.Contains(i);
            Round(dc, Theme.B(on ? Of(b.Kind) : T.Track), 44 + 60 * i, Tray - 17, 54, 34, 8);
            Text(dc, Names[i], DayX(i), Tray + 4.8, 13.5, on ? T.Bg : T.T2, on ? 600 : 400, middle: true);
        }
    }

    const double ItemH = 31;

    void Menu(DrawingContext dc, (double X, double Y, double At, int Hot) m)
    {
        const double w = 232, h = 5 + ItemH + 11 + ItemH + 5;
        dc.PushOpacity(Math.Clamp((time - m.At) / .08, 0, 1));
        Shade(dc, m.X, m.Y, w, h, 10, 14, 4, T.Dark ? .5 : .2);
        dc.DrawRoundedRectangle(Theme.B(T.Menu), new Pen(Theme.B(T.Line), 1), new Rect(m.X + .5, m.Y + .5, w - 1, h - 1), 10, 10);
        if (m.Hot == 0) Round(dc, T.Ink(.10), m.X + 5, m.Y + 5, w - 10, ItemH, 6);
        Text(dc, "Add free time Sat 17:00", m.X + 15, m.Y + 25, 13, T.T1);
        dc.DrawRectangle(Theme.B(T.Line), null, new Rect(m.X + 15, m.Y + 5 + ItemH + 5, w - 30, 1));
        Text(dc, "Delete these smart hours", m.X + 15, m.Y + 25 + ItemH + 11, 13, T.T1);
        dc.Pop();
    }

    void Captions(DrawingContext dc)
    {
        foreach (var c in captions)
        {
            var alpha = Math.Min(Ease(time, c.From, c.From + .2), 1 - Ease(time, c.To - .12, c.To + .06));
            if (alpha <= 0) continue;
            var y = 1029 + (1 - Ease(time, c.From, c.From + .24)) * 14;
            var keys = c.Key?.Split('+') ?? Array.Empty<string>();
            double tw = Wide(c.Text, 30, 500), kw = keys.Sum(k => Wide(k, 21, 500) + 32) + Math.Max(0, keys.Length - 1) * 6;
            var w = tw + 60 + (keys.Length > 0 ? kw + 4 : 0);
            var x = 960 - w / 2;
            dc.PushOpacity(alpha);
            dc.PushTransform(new ScaleTransform(1.2, 1.2, 960, 1029));
            Shade(dc, x, y - 31, w, 62, 31, 12, 5, .18);
            Round(dc, Theme.B(T.T1), x, y - 31, w, 62, 31);
            Text(dc, c.Text, x + 30, y + 10.5, 30, T.Bg, 500);
            var pressed = time >= c.Press && time < c.Press + .16;
            var kx = x + 30 + tw + 18;
            foreach (var k in keys)
            {
                var one = Wide(k, 21, 500) + 32; var ky = y - 20 + (pressed ? 2 : 0);
                Round(dc, Theme.B(T.Bg, .45), kx, y - 16, one, 38, 9);
                Round(dc, Theme.B(T.Bg), kx, ky, one, 38, 9);
                Text(dc, k, kx + one / 2, ky + 26, 21, T.T1, 500, middle: true);
                kx += one + 6;
            }
            dc.Pop(); dc.Pop();
        }
    }

    // Windows' pointers.
    static Geometry G(string d) { var g = Geometry.Parse(d); g.Freeze(); return g; }
    static readonly Geometry Arrow = G("M0 0 V16.3 L3.9 12.7 L6.3 18.4 L8.9 17.3 L6.5 11.7 H11.8 z"),
        Sides = G("M-10 0 L-6 -4 V-1 H6 V-4 L10 0 L6 4 V1 H-6 V4 z"),
        Every = G("M0 -10 L3.5 -6.2 H1 V-1 H6.2 V-3.5 L10 0 L6.2 3.5 V1 H1 V6.2 H3.5 L0 10 L-3.5 6.2 H-1 V1 H-6.2 V3.5 L-10 0 L-6.2 -3.5 V-1 H-1 V-6.2 H-3.5 z"),
        Beam = G("M-3.5 -9 H-1 L0 -8.4 L1 -9 H3.5 M0 -8.4 V8.4 M-3.5 9 H-1 L0 8.4 L1 9 H3.5"),
        Hand = G("M-1.6 -1 a1.6 1.6 0 0 1 3.2 0 V6 a1.5 1.5 0 0 1 3 .3 V7 a1.5 1.5 0 0 1 2.9 .5 V8.2 a1.4 1.4 0 0 1 2.6 .6 V13 q0 5.4 -5 5.4 H1.6 q-2.8 0 -4.4 -2.8 L-6 9.9 q-.6 -1.4 .6 -1.9 q1.1 -.4 2 .7 L-1.6 11 z");

    Geometry PointerShape()
    {
        if (menu != null) return Arrow;
        if (chipDrag) return Every;
        if (drag != null) return drag.Mode == 'm' ? Every : Sides;
        if (cur.Y is > 596 and < 632 && chips.Values.Any(c => cur.X > c.X && cur.X < c.X + c.W)) return Every;
        var row = (int)Math.Floor((cur.Y - Top) / RowH);
        foreach (var s in Enumerable.Reverse(segs).Where(s => s.Row == row))
        {
            double a = X(s.A), b = X(s.B);
            if (cur.X < a - 4 || cur.X > b + 4) continue;
            return s.Start && Math.Abs(cur.X - a) < 9 || s.Stop && Math.Abs(cur.X - b) < 9 ? Sides : Every;
        }
        if (sel != null && Math.Abs(cur.Y - EditY) < 16 && (cur.X > startBoxX && cur.X < startBoxX + 61 || cur.X > endBoxX && cur.X < endBoxX + 61)) return Beam;
        if (sel != null && Math.Abs(cur.Y - Tray) < 17 && cur.X is > 44 and < 458) return Hand;
        return cur.Y > H - 59 && cur.Y < H - 24 && cur.X > W - 170 && cur.X < W - 44 ? Hand : Arrow;
    }

    void Pointer(DrawingContext dc, double x, double y, double z)
    {
        var since = time - ripple;
        if (since is >= 0 and < .45)
        {
            var r = Lerp(8, 34, 1 - Math.Pow(1 - since / .45, 3));
            dc.DrawEllipse(null, new Pen(T.Ink((T.Dark ? .7 : .45) * (1 - since / .45)), 3), new Point(x, y), r, r);
        }
        if (down) z *= .92;
        dc.PushTransform(new MatrixTransform(z, 0, 0, z, x, y));
        var g = PointerShape();
        if (g == Beam) { dc.DrawGeometry(null, new Pen(Brushes.White, 3.4), g); dc.DrawGeometry(null, new Pen(Brushes.Black, 1.4), g); }
        else if (g == Sides || g == Every) { dc.DrawGeometry(null, new Pen(Brushes.White, 2.6) { LineJoin = PenLineJoin.Round }, g); dc.DrawGeometry(Brushes.Black, null, g); }
        else dc.DrawGeometry(Brushes.White, new Pen(Brushes.Black, 1.1) { LineJoin = PenLineJoin.Round }, g); // Windows' arrow is white
        dc.Pop();
    }
}

/// The film with its buttons under it. It plays by itself, unless animations are off in Windows
/// (Settings > Accessibility > Visual effects): then it waits on a still from the middle.
sealed class FilmBox : StackPanel
{
    public readonly ScheduleFilm Film;

    public FilmBox(Theme t, FrameworkElement? right = null, bool autoplay = true)
    {
        Film = new ScheduleFilm(t);
        Children.Add(Film);
        var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        var links = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var toggle = C.Link("Play", () => { if (Film.Playing) Film.Pause(); else Film.Play(); });
        var replay = C.Link("Replay", () => { Film.Pause(); Film.Seek(0); Film.Play(); });
        toggle.Margin = new Thickness(0, 0, 20, 0);
        links.Children.Add(toggle); links.Children.Add(replay);
        DockPanel.SetDock(links, Dock.Left); row.Children.Add(links);
        if (right != null) { DockPanel.SetDock(right, Dock.Right); row.Children.Add(right); }
        Children.Add(row);
        void Labels()
        {
            toggle.Content = Film.Playing ? "Pause" : "Play";
            toggle.Visibility = Film.Ended ? Visibility.Collapsed : Visibility.Visible;
        }
        Film.Changed += Labels;
        var started = false;
        Loaded += (_, _) =>
        {
            if (started || !autoplay) return;
            started = true;
            if (SystemParameters.ClientAreaAnimation) Film.Play(); else Film.Seek(Still);
            Labels();
        };
        Labels();
    }

    public const double Still = 6.4;
}
