# Copyright (c) 2026 Jayden Mistry. All rights reserved.
# Windows only. Builds, tests, publishes the four apps into one folder and makes the MSI.
#   .\build.ps1                 test build (Bail included), beta
#   .\build.ps1 -Variant release
param([ValidateSet('test','release')] [string]$Variant = 'test')
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
dotnet test tests/Shutter.Core.Tests -c Release
if (Test-Path out) { Remove-Item out -Recurse -Force }
foreach ($p in 'Shutter.Service','Shutter.Blocker','Shutter.Monitor','Shutter.Setup') {
  # Same runtime and RID for all four, so they share one copy of .NET in out\app.
  dotnet publish "src/$p" -c Release -r win-x64 --self-contained true -p:ShutterVariant=$Variant -o out/app
}
dotnet build installer/WindowsShutter.Installer.wixproj -c Release -o out
Get-ChildItem out/*.msi | ForEach-Object {
  $h = (Get-FileHash $_ -Algorithm SHA256).Hash.ToLower()
  "$($_.Name)  sha256 $h" | Tee-Object -FilePath out/SHA256.txt -Append
}
