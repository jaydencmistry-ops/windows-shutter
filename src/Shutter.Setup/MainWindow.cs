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
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Shutter.Core;
using Shutter.UI;

namespace Shutter.Setup;

public sealed partial class MainWindow : Window
{
    readonly Model m;
    readonly Grid root = new();
    readonly ContentControl page = new() { Focusable = false };
    readonly Grid overlay = new() { Visibility = Visibility.Collapsed };
    WeekTimeline? timeline;
    StackPanel? scheduleStatus, scheduleBelow;
    ScrollViewer? scroller;
    Tab builtTab = (Tab)(-1);
    object? builtOnboarding;
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(30) };
    TextBlock? footerNote;
    Button? saveButton;
    const double Wide = 1240; // full screen: a centred column, not stretched edge to edge

    public MainWindow(Model model)
    {
        m = model;
        Title = Updates.ProductName;
        // Fits the screen it opens on: at 200% scaling a laptop is only about 960 by 500.
        var wa = SystemParameters.WorkArea;
        Width = Math.Min(1180, wa.Width); Height = Math.Min(820, wa.Height);
        MinWidth = Math.Min(860, wa.Width); MinHeight = Math.Min(480, wa.Height);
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
            if (Keyboard.FocusedElement is TextBox or PasswordBox || overlay.Visibility == Visibility.Visible || m.Onboarding) return;
            var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            if (ctrl && e.Key == Key.Z) { if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) m.Redo(); else m.Undo(); e.Handled = true; }
            else if (ctrl && e.Key == Key.Y) { m.Redo(); e.Handled = true; }
            else if (e.Key is Key.Delete or Key.Back && m.Selection is { } s && m.Tab == Tab.Schedule) { m.Remove(s); e.Handled = true; }
        };
        Render();
    }

    void ApplyTheme()
    {
        C.T = Theme.For(m.Appearance);
        Ui.Install(C.T);
        Win32.TitleBar(this, C.T);
        Background = C.B(C.T.Bg);
        Foreground = C.B(C.T.T1);
        timeline?.SetTheme(C.T);
    }

    /// Rebuilds what changed. Text boxes keep focus: while one is being typed in, only the footer updates.
    void Render()
    {
        // Mid-click on a button, or with a list open: rebuilding now would take it away from under
        // the pointer. Do it as soon as the mouse is let go.
        if (Mouse.Captured is ButtonBase or ComboBox && Mouse.Captured is UIElement held)
        {
            void Later(object _, MouseEventArgs __) { held.LostMouseCapture -= Later; Dispatcher.BeginInvoke(Render); }
            held.LostMouseCapture += Later;
            return;
        }
        if (m.Onboarding)
        {
            // Only when something on it changes: the 30 second refresh would restart the film.
            var key = (m.ObStep, m.Mode, C.T, m.S?.AccountIsAdmin);
            if (!key.Equals(builtOnboarding)) { builtOnboarding = key; Rebuild(Onboarding); }
            builtTab = (Tab)(-1);
            return;
        }
        builtOnboarding = null;
        if (Keyboard.FocusedElement is TextBox or PasswordBox && builtTab == m.Tab) { UpdateFooter(); return; }
        if (m.Tab == Tab.Schedule && builtTab == Tab.Schedule && timeline != null)
        {
            // Keep the timeline (a drag may be under way); refresh around it.
            FillAddable();
            timeline.InvalidateVisual();
            Refocus(() => { FillScheduleStatus(); FillScheduleBelow(); RefreshChrome(); });
            return;
        }
        var same = builtTab == m.Tab;
        builtTab = m.Tab;
        Rebuild(Main, same);
    }

    /// Swaps the page, keeping the scroll position and whatever had the keyboard.
    void Rebuild(Func<UIElement> build, bool sameTab = false)
    {
        var y = sameTab ? scroller?.VerticalOffset ?? 0 : 0;
        Refocus(() => page.Content = build());
        if (y > 0 && scroller is { } now) { now.UpdateLayout(); now.ScrollToVerticalOffset(y); }
    }

    void Refocus(Action change)
    {
        var id = (Keyboard.FocusedElement as FrameworkElement)?.Uid ?? "";
        change();
        if (id.Length == 0) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (Keyboard.FocusedElement is TextBox or PasswordBox) return;
            if (ById(root, id) is { Focusable: true, IsEnabled: true } e and not TextBox and not PasswordBox) e.Focus();
        });
    }

    static FrameworkElement? ById(DependencyObject o, string id)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if (c is FrameworkElement f && f.Uid == id) return f;
            if (ById(c, id) is { } hit) return hit;
        }
        return null;
    }

    // ================= Main window =================

    ContentControl? bannerHost, editorHost, footerHost;

    static ContentControl Host() => new() { Focusable = false };

    UIElement Main()
    {
        var dock = new DockPanel { LastChildFill = true };
        void Put(UIElement e, Dock at) { DockPanel.SetDock(e, at); dock.Children.Add(e); }
        Put(Header(), Dock.Top);
        Put(bannerHost = Host(), Dock.Top);
        Put(footerHost = Host(), Dock.Bottom);
        Put(editorHost = Host(), Dock.Bottom); // outside the scrolling part: always in sight
        var body = m.Tab switch { Tab.Schedule => ScheduleTab(), Tab.Smart => SmartTab(), Tab.TimeOff => TimeOffTab(), _ => SettingsTab() };
        if (body is FrameworkElement fe) fe.MaxWidth = Wide;
        // A left click on empty space takes the keyboard out of a text box, which applies what was typed.
        var pad = new Border { Padding = new Thickness(44, 28, 32, 20), Child = body, Background = Brushes.Transparent };
        pad.MouseLeftButtonDown += (_, _) => { Keyboard.ClearFocus(); if (m.Tab == Tab.Schedule && m.Selection != null) { m.Selection = null; m.Touch(); } };
        scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Visible, Content = pad, Focusable = false };
        // Visible, not Auto, so nothing jumps sideways when a page gets longer; hidden while it all fits.
        scroller.ScrollChanged += (sender, _) => { var v = (ScrollViewer)sender; v.VerticalScrollBarVisibility = v.ScrollableHeight > 0 ? ScrollBarVisibility.Visible : ScrollBarVisibility.Hidden; pad.Padding = new Thickness(44, 28, v.ScrollableHeight > 0 ? 32 : 44, 20); };
        dock.Children.Add(scroller);
        RefreshChrome();
        return dock;
    }

    void RefreshChrome()
    {
        if (bannerHost != null) bannerHost.Content = Banner();
        if (footerHost != null) footerHost.Content = Footer();
        if (editorHost != null) editorHost.Content = m.Tab == Tab.Schedule ? Editor() : null;
    }

    UIElement Header()
    {
        var row = new DockPanel { Margin = new Thickness(44, 26, 44, 0), LastChildFill = false, MaxWidth = Wide };
        var name = new StackPanel { Orientation = Orientation.Horizontal };
        name.Children.Add(C.Text(Brand.Name, 24, 600));
        if (Updates.Beta)
        {
            var badge = new Border { Background = C.B(C.T.Track), CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(12, 2, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = C.Text("Beta", 12, 500, C.T.T2) };
            badge.ToolTip = "Beta testing version. Expect rough edges, and send your logs (Settings) when something breaks.";
            name.Children.Add(badge);
        }
        DockPanel.SetDock(name, Dock.Left);
        row.Children.Add(name);
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (t, label) in new[] { (Tab.Schedule, "Schedule"), (Tab.Smart, "Smart block"), (Tab.TimeOff, "Time off"), (Tab.Settings, "Settings") })
        {
            var on = m.Tab == t;
            var s = new StackPanel { Margin = new Thickness(26, 4, 0, 0), Background = Brushes.Transparent };
            s.Children.Add(C.Text(label, 15, on ? 500 : 400, on ? C.T.T1 : C.T.T3));
            s.Children.Add(new Border { Height = 1.5, Background = on ? C.B(C.T.T1) : Brushes.Transparent, Margin = new Thickness(0, 5, 0, 0) });
            var tt = t;
            C.Press(s, "tab:" + label, () => { if (m.Tab == tt) return; m.Tab = tt; m.Selection = null; m.KeyCheck = ""; m.Touch(); }, 4);
            tabs.Children.Add(s);
        }
        DockPanel.SetDock(tabs, Dock.Right);
        row.Children.Add(tabs);
        return row;
    }

    bool Editable => m.Tab is Tab.Schedule or Tab.Smart or Tab.Settings;

    UIElement? Banner()
    {
        Border Box(string title, string sub, UIElement? action = null, UIElement? icon = null)
        {
            var g = new DockPanel();
            if (icon is FrameworkElement ic) { ic.Margin = new Thickness(0, 0, 14, 0); DockPanel.SetDock(ic, Dock.Left); g.Children.Add(ic); }
            if (action is FrameworkElement ac) { ac.VerticalAlignment = VerticalAlignment.Center; ac.Margin = new Thickness(16, 0, 0, 0); DockPanel.SetDock(ac, Dock.Right); g.Children.Add(ac); }
            var left = new StackPanel();
            left.Children.Add(C.Text(title, 18, 600));
            var st = C.Text(sub, 12.5, 400, C.T.T2); st.Margin = new Thickness(0, 3, 0, 0); left.Children.Add(st);
            g.Children.Add(left);
            return new Border { Background = C.B(C.T.Track), CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 13, 18, 15), Margin = new Thickness(44, 20, 44, 0), Child = g, MaxWidth = Wide };
        }
        if (m.S == null)
            return m.Problem == null ? null : Box($"Can't reach {Brand.Name}", "Its service isn't running. Restart the PC, or reinstall from macbricker.co.uk.");
        if (m.S.Latest is { } l && Schedule.IsNewer(l.Version, Updates.ThisVersion) && m.S.Installed)
            return Box($"Version {l.Version} is available", "Download it from macbricker.co.uk, then run it. Everything carries over.",
                C.Pill("Download", true, () => Model.Open("https://macbricker.co.uk/windows.html")));
        if (!m.S.Installed)
            return Box("Not active yet", "Set your schedule and smart block, then press Activate." + (m.TestMode ? " Testing mode is on: Ctrl+Alt+Win+B pauses a block." : ""));
        if (m.Locked && Editable)
            return Box($"Locked until {m.LockedOpens}", $"Changes open {m.S.LockedWindow}.",
                m.S.TestInstall ? BailLink() : null, Symbols.Padlock(C.B(C.T.T1), 20));
        return null;
    }

    Button BailLink()
    {
        var b = C.Link("Bail", () => _ = m.Bail(), C.Red);
        b.ToolTip = $"Testing mode: pauses blocks and unlocks settings for {Limits.BailUnlockMinutes} minutes.";
        return b;
    }

    /// One line above the buttons: what's stopping Save, else what just happened, else a likely mistake.
    string? Note => m.S == null ? null : Editable ? m.Problem ?? m.Message ?? m.Warning : m.Message;

    UIElement Footer()
    {
        var s = new StackPanel { Margin = new Thickness(44, 12, 44, 20), MaxWidth = Wide };
        footerNote = C.Text(Note ?? "", 12.5, 400, C.T.T2);
        footerNote.Visibility = Note == null ? Visibility.Collapsed : Visibility.Visible;
        footerNote.Margin = new Thickness(0, 0, 0, 12);
        s.Children.Add(footerNote);
        var row = new DockPanel { LastChildFill = false };
        var ver = C.Text($"{Brand.Name} v{Updates.DisplayVersion} · © 2026 Jayden Mistry", 11, 400, C.T.T3);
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
            saveButton.IsEnabled = CanSave;
            saveButton.IsDefault = overlay.Visibility != Visibility.Visible;
            buttons.Children.Add(Gap(saveButton));
        }
        DockPanel.SetDock(buttons, Dock.Right); row.Children.Add(buttons);
        s.Children.Add(row);
        return s;
        static FrameworkElement Gap(FrameworkElement e) { e.Margin = new Thickness(10, 0, 0, 0); return e; }
    }

    bool CanSave => m.Problem == null && !m.Locked && !m.Busy && m.S != null;

    void UpdateFooter()
    {
        if (footerNote != null)
        {
            footerNote.Text = Note ?? "";
            footerNote.Visibility = Note == null ? Visibility.Collapsed : Visibility.Visible;
        }
        if (saveButton != null) saveButton.IsEnabled = CanSave;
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

    void PreviewWarning()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "Shutter.Monitor.exe");
        if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe, "--preview-warning") { UseShellExecute = false });
        else { m.Message = "The warning isn't installed next to Setup."; m.Touch(); }
    }

    /// A card over the dimmed window, in the app's colours and type.
    void Dialog(string title, string message, params (string Label, Action? Run, bool Destructive)[] buttons)
    {
        var s = new StackPanel { Width = 404 };
        s.Children.Add(C.Text(title, 24, 600));
        var msg = C.Text(message, 14, 400, C.T.T2); msg.Margin = new Thickness(0, 10, 0, 0); s.Children.Add(msg);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 26, 0, 0) };
        Button? focus = null;
        for (var i = 0; i < buttons.Length; i++)
        {
            var (label, run, destructive) = buttons[i];
            var primary = i == buttons.Length - 1;
            var b = C.Pill(label, primary, () => { CloseOverlay(); run?.Invoke(); }, destructive ? C.Red : null);
            b.Margin = new Thickness(10, 0, 0, 0);
            if (primary) { b.IsDefault = true; focus = b; } else b.IsCancel = true;
            if (buttons.Length == 1) b.IsCancel = true;
            row.Children.Add(b);
        }
        s.Children.Add(row);
        ShowOverlay(s, focus);
    }

    void ShowOverlay(FrameworkElement content, UIElement? focus)
    {
        overlay.Children.Clear();
        var scrim = new Border { Background = C.B(Colors.Black, 0.32) };
        scrim.MouseLeftButtonUp += (_, _) => CloseOverlay();
        overlay.Children.Add(scrim);
        // The shadow is on a plain card behind, or the text would blur with it.
        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24) };
        g.Children.Add(new Border { Background = C.B(C.T.Bg), CornerRadius = new CornerRadius(22), Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 10, Direction = 270, Opacity = 0.3 } });
        g.Children.Add(new Border { Background = C.B(C.T.Bg), CornerRadius = new CornerRadius(22), Padding = new Thickness(28), Child = content, BorderBrush = C.B(C.T.Line), BorderThickness = new Thickness(1) });
        overlay.Children.Add(g);
        overlay.Visibility = Visibility.Visible;
        KeyboardNavigation.SetTabNavigation(overlay, KeyboardNavigationMode.Cycle);
        RefreshChrome(); // Enter now belongs to the card, not to Save
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => focus?.Focus());
    }

    void CloseOverlay()
    {
        overlay.Visibility = Visibility.Collapsed;
        overlay.Children.Clear();
        if (!m.Onboarding) RefreshChrome();
    }
}
