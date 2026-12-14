// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Windows Shutter service. Runs as LocalSystem, starts automatically, restarts on failure (set by the
// installer), and refuses Stop from the Services console: an admin has to kill the process, which
// the recovery settings undo within a second and the tamper record notes. It stops itself only for an
// authorised update or uninstall, or when Windows shuts down.
//
//   Shutter.Service.exe              run as the service (SCM starts it like this)
//   Shutter.Service.exe --console    run in a console for debugging (as an admin, on the VM)
//   Shutter.Service.exe --version    print the version and legal notice

using System.ServiceProcess;
using Shutter.Core;

namespace Shutter.Service;

sealed class ShutterService : ServiceBase
{
    readonly MainLoop loop = new();
    Supervisor? sup;
    PipeServer? pipe;
    Timer? timer;

    public ShutterService()
    {
        ServiceName = Machine.ServiceName;
        CanStop = false;           // `sc stop` and the Services console are refused
        CanShutdown = true;        // Windows shutting down is a clean stop
        CanHandleSessionChangeEvent = true;
        CanHandlePowerEvent = true;
        CanPauseAndContinue = false;
        AutoLog = false;
    }

    public void StartUp()
    {
        loop.Post(_ =>
        {
            sup = new Supervisor();
            sup.RequestStop = why => loop.Post(_ => { sup.Shutdown(why); Stop(); }, null);
            sup.Start();
            pipe = new PipeServer(loop, (r, c) => sup.Handle(r, c));
            pipe.Start();
            timer = new Timer(_ => loop.Post(_ => sup.Tick(), null), null, 0, 1000);
        }, null);
    }

    protected override void OnStart(string[] args) => StartUp();

    protected override void OnShutdown() => Finish("Windows shutting down");
    protected override void OnStop() => Finish("stop");

    void Finish(string why)
    {
        timer?.Dispose();
        pipe?.Stop();
        sup?.Shutdown(why);
    }

    // Lock, unlock, sign-in and wake: check straight away instead of waiting for the next tick.
    protected override void OnSessionChange(SessionChangeDescription d) => loop.Post(_ => sup?.Tick(), null);
    protected override bool OnPowerEvent(PowerBroadcastStatus s) { loop.Post(_ => sup?.Tick(), null); return true; }
}

static class Program
{
    static int Main(string[] args)
    {
        if (args.Contains("--version") || args.Contains("--legal"))
        {
            Console.WriteLine($"Windows Shutter {Updates.ThisVersion} beta");
            Console.WriteLine(Legal.Notice);
            return 0;
        }
        var svc = new ShutterService();
        if (args.Contains("--console"))
        {
            svc.StartUp();
            Console.WriteLine("Windows Shutter service running in this console. Ctrl+C stops it.");
            var done = new ManualResetEventSlim();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; done.Set(); };
            done.Wait();
            return 0;
        }
        ServiceBase.Run(svc);
        return 0;
    }
}
