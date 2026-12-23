# Windows 11 VM test checklist

Run on a Windows 11 VM (UTM on the Mac, Windows 11 ARM is fine: the app is x64 and runs under emulation) and once on a real PC before anyone else gets it. Numbers match [WEAK_POINTS.md](WEAK_POINTS.md). Tick each and note anything odd.

Copyright (c) 2026 Jayden Mistry. All rights reserved.

**Set up the VM:** two accounts: a Standard user (the "student") and an administrator (the "parent"). Turn off Smart App Control (Windows Security > App & browser control > Smart App Control > Off; this can't be turned back on without resetting Windows, which is why it's a VM). Install Chrome, Edge (built in), Opera and Firefox.

## 1. Install
- [ ] 1.1 `build.ps1` builds, all tests pass, the MSI appears (or use `tools/install-dev.ps1` with the `app` folder).
- [ ] 1.2 Download page steps work as written: SmartScreen "More info > Run anyway", UAC asks for the admin password from the Standard account.
- [ ] 1.3 Setup opens on onboarding. "BETA" badge in the header, "beta" in the footer version, "PCBricker (Beta)" in Start and in Installed apps.
- [ ] 1.4 Install the same MSI again with a bumped version: schedule, bail, tamper record and API key all survive (W6).
- [ ] 1.5 Activate with a sleep block starting in 5 minutes; the "A block is on right now" dialog appears when it should.
- [ ] 1.6 Set the PC's clock to 23:30 and install fresh: no block screen while you go through setup, and none after 5 minutes. Then Activate with the default block: the "A block is on right now" dialog comes first, and Ctrl+Alt+Win+B bails (W28).
- [ ] 1.7 On an activated install, as admin delete `C:\ProgramData\WindowsShutter\schedule.conf` at 23:30: it still blocks (W28, W13).
- [ ] 1.8 Install 0.1.4 fresh and don't activate, then install 0.1.5 over it at 23:30: the block goes. Uninstall from Setup and install again at 23:30: no block before Activate (W28).
- [ ] 1.9 With 0.1.5 activated and used (schedule, API key, a bail running), double-click the 0.2.0 MSI: no question about files in use, Setup opens as PCBricker, one entry in Installed apps and in Start. Schedule, key, bail and record are all there and nothing says it was tampered with (W29). CI does this on Windows Server for every push, with a block running (`tools/test-upgrade.ps1`).
- [ ] 1.10 Same as 1.9 but with **Download** in Setup's update notice (needs the new version live on the site).
- [ ] 1.11 Double-click the MSI that's already installed, during a block: nothing changes and the block stays (W29).
- [ ] 1.12 Onboarding: "Draw your week" plays by itself, Pause and Replay work, and "Watch how" on Schedule shows it again. With Settings > Accessibility > Visual effects > Animation effects off, it's a still picture until you press Play (U3).

