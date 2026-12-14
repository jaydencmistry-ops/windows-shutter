// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Setup's window: onboarding on first run, then the four tabs (Schedule, Smart block, Time off,
// Settings) with banners above and the Save bar below. Same layout, order and words as the Mac
// Setup (SetupApp.swift), with "Mac" read as "PC" and ⌃⌥⌘B as Ctrl+Alt+Win+B.

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Shutter.Core;
using Shutter.UI;

namespace Shutter.Setup;

public sealed partial class MainWindow : Window
{
    readonly Model m;
    readonly Grid root = new();
    readonly ContentControl page = new();
    readonly Grid overlay = new() { Visibility = Visibility.Collapsed };
    WeekTimeline? timeline;
    StackPanel? scheduleStatus, scheduleBelow;
    Tab builtTab = (Tab)(-1);
    bool builtOnboarding;
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(30) };
    TextBlock? footerNote;
    Button? saveButton;

    public MainWindow(Model model)
    {
        m = model;
        Title = Updates.ProductName;
        Width = 1180; Height = 820; MinWidth = 900; MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = Theme.Font;
        ApplyTheme();
        root.Children.Add(page);
        root.Children.Add(overlay);
        Content = root;
        m.Changed += () => Dispatcher.BeginInvoke(Render);
        m.Onboarding = Prefs.Get("onboarded", "") != "yes";
        clock.Tick += async (_, _) => { if (!m.Busy && !m.Asking && !m.AskingVeto) await m.Refresh(false); };
        clock.Start();
        Loaded += async (_, _) => { await m.Refresh(true); await m.LoadAdmins(); };
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.FocusedElement is TextBox or PasswordBox) return;
            var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            if (ctrl && e.Key == Key.Z) { if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) m.Redo(); else m.Undo(); e.Handled = true; }
            else if (ctrl && e.Key == Key.Y) { m.Redo(); e.Handled = true; }
            else if (e.Key is Key.Delete && m.Selection is { } s && m.Tab == Tab.Schedule) { m.Remove(s); e.Handled = true; }
        };
        Render();
    }

    void ApplyTheme()
    {
        C.T = Theme.For(m.Appearance);
        Background = C.B(C.T.Bg);
        Foreground = C.B(C.T.T1);
        timeline?.SetTheme(C.T);
    }

    /// Rebuilds what changed. Text boxes keep focus: while one is being typed in, only the footer updates.
    void Render()
    {
        if (m.Onboarding) { if (!builtOnboarding) { page.Content = Onboarding(); builtOnboarding = true; } else page.Content = Onboarding(); return; }
        builtOnboarding = false;
        var typing = Keyboard.FocusedElement is TextBox or PasswordBox && builtTab == m.Tab;
        if (typing) { UpdateFooter(); return; }
        if (m.Tab == Tab.Schedule && builtTab == Tab.Schedule && timeline != null && page.Content != null)
        {
            // Keep the timeline (a drag may be under way); refresh around it.
            timeline.InvalidateVisual();
            FillScheduleStatus(); FillScheduleBelow(); RefreshChrome();
            return;
        }
        page.Content = Main();
        builtTab = m.Tab;
    }

    // ================= Main window =================

    DockPanel? chrome;
    ContentControl? bannerHost, footerHost;

    UIElement Main()
    {
        var dock = new DockPanel { LastChildFill = true };
        chrome = dock;
        var header = Header();
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);
        bannerHost = new ContentControl { Content = Banner() };
        DockPanel.SetDock(bannerHost, Dock.Top);
        dock.Children.Add(bannerHost);
        footerHost = new ContentControl { Content = Footer() };
        DockPanel.SetDock(footerHost, Dock.Bottom);
        dock.Children.Add(footerHost);
        var body = m.Tab switch { Tab.Schedule => ScheduleTab(), Tab.Smart => SmartTab(), Tab.TimeOff => TimeOffTab(), _ => SettingsTab() };
        if (body is FrameworkElement fe) fe.MaxWidth = 1240;
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new Border { Padding = new Thickness(44, 30, 44, 20), Child = body } };
        dock.Children.Add(scroll);
        return dock;
    }

    void RefreshChrome()
    {
        if (bannerHost != null) bannerHost.Content = Banner();
        if (footerHost != null) footerHost.Content = Footer();
    }

    UIElement Header()
    {
        var row = new DockPanel { Margin = new Thickness(44, 34, 44, 0), LastChildFill = false };
        var name = new StackPanel { Orientation = Orientation.Horizontal };
        name.Children.Add(C.Text("Windows Shutter", 24, 600));
        if (Updates.Beta)
        {
            var badge = new Border { BorderBrush = C.B(C.T.T1), BorderThickness = new Thickness(1.5), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(10, 6, 0, 0), VerticalAlignment = VerticalAlignment.Top, Child = C.Text("BETA", 10.5, 700) };
            badge.ToolTip = "Beta testing version. Expect rough edges, and send your logs (Settings) when something breaks.";
            name.Children.Add(badge);
        }
        DockPanel.SetDock(name, Dock.Left);
        row.Children.Add(name);
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (t, label) in new[] { (Tab.Schedule, "Schedule"), (Tab.Smart, "Smart block"), (Tab.TimeOff, "Time off"), (Tab.Settings, "Settings") })
        {
            var on = m.Tab == t;
            var s = new StackPanel { Margin = new Thickness(26, 0, 0, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            s.Children.Add(C.Text(label, 15, on ? 500 : 400, on ? C.T.T1 : C.T.T3));
            s.Children.Add(new Border { Height = 1.5, Background = on ? C.B(C.T.T1) : Brushes.Transparent, Margin = new Thickness(0, 5, 0, 0) });
            var tt = t;
            s.MouseLeftButtonUp += (_, _) => { m.Tab = tt; m.Selection = null; m.Touch(); };
            tabs.Children.Add(s);
        }
        DockPanel.SetDock(tabs, Dock.Right);
        row.Children.Add(tabs);
        return row;
    }

    bool Editable => m.Tab is Tab.Schedule or Tab.Smart or Tab.Settings;

    UIElement Banner()
    {
        Border Box(string title, string sub, UIElement? action)
        {
            var g = new DockPanel();
            var left = new StackPanel();
            left.Children.Add(C.Text(title, 18, 600));
            var st = C.Text(sub, 13, 400, C.T.T2); st.Margin = new Thickness(0, 3, 0, 0); left.Children.Add(st);
            if (action != null) { DockPanel.SetDock(action, Dock.Right); g.Children.Add(action); }
            g.Children.Add(left);
            return new Border { Background = C.B(C.T.Track), CornerRadius = new CornerRadius(14), Padding = new Thickness(20, 16, 20, 16), Margin = new Thickness(44, 22, 44, 0), Child = g, MaxWidth = 1240 };
        }
        if (m.S?.Latest is { } l && Schedule.IsNewer(l.Version, Updates.ThisVersion) && m.S.Installed)
            return Box($"Version {l.Version} is available", "Download it from macbricker.co.uk, then run it. Everything carries over.",
                C.Pill("Download", true, () => Model.Open("https://macbricker.co.uk/windows.html")));
        if (m.S is { Installed: false })
            return Box("Not active yet", "Set your schedule, smart block and way out, then Activate. Testing mode: Ctrl+Alt+Win+B pauses a block.", null);
        if (m.Locked && Editable)
            return Box($"Locked until {m.LockedOpens}", $"Changes open {m.S?.LockedWindow}.", null);
        if (m.S == null)
            return Box("Can't reach Windows Shutter", "The service isn't running. Restart the PC, or reinstall from macbricker.co.uk.", null);
        return new Border();
    }

    UIElement Footer()
    {
        var s = new StackPanel { Margin = new Thickness(44, 14, 44, 24), MaxWidth = 1240 + 88 };
        var note = Editable ? (m.Problem ?? m.Message) : m.Message;
        footerNote = C.Text(note ?? "", 12.5, 400, C.T.T2);
        footerNote.Visibility = note == null ? Visibility.Collapsed : Visibility.Visible;
        footerNote.Margin = new Thickness(0, 0, 0, 12);
        s.Children.Add(footerNote);
        var row = new DockPanel { LastChildFill = false };
        var ver = C.Text($"Windows Shutter v{Updates.DisplayVersion} · © 2026 Jayden Mistry", 11, 400, C.T.T3);
        ver.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(ver, Dock.Left); row.Children.Add(ver);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        if (m.S?.BailUntil != null)
        {
            var cb = C.Pill("Cancel bail", false, async () => await m.CancelBail());
            cb.ToolTip = "Ends the bail now: blocks come back and settings lock outside your change window.";
            buttons.Children.Add(cb);
        }
        buttons.Children.Add(Gap(C.Pill("Preview", false, Preview)));
        if (Editable)
        {
            saveButton = C.Pill(!m.Installed ? "Activate" : m.Locked ? $"Locked until {m.LockedOpens}" : m.Busy ? "Saving…" : "Save changes", true, () => _ = Save());
            saveButton.IsEnabled = m.Problem == null && !m.Locked && !m.Busy && m.S != null;
            saveButton.IsDefault = overlay.Visibility != Visibility.Visible;
            buttons.Children.Add(Gap(saveButton));
        }
        DockPanel.SetDock(buttons, Dock.Right); row.Children.Add(buttons);
        s.Children.Add(row);
        return s;
        static FrameworkElement Gap(FrameworkElement e) { e.Margin = new Thickness(10, 0, 0, 0); return e; }
    }

    void UpdateFooter()
    {
        if (footerNote != null)
        {
            var note = Editable ? (m.Problem ?? m.Message) : m.Message;
            footerNote.Text = note ?? "";
            footerNote.Visibility = note == null ? Visibility.Collapsed : Visibility.Visible;
        }
        if (saveButton != null) saveButton.IsEnabled = m.Problem == null && !m.Locked && !m.Busy && m.S != null;
    }

    async Task Save(bool confirmed = false)
    {
        m.Validate();
        if (m.Problem != null) { UpdateFooter(); return; }
        if (!confirmed && m.BlockOnNow && !(m.S?.Exempt ?? false))
        {
            Dialog("A block is on right now",
                m.TestMode ? $"Your screen locks within seconds. Ctrl+Alt+Win+B pauses it for {Limits.BailUnlockMinutes} minutes." : "Your screen locks within seconds, until the block ends.",
                ("Cancel", null, false), (m.Installed ? "Save anyway" : "Activate anyway", () => _ = Save(true), false));
            return;
        }
        var err = await m.Save();
        if (err != null) Dialog(m.Installed ? "Couldn't save" : "Couldn't activate", err, ("OK", null, false));
    }

    void Preview()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "Shutter.Blocker.exe");
        if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe, "--preview --session -2") { UseShellExecute = false });
        else { m.Message = "The block screen isn't installed next to Setup."; m.Touch(); }
    }

    /// In-window dialog in the app's own style.
    void Dialog(string title, string message, params (string Label, Action? Run, bool Destructive)[] buttons)
    {
        overlay.Children.Clear();
        overlay.Background = C.B(Colors.Black, 0.35);
        var s = new StackPanel { Width = 420 };
        s.Children.Add(C.Text(title, 18, 600));
        var msg = C.Text(message, 13, 400, C.T.T2); msg.Margin = new Thickness(0, 8, 0, 0); s.Children.Add(msg);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        for (var i = 0; i < buttons.Length; i++)
        {
            var (label, run, destructive) = buttons[i];
            var primary = i == buttons.Length - 1;
            var b = C.Pill(label, primary, () => { overlay.Visibility = Visibility.Collapsed; run?.Invoke(); RefreshChrome(); }, destructive ? C.Red : null);
            b.Margin = new Thickness(10, 0, 0, 0);
            if (primary) b.IsDefault = true; else b.IsCancel = true;
            row.Children.Add(b);
        }
        s.Children.Add(row);
        overlay.Children.Add(new Border { Background = C.B(C.T.Bg), CornerRadius = new CornerRadius(16), Padding = new Thickness(24), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = s, BorderBrush = C.B(C.T.Line), BorderThickness = new Thickness(1) });
        overlay.Visibility = Visibility.Visible;
    }
}
