// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Shutter.Core;
using Shutter.Core.Smart;
using Shutter.Setup;
using Shutter.UI;

namespace Shutter.Snapshots;

static partial class Program
{
    static WeekTimeline Timeline(Window w) => Find<WeekTimeline>((DependencyObject)w.Content).First();
    static T ById<T>(Window w, string id) where T : FrameworkElement => Find<T>((DependencyObject)w.Content).First(e => e.Uid == id);
    static void Press(Window w, string label) =>
        Find<Button>((DependencyObject)w.Content).First(b => b.Content as string == label).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    static readonly Color Desk = Color.FromRgb(0x8a, 0x8f, 0x96);

    static async Task Scenes()
    {
        foreach (var look in new[] { "light", "dark" })
        {
            Task Page(string name, StatusReply s, Tab tab, Action<Model>? set = null, double w = 1180, double h = 820, Func<MainWindow, Task>? then = null, bool photo = false, bool onboarding = false) =>
                Scene($"{name}-{look}", async () =>
                {
                    var win = Open(s, tab, look, w, h, set, onboarding);
                    await Settle(win);
                    if (then != null) { await then(win); await Settle(win, 150); }
                    Shot($"{name}-{look}", win);
                    if (photo) Photo($"{name}-{look}");
                });

            // Each tab
            await Page("schedule", Demo(), Tab.Schedule);
            await Page("smart", Demo(), Tab.Smart);
            await Page("timeoff", Demo(), Tab.TimeOff);
            await Page("settings", Demo(), Tab.Settings);
            await Page("settings-end", Demo(), Tab.Settings, then: w => { Scroll(w, 9999); return Task.CompletedTask; });
            await Page("settings-more", Demo(), Tab.Settings, then: w => { Press(w, "More options"); return Task.CompletedTask; });

            // The schedule
            await Page("schedule-selected", Demo(), Tab.Schedule, m => m.Selection = new Sel(Kind.Smart, m.SmartRows[0].Id));
            await Page("schedule-free", Demo(), Tab.Schedule, m => m.Selection = new Sel(Kind.Free, default, 0));
            await Page("schedule-new", Demo(installed: false, admin: true), Tab.Schedule);
            await Page("schedule-locked", Demo(locked: true), Tab.Schedule, m => m.Selection = new Sel(Kind.Sleep, m.Rows[0].Id));
            await Page("schedule-small", Demo(), Tab.Schedule, m => m.Selection = new Sel(Kind.Smart, m.SmartRows[0].Id), 960, 520);
            await Page("settings-small", Demo(), Tab.Settings, null, 960, 520);
            await Page("smart-medium", Demo(), Tab.Smart, null, 1280, 690);
            await Page("schedule-wide", Demo(), Tab.Schedule, m => m.Selection = new Sel(Kind.Sleep, m.Rows[0].Id), 1900, 1000);

            // Right-click menus: on each kind of bar, on empty space, at the edges, locked
            foreach (var (name, row, min, demo) in new[]
            {
                ("menu-sleep", 1, 60, Demo()), ("menu-smart", 5, 17 * 60 + 40, Demo(free: false)), ("menu-free", 5, 18 * 60, Demo()),
                ("menu-empty", 5, 12 * 60 + 10, Demo()), ("menu-edge", 6, 22 * 60, Demo()), ("menu-locked", 2, 60, Demo(locked: true)), ("menu-ask", 2, 12 * 60, Demo(locked: true)),
            })
                await Page(name, demo, Tab.Schedule, then: async w => { var t = Timeline(w); await RightClick(t, OnTimeline(t, row, min)); await MoveTo(t, OnTimeline(t, row, min) + new Vector(40, 26)); }, photo: name is "menu-smart" or "menu-empty");

            // Drop-downs
            async Task Drop(Window w, string id)
            {
                var c = ById<ComboBox>(w, id);
                c.BringIntoView(); await Settle(w, 100);
                c.Focus(); c.IsDropDownOpen = true; await Settle(w, 400);
            }
            await Page("dropdown", Demo(), Tab.Settings, then: async w => { Press(w, "More options"); await Settle(w, 200); await Drop(w, "zone"); }, photo: true);
            await Page("dropdown-long", Demo(), Tab.Settings, then: async w => { Press(w, "More options"); await Settle(w, 200); await Drop(w, "exempt"); });
            await Page("dropdown-rules", Demo(), Tab.Smart, then: w => Drop(w, "negotiating"));

            // Smart block, in its other states
            await Page("smart-saved", Demo(), Tab.Smart, then: async w => { Press(w, "Show 4"); await Settle(w, 100); Scroll(w, 9999); });
            await Page("smart-new", Demo(installed: false, admin: true), Tab.Smart);
            await Page("smart-help", Demo(installed: false), Tab.Smart, then: w => { Press(w, "How to get one"); return Task.CompletedTask; });
            await Page("timeoff-none", Demo(smart: false, key: false), Tab.TimeOff);
            await Page("settings-warning", Demo(admin: true), Tab.Settings);
            await Page("dialog", Demo(), Tab.Settings, then: w => { Press(w, "Uninstall"); return Task.CompletedTask; });
            await Page("tooltip", Demo(), Tab.Schedule, then: async w =>
            {
                var chip = Find<Swatch>((DependencyObject)w.Content).First();
                await MoveTo(chip, new Point(8, 8)); await Task.Delay(900);
            });

            // First run
            for (var i = 0; i < 5; i++)
            {
                var n = i;
                await Page($"onboarding-{n + 1}", Demo(installed: false, admin: true), Tab.Schedule, m => m.ObStep = n, onboarding: true, then: async w =>
                {
                    if (n != 2) return;
                    await Settle(w, 300);
                    var f = Find<FilmBox>((DependencyObject)w.Content).First().Film; f.Pause(); f.Seek(FilmBox.Still);
                });
            }
            await Page("onboarding-3-small", Demo(installed: false), Tab.Schedule, m => m.ObStep = 2, 960, 520, onboarding: true);
            await Page("onboarding-4-strict", Demo(installed: false, admin: true), Tab.Schedule, m => { m.Mode = ProtectionMode.Strict; m.ObStep = 3; }, onboarding: true);
            await Page("watch-how", Demo(), Tab.Schedule, then: async w =>
            {
                Press(w, "Watch how"); await Settle(w, 400);
                var f = Find<FilmBox>((DependencyObject)w.Content).First().Film; f.Pause(); f.Seek(14.4);
            });

            // The film, a frame for each thing it shows
            await Scene($"film-{look}", async () =>
            {
                var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
                foreach (var at in new[] { .2, 2.2, 3.9, 6.2, 8.2, 10.1, 12.2, 14.5, 15.3, 16.2, 17.5, 19.6 })
                {
                    var f = new ScheduleFilm(Theme.For(look)) { Margin = new Thickness(5) };
                    f.Seek(at);
                    grid.Children.Add(f);
                }
                var w = new Window { Content = grid, Width = 1700, Height = 1040, Left = 0, Top = 0, Background = Brushes.Gray };
                w.Show(); await Settle(w);
                Shot($"film-{look}", w);
            });

            // Warnings
            PanelSnapshot Panel(string reply = "", bool busy = false, bool asks = false) => new(true, 1, asks, "This looks like a gaming video, not maths.", 272, 5, false, false, null, reply, busy);
            await Scene($"warning-{look}", async () =>
            {
                Ui.Install(Theme.For(look));
                var p = new Shutter.Monitor.WarningPanel(Theme.For(look), Panel(), _ => Task.CompletedTask);
                p.Show(); await Settle(p);
                Shot($"warning-{look}", p, Desk);
                Find<TextBox>((DependencyObject)p.Content).First().Text = "It's the revision playlist our physics teacher set, the first two minutes are an advert for a game and then it goes on to circular motion and centripetal force.";
                await Settle(p, 100);
                Shot($"warning-long-{look}", p, Desk);
            });
            await Scene($"presleep-{look}", async () =>
            {
                var p = new Shutter.Monitor.PreSleepPanel(Theme.For(look), new PreSleepWarning { Id = "x", StartsAt = DateTimeOffset.UtcNow.AddSeconds(272), LeftSeconds = 272, StartsText = "23:00", EndsText = "07:00" });
                p.Show(); await Settle(p);
                Shot($"presleep-{look}", p, Desk);
            });
            await Scene($"notice-{look}", async () =>
            {
                var p = new Shutter.Monitor.NoticePanel(Theme.For(look), new Notice("Smart block this week", "It cost $0.31 this week and $1.12 in the last 30 days."), () => { });
                p.Show(); await Settle(p);
                Shot($"notice-{look}", p, Desk);
            });
        }

        // It plays, on a machine with no graphics card.
        await Scene("film-plays", async () =>
        {
            var f = new ScheduleFilm(Theme.Paper);
            var w = new Window { Content = f, Width = 760, Height = 460, Left = 0, Top = 0 };
            w.Show(); await Settle(w);
            var frames = 0; EventHandler count = (_, _) => frames++;
            CompositionTarget.Rendering += count;
            f.Play(); await Task.Delay(21500);
            CompositionTarget.Rendering -= count;
            Console.WriteLine($"film: ended {f.Ended}, {frames / 21.5:0} frames a second");
            if (!f.Ended) failed++;
        });

        // The block screen
        await Scene("block", async () =>
        {
            Ui.Install(Theme.Ember);
            var owner = new Shutter.Blocker.BlockScreen(1, preview: true);
            var c = new Shutter.Blocker.CoverWindow(new Win32.Monitor(new Win32.RECT { Right = 1600, Bottom = 900 }, new Win32.RECT { Right = 1600, Bottom = 900 }, true), true, owner);
            c.Show();
            c.Show(new BlockStatusReply { Block = true, Left = 27134, Total = 28800, UnlockAt = "07:00", Clock = "23:27  ·  Wednesday 23 December", VetoOffered = true, TestBuild = true, TamperNotes = new() { "The block screen was closed at 23:14" } });
            await Settle(c);
            Shot("block", c);
            Press(c, "Appeal"); await Settle(c, 100);
            Shot("block-appeal", c);
        });
    }
}
