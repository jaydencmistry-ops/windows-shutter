// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// The service's bypass rules, kept here (not in the Windows-only service) so they're unit tested.
// See docs/WEAK_POINTS.md.

namespace Shutter.Core;

public static class Guard
{
    /// Kill route (W8): a block screen or monitor that died. Exit code 0 means it closed itself.
    /// Returns true when the session should be signed out (3 deaths within a minute).
    public static bool NoteDeath(List<DateTimeOffset> deaths, DateTimeOffset now, int? exitCode, bool escalate)
    {
        if (exitCode is { } c && c != 0 && escalate) deaths.Add(now);
        deaths.RemoveAll(d => now - d > TimeSpan.FromMinutes(1));
        if (!escalate || deaths.Count < Limits.MaxMisses) return false;
        deaths.Clear();
        return true;
    }

    /// Clock route (W9): wall time should move with the monotonic clock. Returns the jump in
    /// minutes when it's over 2 minutes (someone changed the clock, or it was synced a long way).
    public static double? ClockJump(DateTimeOffset now, DateTimeOffset expected)
    {
        var d = now - expected;
        return d.Duration() > TimeSpan.FromMinutes(2) ? Math.Round(d.TotalMinutes) : null;
    }

    /// Freeze route (W10): the monitor is running but hasn't asked for its tick in 20 seconds
    /// (it asks every second), and it's had 20 seconds to start.
    public static bool Stalled(DateTimeOffset lastTick, DateTimeOffset launched, DateTimeOffset now) =>
        now - launched > TimeSpan.FromSeconds(20) && now - (lastTick > launched ? lastTick : launched) > TimeSpan.FromSeconds(20);
}
