// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Win32 calls the service needs: sessions, tokens, launching into a session, logging off, LSA rights.

using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Shutter.Service;

static unsafe class Native
{
    public const int WTS_CURRENT_SERVER_HANDLE = 0;
    public enum WTS_CONNECTSTATE_CLASS { Active, Connected, ConnectQuery, Shadow, Disconnected, Idle, Listen, Reset, Down, Init }

    [StructLayout(LayoutKind.Sequential)]
    public struct WTS_SESSION_INFO { public int SessionId; public IntPtr pWinStationName; public WTS_CONNECTSTATE_CLASS State; }

    [DllImport("wtsapi32.dll", SetLastError = true)]
    public static extern bool WTSEnumerateSessions(IntPtr hServer, int reserved, int version, out IntPtr ppSessionInfo, out int count);
    [DllImport("wtsapi32.dll")] public static extern void WTSFreeMemory(IntPtr p);
    [DllImport("wtsapi32.dll", SetLastError = true)] public static extern bool WTSQueryUserToken(int sessionId, out IntPtr token);
    [DllImport("wtsapi32.dll", SetLastError = true)] public static extern bool WTSLogoffSession(IntPtr hServer, int sessionId, bool wait);
    [DllImport("kernel32.dll")] public static extern int WTSGetActiveConsoleSessionId();

    public const uint TOKEN_ALL_ACCESS = 0xF01FF;
    public const uint MAXIMUM_ALLOWED = 0x02000000;
    public enum SECURITY_IMPERSONATION_LEVEL { Anonymous, Identification, Impersonation, Delegation }
    public enum TOKEN_TYPE { Primary = 1, Impersonation }
    public const int TokenUser = 1, TokenSessionId = 12, TokenElevationType = 18, TokenLinkedToken = 19;

    [DllImport("advapi32.dll", SetLastError = true)] public static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool DuplicateTokenEx(IntPtr existing, uint access, IntPtr attrs, SECURITY_IMPERSONATION_LEVEL level, TOKEN_TYPE type, out IntPtr newToken);
    [DllImport("advapi32.dll", SetLastError = true)] public static extern bool SetTokenInformation(IntPtr token, int cls, ref int info, int len);
    [DllImport("advapi32.dll", SetLastError = true)] public static extern bool GetTokenInformation(IntPtr token, int cls, IntPtr info, int len, out int retLen);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern bool ConvertSidToStringSid(IntPtr sid, out IntPtr str);
    [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] public static extern IntPtr LocalFree(IntPtr h);
    [DllImport("userenv.dll", SetLastError = true)] public static extern bool CreateEnvironmentBlock(out IntPtr env, IntPtr token, bool inherit);
    [DllImport("userenv.dll", SetLastError = true)] public static extern bool DestroyEnvironmentBlock(IntPtr env);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct STARTUPINFO
    {
        public int cb; public string? lpReserved; public string? lpDesktop; public string? lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    public const uint CREATE_UNICODE_ENVIRONMENT = 0x400, CREATE_NO_WINDOW = 0x08000000, NORMAL_PRIORITY_CLASS = 0x20, CREATE_NEW_PROCESS_GROUP = 0x200;

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool CreateProcessAsUser(IntPtr token, string? app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit,
        uint flags, IntPtr env, string? dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);

    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool ProcessIdToSessionId(int pid, out int session);

    // Named pipe client identity
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int pid);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GetNamedPipeClientSessionId(SafePipeHandle pipe, out int session);

    /// String SID of a token's user.
    public static string? TokenSid(IntPtr token)
    {
        GetTokenInformation(token, TokenUser, IntPtr.Zero, 0, out var len);
        var buf = Marshal.AllocHGlobal(len);
        try
        {
            if (!GetTokenInformation(token, TokenUser, buf, len, out _)) return null;
            var sid = Marshal.ReadIntPtr(buf); // TOKEN_USER.User.Sid
            if (!ConvertSidToStringSid(sid, out var s)) return null;
            try { return Marshal.PtrToStringUni(s); } finally { LocalFree(s); }
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public sealed record Session(int Id, string Sid);

    /// Signed-in, active sessions (at the screen or over Remote Desktop) and who is in each.
    public static List<Session> ActiveSessions()
    {
        var list = new List<Session>();
        if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out var p, out var n)) return list;
        try
        {
            var size = Marshal.SizeOf<WTS_SESSION_INFO>();
            for (var i = 0; i < n; i++)
            {
                var s = Marshal.PtrToStructure<WTS_SESSION_INFO>(p + i * size);
                if (s.State != WTS_CONNECTSTATE_CLASS.Active || s.SessionId == 0) continue;
                if (!WTSQueryUserToken(s.SessionId, out var tok)) continue;
                try { if (TokenSid(tok) is { } sid) list.Add(new Session(s.SessionId, sid)); }
                finally { CloseHandle(tok); }
            }
        }
        finally { WTSFreeMemory(p); }
        return list;
    }

    // MARK: LSA account rights (time zone privilege)

