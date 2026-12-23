// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// The warning panel and notice panel, copied from MacBricker's Smart.swift: same sizes, words,
// order and behaviour (Dismiss shrinks it to a "Locks in 4:32" pill; the countdown keeps running).
// Both sit top right of the main display's work area, above other windows, without taking focus
// until the user clicks into the field.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Shutter.Core;
using Shutter.Core.Smart;
using Shutter.UI;

namespace Shutter.Monitor;

abstract class Panel : Window
{
    protected readonly Theme T;
    protected Panel(Theme t, double width)
    {
        T = t;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; ShowActivated = false;
        SizeToContent = SizeToContent.Height; Width = width + 24;
    }

    protected Border Box(UIElement content) => new()
    {
        Background = Theme.B(T.Bg), CornerRadius = new CornerRadius(18), BorderBrush = T.Ink(0.08), BorderThickness = new Thickness(1),
        Margin = new Thickness(12), Child = content,
        Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.25, Direction = 270 },
    };

    protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); Win32.ToolWindow(this); }

    /// Top right of the main display's work area, 16 px in (as on the Mac).
    public void Place()
    {
        var wa = SystemParameters.WorkArea;
        UpdateLayout();
        Left = wa.Right - ActualWidth - 16 + 12;
        Top = wa.Top + 16 - 12;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { base.OnMouseLeftButtonDown(e); try { DragMove(); } catch { } }
}

sealed class WarningPanel : Panel
{
    readonly Func<string, Task> send;
    public readonly int Generation;
    readonly bool explainOff, lift;
    readonly TextBlock title, countdown, reason, replyText, left;
    readonly Border fieldBox;
    readonly TextBox field;
    readonly Button button, open, dismiss;
    readonly List<FrameworkElement> expandedOnly = new();
    readonly StackPanel stack;
    bool compact, busy, followUp;
    bool sending;      // waiting for the service to answer
    string? sent;      // what was sent, until we know the AI judged it
    int appealsLeft = Limits.AppealsPerDay;
    readonly string fullTitle, compactTitle;

    public WarningPanel(Theme t, PanelSnapshot s, Func<string, Task> send) : base(t, 380)
    {
        this.send = send;
        Generation = s.Generation;
        explainOff = s.ExplainOff;
        lift = s.LiftScope != null;
        fullTitle = lift ? "Back to your task?" : s.Asks ? "What are you working on?" : "Back to work?";
        compactTitle = lift ? "Block returns in" : "Locks in";

        title = Ui.Text(fullTitle, 18, Theme.B(t.T1), 600, wrap: false);
        countdown = Ui.Text("", 18, Theme.B(t.T1), 300, wrap: false, mono: true);
        countdown.HorizontalAlignment = HorizontalAlignment.Right;
        open = Ui.Pill(t, "Open", click: Expand);
        open.Visibility = Visibility.Collapsed; open.Margin = new Thickness(10, 0, 0, 0);
        var top = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(open, Dock.Right); DockPanel.SetDock(countdown, Dock.Right);
        top.Children.Add(open); top.Children.Add(countdown); top.Children.Add(title);

        reason = Ui.Text(s.Reason, 13, Theme.B(t.T2));
        var lockNote = Ui.Text(s.LiftScope is { } scope ? $"Allowed: {scope}. Switch back, or the sleep block returns."
            : explainOff ? "Switch back, or it locks for 10 minutes." : "Switch back or explain, or it locks for 10 minutes.", 12, Theme.B(t.T3));

        (fieldBox, field) = Ui.Field(t, s.Asks ? "e.g. Tutorial for the spreadsheet I'm building" : "Why is this work?", grows: true, maxHeight: 110);
        button = Ui.Pill(t, "Explain", primary: true, click: Submit);
        field.KeyDown += (_, e) => { if (e.Key == Key.Enter) Submit(); };
        var row = new DockPanel();
        DockPanel.SetDock(button, Dock.Right); button.Margin = new Thickness(8, 0, 0, 0); button.VerticalAlignment = VerticalAlignment.Bottom;
        row.Children.Add(button); row.Children.Add(fieldBox);

        replyText = Ui.Text("", 13, Theme.B(t.T1));
        replyText.Visibility = Visibility.Collapsed;
        left = Ui.Text("", 11.5, Theme.B(t.T3), wrap: false);
        dismiss = Ui.Link(t, "Dismiss", Theme.B(t.T2), 12, Collapse);
        dismiss.FontWeight = Theme.W(500);
        var bottom = new DockPanel();
        DockPanel.SetDock(dismiss, Dock.Right);
        bottom.Children.Add(dismiss); bottom.Children.Add(left);

        stack = new StackPanel { Margin = new Thickness(20, 18, 20, 14) };
        void Add(FrameworkElement e, double gap) { e.Margin = new Thickness(0, gap, 0, 0); stack.Children.Add(e); }
        Add(top, 0); Add(reason, 4); Add(lockNote, 8); Add(row, 14); Add(replyText, 8); Add(bottom, 12);
        expandedOnly.AddRange(new FrameworkElement[] { reason, lockNote, row, bottom });
        if (explainOff) { row.Visibility = Visibility.Collapsed; expandedOnly.Remove(row); }
        if (lift) left.Visibility = Visibility.Collapsed;
        Content = Box(stack);
        // Clicking into the field is the one moment the panel takes focus (so typing works).
        field.PreviewMouseDown += (_, _) => { ShowActivated = true; Activate(); };
        Update(s);
    }

