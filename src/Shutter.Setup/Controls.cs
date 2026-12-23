// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Setup's small controls, styled like the Mac Setup: switch, segmented picker, drop-down, choice
// cards, setting row, section, time box. All of them work from the keyboard: Tab to reach one,
// Space or Enter to use it. The look of open menus and lists is in Shutter.UI/Styles.cs.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Shutter.UI;

namespace Shutter.Setup;

static class C
{
    public static Theme T = Theme.Paper;
    public static Brush B(Color c, double a = 1) => Theme.B(c, a);

    public static TextBlock Text(string s, double size = 13, int weight = 400, Color? color = null) =>
        Ui.Text(s, size, B(color ?? T.T1), weight);

    public static Color KindColor(Kind k) => k switch { Kind.Sleep => T.Sleep, Kind.Smart => T.Smart, _ => T.Free };

    /// Makes anything a button: click, or Tab to it and press Space or Enter. The id lets the window
    /// put the keyboard back on it after a screen is rebuilt.
    public static void Press(FrameworkElement e, string id, Action run, double radius = 8)
    {
        e.Uid = id;
        e.Focusable = true;
        e.Cursor = Cursors.Hand;
        e.FocusVisualStyle = Ui.Focus(T, radius);
        e.MouseLeftButtonDown += (_, a) => { e.Focus(); a.Handled = true; };
        e.MouseLeftButtonUp += (_, a) => { a.Handled = true; run(); };
        e.KeyDown += (_, a) => { if (a.Key is Key.Space or Key.Enter && a.OriginalSource == e) { a.Handled = true; run(); } };
    }

