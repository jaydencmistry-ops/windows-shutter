# PCBricker (Beta)

The Windows version of MacBricker: a sleep block that covers the screen at night, and a smart block that has AI keep you on task during the day. Called Windows Shutter until 0.1.5; what a rename touches, and the hidden names that stayed, are in `docs/RENAME.md`.

**Beta testing version 0.2.0.** Not code signed yet.

Copyright (c) 2026 Jayden Mistry. All rights reserved. PCBricker™ is a trademark of Jayden Mistry. See the MacBricker LICENSE.

## Layout

| Path | What |
|---|---|
| `src/Shutter.Core` | Schedule (reads and writes MacBricker's `schedule.conf`), rules and limits, AI client and prompts, smart block engine, tamper record, dormant subscription, pipe protocol. No Windows APIs, so it's unit tested anywhere |
| `src/Shutter.Service` | The Windows service (LocalSystem). Decides everything: schedule, smart block, launching the block screen and monitor into each session, policies, time zone lock, Safe Mode, hosts, tamper record |
| `src/Shutter.Blocker` | The block screen. Started by the service as SYSTEM in the user's session |
| `src/Shutter.Monitor` | Runs as the user: reads the front window and browser URL, shows the warning and notice panels |
| `src/Shutter.Setup` | The settings app: onboarding, Schedule, Smart block, Time off, Settings |
| `src/Shutter.UI` | Paper and Ember colours and the shared pill buttons and fields |
| `tests/Shutter.Core.Tests` | Unit tests |
| `installer/` | WiX MSI |
| `assets/`, `tools/make_icon.py` | The app icon and the script that draws it |
| `tools/install-dev.ps1` | Install the published `app` folder in a VM without the MSI |
| `docs/WEAK_POINTS.md` | Every MacBricker bug and bypass, and how this handles it |
| `docs/VM_TESTS.md` | What to check on Windows 11 |
| `docs/RENAME.md` | Where the product name is set, and the names that stay |
| `docs/SUBSCRIPTION.md` | The dormant subscription |

## Build
- **Anywhere (Mac, Linux):** `dotnet build` and `dotnet test` with the .NET 10 SDK. `dotnet publish src/<app> -r win-x64 --self-contained -o out/app` for each of the four apps makes a runnable Windows folder.
- **Windows:** `.\build.ps1` (or `-Variant release` to compile Bail out) builds, tests, publishes and makes `out\PCBricker-0.2.0-beta.msi` plus its SHA-256.
- **GitHub Actions:** `.github/workflows/windows.yml` does the same on every push.

Updates are only run if the MSI's SHA-256 matches the one in `macbricker.co.uk/version.json` (`"windows": {"version", "url", "sha256", "notes"}`), because the MSI isn't signed.
