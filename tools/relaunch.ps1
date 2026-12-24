# Build Release, then replace the running instance. ASCII only.
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\src\InputPilot\InputPilot.csproj'
$exe = Join-Path (& dotnet msbuild $project -nologo -p:Configuration=Release -getProperty:TargetDir).Trim() 'InputPilot.exe'
$running = Get-Process InputPilot -ErrorAction SilentlyContinue | Where-Object Path -eq $exe
if ($running) { $running | Stop-Process -Force; $running | Wait-Process -Timeout 5 }
dotnet build $project -c Release -v q --nologo
if ($LASTEXITCODE -ne 0) { if ($running) { explorer.exe $exe }; throw 'Build failed; the previous build was started again if it still exists.' }
explorer.exe $exe   # started by the shell, so it does not depend on this console
Start-Sleep 3
$new = Get-Process InputPilot -ErrorAction SilentlyContinue | Where-Object Path -eq $exe
if (-not $new) { throw 'InputPilot did not start.' }
"Running: PID $($new.Id), built $((Get-Item (Join-Path (Split-Path $exe) 'InputPilot.dll')).LastWriteTime)"
