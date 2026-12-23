// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Pictures of the screens, for reviewing changes without a Windows PC: runs on GitHub's Windows
// machine (Actions > snapshots). Every screen gets made-up data, no service and no API key.
//   Shutter.Snapshots <folder> [name filter]
// Each picture is the window drawn at 2x, with any open menu or drop-down in its real place.
// Pictures starting "screen-" are photographs of the actual desktop instead.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Shutter.Core;
using Shutter.Core.Smart;
using Shutter.Setup;
using Shutter.UI;

namespace Shutter.Snapshots;

static partial class Program
{
    static string dir = ".", filter = "";
    static int failed;

    [STAThread]
    static int Main(string[] args)
    {
        dir = Path.GetFullPath(args.Length > 0 ? args[0] : "shots");
        filter = args.Length > 1 ? args[1] : "";
        Directory.CreateDirectory(dir);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => { Console.WriteLine("UNHANDLED " + e.Exception); failed++; e.Handled = true; };
        app.Startup += async (_, _) =>
        {
            try { await Scenes(); } catch (Exception e) { Console.WriteLine("FAILED " + e); failed++; }
            app.Shutdown(failed == 0 ? 0 : 1);
        };
        return app.Run();
    }

    // ---------- Made-up data ----------

    static Config DemoConfig(bool smart = true, ProtectionMode mode = ProtectionMode.Strict, bool change = true)
    {
        var c = Schedule.Parse("23:00-07:00\n");
        c.Goals = "A-level maths, physics and economics";
        c.Mode = mode;
        if (change) c.ChangeWindow = new BlockRange(7 * 60, 8 * 60);
        if (smart)
        {
            c.SmartRanges.Add(new BlockRange(9 * 60, 15 * 60 + 30, new HashSet<int> { 2, 3, 4, 5, 6 }));
            c.SmartRanges.Add(new BlockRange(17 * 60, 21 * 60, new HashSet<int> { 2, 3, 4, 5, 6, 7, 1 }));
            c.SocialSites = Rules.DefaultSocialSites.ToList();
        }
        return c;
    }

    static StatusReply Demo(bool installed = true, bool smart = true, bool locked = false, bool admin = false, bool free = true,
        bool key = true, ProtectionMode mode = ProtectionMode.Strict)
    {
        var today = Schedule.StartOfDay(DateTimeOffset.UtcNow, TimeZoneInfo.Local);
        var sat = today.AddDays(((int)DayOfWeek.Saturday - (int)today.DayOfWeek + 7) % 7 is var d && d == 0 ? 7 : d);
        return new StatusReply
        {
            Installed = installed, TestInstall = installed, HasKey = key && installed, Version = Updates.ThisVersion,
            ConfigText = installed ? Schedule.Serialize(DemoConfig(smart, mode)) : "", Locked = locked,
            LockedOpens = "07:00", LockedWindow = "07:00 to 08:00 (this PC's time zone)", Status = "Active · free now",
            FreeRemaining = 3, VetoesRemaining = 2, AccountIsAdmin = admin,
            FreeTimes = free && smart && installed ? new() { new FreeTime(sat.AddHours(17), sat.AddHours(19), "Football match") } : new(),
            SpendText = "So far: $0.31 this week, $1.12 in 30 days.",
            Tamper = installed ? new() { "The block screen was closed at 23:14 on Tuesday 15 December", "The clock was changed at 22:58 on Sunday 13 December" } : new(),
            Categories = !installed ? new() : new()
            {
                new() { Key = "web:khanacademy.org", Name = "khanacademy.org", Category = Category.Productive },
                new() { Key = "app:winword.exe", Name = "Word", Category = Category.Productive },
                new() { Key = "web:youtube.com", Name = "youtube.com", Category = Category.Either },
                new() { Key = "app:steam.exe", Name = "Steam", Category = Category.Unproductive },
            },
        };
    }

    static MainWindow Open(StatusReply s, Tab tab, string look, double w = 1180, double h = 820, Action<Model>? set = null, bool onboarding = false)
    {
        var m = new Model { Demo = () => s, Appearance = look, Over18 = s.HasKey };
        var win = new MainWindow(m) { Width = w, Height = h, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Topmost = true };
        m.Onboarding = onboarding;
        m.Tab = tab;
        win.Show();
        win.Activate();
        models[win] = m;
        after[win] = set;
        return win;
    }
    static readonly Dictionary<Window, Model> models = new();
    static readonly Dictionary<Window, Action<Model>?> after = new();

