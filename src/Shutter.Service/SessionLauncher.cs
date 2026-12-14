// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Starts the block screen and the smart monitor in a user's session.
//  - Block screen: as SYSTEM (the service's own token, moved to that session). A Standard user's
//    Task Manager or taskkill gets "Access denied". This is the big win over launchd's "relaunch in 2 s".
//  - Monitor: as the user (it needs their desktop and UI Automation), so it can be killed: it is
//    relaunched at once, and repeated deaths during smart hours log the user out (Supervisor).

using System.Diagnostics;
using System.Text;
using static Shutter.Service.Native;

namespace Shutter.Service;

static class SessionLauncher
{
    public static string AppDir => AppContext.BaseDirectory;

    public static Process? StartAsSystem(int session, string exe, string args)
    {
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ALL_ACCESS, out var own)) return null;
        try
        {
            if (!DuplicateTokenEx(own, MAXIMUM_ALLOWED, IntPtr.Zero, SECURITY_IMPERSONATION_LEVEL.Impersonation, TOKEN_TYPE.Primary, out var tok)) return null;
            try
            {
                var s = session;
                if (!SetTokenInformation(tok, TokenSessionId, ref s, sizeof(int))) return null;
                return Start(tok, exe, args, IntPtr.Zero);
            }
            finally { CloseHandle(tok); }
        }
        finally { CloseHandle(own); }
    }

    public static Process? StartAsUser(int session, string exe, string args)
    {
        if (!WTSQueryUserToken(session, out var user)) return null;
        try
        {
            if (!DuplicateTokenEx(user, MAXIMUM_ALLOWED, IntPtr.Zero, SECURITY_IMPERSONATION_LEVEL.Impersonation, TOKEN_TYPE.Primary, out var tok)) return null;
            try
            {
                CreateEnvironmentBlock(out var env, tok, false);
                try { return Start(tok, exe, args, env); }
                finally { if (env != IntPtr.Zero) DestroyEnvironmentBlock(env); }
            }
            finally { CloseHandle(tok); }
        }
        finally { CloseHandle(user); }
    }

    static Process? Start(IntPtr token, string exe, string args, IntPtr env)
    {
        var path = Path.Combine(AppDir, exe);
        var si = new STARTUPINFO { cb = System.Runtime.InteropServices.Marshal.SizeOf<STARTUPINFO>(), lpDesktop = @"winsta0\default" };
        var cmd = new StringBuilder($"\"{path}\" {args}");
        var flags = NORMAL_PRIORITY_CLASS | (env != IntPtr.Zero ? CREATE_UNICODE_ENVIRONMENT : 0);
        if (!CreateProcessAsUser(token, path, cmd, IntPtr.Zero, IntPtr.Zero, false, flags, env, AppDir, ref si, out var pi))
        {
            ServiceLog.Write($"launch failed: {exe} ({System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
            return null;
        }
        CloseHandle(pi.hThread);
        try { var p = Process.GetProcessById(pi.dwProcessId); CloseHandle(pi.hProcess); return p; }
        catch { CloseHandle(pi.hProcess); return null; }
    }
}

static class ServiceLog
{
    public static string Path = Core.Paths.Default.ServiceLog;
    public static void Write(string line) => Core.TextLog.Append(Path, line);
}