    [StructLayout(LayoutKind.Sequential)]
    struct LSA_OBJECT_ATTRIBUTES { public int Length; public IntPtr RootDirectory, ObjectName; public int Attributes; public IntPtr SecurityDescriptor, SecurityQualityOfService; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct LSA_UNICODE_STRING { public ushort Length, MaximumLength; public IntPtr Buffer; }

    [DllImport("advapi32.dll")] static extern uint LsaOpenPolicy(IntPtr system, ref LSA_OBJECT_ATTRIBUTES attrs, uint access, out IntPtr policy);
    [DllImport("advapi32.dll")] static extern uint LsaAddAccountRights(IntPtr policy, byte[] sid, LSA_UNICODE_STRING[] rights, int count);
    [DllImport("advapi32.dll")] static extern uint LsaRemoveAccountRights(IntPtr policy, byte[] sid, bool all, LSA_UNICODE_STRING[] rights, int count);
    [DllImport("advapi32.dll")] static extern uint LsaEnumerateAccountRights(IntPtr policy, byte[] sid, out IntPtr rights, out int count);
    [DllImport("advapi32.dll")] static extern uint LsaClose(IntPtr policy);
    [DllImport("advapi32.dll")] static extern uint LsaFreeMemory(IntPtr p);
    const uint POLICY_ALL_ACCESS = 0x00F0FFF;

    static LSA_UNICODE_STRING Lsa(string s)
    {
        var p = Marshal.StringToHGlobalUni(s);
        return new LSA_UNICODE_STRING { Buffer = p, Length = (ushort)(s.Length * 2), MaximumLength = (ushort)(s.Length * 2 + 2) };
    }

    static T WithPolicy<T>(Func<IntPtr, T> f)
    {
        var a = new LSA_OBJECT_ATTRIBUTES { Length = Marshal.SizeOf<LSA_OBJECT_ATTRIBUTES>() };
        if (LsaOpenPolicy(IntPtr.Zero, ref a, POLICY_ALL_ACCESS, out var pol) != 0) throw new InvalidOperationException("LsaOpenPolicy failed");
        try { return f(pol); } finally { LsaClose(pol); }
    }

    public static bool HasRight(byte[] sid, string right) => WithPolicy(pol =>
    {
        if (LsaEnumerateAccountRights(pol, sid, out var p, out var n) != 0) return false; // none at all
        try
        {
            var size = Marshal.SizeOf<LSA_UNICODE_STRING>();
            for (var i = 0; i < n; i++)
            {
                var u = Marshal.PtrToStructure<LSA_UNICODE_STRING>(p + i * size);
                if (Marshal.PtrToStringUni(u.Buffer, u.Length / 2) == right) return true;
            }
            return false;
        }
        finally { LsaFreeMemory(p); }
    });

    public static void SetRight(byte[] sid, string right, bool on) => WithPolicy(pol =>
    {
        var r = new[] { Lsa(right) };
        try { return on ? LsaAddAccountRights(pol, sid, r, 1) : LsaRemoveAccountRights(pol, sid, false, r, 1); }
        finally { Marshal.FreeHGlobal(r[0].Buffer); }
    });

    // MARK: Local admins (for Setup's exempt account picker)

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct LOCALGROUP_MEMBERS_INFO_2 { public IntPtr lgrmi2_sid; public int lgrmi2_sidusage; public string lgrmi2_domainandname; }
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    static extern int NetLocalGroupGetMembers(string? server, string group, int level, out IntPtr buf, int max, out int read, out int total, IntPtr resume);
    [DllImport("netapi32.dll")] static extern int NetApiBufferFree(IntPtr buf);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool LookupAccountSid(string? system, byte[] sid, StringBuilder name, ref int cchName, StringBuilder domain, ref int cchDomain, out int use);

    public static List<(string Sid, string Name)> LocalAdmins()
    {
        var outList = new List<(string, string)>();
        // The group's real name varies by language, so look it up from its well-known SID.
        var sid = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, null);
        var bytes = new byte[sid.BinaryLength]; sid.GetBinaryForm(bytes, 0);
        int cn = 256, cd = 256; var name = new StringBuilder(cn); var dom = new StringBuilder(cd);
        if (!LookupAccountSid(null, bytes, name, ref cn, dom, ref cd, out _)) return outList;
        if (NetLocalGroupGetMembers(null, name.ToString(), 2, out var buf, -1, out var read, out _, IntPtr.Zero) != 0) return outList;
        try
        {
            var size = Marshal.SizeOf<LOCALGROUP_MEMBERS_INFO_2>();
            for (var i = 0; i < read; i++)
            {
                var m = Marshal.PtrToStructure<LOCALGROUP_MEMBERS_INFO_2>(buf + i * size);
                if (m.lgrmi2_sidusage != 1) continue; // users only, not groups
                if (!ConvertSidToStringSid(m.lgrmi2_sid, out var s)) continue;
                try { outList.Add((Marshal.PtrToStringUni(s)!, m.lgrmi2_domainandname)); } finally { LocalFree(s); }
            }
        }
        finally { NetApiBufferFree(buf); }
        return outList;
    }
}