    public void Update(PanelSnapshot s)
    {
        countdown.Text = Schedule.FormatDuration(Math.Max(s.LeftSeconds, 0));
        if (reason.Text != s.Reason) reason.Text = s.Reason;
        appealsLeft = s.AppealsLeft; followUp = s.FollowUp;
        SetBusy(s.Busy || sending);
        if (sent != null && !busy)
        {
            // The AI never judged it (no internet, no credit): give the words back, so they needn't be typed twice.
            if (!s.Judged && field.Text.Length == 0) { field.Text = sent; field.CaretIndex = sent.Length; }
            sent = null;
        }
        SetReply(s.Reply);
        left.Text = explainOff ? ""
            : followUp ? $"Answering is free · {appealsLeft} left today"
            : appealsLeft == 0 ? "No explanations left today"
            : $"{appealsLeft} of {Limits.AppealsPerDay} explanations left today";
    }

    void SetBusy(bool b)
    {
        busy = b;
        var can = appealsLeft > 0 || followUp;
        field.IsEnabled = !b && can; button.IsEnabled = !b && can;
        button.Content = b ? "Checking…" : followUp ? "Reply" : "Explain";
    }

    void SetReply(string r)
    {
        replyText.Text = r;
        replyText.Visibility = r.Length == 0 || compact ? Visibility.Collapsed : Visibility.Visible;
    }

    async void Submit()
    {
        var text = Core.Ai.AiText.Tidy(field.Text).Trim();
        if (text.Length == 0 || busy) return;
        sent = text; sending = true;
        field.Text = "";
        SetBusy(true);
        try { await send(text); } finally { sending = false; }
    }

    /// Setup's "Preview the warning": the real panel with made-up words. Locks nothing, sends nothing.
    public static void Preview(Action done)
    {
        var t = Theme.Current;
        Ui.Install(t);
        var ends = DateTimeOffset.UtcNow.AddSeconds(30);
        var reply = "";
        PanelSnapshot Now() => new(true, 0, true, "Preview: the AI's reason goes here. This one closes by itself and locks nothing.",
            (int)Math.Ceiling((ends - DateTimeOffset.UtcNow).TotalSeconds), Limits.AppealsPerDay, false, false, null, reply, false);
        var p = new WarningPanel(t, Now(), _ => { reply = "The AI's answer goes here. Nothing was sent."; return Task.CompletedTask; });
        var clock = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        clock.Tick += (_, _) => { if (DateTimeOffset.UtcNow < ends) p.Update(Now()); else { clock.Stop(); p.Close(); done(); } };
        p.Show();
        p.Place();
        clock.Start();
    }

    void Collapse()
    {
        if (compact) return;
        compact = true;
        foreach (var e in expandedOnly) e.Visibility = Visibility.Collapsed;
        replyText.Visibility = Visibility.Collapsed;
        title.Text = compactTitle; title.FontSize = 14; title.FontWeight = Theme.W(500);
        countdown.FontSize = 14; countdown.FontWeight = Theme.W(400);
        open.Visibility = Visibility.Visible;
        var right = Left + Width; Width = 250 + 24; Left = right - Width;
    }

    void Expand()
    {
        if (!compact) return;
        compact = false;
        foreach (var e in expandedOnly) e.Visibility = Visibility.Visible;
        replyText.Visibility = replyText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        title.Text = fullTitle; title.FontSize = 18; title.FontWeight = Theme.W(600);
        countdown.FontSize = 18; countdown.FontWeight = Theme.W(300);
        open.Visibility = Visibility.Collapsed;
        var right = Left + Width; Width = 380 + 24; Left = right - Width;
    }
}

