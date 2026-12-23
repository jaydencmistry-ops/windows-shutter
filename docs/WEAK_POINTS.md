# Weak points checklist

Every bug, confusion and bypass that MacBricker had to fix, and how PCBricker handles it from the first build. Each item says where it lives in the code and how it's tested. **Unit** = `tests/Shutter.Core.Tests` (runs anywhere, 63 passing on 14 Dec 2026). **VM** = a step in [VM_TESTS.md](VM_TESTS.md), because it needs real Windows.

Copyright (c) 2026 Jayden Mistry. All rights reserved.

## Bugs and confusions MacBricker had

| # | On the Mac | On Windows | Code | Test |
|---|---|---|---|---|
| W1 | Bail pause had to survive a reinstall (bail-unlock file) | Bail lives in `ProgramData\WindowsShutter\bail.json`, written only by the service. The MSI never touches ProgramData, so an upgrade or forced reinstall keeps it. Only an authorised uninstall clears it | `Store.cs` Paths, `Supervisor` SetBail, `installer/Package.wxs` | Unit `W1_StateLivesOutsideTheInstallFolder`, VM 5.3 |
| W2 | Settings locked until the change window (05:00) unless Bail | The service refuses Save, Uninstall, saved-list edits and timeline free time outside the window unless the caller is exempt or bailed. Setup only displays the lock; it can't skip it. A plain re-save that changes nothing is allowed (as install.sh) | `Rules.CanChange`, `Handlers` Save/Uninstall/SetCategory/PlaceFree | Unit (ScheduleTests change window and bail), VM 3.1-3.3 |
| W3 | "No popup on Reddit" was the strike rule, not a crash | It takes **2** unproductive checks in 10 minutes (MacBricker changed 3 to 2 in 2.15), or 1 on a time sink (Reddit, YouTube, X, TikTok, Instagram). Every strike is logged as `[strike 1 of 2 in 10 min, no warning yet]` | `SmartEngine.Record` | Unit `TwoStrikesWarn`, `TimeSinkWarnsOnFirstStrike` |
| W4 | Nothing logged while paused, or for always-fine apps, which looked broken | The log says every time watching starts or stops and why (outside smart hours, hard block or cooldown, free time until, bail until). Always-fine apps log one line per app per day, still with no API call | `Supervisor.LogWatchChange`, `SmartEngine.CheckAsync` | Unit `AlwaysFineCostsNothingAndLogsOnceADay`, VM 4.6 |
| W5 | Smart state reset with no trace | A missing or unreadable smart-state.json is logged as `STATE RESET` | `SmartEngine` constructor | Unit (state reset logged) |
| W6 | Permissions broke on every rebuild until a stable signing identity | Nothing depends on a signature: the service name, pipe name, ProgramData path, MSI UpgradeCode and registry keys are fixed strings with no version in them. The pipe identifies callers by Windows token and by the process IDs the service launched itself | `Protocol.Pipe`, `Machine.ServiceName`, `Handlers.UpgradeCode` | Unit `W6_StableNames`, VM 1.4 (upgrade keeps everything) |
| W7 | Smart state was in a folder the user owned, so editing it got round smart block | All state is per user under ProgramData, written only by SYSTEM. The user can read their own folder, not write it. An edit to schedule.conf outside the service is recorded | `Machine.SecureUserDir`, `Supervisor.WriteConfig` | VM 4.7 |
| W12 | Subscription 402 (lapsed) and 429 (daily cap) | Both fall back to the saved list plus time sinks, with a notice once a day. Cancelling never unlocks anything | `AiClient`, `SmartEngine` | Unit `SubscriptionErrors`, Lapsed/Capped tests |
| W13 | Fails closed | Broken config = 23:00-07:00. If the block screen can't reach the service it keeps blocking on its own reading of the schedule and tries to restart the service. Out of the schedule with no service, it holds for a minute before letting go | `Schedule.Load`, `Shutter.Blocker` Fallback | Unit `W13_MissingConfigFailsClosed`, VM 2.6 |
| W14 | Claude blocked by hosts file or firewall | "Internet works but the AI host doesn't" counts as unproductive and is logged as `TAMPER?`. Covers the subscription proxy host too | `SmartEngine`, `AiClient.InternetWorksAsync` | Unit (tamper on a blocked API), VM 4.8 |

