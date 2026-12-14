// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

using System.Collections.Concurrent;

namespace Shutter.Service;

/// One thread for all state, like the Mac app's main actor: the tick and every pipe request run here,
/// and awaits (AI calls) come back here, so nothing needs a lock and nothing races.
sealed class MainLoop : SynchronizationContext
{
    readonly BlockingCollection<(SendOrPostCallback, object?)> queue = new();
    public Thread Thread { get; }

    public MainLoop()
    {
        Thread = new Thread(Run) { IsBackground = true, Name = "Shutter main" };
        Thread.Start();
    }

    void Run()
    {
        SetSynchronizationContext(this);
        foreach (var (cb, state) in queue.GetConsumingEnumerable())
        {
            try { cb(state); }
            catch (Exception e) { ServiceLog.Write($"main loop: {e}"); }
        }
    }

    public override void Post(SendOrPostCallback d, object? state) => queue.Add((d, state));
    public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

    /// Runs `f` on the loop and returns its result to the caller's thread.
    public Task<T> Run<T>(Func<Task<T>> f)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async _ =>
        {
            try { tcs.SetResult(await f()); }
            catch (Exception e) { tcs.SetException(e); }
        }, null);
        return tcs.Task;
    }

    public void Stop() => queue.CompleteAdding();
}
