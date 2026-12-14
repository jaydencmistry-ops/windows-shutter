// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// First run: the Mac's three screens (Welcome, How it works, Setting up) plus one Windows screen,
// Strict or Soft, because on Windows that choice decides how the account must be set up.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Shutter.Core;

namespace Shutter.Setup;

public sealed partial class MainWindow
{
    static readonly string[] Chapters = { "Welcome", "How it works", "Protection", "Setting up" };

    UIElement Onboarding()
    {
        var pos = Math.Clamp(m.ObStep, 0, Chapters.Length - 1);
        var dock = new DockPanel();

        var progress = new Grid { Margin = new Thickness(44, 40, 44, 0), MaxWidth = 1000 };
        progress.ColumnDefinitions.Add(new ColumnDefinition());
        progress.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        var bars = new UniformGrid4(Chapters.Length);
        for (var k = 0; k < Chapters.Length; k++)
            bars.Children.Add(new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = C.B(k <= pos ? C.T.T1 : C.T.Track), Margin = new Thickness(0, 0, 4, 0) });
        progress.Children.Add(bars);
        var chap = C.Text(Chapters[pos].ToUpperInvariant(), 10.5, 600, C.T.T3);
        chap.HorizontalAlignment = HorizontalAlignment.Right; chap.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(chap, 1); progress.Children.Add(chap);
        DockPanel.SetDock(progress, Dock.Top); dock.Children.Add(progress);

        var foot = new DockPanel { Margin = new Thickness(44, 18, 44, 18), MaxWidth = 1000, LastChildFill = false };
        var count = C.Text($"{pos + 1} of {Chapters.Length}", 12, 400, C.T.T3); count.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(count, Dock.Left); foot.Children.Add(count);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        if (pos > 0) buttons.Children.Add(C.Pill("Back", false, () => { m.ObStep = pos - 1; m.Touch(); }));
        var next = pos == Chapters.Length - 1
            ? C.Pill("Set it up", true, () => { m.Onboarding = false; Prefs.Set("onboarded", "yes"); m.Tab = Tab.Schedule; m.Message = null; m.Touch(); })
            : C.Pill(pos == 0 ? "Get started" : "Continue", true, () => { m.ObStep = pos + 1; m.Touch(); });
        next.IsDefault = true; next.Margin = new Thickness(10, 0, 0, 0);
        buttons.Children.Add(next);
        DockPanel.SetDock(buttons, Dock.Right); foot.Children.Add(buttons);
        var footWrap = new StackPanel();
        footWrap.Children.Add(new Border { Height = 1, Background = C.B(C.T.Line) });
        footWrap.Children.Add(foot);
        DockPanel.SetDock(footWrap, Dock.Bottom); dock.Children.Add(footWrap);

