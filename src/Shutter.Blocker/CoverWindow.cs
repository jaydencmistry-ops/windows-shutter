// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// One display's cover. Same layout and words as MacBricker's block screen (main.swift):
// Ember background, "Time to switch off", big countdown, thin progress bar, "Unlocks at",
// clock at the bottom, Appeal on the main display only. Always dark, whatever the theme.

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Shutter.Core;
using Shutter.UI;

namespace Shutter.Blocker;

sealed class CoverWindow : Window
{
    static readonly Theme T = Theme.Ember;
    public readonly Win32.Monitor Display;
    public readonly bool Primary;
    readonly BlockScreen owner;
    bool closing;

    readonly TextBlock headline, countdown, unlocks, clock, note, reply, tamper, bailNote;
    readonly Button bailLink;
    string? bailMessage;
    readonly Border barFill;
    readonly Grid bar;
    readonly Button appealLink;
    readonly Border appealBox;
    readonly TextBox appealField;
    readonly Button send;

    public CoverWindow(Win32.Monitor display, bool primary, BlockScreen owner)
    {
        Display = display; Primary = primary; this.owner = owner;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
        Background = Theme.B(T.Bg); Cursor = Cursors.Arrow; ShowActivated = primary;
        Left = display.Bounds.Left; Top = display.Bounds.Top; Width = display.Bounds.W; Height = display.Bounds.H;

        headline = Ui.Text("Time to switch off", 22, T.Ink(0.55), 300, wrap: false);
        countdown = Ui.Text("", 124, T.Ink(0.92), 200, wrap: false, display: true, mono: true);
        countdown.Margin = new Thickness(0, 14, 0, 0);
        barFill = new Border { Background = Theme.B(T.Sleep), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        bar = new Grid { Width = 320, Height = 2, Background = T.Ink(0.10), Margin = new Thickness(0, 18, 0, 0) };
        bar.Children.Add(barFill);
        unlocks = Ui.Text("", 14, T.Ink(0.58), wrap: false);
        unlocks.Margin = new Thickness(0, 22, 0, 0);
        tamper = Ui.Text("", 12.5, T.Ink(0.58));
        tamper.TextAlignment = TextAlignment.Center; tamper.MaxWidth = 520; tamper.Margin = new Thickness(0, 18, 0, 0);

        var middle = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        foreach (var e in new UIElement[] { headline, countdown, bar, unlocks, tamper }) { ((FrameworkElement)e).HorizontalAlignment = HorizontalAlignment.Center; middle.Children.Add(e); }

        // Appeal (main display only): the same words as the Mac.
        (appealBox, appealField) = Ui.Field(T, "What do you need the PC for right now? e.g. Presentation at 9 tomorrow, finishing the slides", 36, grows: true);
        appealBox.Width = 560;
        appealField.ContextMenuOpening += (_, e) => e.Handled = true; // a menu would end up behind the cover
        send = Ui.Pill(T, "Ask", primary: true, click: () => _ = Send());
        reply = Ui.Text("", 13, T.Ink(0.6));
        reply.TextAlignment = TextAlignment.Center; reply.MaxWidth = 560;
        send.VerticalAlignment = VerticalAlignment.Bottom;
        var askRow = Ui.H(10, appealBox, send);
        askRow.HorizontalAlignment = HorizontalAlignment.Center;
        var askPanel = Ui.V(10, askRow, reply);
        askPanel.Visibility = Visibility.Collapsed;
        askPanel.Margin = new Thickness(0, 28, 0, 0);
        reply.HorizontalAlignment = HorizontalAlignment.Center;
        appealLink = Ui.Link(T, "Appeal", T.Ink(0.58), 13, () =>
        {
            askPanel.Visibility = askPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            owner.Asking(askPanel.Visibility == Visibility.Visible);
            if (askPanel.Visibility == Visibility.Visible) { Activate(); appealField.Focus(); }
        });
        appealLink.HorizontalAlignment = HorizontalAlignment.Center;
        appealLink.Margin = new Thickness(0, 26, 0, 0);
        appealField.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ = Send(); };
        if (primary) { middle.Children.Add(appealLink); middle.Children.Add(askPanel); }

        clock = Ui.Text("", 12, T.Ink(0.55), wrap: false);
        clock.HorizontalAlignment = HorizontalAlignment.Center; clock.VerticalAlignment = VerticalAlignment.Bottom;
        clock.Margin = new Thickness(0, 0, 0, 34);
        note = Ui.Text("", 12, T.Ink(0.55), wrap: false);
        // Test installs only: a clickable Bail next to the shortcut hint, for keyboards where
        // Ctrl+Alt+Win+B can't be pressed (Win lock on gaming keyboards, some remote desktops) (W25).
        bailLink = Ui.Link(T, "Bail", T.Ink(0.8), 13, () => owner.Bail("button"));
        bailLink.Visibility = Visibility.Collapsed;
        bailLink.Margin = new Thickness(0, 0, 0, 0);
        bailNote = Ui.Text("", 12, T.Ink(0.7), wrap: false);
        bailNote.Visibility = Visibility.Collapsed;
        var top = Ui.V(6, note, bailLink, bailNote);
        top.HorizontalAlignment = HorizontalAlignment.Left; top.VerticalAlignment = VerticalAlignment.Top; top.Margin = new Thickness(24, 22, 0, 0);
        note.HorizontalAlignment = HorizontalAlignment.Left; bailLink.HorizontalAlignment = HorizontalAlignment.Left; bailNote.HorizontalAlignment = HorizontalAlignment.Left;

        var root = new Grid();
        root.Children.Add(middle); root.Children.Add(clock); root.Children.Add(top);
        Content = root;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) owner.Escape(); };
    }

    public void Show(BlockStatusReply s)
    {
        headline.Text = s.Cooldown ? "Cooldown. Back to work after this." : "Time to switch off";
        countdown.Text = Format(s.Left);
        var frac = s.Total <= 0 ? 0 : 1 - Math.Clamp((double)s.Left / s.Total, 0, 1);
        barFill.Width = 320 * frac;
        unlocks.Text = s.UnlockAt.Length > 0 ? $"Unlocks at {s.UnlockAt}" : "";
        clock.Text = s.Clock;
        tamper.Text = string.Join("\n", s.TamperNotes);
        tamper.Visibility = s.TamperNotes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        appealLink.Visibility = s.VetoOffered || s.VetoReply != null ? Visibility.Visible : Visibility.Collapsed;
        if (s.VetoReply != null) reply.Text = s.VetoReply;
        send.IsEnabled = !s.VetoBusy; appealField.IsEnabled = !s.VetoBusy && s.VetoOffered;
        note.Text = s.TestBuild ? $"Testing mode is on: Ctrl+Alt+Win+B pauses this for {Limits.BailUnlockMinutes} minutes." : "";
        bailLink.Visibility = s.TestBuild ? Visibility.Visible : Visibility.Collapsed;
        bailNote.Text = bailMessage ?? "";
        bailNote.Visibility = bailMessage != null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// What the last bail press did ("Bailing…", or why it was refused). Null clears it.
    public void BailNote(string? text)
    {
        bailMessage = text;
        bailNote.Text = text ?? "";
        bailNote.Visibility = text != null ? Visibility.Visible : Visibility.Collapsed;
    }

    static string Format(int left)
    {
        left = Math.Max(0, left);
        var h = left / 3600; var m = left % 3600 / 60; var sec = left % 60;
        return h > 0 ? $"{h}:{m:00}:{sec:00}" : $"{m}:{sec:00}";
    }

    async Task Send()
    {
        var text = Core.Ai.AiText.Tidy(appealField.Text).Trim();
        if (text.Length == 0 || !send.IsEnabled) return;
        send.IsEnabled = false;
        reply.Text = "Asking…";
        appealField.Text = "";
        // Not judged (no internet, no credit): give the words back.
        if (!await owner.Appeal(text) && appealField.Text.Length == 0) appealField.Text = text;
    }

    // Alt+F4 and anything else that asks politely: no.
    protected override void OnClosing(CancelEventArgs e) { if (!closing) e.Cancel = true; base.OnClosing(e); }
    public void CloseForReal() { closing = true; Close(); }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win32.ToolWindow(this, noActivate: !Primary);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (Primary) Dispatcher.BeginInvoke(async () =>
        {
            if (owner.AllowTaskManager)
            {
                await Task.Delay(300); // give Task Manager's window time to appear in front
                if (closing || owner.ArrangeWithTaskManager()) return;
            }
            Win32.Cover(this, Display.Bounds); Activate();
        });
    }
}
