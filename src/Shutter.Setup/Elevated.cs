// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Calls that need an administrator (save, uninstall, lift a sleep block, update): Setup starts a
// second copy of itself with "runas", which shows UAC. On a Standard account UAC asks for an
// admin's name and password (strict mode: someone else's). That copy makes the one pipe call and
// exits. The request and reply pass through a file only the user, SYSTEM and Administrators can
// read, deleted straight after. Nothing here is trusted by the service: it re-checks the caller.

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;
using Shutter.Core;

namespace Shutter.Setup;

public static class Elevated
{
    sealed class Job { public string Op { get; set; } = ""; public JsonObject? Args { get; set; } public Response? Reply { get; set; } }

    static string Dir()
    {
        var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowsShutter", "elevated");
        var info = Directory.CreateDirectory(d);
        var sec = new DirectorySecurity();
        sec.SetAccessRuleProtection(true, false);
        var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        sec.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        info.SetAccessControl(sec);
        return d;
    }

    /// Null when the user cancelled UAC.
    public static async Task<Response?> Call(string op, object? args, TimeSpan? timeout = null)
    {
        var file = Path.Combine(Dir(), Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(file, Json.Serialize(new Job { Op = op, Args = args == null ? null : JsonNode.Parse(Json.Serialize(args)) as JsonObject }));
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!, $"--elevated \"{file}\"") { UseShellExecute = true, Verb = "runas" };
            Process p;
            try { p = Process.Start(psi)!; }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return null; } // cancelled
            using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(60));
            try { await p.WaitForExitAsync(cts.Token); } catch (OperationCanceledException) { }
            var job = Json.Deserialize<Job>(await File.ReadAllTextAsync(file));
            return job?.Reply ?? Response.Fail("The administrator step didn't finish.");
        }
        finally { try { File.Delete(file); } catch { } }
    }

    /// In the elevated copy: run the one call and write the reply back.
    public static int Run(string file)
    {
        try
        {
            var job = Json.Deserialize<Job>(File.ReadAllText(file));
            if (job == null) return 1;
            using var pipe = new PipeClient();
            var t = TimeSpan.FromSeconds(120);
            var reply = pipe.Call(job.Op, job.Args, default, t).GetAwaiter().GetResult() ?? Response.Fail("Couldn't reach the Windows Shutter service.");
            job.Reply = reply;
            job.Args = null; // don't leave the API key on disk any longer than needed
            File.WriteAllText(file, Json.Serialize(job));
            return 0;
        }
        catch { return 1; }
    }
}
