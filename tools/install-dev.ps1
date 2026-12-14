# Copyright (c) 2026 Jayden Mistry. All rights reserved.
# For testing in the Windows 11 VM without the MSI. Run from an ADMIN PowerShell, in the folder
# that holds the unzipped "app" folder:
#   Set-ExecutionPolicy -Scope Process Bypass; .\install-dev.ps1
#   .\install-dev.ps1 -Remove        (stops and removes it again; restores Windows first)
param([switch]$Remove)
$ErrorActionPreference = 'Stop'
$dest = Join-Path $env:ProgramFiles 'Windows Shutter'
$svc = 'WindowsShutter'
if ($Remove) {
  # The service refuses a normal stop. -Remove goes through Setup's authorised uninstall when the
  # change window is open; otherwise use Bail first (test builds).
  & "$dest\Shutter.Setup.exe"
  Write-Host 'Use Settings > Uninstall in Setup. A dev install has no MSI, so after it finishes run:'
  Write-Host "  sc.exe delete $svc; Remove-Item '$dest' -Recurse -Force"
  exit
}
$src = Join-Path $PSScriptRoot 'app'
if (-not (Test-Path "$src\Shutter.Service.exe")) { throw "Put the 'app' folder next to this script." }
# Downloaded zips carry the mark of the web; clear it so SmartScreen doesn't stop each exe.
Get-ChildItem $src -Recurse | Unblock-File
New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item "$src\*" $dest -Recurse -Force
if (-not (Get-Service $svc -ErrorAction SilentlyContinue)) {
  sc.exe create $svc binPath= "`"$dest\Shutter.Service.exe`"" start= auto obj= LocalSystem DisplayName= "Windows Shutter" | Out-Null
  sc.exe description $svc "Windows Shutter (Beta): sleep block and smart block." | Out-Null
  sc.exe failure $svc reset= 86400 actions= restart/1000/restart/1000/restart/1000 | Out-Null
}
Start-Service $svc
Write-Host 'Installed. Opening Setup.'
Start-Process "$dest\Shutter.Setup.exe"