## 2. Block screen (as the Standard user)
- [ ] 2.1 Covers every display, including after plugging a second one in mid-block; Win, Alt+Tab, Alt+Esc, Ctrl+Esc, Alt+F4, Ctrl+Shift+Esc do nothing; a notification or another app can't stay on top; text is sharp at 125% and 150% scaling (W17, W18).
- [ ] 2.2 Ctrl+Alt+Del: Task Manager, Lock and Switch user are missing; Sign out works and the block is back after signing in.
- [ ] 2.3 As admin, end Shutter.Blocker.exe in Task Manager: back within a second, tamper record says so (W8).
- [ ] 2.4 As admin, kill it 3 times in a minute (`taskkill /f /im Shutter.Blocker.exe` in a loop): the session signs out (W8).
- [ ] 2.5 As admin, `sc stop WindowsShutter`: refused. Kill the service process: Windows restarts it, tamper record shows an unclean stop (W8b). As Standard: `sc config WindowsShutter start= disabled` is refused.
- [ ] 2.6 With the service killed and not yet restarted, the block screen stays up (W13).
- [ ] 2.7 Reboot into Safe Mode and Safe Mode with Networking during a block: blocked (W16).
- [ ] 2.8 Appeal from the block screen: the box takes typing, the reply shows, the block lifts if approved.
- [ ] 2.9 Test build: Ctrl+Alt+Win+B bails, the note on the block screen says "Testing mode is on". Try it with the keys pressed in different orders (Win first, Ctrl first) and with left and right Ctrl/Alt. The log says `bail (shortcut)` (W25).
- [ ] 2.10 Leave the block screen up for 2 minutes while typing in the Appeal box, then Ctrl+Alt+Win+B: still bails, and Win still opens nothing before that (hook not dropped) (W25).
- [ ] 2.11 Click Bail under the note at the top left: bails, and the log says `bail (button)`. With Testing mode off: no Bail link, no hint, and the shortcut does nothing (W25).
- [ ] 2.13 Set a sleep block to start in 7 minutes. At 5:00 to go a panel appears top centre ("Sleep block soon", countdown) without taking focus from what you're typing, plus a Windows notification. The smart log says `sleep block starts at HH:MM: 05:00 warning shown` once (W26).
- [ ] 2.14 Dismiss it: it doesn't come back for that block, and the block still starts exactly on time.
- [ ] 2.15 Open Notepad with unsaved text, press **Shut down now**: Windows asks to save, then shuts down normally. After switching back on during the block, the block screen is there and no warning shows.
- [ ] 2.16 Sign in (or restart PCBricker's monitor) with 2 minutes to go: the panel shows about 2:00, not 5:00.
- [ ] 2.17 Sleep the PC at 4 minutes to go, wake it after the start: block screen, no warning. Wake it before the start: the panel shows the real time left.
- [ ] 2.18 With the panel up, move the block 30 minutes later in Setup (inside the change window) and Save: the panel disappears within a second and comes back 5 minutes before the new time. A vetoed night and a bail running past the start show no warning. An exempt account never sees it.
- [ ] 2.12 Ctrl+Alt+Del during a block: Task Manager, Lock and Switch user are missing; Cancel brings the block screen straight back on top. Sign out, sign back in: the block is back within seconds.
- [ ] 2.19 Settings > Protection > More options > Block Task Manager off, Save, start a block. Ctrl+Shift+Esc and Ctrl+Alt+Del > Task Manager both open it on top of the block screen without flicker, and you can click and type in it. Lock and Switch user are still missing (W27).
- [ ] 2.20 With it open: "Run new task" > Notepad opens behind the block screen, not over it. Close or minimise Task Manager: the block screen takes the keyboard back. As a Standard user, ending Shutter.Blocker.exe says Access denied. When the block ends, Task Manager stops staying on top (W27).
- [ ] 2.21 Switch it back on, Save, start a block: Ctrl+Shift+Esc does nothing and it's gone from Ctrl+Alt+Del. No "policy removed" tamper entry after either switch. While settings are locked the switch is greyed out (W27).

## 3. Settings lock, clock, time zone
- [ ] 3.1 Outside the change window, Save is disabled and the Locked banner shows; forcing a save via the pipe is refused (W2).
- [ ] 3.2 Bail opens settings for 30 minutes; Cancel bail locks them again.
- [ ] 3.3 The exempt account can always save.
- [ ] 3.4 As admin, move the clock forward an hour: recorded (W9). As Standard: can't.
- [ ] 3.5 As Standard, Settings > Time & language > Time zone is greyed out or refused; "Set time zone automatically" stays off. As admin, change it: recorded; with a pinned zone, blocks don't move (W9b).

## 4. Smart block (needs an API key: about $0.01 for this section; ask Jayden first)
- [ ] 4.1 Chrome, Edge and Opera URLs are read (check the log). Try a new tab, a PDF, an incognito window.
- [ ] 4.2 Two unproductive checks in 10 minutes give the warning panel; the log shows `strike 1 of 2`. One Reddit visit warns straight away (W3).
- [ ] 4.3 Firefox, and a renamed portable Chrome copy, count as off task with no API call (W11).
- [ ] 4.4 Social lock: Instagram in Chrome goes blank; with DoH on in Chrome settings it's still blocked (policy) (W11b).
- [ ] 4.5 Suspend Shutter.Monitor.exe (Resource Monitor > Suspend process, as admin): killed and restarted within about 20 s, recorded (W10).
- [ ] 4.6 The log says "watching" / "outside smart hours" / "free time until" / "bail until" at each change, and "not checked, always fine" once for VS Code (W4).
- [ ] 4.7 As Standard, try to edit or delete files in `C:\ProgramData\WindowsShutter`: refused (W7).
- [ ] 4.8 Add `127.0.0.1 api.anthropic.com` to hosts as admin: checks count as unproductive, log says `TAMPER?` (W14).
- [ ] 4.9 Warning panel: Dismiss shrinks it to "Locks in 4:32", Open brings it back, Explain works, a UWP app (Netflix, Xbox) is named correctly.
- [ ] 4.10 Cooldown lock after the warning runs out.
- [ ] 4.11 Let a warning run to 0:00 while still on Reddit: the panel says "Checking what's on screen", the log shows `FINAL CHECK` then `final check: not back on task`, and the cooldown starts (W21).
- [ ] 4.12 Let a warning run down, and in the last 30 s switch to VS Code or a work page: at 0:00 the log shows `FINAL CHECK PRODUCTIVE`, the panel goes and no lock starts. Go back to Reddit: the warning comes back with at least 30 s (W21).
- [ ] 4.13 Turn the network off at 0:10 left, on Reddit: at 0:00 it locks (an error never lets you off) (W21).
- [ ] 4.14 The panel says "6 of 6 explanations left today"; after one, "5 of 6" (W22).
- [ ] 4.15 Get a warning, wait 2 minutes, have an explanation approved. When the exception ends, go off task again: the new warning starts at 5:00, not 3:00 (W23).
- [ ] 4.16 Book a veto for tonight's sleep block (live call). During the vetoed hours the log says `smart block watching: sleep block vetoed`, and Reddit gets a warning and a cooldown as in smart hours (W24).
- [ ] 4.17 During those vetoed hours: restart the PC, and reinstall the MSI over the top: smart block is still watching. Bail: smart block pauses for 30 min and the log says `bail until` (W24).
- [ ] 4.18 Smart block tab without "I'm 18 or over" ticked: the key box is off, and Save says to confirm your age. Tick it and it saves. On an install that already had a key, smart block keeps running until the next save (U5).

## 5. Reinstall and uninstall
- [ ] 5.1 Uninstall from Setup inside the change window: Windows is put back (Task Manager, time zone right, hosts, browser policies), the app and ProgramData are gone.
- [ ] 5.2 As admin, uninstall from Installed apps outside Setup: refused because the service won't stop; if forced, the reinstall shows it in the tamper record (W15).
- [ ] 5.3 Bail, then reinstall over the top: the bail is still running (W1).

## 6. AI changes from the MacBricker TODO (live calls: ask Jayden first, about $0.02 total)
- [ ] 6.1 Explanations: "idk" locks straight away; "physics homework" on a PDF is approved (Haiku, high effort) (T2).
- [ ] 6.2 Veto request for an overnight competition is approved; "gaming with friends" is refused (Sonnet 5.6, high). The smart log or cost report shows claude-sonnet-5-6, or claude-sonnet-5-5 if the server fell back. Repeat once with a subscription key: needs the updated subscription server live, or the veto fails as "unavailable" (T1).
- [ ] 6.3 Subscription stays dormant: no Subscribe card unless `subscription.json` has `"enabled": true`.
- [ ] 6.4 Same three with an OpenAI key (gpt-6-luna / gpt-6.2-sol) (T6).

## 7. Looks
- [ ] 7.0 The WS icon shows on the Start menu entry, taskbar, title bar, Alt+Tab, Task Manager, Settings > Apps > Installed apps, and the 5-minute warning's notification. Check light and dark taskbars. If an update still shows the old blank icon, sign out and in (Windows caches icons).
- [ ] 7.1 Every screen reads "AI", not Claude/Opus/Sonnet/Haiku, except key help and billing messages (T3).
- [ ] 7.2 Paper (light) and Ember (dark) follow Windows' setting; Settings > Appearance overrides it.
- [ ] 7.3 Timeline: drag a colour on, drag a bar, its ends, to another day, Delete, Ctrl+Z, Ctrl+Y, right-click menu, typed times.

## 8. New look (0.2.0)
CI takes pictures of every screen at 100% on Windows Server. These need a real display.
- [ ] 8.1 Right-click a sleep block, smart hours, free time and an empty spot, near each edge of the display and on a second display: the menu matches the app, stays on screen and only offers what makes sense. Shift+F10, arrows, Enter and Esc work (U1).
- [ ] 8.2 Every drop-down at 125%, 150% and 200% scaling: opens under its box, long names fit, the time zone list scrolls with the wheel and keys (U1).
- [ ] 8.3 Light, Dark and System: Setup, menus, tooltips and warnings all follow (U2).
- [ ] 8.4 Someone who hasn't seen it before answers "Who has the administrator password?" and can say what each choice does (U4).
