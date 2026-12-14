# Subscription (dormant)

The subscription code ships switched off. Nothing about it shows or runs until `C:\ProgramData\WindowsShutter\subscription.json` exists with `"enabled": true`.

Copyright (c) 2026 Jayden Mistry. All rights reserved.

## What's in the app
- Keys starting `mbs_` go to `https://api.macbricker.co.uk` (or `apiBase` in subscription.json while the Worker is on workers.dev), the same Worker as MacBricker (`MacBlocker/subscription-backend`).
- 402 (lapsed) and 429 (daily cap) fall back to the saved list plus time sinks, with a notice once a day. Nothing unlocks.
- The key is stored with DPAPI at machine scope in a file only SYSTEM can read.
- Setup's Smart block tab shows a Subscribe card with two buttons when enabled. Links only open if they're https on buy.stripe.com, billing.stripe.com, macbricker.co.uk or workers.dev.
- Each request carries `x-shutter-device: <random id>` (made once per install, not from hardware). The Worker ignores it today.

## Turning it on (later)
```json
{
  "enabled": true,
  "standardLookupKey": "smart_standard_monthly",
  "multiLookupKey": "smart_multi_monthly",
  "standardPrice": "£2.49/month",
  "multiPrice": "£2.99/month",
  "standardCheckoutUrl": "https://buy.stripe.com/…",
  "multiCheckoutUrl": "https://buy.stripe.com/…",
  "portalUrl": "https://billing.stripe.com/p/login/…"
}
```

## Proposed Worker change (not made; the Mac backend is untouched)
One Stripe product, two prices, told apart by lookup key:
- `smart_standard_monthly`: one device, normal daily cap.
- `smart_multi_monthly`: up to 3 devices (PCs or Macs), 3x the daily cap.

In the webhook, read the price's `lookup_key` and store `tier` with the token. In the proxy, for `standard`, remember the first `x-shutter-device` (or the Mac's equivalent header) seen and answer 403 for any other; for `multi`, allow 3 and cap at 3x. The Mac app needs the same header added before device limits are switched on.
