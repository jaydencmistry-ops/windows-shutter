// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// Smart block subscription: DORMANT. Matches subscription-backend/ (Cloudflare Worker + Stripe):
// one Stripe product, two prices told apart by lookup key:
//   smart_standard_monthly  Standard, about £2.49/month, one machine
//   smart_multi_monthly     Multi-machine, about £2.99/month, 3x the daily check cap (MULTI_CAP_FACTOR)
// A token starting "mbs_" is a subscription and goes to the proxy (Keys.ApiBase); that routing is
// always on, exactly like the Mac app, so a hand-issued test token works today.
//
// What is dormant: the Subscribe card in Setup, the Payment Link buttons and the device ID header.
// They switch on when C:\ProgramData\WindowsShutter\subscription.json exists with "enabled": true
// (the installer can drop it, or an admin can). Off by default, so nothing about payments shows.
//
// Later (noted in SETUP.md "Left for later"): Standard limited to one machine. The hook is here:
// every subscription call sends x-shutter-device with a random per-install ID. The Worker ignores
// it today; docs/SUBSCRIPTION.md has the Worker change that would enforce it.

namespace Shutter.Core;

public sealed class SubscriptionOptions
{
    public bool Enabled { get; set; }
    /// Overrides Keys.SubscriptionApiBase while the Worker is on workers.dev.
    public string? ApiBase { get; set; }
    public string StandardLookupKey { get; set; } = "smart_standard_monthly";
    public string MultiLookupKey { get; set; } = "smart_multi_monthly";
    public string StandardPrice { get; set; } = "£2.49/month";
    public string MultiPrice { get; set; } = "£2.99/month";
    /// Stripe Payment Links (they redirect to <worker>/claim?session_id={CHECKOUT_SESSION_ID}).
    public string? StandardCheckoutUrl { get; set; }
    public string? MultiCheckoutUrl { get; set; }
    /// Stripe customer portal, for cancelling.
    public string? PortalUrl { get; set; }
    /// Send the device ID header (the Worker ignores it until device limiting is built).
    public bool SendDeviceId { get; set; } = true;

    public static SubscriptionOptions Load(Paths p) => Json.Read<SubscriptionOptions>(p.Subscription) ?? new SubscriptionOptions();

    /// Only https links on our own domains are ever opened from Setup.
    public static bool SafeLink(string? url) =>
        url != null && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https"
        && (u.Host is "buy.stripe.com" or "billing.stripe.com" || u.Host == "macbricker.co.uk" || u.Host.EndsWith(".macbricker.co.uk") || u.Host.EndsWith(".workers.dev"));
}

public static class DeviceId
{
    /// A random ID made once per install and kept across updates (never derived from hardware or the user).
    public static string Get(Paths p)
    {
        try
        {
            if (File.Exists(p.DeviceId)) { var s = File.ReadAllText(p.DeviceId).Trim(); if (s.Length == 32) return s; }
            var id = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            Directory.CreateDirectory(p.Root);
            File.WriteAllText(p.DeviceId, id);
            return id;
        }
        catch { return "unknown"; }
    }
}