    static async Task Settle(Window w, int ms = 350)
    {
        await Task.Delay(ms);
        if (after.Remove(w, out var set) && set != null) { set(models[w]); models[w].Touch(); await Task.Delay(200); }
        await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        w.UpdateLayout();
    }

    static async Task Scene(string name, Func<Task> run)
    {
        if (filter.Length > 0 && !name.Contains(filter)) return;
        try { await run(); }
        catch (Exception e) { Console.WriteLine($"FAILED {name}: {e}"); failed++; }
        foreach (var w in Application.Current.Windows.OfType<Window>().ToList())
            if (w is Shutter.Blocker.CoverWindow c) c.CloseForReal(); else w.Close();
        await Task.Delay(50);
    }

    // ---------- Pictures ----------

    const double Scale = 2;

    static RenderTargetBitmap Draw(Visual v, double w, double h)
    {
        var b = new RenderTargetBitmap((int)Math.Ceiling(w * Scale), (int)Math.Ceiling(h * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        b.Render(v);
        return b;
    }

    static void Shot(string name, Window w, Color? behind = null)
    {
        var root = (FrameworkElement)w.Content;
        double W = root.ActualWidth, H = root.ActualHeight;
        var dpi = VisualTreeHelper.GetDpi(w);
        var origin = root.PointToScreen(new Point(0, 0));
        var layers = new List<(ImageSource, Rect)>();
        foreach (var src in PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>())
            if (src.RootVisual is FrameworkElement r && r.GetType().Name == "PopupRoot" && r.IsVisible && r.ActualWidth > 0)
            {
                var p = r.PointToScreen(new Point(0, 0));
                layers.Add((Draw(r, r.ActualWidth, r.ActualHeight), new Rect((p.X - origin.X) / dpi.DpiScaleX, (p.Y - origin.Y) / dpi.DpiScaleY, r.ActualWidth, r.ActualHeight)));
            }
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(behind is { } b ? new SolidColorBrush(b) : w.Background, null, new Rect(0, 0, W, H));
            dc.DrawImage(Draw(root, W, H), new Rect(0, 0, W, H));
            foreach (var (img, at) in layers) dc.DrawImage(img, at);
        }
        Save(name, Draw(dv, W, H));
        Console.WriteLine($"{name}  {W:0}x{H:0}  popups {layers.Count}");
    }

    static void Save(string name, BitmapSource b)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(b));
        using var f = File.Create(Path.Combine(dir, name + ".png"));
        enc.Save(f);
    }

    /// A photograph of the real desktop.
    static void Photo(string name)
    {
        try
        {
            int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
            using var bmp = new System.Drawing.Bitmap(w, h);
            using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(0, 0, 0, 0, bmp.Size);
            bmp.Save(Path.Combine(dir, "screen-" + name + ".png"));
            Console.WriteLine($"screen-{name}  {w}x{h}");
        }
        catch (Exception e) { Console.WriteLine($"no photograph of {name}: {e.Message}"); }
    }

    static IEnumerable<T> Find<T>(DependencyObject o) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if (c is T t) yield return t;
            foreach (var x in Find<T>(c)) yield return x;
        }
    }

    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);

    static async Task MoveTo(FrameworkElement e, Point p)
    {
        var s = e.PointToScreen(p);
        SetCursorPos((int)s.X, (int)s.Y);
        mouse_event(1, 1, 0, 0, UIntPtr.Zero); mouse_event(1, -1, 0, 0, UIntPtr.Zero);
        await Task.Delay(120);
    }

    /// A real right click with the real pointer.
    static async Task RightClick(FrameworkElement e, Point p)
    {
        await MoveTo(e, p);
        mouse_event(8, 0, 0, 0, UIntPtr.Zero); await Task.Delay(40); mouse_event(16, 0, 0, 0, UIntPtr.Zero);
        await Task.Delay(450);
    }

    static Point OnTimeline(WeekTimeline t, int row, int minute) => new(50 + (t.ActualWidth - 50) * minute / 1440.0, 20 + 46 * row + 23);

    static void Scroll(Window w, double to) { foreach (var s in Find<ScrollViewer>((DependencyObject)w.Content).Where(s => s.ScrollableHeight > 0)) s.ScrollToVerticalOffset(to); w.UpdateLayout(); }
}
