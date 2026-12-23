# The name

PCBricker was called Windows Shutter until 0.1.5. The name people see is set once, as `AppName` in `Directory.Build.props`. From there it reaches the apps (`Brand.Name`), the installer, Installed apps, the Start menu, Task Manager, the installer's file name and the file properties.

## Changing it touches

| What | Where |
|---|---|
| Every name on screen | `AppName` |
| Icon letters | `tools/make_icon.py` |
| Trademark lines | `installer/Package.wxs`, README |
| Site | `windows.html`, `index.html`, `privacy.html`, `terms.html`, `version.json` in macbricker-site |

## Never changes, whatever the app is called

Existing installs are found by these, so changing one would lose a tester's schedule or leave two copies installed. Nobody sees them in normal use.

| Name | Why it stays |
|---|---|
| Installer upgrade code `D4D72DD0-...` | It's how a new version replaces an old one |
| Service `WindowsShutter` | The block screen restarts it by this name |
| `C:\ProgramData\WindowsShutter` | Schedule, saved key, bail, tamper record, logs |
| `HKLM\SOFTWARE\WindowsShutter` | "Activated", saved Windows settings to put back |
| `%LOCALAPPDATA%\WindowsShutter` | Theme and "onboarding seen" |
| Pipe and mutex names, key encryption salt | A running older part must still be recognised, and the saved key still decrypt |
| Folder `C:\Program Files\Windows Shutter` | Stable service path |
| Marker lines in the hosts file | An older version's lines must still be found and removed |
| `version.json` entry `windows`, page `windows.html` | 0.1.x checks and opens these |

The GitHub repository is still `windows-shutter`. It can be renamed at any time (GitHub redirects the old address).
