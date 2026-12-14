// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// \\.\pipe\WindowsShutter. Local signed-in users can connect; network clients can't. Who is calling
// comes from Windows (the client's token, process and session), never from the message.

using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Shutter.Core;

namespace Shutter.Service;

sealed record Caller(string Sid, int Session, int Pid, bool ElevatedAdmin, bool IsSystem);

sealed class PipeServer(MainLoop loop, Func<Request, Caller, Task<Response>> handle)
{
    readonly CancellationTokenSource stop = new();

    static PipeSecurity Security()
    {
        var s = new PipeSecurity();
        s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        return s;
    }

    public void Start()
    {
        for (var i = 0; i < 4; i++) _ = Task.Run(AcceptLoop);
    }

    public void Stop() => stop.Cancel();

    async Task AcceptLoop()
    {
        while (!stop.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = NamedPipeServerStreamAcl.Create(Core.Pipe.Name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, Security());
                await pipe.WaitForConnectionAsync(stop.Token);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { ServiceLog.Write($"pipe: {e.Message}"); await Task.Delay(1000); continue; }
            _ = Task.Run(() => Serve(pipe));
        }
    }

    async Task Serve(NamedPipeServerStream pipe)
    {
        using (pipe)
        {
            Caller? caller;
            try { caller = Identify(pipe); }
            catch (Exception e) { ServiceLog.Write($"pipe identify: {e.Message}"); return; }
            if (caller == null) return;
            var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, leaveOpen: true);
            var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
            while (pipe.IsConnected && !stop.IsCancellationRequested)
            {
                string? line;
                try { line = await ReadLineLimited(reader); } catch { return; }
                if (line == null) return;
                Response resp;
                var req = Json.Deserialize<Request>(line);
                if (req == null || req.Op.Length == 0) resp = Response.Fail("Bad request.");
                else
                {
                    try { resp = await loop.Run(() => handle(req, caller)); }
                    catch (Exception e) { ServiceLog.Write($"op {req.Op}: {e}"); resp = Response.Fail("Something went wrong in the service."); }
                }
                try { await writer.WriteLineAsync(Json.Serialize(resp)); } catch { return; }
            }
        }
    }

    /// A line no longer than Pipe.MaxLine: a client can't make the SYSTEM service buffer gigabytes.
    static async Task<string?> ReadLineLimited(StreamReader r)
    {
        var sb = new StringBuilder();
        var buf = new char[1];
        while (true)
        {
            var n = await r.ReadAsync(buf, 0, 1);
            if (n == 0) return sb.Length > 0 ? sb.ToString() : null;
            if (buf[0] == '\n') return sb.ToString();
            sb.Append(buf[0]);
            if (sb.Length > Core.Pipe.MaxLine) throw new InvalidDataException("line too long");
        }
    }

    static Caller? Identify(NamedPipeServerStream pipe)
    {
        Native.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid);
        Native.GetNamedPipeClientSessionId(pipe.SafePipeHandle, out var session);
        string? sid = null; var admin = false; var system = false;
        pipe.RunAsClient(() =>
        {
            using var id = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
            sid = id.User?.Value;
            system = id.IsSystem;
            // True only for an elevated token: a UAC-filtered admin isn't an admin here.
            admin = new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        });
        return sid == null ? null : new Caller(sid, session, pid, admin, system);
    }
}
