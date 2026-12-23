// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Machine-wide settings the service owns: folder permissions, the API key store, time zone rights,
// Safe Mode registration, browser policies, per-user lock policies during a block, and the hosts
// file for the social lock. Every "apply" is idempotent and reports whether something had been undone,
// so the caller can record it as tampering.

using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using Shutter.Core;

namespace Shutter.Service;

static class Machine
{
    public const string ServiceName = "WindowsShutter";
    static readonly SecurityIdentifier System = new(WellKnownSidType.LocalSystemSid, null);
    static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);

    // MARK: Folders

    /// ProgramData\WindowsShutter: SYSTEM and Administrators full, Users read. Not inherited from
    /// ProgramData, where Users can create files (weak point W6: stable, locked-down paths).
    public static void SecureRoot(Paths p)
    {
        var dir = Directory.CreateDirectory(p.Root);
        var sec = new DirectorySecurity();
        sec.SetAccessRuleProtection(true, false);
        sec.AddAccessRule(new FileSystemAccessRule(System, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(Admins, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(Users, FileSystemRights.ReadAndExecute, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        dir.SetAccessControl(sec);
        // users\ is not readable by everyone: each user only gets their own folder (UserDir).
        var users = Directory.CreateDirectory(Path.Combine(p.Root, "users"));
        var us = new DirectorySecurity();
        us.SetAccessRuleProtection(true, false);
        us.AddAccessRule(new FileSystemAccessRule(System, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        us.AddAccessRule(new FileSystemAccessRule(Admins, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        users.SetAccessControl(us);
    }

    public static void SecureUserDir(Paths p, string sid)
    {
        var dir = Directory.CreateDirectory(p.UserDir(sid));
        var sec = dir.GetAccessControl();
        sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid), FileSystemRights.ReadAndExecute,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        dir.SetAccessControl(sec);
    }

    /// A file only SYSTEM can read (the API key).
    static void SystemOnly(string file)
    {
        var sec = new FileSecurity();
        sec.SetAccessRuleProtection(true, false);
        sec.AddAccessRule(new FileSystemAccessRule(System, FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(file).SetAccessControl(sec);
    }

    // MARK: API key: DPAPI machine scope, SYSTEM-only file. AI calls run in the service, so the
    // key is never readable by the user (on the Mac it had to be readable by the blocker).

    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("WindowsShutter.apikey.v1");

    public static void SaveKey(Paths p, string key)
    {
        var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), Entropy, DataProtectionScope.LocalMachine);
        var tmp = p.ApiKey + ".tmp";
        File.WriteAllBytes(tmp, data);
        SystemOnly(tmp);
        File.Move(tmp, p.ApiKey, true);
    }

    public static string LoadKey(Paths p)
    {
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(p.ApiKey), Entropy, DataProtectionScope.LocalMachine)).Trim(); }
        catch { return ""; }
    }

    // MARK: Time zone (decided 14 Dec: Standard users must not be able to change it)

    const string TzRight = "SeTimeZonePrivilege";
    static byte[] Bin(SecurityIdentifier s) { var b = new byte[s.BinaryLength]; s.GetBinaryForm(b, 0); return b; }

    /// Takes the time zone right from Users and turns off "Set time zone automatically" (otherwise
    /// the service can't tell a deliberate change from travel). Returns true if it had been put back.
    public static bool LockTimeZone()
    {
        var undone = false;
        try { if (Native.HasRight(Bin(Users), TzRight)) { Native.SetRight(Bin(Users), TzRight, false); undone = true; } }
        catch (Exception e) { ServiceLog.Write($"tz right: {e.Message}"); }
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\tzautoupdate", true);
        if (k != null && (k.GetValue("Start") as int? ?? 3) != 4) { k.SetValue("Start", 4, RegistryValueKind.DWord); undone = true; }
        return undone;
    }

    /// Uninstall: puts Windows back as it was.
    public static void UnlockTimeZone()
    {
        try { Native.SetRight(Bin(Users), TzRight, true); } catch { }
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\tzautoupdate", true);
        k?.SetValue("Start", 3, RegistryValueKind.DWord);
    }

    public static string ZoneId()
    {
        TimeZoneInfo.ClearCachedData();
        return TimeZoneInfo.Local.Id;
    }

    // MARK: Safe Mode: Shift+Restart reaches it with no admin password. Registering here makes the
    // service start in Safe Mode (and Safe Mode with Networking) too. Test this first on the VM.

    public static void RegisterSafeBoot()
    {
        foreach (var mode in new[] { "Minimal", "Network" })
        {
            using var k = Registry.LocalMachine.CreateSubKey($@"SYSTEM\CurrentControlSet\Control\SafeBoot\{mode}\{ServiceName}");
            k.SetValue("", "Service");
        }
    }

    public static void UnregisterSafeBoot()
    {
        foreach (var mode in new[] { "Minimal", "Network" })
            Registry.LocalMachine.DeleteSubKeyTree($@"SYSTEM\CurrentControlSet\Control\SafeBoot\{mode}\{ServiceName}", false);
    }

    public static bool InSafeMode()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SafeBoot\Option");
        return k?.GetValue("OptionValue") != null;
    }

    // MARK: Browser policies: DNS over HTTPS off, so the hosts file (social lock) applies.
    // Opera's support for these is patchy; check on the VM.

    public static bool ApplyBrowserPolicies()
    {
        var undone = false;
        foreach (var path in new[] { @"SOFTWARE\Policies\Google\Chrome", @"SOFTWARE\Policies\Microsoft\Edge" })
        {
            using var k = Registry.LocalMachine.CreateSubKey(path);
            if (k.GetValue("DnsOverHttpsMode") as string != "off") { if (k.GetValue("DnsOverHttpsMode") != null) undone = true; k.SetValue("DnsOverHttpsMode", "off"); }
        }
        return undone;
    }

    public static void RemoveBrowserPolicies()
    {
        foreach (var path in new[] { @"SOFTWARE\Policies\Google\Chrome", @"SOFTWARE\Policies\Microsoft\Edge" })
        {
            using var k = Registry.LocalMachine.OpenSubKey(path, true);
            k?.DeleteValue("DnsOverHttpsMode", false);
        }
    }

    // MARK: During a block, for that user: no Task Manager, no Lock, no fast user switching.
    // Ctrl+Alt+Del itself can never be blocked; these strip what it offers.

    const string UserPolicies = @"Software\Microsoft\Windows\CurrentVersion\Policies\System";

    /// Returns true if a policy we'd set was found removed (tampering) while `on`.
    /// Task Manager is only covered when the setting says so. `wasTaskMgr`: we had set its policy, so
    /// switching the setting mid-block isn't mistaken for tampering.
    public static bool SetBlockPolicies(string sid, bool on, bool wasOn, bool taskMgr = true, bool wasTaskMgr = true)
    {
        var undone = false;
        try
        {
            using var hive = Registry.Users.OpenSubKey(sid, true);
            if (hive == null) return false; // not signed in
            using var k = hive.CreateSubKey(UserPolicies);
            foreach (var name in new[] { "DisableTaskMgr", "DisableLockWorkstation" })
            {
                var isTaskMgr = name == "DisableTaskMgr";
                if (on && (!isTaskMgr || taskMgr))
                {
                    if (wasOn && (!isTaskMgr || wasTaskMgr) && k.GetValue(name) as int? != 1) undone = true;
                    k.SetValue(name, 1, RegistryValueKind.DWord);
                }
                // Allowed during a block: clear ours once (or one left by a crash), then leave it alone.
                else if (!on || !wasOn || wasTaskMgr) k.DeleteValue(name, false);
            }
        }
        catch (Exception e) { ServiceLog.Write($"policies {sid}: {e.Message}"); }
        return undone;
    }

    public static void SetFastUserSwitching(bool hidden)
    {
        using var k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System");
        if (hidden) k.SetValue("HideFastUserSwitching", 1, RegistryValueKind.DWord); else k.DeleteValue("HideFastUserSwitching", false);
    }

    // MARK: Social lock: hosts file entries between markers. The service is the only writer.

    // Fixed text, never the product name: it has to find lines an older version wrote.
    const string Begin = "# >>> Windows Shutter social lock (removed automatically) >>>";
    const string End = "# <<< Windows Shutter social lock <<<";

    /// Writes (or clears, with no sites) the block. Returns true if the block had been removed by hand.
    public static bool SetHosts(Paths p, IReadOnlyCollection<string> sites, bool expectBlock)
    {
        try
        {
            var text = File.Exists(p.Hosts) ? File.ReadAllText(p.Hosts) : "";
            var had = text.Contains(Begin);
            var clean = Strip(text);
            var want = clean;
            if (sites.Count > 0)
            {
                var sb = new StringBuilder(clean.TrimEnd('\r', '\n')).Append("\r\n").Append(Begin).Append("\r\n");
                foreach (var s in sites.Where(ValidHost))
                    foreach (var h in new[] { s, "www." + s, "m." + s }) sb.Append($"0.0.0.0 {h}\r\n").Append($":: {h}\r\n");
                sb.Append(End).Append("\r\n");
                want = sb.ToString();
            }
            if (want != text) File.WriteAllText(p.Hosts, want);
            return expectBlock && !had;
        }
        catch (Exception e) { ServiceLog.Write($"hosts: {e.Message}"); return false; }
    }

    static string Strip(string text)
    {
        var a = text.IndexOf(Begin, StringComparison.Ordinal);
        if (a < 0) return text;
        var b = text.IndexOf(End, a, StringComparison.Ordinal);
        return b < 0 ? text[..a] : text[..a] + text[(b + End.Length)..].TrimStart('\r', '\n');
    }

    static bool ValidHost(string h) => h.Length is > 3 and < 100 && h.Contains('.') && h.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-');

    // MARK: Anchor for the tamper record's hash chain

    public static string? ReadAnchor()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WindowsShutter");
        return k?.GetValue("TamperAnchor") as string;
    }

    public static void WriteAnchor(string h)
    {
        using var k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\WindowsShutter");
        k.SetValue("TamperAnchor", h);
    }

    /// Whether Activate has ever been pressed on this install. Kept apart from ProgramData, so deleting
    /// schedule.conf (or the whole folder) isn't mistaken for a fresh install. Only administrators can
    /// change it; the authorised uninstall removes it with the anchor below.
    public static bool Activated()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WindowsShutter");
        return k?.GetValue("Activated") as int? == 1;
    }

    public static void SetActivated()
    {
        using var k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\WindowsShutter");
        k.SetValue("Activated", 1, RegistryValueKind.DWord);
    }

    /// Authorised uninstall only: the record goes with ProgramData, so a later install starts clean
    /// instead of reporting the deleted record as tampering.
    public static void DeleteAnchor()
    {
        try { Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\WindowsShutter", false); } catch { }
    }
}
