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
    public required Color Bg, Track, Field, Line, T1, T2, T3, Sleep, Smart, Free, Menu;
    public required bool Dark;

    static Color C(uint v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);

    public static readonly Theme Paper = new()
    {
        Bg = C(0xf3efe7), Track = C(0xe6e0d4), Field = C(0xe8e2d6), Line = C(0xddd6c8),
        T1 = C(0x26231f), T2 = C(0x6e675d), T3 = C(0x6f685e),
        Sleep = C(0x5d6f8f), Smart = C(0x6b7a49), Free = C(0x9c6f36), Menu = C(0xfaf7f1), Dark = false,
    };
    public static readonly Theme Ember = new()
    {
        Bg = C(0x181514), Track = C(0x221e1c), Field = C(0x26211f), Line = C(0x2b2523),
        T1 = C(0xece6e1), T2 = C(0xa89c94), T3 = C(0x8a7e76),
        Sleep = C(0x9a86a8), Smart = C(0xa9ad7f), Free = C(0xb48a6e), Menu = C(0x26211f), Dark = true,
    };

    // In both themes green is smart block and tan is free time.

    /// The theme picked in Setup: the warnings use it too.
    public static Theme Current => For(Prefs.Get("appearance", "system"));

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
public static partial class Ui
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
        var b = new Button { Content = label, Cursor = Cursors.Hand, Focusable = true, FocusVisualStyle = Focus(th, 18) };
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
        var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        over.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88, "b"));
        var press = new Trigger { Property = Button.IsPressedProperty, Value = true };
        press.Setters.Add(new Setter(UIElement.OpacityProperty, 0.75, "b"));
        t.Triggers.Add(over); t.Triggers.Add(dis); t.Triggers.Add(press);
        return t;
    }

    /// A plain text link-style button ("Dismiss", "Open the log").
    public static Button Link(Theme th, string label, Brush? fg = null, double size = 13, Action? click = null)
    {
        var b = new Button { Content = label, Cursor = Cursors.Hand, Foreground = fg ?? Theme.B(th.T2), FontSize = size, FontFamily = Theme.Font, FocusVisualStyle = Focus(th, 4) };
        var t = new ControlTemplate(typeof(Button));
        var hit = new FrameworkElementFactory(typeof(Border), "b"); // a transparent box, so the gaps between letters click too
        hit.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        hit.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        t.VisualTree = hit;
        var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        over.Setters.Add(new Setter(UIElement.OpacityProperty, 0.7, "b"));
        var dis = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        dis.Setters.Add(new Setter(UIElement.OpacityProperty, 0.4, "b"));
        t.Triggers.Add(over); t.Triggers.Add(dis);
        b.Template = t;
        b.Background = Brushes.Transparent;
        if (click != null) b.Click += (_, _) => click();
        return b;
    }

    /// A text box on the field colour in a rounded box, as in the Mac panels. A growing one gets
    /// taller with its text, up to maxHeight, then scrolls. Enter still means "send" (the caller
    /// handles it), and pasted line breaks become spaces.
    public static (Border Box, TextBox Field) Field(Theme th, string placeholder, double height = 32, bool grows = false, double maxHeight = 140)
    {
        var tb = new TextBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Theme.B(th.T1),
            CaretBrush = Theme.B(th.T1), SelectionBrush = Theme.B(th.Sleep), FontFamily = Theme.Font, FontSize = 13,
            VerticalContentAlignment = VerticalAlignment.Center, FocusVisualStyle = null, ContextMenu = EditMenu(),
            TextWrapping = grows ? TextWrapping.Wrap : TextWrapping.NoWrap,
        };
        var hint = Text(placeholder, 13, Theme.B(th.T3), wrap: false);
        hint.IsHitTestVisible = false;
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new Thickness(2, 0, 0, 0);
        tb.TextChanged += (_, _) => hint.Visibility = tb.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var g = new Grid();
        g.Children.Add(hint); g.Children.Add(tb);
        var pad = Math.Max(0, (height - 20) / 2);
        var box = new Border
        {
            Background = Theme.B(th.Field), CornerRadius = new CornerRadius(10), Child = g, BorderThickness = new Thickness(1.5), BorderBrush = Brushes.Transparent,
            Padding = new Thickness(10.5, grows ? pad - 1.5 : 0, 10.5, grows ? pad - 1.5 : 0),
        };
        if (grows)
        {
            box.MinHeight = height;
            tb.MaxHeight = maxHeight;
            tb.MaxLength = Core.Ai.AiText.Max;
            tb.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            DataObject.AddPastingHandler(tb, (_, e) =>
            {
                if (e.DataObject.GetData(DataFormats.UnicodeText) is string t && t.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                    e.DataObject = new DataObject(DataFormats.UnicodeText, Core.Ai.AiText.Tidy(t));
            });
        }
        else box.Height = height;
        FocusRing(th, tb, box);
        return (box, tb);
    }

    /// An outline on the box that has the keyboard.
    public static void FocusRing(Theme th, UIElement field, Border box)
    {
        field.GotKeyboardFocus += (_, _) => box.BorderBrush = th.Ink(0.45);
        field.LostKeyboardFocus += (_, _) => box.BorderBrush = Brushes.Transparent;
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
}
