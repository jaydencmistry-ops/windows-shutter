// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Setup's small controls, styled like the Mac Setup: switch, segmented picker, drop-down,
// setting row, section, dialog card.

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

    /// A small switch (the Mac's .switch toggle at .small size).
    public static FrameworkElement Switch(bool on, Action<bool> set, bool enabled = true)
    {
        var knob = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = Brushes.White, Margin = new Thickness(2) };
        var track = new Border { Width = 36, Height = 20, CornerRadius = new CornerRadius(10), Child = knob, Cursor = enabled ? Cursors.Hand : Cursors.Arrow };
        void Paint() { track.Background = B(on ? T.T1 : T.Track); knob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left; knob.Background = B(on ? T.Bg : T.T3); }
        Paint();
        track.Opacity = enabled ? 1 : 0.4;
        track.MouseLeftButtonUp += (_, _) => { if (!enabled) return; on = !on; Paint(); set(on); };
        return track;
    }

    /// Segmented picker.
    public static FrameworkElement Segments<TV>(IEnumerable<(string Label, TV Value)> items, TV current, Action<TV> set, bool enabled = true)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var box = new Border { Background = B(T.Track), CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = row, Opacity = enabled ? 1 : 0.4 };
        foreach (var (label, value) in items)
        {
            var on = Equals(value, current);
            var t = Text(label, 12.5, on ? 600 : 400, on ? T.T1 : T.T2);
            var b = new Border { Child = t, Padding = new Thickness(12, 4, 12, 5), CornerRadius = new CornerRadius(7), Background = on ? B(T.Bg) : Brushes.Transparent, Cursor = enabled ? Cursors.Hand : Cursors.Arrow };
            var v = value;
            b.MouseLeftButtonUp += (_, _) => { if (enabled) set(v); };
            row.Children.Add(b);
        }
        return box;
    }

    /// A drop-down in the field colour.
    public static ComboBox Menu<TV>(IEnumerable<(string Label, TV Value)> items, TV current, Action<TV> set, double width = 180, bool enabled = true)
    {
        var cb = new ComboBox { Width = width, IsEnabled = enabled, FontFamily = Theme.Font, FontSize = 13 };
        foreach (var (label, value) in items) cb.Items.Add(new ComboBoxItem { Content = label, Tag = value, IsSelected = Equals(value, current) });
        cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is ComboBoxItem { Tag: TV v }) set(v); else if (cb.SelectedItem is ComboBoxItem { Tag: null }) set(default!); };
        return cb;
    }

    /// Title and detail on the left, a control on the right.
    public static FrameworkElement Row(string title, string detail, UIElement? control)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel();
        left.Children.Add(Text(title, 14.5, 400, T.T1));
        if (detail.Length > 0) { var d = Text(detail, 12, 400, T.T2); d.Margin = new Thickness(0, 3, 16, 0); left.Children.Add(d); }
        g.Children.Add(left);
        if (control is FrameworkElement fe) { fe.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(fe, 1); g.Children.Add(fe); }
        return g;
    }

    /// A titled section ("Plain" on the Mac).
    public static StackPanel Section(string title, params UIElement[] kids)
    {
        var s = new StackPanel();
        s.Children.Add(Text(title, 18, 600));
        foreach (var k in kids) { if (k is FrameworkElement fe) fe.Margin = new Thickness(0, 14, 0, 0); s.Children.Add(k); }
        return s;
    }

    public static Border Card(UIElement child, double pad = 18) => new()
    {
        Background = B(T.Track, 0.6), CornerRadius = new CornerRadius(14), Padding = new Thickness(pad), Child = child,
    };

    public static Button Pill(string label, bool primary = false, Action? click = null, Color? tint = null) => Ui.Pill(T, label, primary, tint, click);
    public static Button Link(string label, Action click, Color? color = null, double size = 13) => Ui.Link(T, label, B(color ?? T.T2), size, click);

    public static readonly Color Red = Color.FromRgb(0xd0, 0x4a, 0x3c);

    public static (Border, TextBox) Field(string placeholder, string value, Action<string> set, bool multiline = false, bool enabled = true)
    {
        var (box, tb) = Ui.Field(T, placeholder, multiline ? 52 : 34, multiline);
        tb.Text = value;
        tb.IsEnabled = enabled;
        box.Opacity = enabled ? 1 : 0.5;
        tb.TextChanged += (_, _) => set(tb.Text);
        return (box, tb);
    }

    public static (Border, PasswordBox) Secret(string placeholder, Action<string> set, bool enabled = true)
    {
        var pb = new PasswordBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = B(T.T1), CaretBrush = B(T.T1), FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center, IsEnabled = enabled };
        var hint = Ui.Text(placeholder, 13, B(T.T3), wrap: false);
        hint.IsHitTestVisible = false; hint.VerticalAlignment = VerticalAlignment.Center;
        pb.PasswordChanged += (_, _) => { hint.Visibility = pb.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed; set(pb.Password); };
        var g = new Grid(); g.Children.Add(hint); g.Children.Add(pb);
        return (new Border { Background = B(T.Field), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 0, 12, 0), Height = 34, Child = g, Opacity = enabled ? 1 : 0.5 }, pb);
    }

    public static System.Windows.Shapes.Ellipse Dot(Color c, double size = 8) => new() { Width = size, Height = size, Fill = B(c), VerticalAlignment = VerticalAlignment.Center };
}
