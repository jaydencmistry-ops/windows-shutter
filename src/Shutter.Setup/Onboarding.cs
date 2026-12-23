// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// First run: the Mac's four screens (Welcome, How it works, Draw your week, Setting up) plus one for
// Windows, who has the administrator password, because that decides how hard a block is to get past.
// It's the same question, answers and words as in Settings (PasswordChoice in Tabs.cs).

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Shutter.Core;
using Shutter.UI;

namespace Shutter.Setup;

public sealed partial class MainWindow
{
    static readonly string[] Chapters = { "Welcome", "How it works", "Draw your week", "Password", "Setting up" };

    UIElement Onboarding()
    {
        var pos = Math.Clamp(m.ObStep, 0, Chapters.Length - 1);
        var dock = new DockPanel();

        var progress = new Grid { Margin = new Thickness(44, 34, 44, 0), MaxWidth = 1000 };
        progress.ColumnDefinitions.Add(new ColumnDefinition());
        progress.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        var bars = new UniformGrid4(Chapters.Length);
        for (var k = 0; k < Chapters.Length; k++)
            bars.Children.Add(new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = C.B(k <= pos ? C.T.T1 : C.T.Track), Margin = new Thickness(0, 0, 4, 0) });
        progress.Children.Add(bars);
        var chap = C.Text(Chapters[pos], 12, 500, C.T.T3);
        chap.HorizontalAlignment = HorizontalAlignment.Right; chap.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(chap, 1); progress.Children.Add(chap);
        DockPanel.SetDock(progress, Dock.Top); dock.Children.Add(progress);

        var foot = new DockPanel { Margin = new Thickness(44, 16, 44, 18), MaxWidth = 1000, LastChildFill = false };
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

        var body = new StackPanel { MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
        Screen(pos, body);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = new Border { Padding = new Thickness(44, 36, 44, 20), MaxWidth = 1088, Child = body } };
        // The film takes what height is left, so its buttons are in sight on a small screen too.
        if (pos == 2) scroll.SizeChanged += (_, _) => body.Width = Math.Clamp((scroll.ActualHeight - 215) * 16 / 9, 420, 720);
        dock.Children.Add(scroll);
        return dock;
    }

    void Heading(StackPanel s, string t, string lead)
    {
        s.Children.Add(C.Text(t, 34, 600));
        var l = C.Text(lead, 15, 400, C.T.T2); l.Margin = new Thickness(0, 8, 0, 22); s.Children.Add(l);
    }

    static FrameworkElement Tile(Kind kind, string title, string detail)
    {
        var s = new StackPanel();
        s.Children.Add(new Swatch(kind, 40, 19, symbol: true) { HorizontalAlignment = HorizontalAlignment.Left });
        var t = C.Text(title, 18, 600); t.Margin = new Thickness(0, 14, 0, 0); s.Children.Add(t);
        var d = C.Text(detail, 13, 400, C.T.T2); d.Margin = new Thickness(0, 6, 0, 0); s.Children.Add(d);
        var card = C.Card(s);
        card.Margin = new Thickness(0, 0, 12, 0);
        return card;
    }

    FrameworkElement Step(int n, string title, string detail)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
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
                s.Children.Add(new Image { Source = Ui.AppIcon(), Width = 76, Height = 76, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 22) });
                s.Children.Add(C.Text("Screen time you can't cheat.", 46, 600));
                var l = C.Text($"{Brand.Name} locks your PC overnight, and can have AI keep you on task during the day.", 16, 400, C.T.T2);
                l.Margin = new Thickness(0, 12, 0, 0); s.Children.Add(l);
                if (Updates.Beta)
                {
                    var b = C.Card(C.Text("This is a beta, so expect rough edges. If something breaks, go to Settings, press Save logs for testing and send the file to Jayden.", 13), 14);
                    b.Margin = new Thickness(0, 24, 0, 0); s.Children.Add(b);
                }
                break;
            case 1:
            {
                Heading(s, "Three parts. Only the first is required.", "Change any of it later, in your change window.");
                var g = new UniformGrid4(3);
                g.Children.Add(Tile(Kind.Sleep, "Sleep block", "Your screen is covered at night, at the times you set."));
                g.Children.Add(Tile(Kind.Smart, "Smart block", "AI checks your screen once a minute and warns you if you drift. 18 or over only."));
                g.Children.Add(Tile(Kind.Free, "Time off", "Ask the AI for time off. It decides if the reason is fair."));
                s.Children.Add(g);
                break;
            }
            case 2:
                Heading(s, "Draw your week", "How the schedule works, in 20 seconds. Watch it again any time from the Schedule tab.");
                s.Children.Add(new FilmBox(C.T));
                s.Children.Add(Spaced(C.Text("The first time, Save changes says Activate. Free time can be added once smart block is on.", 12.5, 400, C.T.T3), 10));
                break;
            case 3:
                Heading(s, PasswordQuestion, "Windows asks for it when settings are saved. It decides how hard a block is to get past. Change your answer later in Settings.");
                s.Children.Add(PasswordChoice(false));
                break;
            default:
                Heading(s, "Set it up your way", "Nothing is blocked until you press Activate.");
                s.Children.Add(Step(1, "Schedule", "Drag the bars to set your sleep block and smart hours."));
                s.Children.Add(Step(2, "Smart block", "For people aged 18 or over. Add your goals and an API key, and use Chrome, Edge or Opera. Skip it if you only want the sleep block."));
                s.Children.Add(Step(3, "Settings", "Testing mode is on, so Ctrl+Alt+Win+B pauses a block. Turn it off once you trust it."));
                s.Children.Add(Step(4, "Activate", "Windows asks for the administrator password once. Blocks start straight away."));
                break;
        }
    }
}

/// Equal columns.
sealed class UniformGrid4 : System.Windows.Controls.Primitives.UniformGrid
{
    public UniformGrid4(int columns) { Columns = columns; Rows = 1; }
}