    /// A small switch (the Mac's .switch toggle at .small size).
    public static FrameworkElement Switch(string id, bool on, Action<bool> set, bool enabled = true)
    {
        var knob = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Margin = new Thickness(2) };
        var track = new Border { Width = 36, Height = 20, CornerRadius = new CornerRadius(10), Child = knob };
        void Paint() { track.Background = B(on ? T.T1 : T.Track); knob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left; knob.Background = B(on ? T.Bg : T.T3); }
        Paint();
        track.Opacity = enabled ? 1 : 0.4;
        if (enabled) Press(track, id, () => { on = !on; Paint(); set(on); }, 12);
        return track;
    }

    /// A tick box with its label.
    public static FrameworkElement Check(string id, string label, bool on, Action<bool> set)
    {
        var tick = new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,4 L3.5,7.5 L10,0.5"), Stroke = B(T.Bg), StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var box = new Border { Width = 19, Height = 19, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1.5), BorderBrush = B(on ? T.T1 : T.T3), Background = on ? B(T.T1) : Brushes.Transparent, Child = on ? tick : null, VerticalAlignment = VerticalAlignment.Center };
        var t = Text(label, 14.5, 500); t.Margin = new Thickness(10, 0, 0, 0);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left };
        row.Children.Add(box); row.Children.Add(t);
        Press(row, id, () => set(!on), 6);
        return row;
    }

    /// Segmented picker.
    public static FrameworkElement Segments<TV>(string id, IEnumerable<(string Label, TV Value)> items, TV current, Action<TV> set, bool enabled = true)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var box = new Border { Background = B(T.Track), CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = row, Opacity = enabled ? 1 : 0.4 };
        foreach (var (label, value) in items)
        {
            var on = Equals(value, current);
            var b = new Border { Child = Text(label, 12.5, on ? 600 : 400, on ? T.T1 : T.T2), Padding = new Thickness(12, 4, 12, 5), CornerRadius = new CornerRadius(7), Background = on ? B(T.Bg) : Brushes.Transparent };
            var v = value;
            if (enabled) Press(b, $"{id}:{label}", () => set(v), 9);
            row.Children.Add(b);
        }
        return box;
    }

    /// One answer to a question, with a line saying what it means. All the answers show at once, so
    /// nobody has to switch between them to find out.
    public static FrameworkElement Choice(string id, string title, string detail, bool on, Action pick, bool enabled = true)
    {
        var dot = new Border
        {
            Width = 18, Height = 18, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1.5), BorderBrush = B(on ? T.T1 : T.T3), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 12, 0),
            Child = on ? new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(4.5), Background = B(T.T1) } : null,
        };
        var d = Text(detail, 12.5, 400, T.T2); d.Margin = new Thickness(0, 3, 0, 0);
        var words = new StackPanel();
        words.Children.Add(Text(title, 14.5, on ? 600 : 500)); words.Children.Add(d);
        var row = new DockPanel();
        DockPanel.SetDock(dot, Dock.Left); row.Children.Add(dot); row.Children.Add(words);
        var card = new Border
        {
            Child = row, Padding = new Thickness(15, 13, 16, 14), CornerRadius = new CornerRadius(12), Background = B(T.Track, on ? 0.9 : 0.45),
            BorderThickness = new Thickness(1.5), BorderBrush = on ? B(T.T1) : B(T.Line), Opacity = enabled ? 1 : 0.5,
        };
        if (enabled) Press(card, id, pick, 14);
        return card;
    }

    /// A drop-down in the field colour.
    public static ComboBox Menu<TV>(string id, IEnumerable<(string Label, TV Value)> items, TV current, Action<TV> set, double width = 200, bool enabled = true)
    {
        var cb = new ComboBox { Uid = id, Width = width, IsEnabled = enabled };
        foreach (var (label, value) in items) cb.Items.Add(new ComboBoxItem { Content = label, Tag = value, IsSelected = Equals(value, current) });
        cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is ComboBoxItem i) set(i.Tag is TV v ? v : default!); };
        // The wheel scrolls the page, and doesn't change the setting under the pointer.
        cb.PreviewMouseWheel += (_, e) =>
        {
            if (cb.IsDropDownOpen) return;
            e.Handled = true;
            (cb.Parent as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
        };
        return cb;
    }

    /// Type "22:30", "2230" or "22"; Enter or clicking away applies it. `apply` says if it was taken.
    public static FrameworkElement TimeBox(string id, Func<int> get, Func<int, bool> apply, string tip, bool enabled = true)
    {
        var tb = new TextBox
        {
            Uid = id, Text = Core.Schedule.Hhmm(get()), Width = 61, FontSize = 16, TextAlignment = TextAlignment.Center, Padding = new Thickness(0, 5, 0, 6), IsEnabled = enabled,
            Background = Brushes.Transparent, Foreground = B(T.T1), BorderThickness = new Thickness(0), CaretBrush = B(T.T1), SelectionBrush = B(T.Sleep), ToolTip = tip, ContextMenu = Ui.EditMenu(), MaxLength = 8, FocusVisualStyle = null,
        };
        System.Windows.Documents.Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);
        tb.GotKeyboardFocus += (_, _) => tb.SelectAll();
        tb.PreviewMouseLeftButtonDown += (_, e) => { if (!tb.IsKeyboardFocusWithin) { tb.Focus(); e.Handled = true; } };
        tb.LostKeyboardFocus += (_, _) =>
        {
            var old = get();
            var v = ParseTime(tb.Text);
            if (v != old && (v == null || !apply(v.Value))) { Model.Beep(); v = old; }
            tb.Text = Core.Schedule.Hhmm(v.Value);
        };
        tb.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) tb.Text = Core.Schedule.Hhmm(get());
            if (e.Key is Key.Enter or Key.Escape) { e.Handled = true; Keyboard.ClearFocus(); }
        };
        var box = new Border { CornerRadius = new CornerRadius(8), Background = B(T.Field), Child = tb, BorderThickness = new Thickness(1.5), BorderBrush = Brushes.Transparent, Opacity = enabled ? 1 : 0.5 };
        Ui.FocusRing(T, tb, box);
        return box;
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

    /// Title and detail on the left, a control on the right.
    public static FrameworkElement Row(string title, string detail, UIElement? control)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, control == null ? 0 : 24, 0) };
        left.Children.Add(Text(title, 14.5, 400, T.T1));
        if (detail.Length > 0) { var d = Text(detail, 12.5, 400, T.T2); d.Margin = new Thickness(0, 3, 0, 0); left.Children.Add(d); }
        g.Children.Add(left);
        if (control is FrameworkElement fe) { fe.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(fe, 1); g.Children.Add(fe); }
        return g;
    }

    /// A titled section ("Plain" on the Mac).
    public static StackPanel Section(string title, params UIElement[] kids)
    {
        var s = new StackPanel();
        s.Children.Add(Text(title, 22, 600));
        foreach (var k in kids) { if (k is FrameworkElement fe) fe.Margin = new Thickness(0, 16, 0, 0); s.Children.Add(k); }
        return s;
    }

    public static Border Card(UIElement child, double pad = 18) => new()
    {
        Background = B(T.Track, 0.6), CornerRadius = new CornerRadius(14), Padding = new Thickness(pad), Child = child,
    };

    public static Button Pill(string label, bool primary = false, Action? click = null, Color? tint = null) => Ui.Pill(T, label, primary, tint, click);
    public static Button Link(string label, Action click, Color? color = null, double size = 13) => Ui.Link(T, label, B(color ?? T.T2), size, click);

    public static readonly Color Red = Color.FromRgb(0xd0, 0x4a, 0x3c);

    /// A box that grows with what's typed. Enter runs `enter`, or just leaves the box.
    public static (Border, TextBox) Field(string id, string placeholder, string value, Action<string> set, bool enabled = true, Action? enter = null)
    {
        var (box, tb) = Ui.Field(T, placeholder, 36, grows: true);
        tb.Uid = id;
        tb.Text = value;
        tb.IsEnabled = enabled;
        box.Opacity = enabled ? 1 : 0.5;
        tb.TextChanged += (_, _) => set(tb.Text);
        tb.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; if (enter != null) enter(); else Keyboard.ClearFocus(); } };
        return (box, tb);
    }

    public static (Border, PasswordBox) Secret(string id, string placeholder, Action<string> set, bool enabled = true)
    {
        var pb = new PasswordBox { Uid = id, ContextMenu = Ui.EditMenu(pasteOnly: true), FocusVisualStyle = null, SelectionBrush = B(T.Sleep), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = B(T.T1), CaretBrush = B(T.T1), FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center, IsEnabled = enabled };
        var hint = Ui.Text(placeholder, 13, B(T.T3), wrap: false);
        hint.IsHitTestVisible = false; hint.VerticalAlignment = VerticalAlignment.Center;
        pb.PasswordChanged += (_, _) => { hint.Visibility = pb.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed; set(pb.Password); };
        var g = new Grid(); g.Children.Add(hint); g.Children.Add(pb);
        pb.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Keyboard.ClearFocus(); } };
        var box = new Border { Background = B(T.Field), CornerRadius = new CornerRadius(10), Padding = new Thickness(10.5, 0, 10.5, 0), BorderThickness = new Thickness(1.5), BorderBrush = Brushes.Transparent, Height = 36, Child = g, Opacity = enabled ? 1 : 0.5 };
        Ui.FocusRing(T, pb, box);
        return (box, pb);
    }

    public static System.Windows.Shapes.Ellipse Dot(Color c, double size = 8) => new() { Width = size, Height = size, Fill = B(c), VerticalAlignment = VerticalAlignment.Center };
}
