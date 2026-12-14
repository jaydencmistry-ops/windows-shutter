// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;

namespace Shutter.Core;

/// The apps' side of the pipe. One connection, reconnected when the service restarts.
public sealed class PipeClient : IDisposable
{
    NamedPipeClientStream? pipe;
    StreamReader? reader;
    StreamWriter? writer;
    readonly SemaphoreSlim gate = new(1, 1);

    async Task Connect(CancellationToken ct)
    {
        Close();
        // Identification lets the service see who we are; it can't act as us.
        pipe = new NamedPipeClientStream(".", Pipe.Name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        await pipe.ConnectAsync(3000, ct);
        reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, true);
        writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, true) { AutoFlush = true, NewLine = "\n" };
    }

    void Close()
    {
        try { pipe?.Dispose(); } catch { }
        pipe = null; reader = null; writer = null;
    }

    /// Sends one request. Null when the service can't be reached (callers fail closed).
    public async Task<Response?> Call(string op, object? args = null, CancellationToken ct = default, TimeSpan? timeout = null)
    {
        await gate.WaitAsync(ct);
        try
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    if (pipe is not { IsConnected: true }) await Connect(ct);
                    var req = new Request { Op = op, Args = args == null ? null : JsonNode.Parse(Json.Serialize(args)) as JsonObject };
                    await writer!.WriteLineAsync(Json.Serialize(req));
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    cts.CancelAfter(timeout ?? TimeSpan.FromSeconds(10));
                    var line = await reader!.ReadLineAsync(cts.Token);
                    if (line == null) { Close(); continue; }
                    return Json.Deserialize<Response>(line);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { Close(); return null; }
                catch (Exception) when (attempt == 0) { Close(); }
                catch (Exception) { Close(); return null; }
            }
            return null;
        }
        finally { gate.Release(); }
    }

    public async Task<T?> Get<T>(string op, object? args = null, TimeSpan? timeout = null) where T : class
    {
        var r = await Call(op, args, default, timeout);
        return r is { Ok: true, Data: { } d } ? Json.Deserialize<T>(d.ToJsonString()) : null;
    }

    public void Dispose() => Close();
}
