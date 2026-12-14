// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

using System.Windows;
using Shutter.Core;

namespace Shutter.Setup;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--elevated") return Elevated.Run(args[1]);
        if (args.Contains("--version")) { Console.WriteLine(Updates.DisplayVersion); return 0; }
        using var single = new Mutex(true, @"Local\WindowsShutter.Setup", out var first);
        if (!first) return 0;
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var w = new MainWindow(new Model());
        app.MainWindow = w;
        w.Show();
        return app.Run();
    }
}
