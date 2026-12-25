# Runs the real-window checks one at a time, only while nobody uses the computer. ASCII only.
# The running InputPilot is paused during a check, because two instances would both switch the IME.
param([Parameter(Mandatory)]$BuildRoot, [string[]]$Parts = @('taps','ui','features win32','features chrome','features terminal','features fast','features focus','terminal single','terminal panes','engine 1'), [int]$Minutes = 45, [int]$Tries = 4)
$ErrorActionPreference = 'Stop'
Add-Type 'using System;using System.Runtime.InteropServices;public static class Idle{[StructLayout(LayoutKind.Sequential)]struct L{public uint cb,t;}[DllImport("user32.dll")]static extern bool GetLastInputInfo(ref L l);public static long Ms(){var l=new L{cb=8};GetLastInputInfo(ref l);return unchecked((uint)Environment.TickCount-l.t);}}'
$probe = (Get-ChildItem "$BuildRoot\ImeProbe\bin" -Recurse -Filter ImeProbe.exe | Select-Object -First 1).FullName
$app = if ($Parts -contains 'ui') { (Get-ChildItem "$BuildRoot\InputPilot\bin" -Recurse -Filter InputPilot.exe | Select-Object -First 1).FullName }
$release = Join-Path (& dotnet msbuild "$PSScriptRoot\..\src\InputPilot\InputPilot.csproj" -nologo -p:Configuration=Release -getProperty:TargetDir).Trim() 'InputPilot.exe'
$installed = Join-Path $env:LOCALAPPDATA 'Programs\InputPilot\InputPilot.exe'
$admin = Test-Path "$env:ProgramFiles\InputPilot\users\$([Security.Principal.WindowsIdentity]::GetCurrent().User.Value)"
$out = Join-Path $BuildRoot 'ui-test'; New-Item -ItemType Directory -Force $out | Out-Null
$until = (Get-Date).AddMinutes($Minutes); $failed = @()
foreach ($part in $Parts) {
  $done = $false
  for ($try = 1; $try -le $Tries -and -not $done; $try++) {
    while ([Idle]::Ms() -lt 15000 -and (Get-Date) -lt $until) { Start-Sleep 1 }
    if ((Get-Date) -ge $until) { break }
    $running = @(Get-Process InputPilot -ErrorAction SilentlyContinue)
    if ($running -and $admin) {   # administrator mode: it cannot be stopped from here, but it exits when asked
      $exit = [Threading.EventWaitHandle]::OpenExisting('InputPilot.Exit'); [void]$exit.Set(); $exit.Dispose()
      $running | Wait-Process -Timeout 10
      $running = @(); $paused = @($installed)
    } else { $paused = @() }
    if ($running | Where-Object Path -notin $release, $installed) { throw 'Another InputPilot build is running. Leaving it untouched.' }
    $paused += @($running | ForEach-Object { $_.Path; Stop-Process -Id $_.Id })
    try {
      if ($part -eq 'ui') { $text = & pwsh -NoProfile -File "$PSScriptRoot\ui-check.ps1" -Exe $app -Out $out -Probe $probe 2>&1 | Out-String }
      else { $words = @(if ($part -eq 'taps') { 'features','taps' } else { $part -split ' ' }); $text = & $probe @words 2>&1 | Out-String }
      $done = $LASTEXITCODE -eq 0
    } finally { foreach ($path in $paused) { explorer.exe $path } }
    "=== $part, try ${try}: $(if ($done) { 'PASS' } else { 'not passed' }) $(Get-Date -Format HH:mm:ss)"
    if (-not $done) { $text.Trim() }
    else { ($text -split "`n" | Where-Object { $_ -match 'passed|memory|badge at|wrong:|missed:|narrow|second window' }) -join "`n" }
  }
  if (-not $done) { $failed += $part }
}
if ($failed) { "NOT PASSED: $($failed -join ', ')"; exit 1 }
'ALL PASS'