## Bypass routes

| # | Route | What happens | Code | Test |
|---|---|---|---|---|
| W8 | Kill the block screen or monitor (Task Manager, taskkill, a loop) | The block screen runs as SYSTEM, so a Standard user can't end it. An admin can: it's back within a second, recorded, and 3 kills in a minute signs the session out. Task Manager is also disabled by policy during a block (unless W27 is switched off) | `Guard.NoteDeath`, `Supervisor.Keep` | Unit `W8_*`, VM 2.2-2.4 |
| W8b | Stop or disable the service | `CanStop = false`; a Standard user can't touch services. An admin who forces it is recorded at next start ("running" marker); Windows restarts it on failure | `Program.cs`, `Package.wxs` ServiceConfig | VM 2.5 |
| W9 | Change the clock | Changing the time needs admin. A jump of over 2 minutes is recorded | `Guard.ClockJump` | Unit `W9_ClockJumpsAreSpotted`, VM 3.4 |
| W9b | Change the time zone | Standard users lose the time zone right (SeTimeZonePrivilege removed from Users) and automatic time zone is off. Any change is recorded. A pinned zone ignores the PC entirely | `Machine.LockTimeZone`, `Supervisor.EveryMinute` | Unit `W9_PinnedZoneIgnoresThePc`, VM 3.5 |
| W10 | Freeze the monitor (the Mac's `kill -STOP`) | A monitor that hasn't asked for its tick in 20 s during smart hours is killed, recorded and restarted, and counts towards the 3-kills sign-out | `Guard.Stalled`, `Supervisor` | Unit `W10_FrozenMonitorIsCaught`, VM 4.5 |
| W11 | Use a second browser | Only Chrome, Edge and Opera are read. Any other browser, including a renamed portable copy (found by its engine DLLs), counts as off task during smart hours, with no API call | `Browsers`, `ActivityReader.LoadsBrowserEngine` | Unit `UnsupportedBrowserCountsAsUnproductive`, VM 4.3 |
| W11b | Browser DNS-over-HTTPS skipping the hosts file (social lock) | DoH is turned off by policy in Chrome and Edge; the monitor also sends a social site's tab to a blank page | `Machine.ApplyBrowserPolicies`, `MonitorApp.SocialLock` | VM 4.4 |
| W15 | Reinstall to reset | Bail, state and the tamper record stay in ProgramData; the tamper record is hash-chained with its anchor in HKLM, so deleting or editing it is spotted | `TamperLog`, `Machine` anchor | Unit (tamper chain/edit/delete/rewind), VM 5.2 |
| W16 | Safe Mode | The service is registered to start in Safe Mode and Safe Mode with Networking | `Machine.RegisterSafeBoot` | VM 2.7 |
| W17 | Switch user, lock, Win+L, Alt+Tab, Win key | Fast user switching hidden and lock disabled during a block; Win, Alt+Tab, Alt+Esc, Ctrl+Esc, Alt+F4, Ctrl+Shift+Esc swallowed. Every other account is blocked too unless exempt | `KeyboardHook`, `Machine.SetBlockPolicies` | VM 2.1 |
| W18 | Another window pushing in front | Re-covered and brought to front every second | `BlockScreen.Tick` | VM 2.1 |

## Smart block changes asked for on 14 Dec 2026 (also made in MacBricker)

| # | Change | PCBricker | Test |
|---|---|---|---|
| W21 | **Final check at 0:00.** The lock used to start the moment the countdown ended, so someone who went back to work after the last check (up to 80 s earlier) still got locked. Now one last look decides: back on task pauses the warning as usual; off task, unsure, nothing in front, an error, or no answer within 12 s locks as before. The final check adds no strike and can't start a social lock. Explanations are refused while it runs; "no real effort" still locks with no final check | `SmartEngine.Tick` (final check), `CheckAsync`, `Limits.FinalCheckTimeout` | Unit `WarningRunsOutToCooldown`, `W21_*`, `TrollingLocksNow`; VM 4.11-4.13 |
| W22 | **6 explanations a day** (was 4) | `Limits.AppealsPerDay`; the panel reads "N of 6 explanations left today" | Unit `W22_SixExplanationsADay`; VM 4.14 |
| W23 | **Approved explanation means a fresh 5:00.** Already true on both platforms (strikes and paused time are wiped on approval); now tested and commented so it stays that way | `SmartEngine.AppealAsync` | Unit `W23_ApprovedAppealMeansAFreshFiveMinutes`; VM 4.15 |
| W24 | **An approved sleep veto keeps smart block on.** The vetoed hours count as smart hours, with the same strikes, warning and cooldown. Supervised lifts (block-screen appeals) keep their own stricter watch. The veto is in the SYSTEM-owned vetoes file, so it survives restarts and reinstalls like before; bail still pauses smart block | `Schedule.VetoedSleep`, `Schedule.SmartHours`, `Supervisor.Tick` | Unit `W24_VetoedSleepCountsAsSmartHours`; VM 4.16-4.17 |
| W25 | **Bail shortcut missed** (beta tester, 18 Dec 2026: Ctrl+Alt+Del worked, Ctrl+Alt+Win+B didn't). The keyboard hook now runs on its own thread, so the block screen's UI work can't make Windows silently drop it, and it re-installs itself every 15 s. Ctrl and Alt are tracked from the hook's own key events as well as Windows' key state. Every press shows "Bailing…" on the cover and, if refused, why (e.g. Testing mode off). Test installs also get a clickable Bail on the block screen for keyboards with a Win lock. The service logs each bail and refusal with how it was asked (shortcut, button, Setup) | `KeyboardHook`, `BlockScreen.Bail`, `CoverWindow.BailNote`, `Handlers` Ops.Bail | VM 2.9-2.12 |
| W26 | **No warning before the sleep block** (Windows only, asked 20 Dec 2026). 5 minutes before a sleep block a topmost panel (top centre) counts down with **Shut down now** (a normal `shutdown /s /t 0`, so apps can ask to save) and Dismiss, plus a Windows toast. Once per block; starting the app or waking the PC inside the 5 minutes shows the time actually left; nothing if the block is already on, the night is vetoed or a bail runs past the start. Worked out from the schedule every second, so schedule, clock and time zone changes apply at once. Dismissing never delays the block. Logged once per block | `Schedule.PreSleep`, `Handlers` MonitorTick, `PreSleepPanel`, `Toast` | Unit `W26_*`; VM 2.13-2.18 |
| W27 | **Task Manager blocking is a setting** (asked 22 Dec 2026). Settings > Protection > More options > Block Task Manager, on by default. Off: the policy isn't set, Ctrl+Shift+Esc goes through, and Task Manager (matched by its full System32 path) sits just above the block screen; everything else stays covered, and Lock and Switch user stay blocked. A Standard user still can't end the SYSTEM block screen; an administrator can, with the same relaunch, record and sign-out as W8. Changing it follows the settings lock | `Config.BlockTaskManager`, `Machine.SetBlockPolicies`, `KeyboardHook`, `BlockScreen.ArrangeWithTaskManager` | Unit `W27_*`; VM 2.19-2.21 |
| W28 | **A fresh install blocked before setup** (tester, 22 Dec 2026). With no schedule yet, the service used the fail-closed 23:00-07:00 fallback from W13, so installing at night locked the screen at once, with no bail because Testing mode is only saved by Activate. Now nothing is blocked until the first Activate, remembered in an admin-only HKLM value: deleting the schedule after that still blocks 23:00-07:00 | `Schedule.LoadEnforced`, `Machine.Activated`, `Supervisor.LoadConfig` | Unit `W28_*`; VM 1.6-1.8 |
| W29 | No version could be installed over another: the service refuses to stop, so Windows Installer gave up with error 1921 (0.1.0 to 0.1.5). Found by CI on 23 Dec 2026 | The new MSI ends the old version itself before replacing it (`StopOld` in Package.wxs), and puts it back if the install fails. Opening an MSI that's already installed doesn't touch it, or it would switch the block off | CI `tools/test-upgrade.ps1`: silent and double-click installs over 0.1.5 during a block, the same MSI twice, a repair. VM 1.9 to 1.11 |

## Holes we can't close (said on the website)

- **Ctrl+Alt+Del** can't be blocked by any app. During a block, Task Manager, Lock and Switch user are taken off its menu by policy; Sign out stays.
- **An administrator can undo anything** (strict mode exists for that reason). Soft mode records it instead.
- **Reinstalling Windows, WinRE, booting another OS.**
- **Faking the monitor's reports**: the monitor runs as the user, so a determined user could inject into it. It can't end a hard block; it could only fool smart block.
- **Smart App Control** has to be off to run an unsigned app at all, until it's code signed.

## MacBricker TODO items, built here first

These are done in PCBricker and still open for the Mac in `TODO.md`.

| # | TODO item | PCBricker | Test |
|---|---|---|---|
| T1 | Sleep block veto on Sonnet 5.6 (high, 4,096 max tokens since 21 Dec 2026), keep fallbacks; any stop but end_turn (refusal, max_tokens, schema_enforcement_failed) is a bad reply, never an approval | `Prompts.RequestVetoAsync` | VM 6.2 (needs OK for live calls) |
| T2 | Explanation judging on Haiku (high) | `Prompts.JudgeAppealAsync` | Unit `T2_AppealsGoToHaikuAtHighEffort`, VM 6.1 |
| T3 | No model names in user-facing text | Setup, panels and block screen say "AI"; key help and billing still name the provider | VM 7.1 (read every screen) |
| T4 | Website says either key works | Windows page, local only | Review before publishing |
| T5 | Privacy policy covers both providers | `privacy.html`, local only | Review before publishing |
| T6 | GPT model per feature | `Models.OpenAIByPurpose`: check, free time, explanations on gpt-6-luna; veto on gpt-6.2-sol. IDs not rechecked live | Unit `T6_OpenAIModelsArePickedPerJob` |
| T7 | Subscription: token stored securely, proxy covered by tamper check, lapsed falls back | DPAPI machine-scope file only SYSTEM can read; dormant until `subscription.json` enables it | Unit, VM 6.3 |

Media improvement, accounts, age check and Stripe setup don't apply to the Windows code.

## New look, from the tester's feedback and MacBricker 3.0/3.1 (0.2.0)

| # | What | Where | Test |
|---|---|---|---|
| U1 | Right-click menu and drop-downs were plain Windows ones, and the menu offered "Add sleep" on a sleep block | `Styles.cs` (one style for menus, drop-downs and tooltips), `WeekTimeline.MenuFor` | Pictures in CI, VM 8.1, 8.2 |
| U2 | Warnings ignored the app's theme | `Theme.Current` | Pictures in CI, VM 8.3 |
| U3 | Nothing showed how the schedule works | `ScheduleFilm.cs`: drawn by the app, so it needs no video player | Pictures and a full play in CI, VM 1.12 |
| U4 | "Strict" and "Soft" meant nothing to a tester | "Who has the administrator password?": Someone else, or Me. Saved as before (`mode soft`), and it does what it did | VM 8.4 |
| U5 | Smart block is for adults only | `Model.ConfirmAge` | Pictures in CI, VM 4.18 |
