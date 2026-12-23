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
    static async Task Scenes()
    {
        foreach (var look in new[] { "light", "dark" })
        {
            foreach (var (tab, name) in new[] { (Tab.Schedule, "schedule"), (Tab.Smart, "smart"), (Tab.TimeOff, "timeoff"), (Tab.Settings, "settings") })
                await Scene($"{name}-{look}", async () =>
                {
                    var w = Open(Demo(), tab, look);
                    await Settle(w);
                    Shot($"{name}-{look}", w);
                    if (tab == Tab.Settings) { Scroll(w, 9999); await Settle(w, 100); Shot($"{name}-end-{look}", w); }
                });
            await Scene($"schedule-selected-{look}", async () =>
            {
                var w = Open(Demo(), Tab.Schedule, look, set: m => m.Selection = new Sel(Kind.Smart, m.SmartRows[0].Id));
                await Settle(w);
                Shot($"schedule-selected-{look}", w);
            });
            await Scene($"menu-bar-{look}", async () =>
            {
                var w = Open(Demo(), Tab.Schedule, look);
                await Settle(w);
                var t = Find<WeekTimeline>((DependencyObject)w.Content).First();
                await RightClick(t, OnTimeline(t, 1, 60));
                Shot($"menu-bar-{look}", w); Photo($"menu-bar-{look}");
            });
            await Scene($"menu-empty-{look}", async () =>
            {
                var w = Open(Demo(), Tab.Schedule, look);
                await Settle(w);
                var t = Find<WeekTimeline>((DependencyObject)w.Content).First();
                await RightClick(t, OnTimeline(t, 5, 12 * 60 + 10));
                Shot($"menu-empty-{look}", w);
            });
            await Scene($"dropdown-{look}", async () =>
            {
                var w = Open(Demo(), Tab.Settings, look);
                await Settle(w);
                var c = Find<ComboBox>((DependencyObject)w.Content).Last();
                c.BringIntoView(); await Settle(w, 100);
                c.Focus(); c.IsDropDownOpen = true;
                await Settle(w, 400);
                Shot($"dropdown-{look}", w); Photo($"dropdown-{look}");
            });
            for (var i = 0; i < 4; i++)
            {
                var n = i;
                await Scene($"onboarding-{n + 1}-{look}", async () =>
                {
                    var w = Open(Demo(installed: false, admin: true), Tab.Schedule, look, onboarding: true, set: m => m.ObStep = n);
                    await Settle(w);
                    Shot($"onboarding-{n + 1}-{look}", w);
                });
            }
            await Scene($"warning-{look}", async () =>
            {
                var p = new Shutter.Monitor.WarningPanel(Theme.For(look), new PanelSnapshot(true, 1, false, "This looks like a gaming video, not maths.", 272, 5, false, false, null, "", false));
                p.Show(); await Settle(p);
                Shot($"warning-{look}", p, Color.FromRgb(0x8a, 0x8f, 0x96));
            });
        }
    }
}
