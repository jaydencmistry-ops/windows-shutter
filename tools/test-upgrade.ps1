# Copyright (c) 2026 Jayden Mistry. All rights reserved.
# For a throwaway Windows machine (GitHub Actions), as administrator. Installs the old MSI, sets
# it up with a block that is on right now, installs the new MSI over the top the way a tester
# would, and checks there is one app, still blocking, with everything it knew.
param([Parameter(Mandatory)] [string]$OldMsi, [Parameter(Mandatory)] [string]$NewMsi, [string]$Ui = "/qn", [string]$Extra = "")
$ErrorActionPreference = 'Stop'
$data = "$env:ProgramData\WindowsShutter"
$reg = 'HKLM:\SOFTWARE\WindowsShutter'
$script:bad = 0
function Check($what, $ok, $detail = '') {
  "{0}  {1}  {2}" -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $what, $detail
  if (-not $ok) { $script:bad++ }
}
function Msi($verb, $file, $log, $ui = "/qn", $extra = "") {
  $p = Start-Process msiexec.exe -ArgumentList "$verb `"$file`" $ui /norestart /l*v `"$log`" $extra" -PassThru
  $t = [Diagnostics.Stopwatch]::StartNew(); $gap = 0.0; $seen = $null
  while (-not $p.HasExited -and $t.Elapsed.TotalMinutes -lt 1.5) {
    Start-Sleep -Milliseconds 250
    if (Get-Process Shutter.Blocker -ErrorAction SilentlyContinue) { $seen = $t.Elapsed.TotalSeconds }
    elseif ($null -ne $seen) { $gap = [Math]::Max($gap, $t.Elapsed.TotalSeconds - $seen) }
  }
  if (-not $p.HasExited) {
    "msiexec is still going: a window is waiting?"
    Get-Process | Where-Object MainWindowTitle | ForEach-Object { "  window: $($_.ProcessName) '$($_.MainWindowTitle)'" }
    Get-Content $log -Tail 12
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
    $root = [Windows.Automation.AutomationElement]::RootElement
    foreach ($w in $root.FindAll('Children', [Windows.Automation.Condition]::TrueCondition)) {
      if ($w.Current.Name -match 'PCBricker|Installer') { $w.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { "    [$($_.Current.ControlType.ProgrammaticName)] $($_.Current.Name)" } }
    }
    $script:exit = -1; return
  }
  "msiexec $verb exit $($p.ExitCode) after $([int]$t.Elapsed.TotalSeconds) s, longest time without a block screen $([Math]::Round($gap, 1)) s"
  $script:exit = $p.ExitCode
  if ($p.ExitCode -notin 0, 3010) { Get-Content $log | Select-String 'Error 1|return value 3|1921|SvcControl|StopServices' | Select-Object -First 25 }
}
function Apps { Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*' | Where-Object { $_.Publisher -eq 'Jayden Mistry' } }
function Running($name) { Get-Process $name -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Id) $($_.FileVersion)" } }

"== Old version"
Msi '/i' $OldMsi "$env:TEMP\old.log"
Check 'old version installs' ($script:exit -eq 0)
Start-Sleep 5
Check 'nothing blocks before Activate' (-not (Running Shutter.Blocker))
# What Activate writes. The block runs from an hour ago to three hours from now.
$now = Get-Date
"changes 07:00-08:00`n$($now.AddHours(-1).ToString('HH:mm'))-$($now.AddHours(3).ToString('HH:mm'))`ngoals A-level maths`nmode soft`n" | Set-Content "$data\schedule.conf" -NoNewline -Encoding utf8NoBOM
'test' | Set-Content "$data\variant" -NoNewline
'not a real key' | Set-Content "$data\apikey.dat" -NoNewline
Start-Sleep 15
"blocker: $(Running Shutter.Blocker)   monitor: $(Running Shutter.Monitor)"
Check 'the block is on' ([bool](Running Shutter.Blocker))
Check 'activated is remembered' ((Get-ItemProperty $reg -ErrorAction SilentlyContinue).Activated)
$before = @{}; foreach ($f in 'schedule.conf','variant','apikey.dat') { $before[$f] = (Get-FileHash "$data\$f").Hash }

"== New version over the top"
Msi '/i' $NewMsi "$env:TEMP\new.log" $Ui $Extra
Check 'new version installs' ($script:exit -in 0, 3010) "exit $($script:exit)"
Start-Sleep 12
Get-Content "$env:TEMP\new.log" | Select-String 'WixQuietExec: |in use|1603|FilesInUse' | Select-Object -First 20
$apps = @(Apps)
Check 'one app in Installed apps' ($apps.Count -eq 1) (($apps | ForEach-Object { "$($_.DisplayName) $($_.DisplayVersion)" }) -join ', ')
Check 'called PCBricker' ($apps.Count -and $apps[0].DisplayName -like 'PCBricker*')
$links = Get-ChildItem "$env:ProgramData\Microsoft\Windows\Start Menu\Programs" -Recurse -Filter *.lnk | Where-Object { $_.Name -match 'Shutter|PCBricker' }
Check 'one Start menu entry' (@($links).Count -eq 1) ($links.Name -join ', ')
$svc = Get-Service WindowsShutter
Check 'service running' ($svc.Status -eq 'Running') $svc.DisplayName
Check 'service renamed' ($svc.DisplayName -eq 'PCBricker')
foreach ($f in $before.Keys) { Check "$f kept" ((Test-Path "$data\$f") -and (Get-FileHash "$data\$f").Hash -eq $before[$f]) }
Check 'activated kept' ((Get-ItemProperty $reg).Activated)
$want = (Get-Item "$env:ProgramFiles\Windows Shutter\Shutter.Blocker.exe").VersionInfo.FileVersion
"installed files: $want"
Check 'the new block screen is on' ((Running Shutter.Blocker) -match [regex]::Escape($want)) "$(Running Shutter.Blocker)"
Check 'files are the new version' ($want -like '0.2.*') $want
"tamper record: $(Get-Content "$data\tamper.log" -ErrorAction SilentlyContinue | Select-Object -Last 5)"
"== The same MSI again"
Msi '/i' $NewMsi "$env:TEMP\again.log"
Check 'installs over itself' ($script:exit -in 0, 3010) "exit $($script:exit)"
Start-Sleep 8
Check 'still one app' (@(Apps).Count -eq 1)
Check 'still blocking' ([bool](Running Shutter.Blocker))
Msi '/fa' $NewMsi "$env:TEMP\repair.log"
Check 'repairs' ($script:exit -in 0, 3010) "exit $($script:exit)"
Start-Sleep 8
Check 'still blocking after a repair' ([bool](Running Shutter.Blocker))
"== Service log"
Get-Content "$data\service.log" -Tail 40
"$script:bad failed"
exit $script:bad