/// One-off messages: cost reports, "check your API key", lapsed subscription, social lock ended.
sealed class NoticePanel : Panel
{
    public NoticePanel(Theme t, Notice n, Action onClose) : base(t, 360)
    {
        var title = Ui.Text(n.Title, 15, Theme.B(t.T1), 600);
        var body = Ui.Text(n.Body, 13, Theme.B(t.T2));
        var ok = Ui.Pill(t, "OK", primary: n.Action.Length == 0, click: () => { Close(); onClose(); });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (n.Action.Length > 0 && SubscriptionOptions.SafeLink(n.Url))
        {
            var act = Ui.Pill(t, n.Action, primary: true, click: () =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(n.Url) { UseShellExecute = true }); } catch { }
                Close(); onClose();
            });
            buttons.Children.Add(ok); ok.Margin = new Thickness(0, 0, 8, 0);
            buttons.Children.Add(act);
        }
        else buttons.Children.Add(ok);
        var stack = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
        stack.Children.Add(title);
        body.Margin = new Thickness(0, 6, 0, 0); stack.Children.Add(body);
        buttons.Margin = new Thickness(0, 14, 0, 0); stack.Children.Add(buttons);
        Content = Box(stack);
    }
}

/// Windows only (20 Dec 2026): 5 minutes before a sleep block, so the PC can be shut down
/// properly instead of being locked mid-task. Top centre of the main display, above everything,
/// without taking focus. Counts down on its own clock (the service tick can be slow during an AI
/// check). Dismiss hides it for this block only; the block still starts on time either way.
sealed class PreSleepPanel : Panel
{
    public readonly string Id;
    public event Action? Dismissed;
    readonly DateTimeOffset startsAt;
    readonly TextBlock countdown, body;
    readonly Button shutDown;
    readonly System.Windows.Threading.DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(250) };

    public PreSleepPanel(Theme t, PreSleepWarning w) : base(t, 400)
    {
        Id = w.Id;
        startsAt = w.StartsAt;
        var title = Ui.Text("Sleep block soon", 18, Theme.B(t.T1), 600, wrap: false);
        countdown = Ui.Text("", 18, Theme.B(t.T1), 300, wrap: false, mono: true);
        countdown.HorizontalAlignment = HorizontalAlignment.Right;
        var top = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(countdown, Dock.Right);
        top.Children.Add(countdown); top.Children.Add(title);

        body = Ui.Text($"Your PC locks at {w.StartsText} until {w.EndsText}. Save your work and shut down now, or it locks wherever you are.", 13, Theme.B(t.T2));

        shutDown = Ui.Pill(t, "Shut down now", primary: true, click: ShutDown);
        var dismiss = Ui.Link(t, "Dismiss", Theme.B(t.T2), 12, () => { Close(); Dismissed?.Invoke(); });
        dismiss.FontWeight = Theme.W(500);
        dismiss.VerticalAlignment = VerticalAlignment.Center;
        var note = Ui.Text("Open apps will ask you to save first.", 11.5, Theme.B(t.T3));
        note.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel();
        DockPanel.SetDock(shutDown, Dock.Right); DockPanel.SetDock(dismiss, Dock.Right);
        dismiss.Margin = new Thickness(0, 0, 14, 0);
        row.Children.Add(shutDown); row.Children.Add(dismiss); row.Children.Add(note);

        var stack = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
        stack.Children.Add(top);
        body.Margin = new Thickness(0, 6, 0, 0); stack.Children.Add(body);
        row.Margin = new Thickness(0, 14, 0, 0); stack.Children.Add(row);
        Content = Box(stack);

        clock.Tick += (_, _) => Tick();
        clock.Start();
        Tick();
        Closed += (_, _) => clock.Stop();
    }

    void Tick()
    {
        var left = (int)Math.Ceiling((startsAt - DateTimeOffset.UtcNow).TotalSeconds);
        countdown.Text = left > 0 ? Schedule.FormatDuration(left) : "Locking";
    }

    /// A normal Windows shutdown (no /f): apps with unsaved work can still ask to save.
    void ShutDown()
    {
        shutDown.IsEnabled = false;
        shutDown.Content = "Shutting down…";
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("shutdown.exe", "/s /t 0") { UseShellExecute = false, CreateNoWindow = true });
        }
        catch
        {
            shutDown.IsEnabled = true;
            shutDown.Content = "Shut down now";
            body.Text = "Windows didn't start the shutdown. Use Start, Power, Shut down instead.";
        }
    }

    /// Top centre of the main display's work area.
    public void PlaceTopCentre()
    {
        var wa = SystemParameters.WorkArea;
        UpdateLayout();
        Left = wa.Left + (wa.Width - ActualWidth) / 2;
        Top = wa.Top + 16 - 12;
    }
}
