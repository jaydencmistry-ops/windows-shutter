// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Paper (light) and Ember (dark): the same colours as MacBricker's Setup, panels and block screen.
// Type: the Mac uses Helvetica Neue; Windows has Segoe UI Variable, the closest native face.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Shutter.UI;

public sealed class Theme
{
    public required Color Bg, Track, Field, Line, T1, T2, T3, Sleep, Smart, Free, Change;
    public required bool Dark;

    static Color C(uint v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);

    public static readonly Theme Paper = new()
    {
        Bg = C(0xf3efe7), Track = C(0xe6e0d4), Field = C(0xe8e2d6), Line = C(0xddd6c8),
        T1 = C(0x26231f), T2 = C(0x6e675d), T3 = C(0xa39b8e),
        Sleep = C(0x5d6f8f), Smart = C(0x8b9a68), Free = C(0xc59a5e), Change = C(0xcfc6b6), Dark = false,
    };
    public static readonly Theme Ember = new()
    {
        Bg = C(0x181514), Track = C(0x221e1c), Field = C(0x26211f), Line = C(0x2b2523),
        T1 = C(0xece6e1), T2 = C(0xa89c94), T3 = C(0x6c615a),
        Sleep = C(0x9a86a8), Smart = C(0xb48a6e), Free = C(0xa9ad7f), Change = C(0x4d4440), Dark = true,
    };

    /// "system", "light" or "dark" (Setup's own preference, not part of the schedule).
    public static Theme For(string appearance) => appearance switch
    {
        "light" => Paper,
        "dark" => Ember,
        _ => SystemIsDark() ? Ember : Paper,
    };

    public static bool SystemIsDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    public static Brush B(Color c, double a = 1) { var b = new SolidColorBrush(Color.FromArgb((byte)(a * 255), c.R, c.G, c.B)); b.Freeze(); return b; }
    public Brush Ink(double a) => B(T1, a);

    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
    public static readonly FontFamily Mono = new("Segoe UI Variable Display, Segoe UI"); // tabular digits via Typography

    public static FontWeight W(int w) => FontWeight.FromOpenTypeWeight(w);
}

/// Small builders so every screen reads like the SwiftUI it mirrors.
public static class Ui
{
    public static TextBlock Text(string s, double size, Brush fg, int weight = 400, bool wrap = true, bool display = false, bool mono = false)
    {
        var t = new TextBlock
        {
            Text = s, FontSize = size, Foreground = fg, FontWeight = Theme.W(weight),
            FontFamily = display || size >= 20 ? Theme.Display : Theme.Font,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        };
        if (mono) System.Windows.Documents.Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        return t;
    }

    /// The app's pill button: ink fill when primary, faint ink otherwise.
    public static Button Pill(Theme th, string label, bool primary = false, Color? tint = null, Action? click = null)
    {
        var b = new Button { Content = label, Cursor = Cursors.Hand, Focusable = true };
        b.Template = PillTemplate(th, primary, tint);
        b.FontFamily = Theme.Font; b.FontSize = 13.5; b.FontWeight = Theme.W(500);
        b.Foreground = primary ? Theme.B(tint != null ? Colors.White : th.Bg) : th.Ink(0.85);
        if (click != null) b.Click += (_, _) => click();
        return b;
    }

    static ControlTemplate PillTemplate(Theme th, bool primary, Color? tint)
    {
        var fill = primary ? Theme.B(tint ?? th.T1) : th.Ink(0.08);
        var t = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.Name = "b";
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(16));
        border.SetValue(Border.BackgroundProperty, fill);
        border.SetValue(Border.PaddingProperty, new Thickness(20, 8, 20, 9));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(cp);
        t.VisualTree = border;
        var dis = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        dis.Setters.Add(new Setter(UIElement.OpacityProperty, 0.35, "b"));
        var press = new Trigger { Property = Button.IsPressedProperty, Value = true };
        press.Setters.Add(new Setter(UIElement.OpacityProperty, 0.75, "b"));
        t.Triggers.Add(dis); t.Triggers.Add(press);
        return t;
    }

    /// A plain text link-style button ("Dismiss", "Open the log").
    public static Button Link(Theme th, string label, Brush? fg = null, double size = 13, Action? click = null)
    {
        var b = new Button { Content = label, Cursor = Cursors.Hand, Foreground = fg ?? Theme.B(th.T2), FontSize = size, FontFamily = Theme.Font };
        var t = new ControlTemplate(typeof(Button));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        t.VisualTree = cp;
        b.Template = t;
        b.Background = Brushes.Transparent;
        if (click != null) b.Click += (_, _) => click();
        return b;
    }

    /// A text box on the field colour in a rounded box, as in the Mac panels.
    public static (Border Box, TextBox Field) Field(Theme th, string placeholder, double height = 32, bool multiline = false)
    {
        var tb = new TextBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Theme.B(th.T1),
            CaretBrush = Theme.B(th.T1), FontFamily = Theme.Font, FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center,
            AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
        };
        var hint = Text(placeholder, 13, Theme.B(th.T3), wrap: false);
        hint.IsHitTestVisible = false;
        hint.VerticalAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center;
        hint.Margin = new Thickness(2, multiline ? 1 : 0, 0, 0);
        tb.TextChanged += (_, _) => hint.Visibility = tb.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var g = new Grid();
        g.Children.Add(hint); g.Children.Add(tb);
        var box = new Border { Background = Theme.B(th.Field), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, multiline ? 7 : 0, 12, multiline ? 7 : 0), Child = g };
        if (!multiline) box.Height = height; else box.MinHeight = height;
        return (box, tb);
    }

    public static StackPanel V(double spacing, params UIElement[] kids) => Stack(Orientation.Vertical, spacing, kids);
    public static StackPanel H(double spacing, params UIElement[] kids) => Stack(Orientation.Horizontal, spacing, kids);

    static StackPanel Stack(Orientation o, double spacing, UIElement[] kids)
    {
        var s = new StackPanel { Orientation = o };
        for (var i = 0; i < kids.Length; i++)
        {
            if (kids[i] is FrameworkElement fe && i > 0)
                fe.Margin = o == Orientation.Vertical ? new Thickness(fe.Margin.Left, fe.Margin.Top + spacing, fe.Margin.Right, fe.Margin.Bottom)
                                                      : new Thickness(fe.Margin.Left + spacing, fe.Margin.Top, fe.Margin.Right, fe.Margin.Bottom);
            s.Children.Add(kids[i]);
        }
        return s;
    }

    /// The maker's mark, boxed like the icon's hard strokes.
    public static Border Stamp(Brush fg, Brush line, double size = 9.5) => new()
    {
        BorderBrush = line, BorderThickness = new Thickness(1), Padding = new Thickness(7, 3, 7, 3),
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        Child = Text(Core.Legal.Stamp, size, fg, 600, wrap: false),
    };
}
