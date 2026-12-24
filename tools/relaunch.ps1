# Build Release, install it and start it in place of the running instance. ASCII only.
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\src\InputPilot\InputPilot.csproj'
$built = (& dotnet msbuild $project -nologo -p:Configuration=Release -getProperty:TargetDir).Trim().TrimEnd('\')
$folder = Join-Path $env:LOCALAPPDATA 'Programs\InputPilot'
$exe = Join-Path $folder 'InputPilot.exe'
$old = Join-Path $built 'InputPilot.exe'   # where it ran before it had an installed folder
$running = Get-Process InputPilot -ErrorAction SilentlyContinue | Where-Object Path -in $exe, $old
if ($running | Where-Object Path -eq $old) { $running | Stop-Process -Force; $running | Wait-Process -Timeout 5; $running = $null }
dotnet build $project -c Release -v q --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed; the installed version was not changed.' }
if ($running) { $running | Stop-Process -Force; $running | Wait-Process -Timeout 5 }
robocopy $built $folder /MIR /R:10 /W:1 /NJH /NJS /NDL /NFL /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Copying to $folder failed ($LASTEXITCODE)." }
explorer.exe $exe   # started by the shell, so it does not depend on this console
Start-Sleep 3
$new = Get-Process InputPilot -ErrorAction SilentlyContinue | Where-Object Path -eq $exe
if (-not $new) { throw 'InputPilot did not start.' }
"Running: PID $($new.Id), built $((Get-Item (Join-Path $folder 'InputPilot.dll')).LastWriteTime)"
exit 0
