// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// The user's own preferences (appearance, onboarding done). Not part of the schedule. Setup writes
// them; the warning panels read them, so a warning matches the app.

using System.IO;
using Shutter.Core;

namespace Shutter.UI;

public static class Prefs
{
    static readonly string Path_ = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowsShutter", "setup.json");
    static Dictionary<string, string> Read() { try { return Json.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path_)) ?? new(); } catch { return new(); } }
    public static string Get(string k, string fallback) => Read().TryGetValue(k, out var v) ? v : fallback;
    public static void Set(string k, string v)
    {
        try
        {
            var d = Read(); d[k] = v;
            Directory.CreateDirectory(Path.GetDirectoryName(Path_)!);
            File.WriteAllText(Path_, Json.Serialize(d));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // a preference isn't worth a crash
    }

    /// New installs start light. Anyone who used Setup before this version without choosing keeps
    /// "system", which is what they've been seeing.
    public static string FirstAppearance()
    {
        var saved = Get("appearance", "");
        if (saved.Length > 0) return saved;
        var a = Get("onboarded", "") == "yes" ? "system" : "light";
        Set("appearance", a);
        return a;
    }
}