        var body = new StackPanel { MaxWidth = 680, HorizontalAlignment = HorizontalAlignment.Left };
        Screen(pos, body);
        dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new Border { Padding = new Thickness(70, 40, 70, 20), MaxWidth = 1000 - 140 + 140, Child = body } });
        return dock;
    }

    void Heading(StackPanel s, string t, string lead)
    {
        s.Children.Add(C.Text(t, 34, 600));
        var l = C.Text(lead, 15, 400, C.T.T2); l.Margin = new Thickness(0, 10, 0, 24); s.Children.Add(l);
    }

    FrameworkElement Tile(string title, string detail, System.Windows.Media.Color color, bool selected = false, Action? pick = null)
    {
        var s = new StackPanel();
        s.Children.Add(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = C.B(color), HorizontalAlignment = HorizontalAlignment.Left });
        var t = C.Text(title, 19, 600); t.Margin = new Thickness(0, 14, 0, 0); s.Children.Add(t);
        var d = C.Text(detail, 13, 400, C.T.T2); d.Margin = new Thickness(0, 8, 0, 0); s.Children.Add(d);
        var card = C.Card(s);
        card.Margin = new Thickness(0, 0, 12, 0);
        if (pick != null)
        {
            card.Cursor = Cursors.Hand;
            card.BorderBrush = C.B(selected ? C.T.T1 : C.T.Line); card.BorderThickness = new Thickness(selected ? 2 : 1);
            card.MouseLeftButtonUp += (_, _) => pick();
        }
        return card;
    }

    FrameworkElement Step(int n, string title, string detail)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 18) };
        row.Children.Add(new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = C.B(C.T.T1), VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = $"{n}", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = C.B(C.T.Bg), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
        var col = new StackPanel { Margin = new Thickness(14, 0, 0, 0), MaxWidth = 620 };
        col.Children.Add(C.Text(title, 18, 500));
        var d = C.Text(detail, 13, 400, C.T.T2); d.Margin = new Thickness(0, 4, 0, 0); col.Children.Add(d);
        row.Children.Add(col);
        return row;
    }

    void Screen(int pos, StackPanel s)
    {
        switch (pos)
        {
            case 0:
                s.Margin = new Thickness(0, 30, 0, 0);
                s.Children.Add(new Border { Width = 76, Height = 76, Background = C.B(C.T.T1), HorizontalAlignment = HorizontalAlignment.Left, Child = new TextBlock { Text = "WS", FontSize = 30, FontWeight = FontWeights.Bold, Foreground = C.B(C.T.Bg), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, Margin = new Thickness(0, 0, 0, 24) });
                s.Children.Add(C.Text("Screen time you can't cheat.", 48, 600));
                var l = C.Text("Windows Shutter locks your PC overnight, and can have Claude keep you on task during the day.", 16, 400, C.T.T2);
                l.Margin = new Thickness(0, 14, 0, 0); s.Children.Add(l);
                if (Updates.Beta)
                {
                    var b = C.Card(C.Text("Beta testing version. It's the Windows version of MacBricker and it's still being tested. Expect rough edges. If something breaks, go to Settings > Save logs for testing and send the file to Jayden.", 13, 400, C.T.T1), 14);
                    b.Margin = new Thickness(0, 24, 0, 0); s.Children.Add(b);
                }
                break;
            case 1:
            {
                Heading(s, "Three parts. Only the first is required.", "Change any of it later, in your change window.");
                var g = new UniformGrid4(3);
                g.Children.Add(Tile("Sleep block", "Your screen is covered at night. No arguing with it.", C.T.Sleep));
                g.Children.Add(Tile("Smart block", "Claude checks your screen once a minute and warns you if you drift. Use Chrome, Edge or Opera during smart hours.", C.T.Smart));
                g.Children.Add(Tile("Time off", "Ask Claude for time off. It decides if the reason is fair.", C.T.Free));
                s.Children.Add(g);
                break;
            }
            case 2:
            {
                Heading(s, "How hard should it be to get round?", "On Windows this depends on who holds the administrator password. Change it later in Settings.");
                var g = new UniformGrid4(2);
                g.Children.Add(Tile("Strict", "Your everyday account is a Standard user. Someone else (a parent, a friend) keeps the administrator password. Nothing can be switched off.", C.T.Sleep, m.Mode == ProtectionMode.Strict, () => { m.Mode = ProtectionMode.Strict; m.Touch(); }));
                g.Children.Add(Tile("Soft", "Your account can stay an administrator. You could force it open, but every time you do it's recorded and shown on the block screen.", C.T.Smart, m.Mode == ProtectionMode.Soft, () => { m.Mode = ProtectionMode.Soft; m.Touch(); }));
                s.Children.Add(g);
                if (m.Mode == ProtectionMode.Strict && m.S?.AccountIsAdmin == true)
                {
                    var w = C.Text("This account is an administrator right now. Before you rely on strict mode: Windows Settings > Accounts > Other users, add a separate administrator account, give its password to someone else, then change this account to Standard user.", 13, 400, C.T.T1);
                    var card = C.Card(w, 14); card.Margin = new Thickness(0, 18, 0, 0); s.Children.Add(card);
                }
                break;
            }
            default:
                Heading(s, "Set it up your way", "Nothing is blocked until you press Activate.");
                s.Children.Add(Step(1, "Schedule", "Drag the bars to set your sleep block and smart hours."));
                s.Children.Add(Step(2, "Smart block", "Your goals and an API key. Skip it for the sleep block only."));
                s.Children.Add(Step(3, "Settings", "Testing mode is on: Ctrl+Alt+Win+B pauses a block. Turn it off once you trust it."));
                s.Children.Add(Step(4, "Activate", "One administrator password (the Windows prompt). Blocks start straight away."));
                break;
        }
    }
}

/// Equal columns.
sealed class UniformGrid4 : System.Windows.Controls.Primitives.UniformGrid
{
    public UniformGrid4(int columns) { Columns = columns; Rows = 1; }
}
