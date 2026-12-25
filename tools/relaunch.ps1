# Build Release, install it and start it in place of the running instance. ASCII only.
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\src\InputPilot\InputPilot.csproj'
$built = (& dotnet msbuild $project -nologo -p:Configuration=Release -getProperty:TargetDir).Trim().TrimEnd('\')
$folder = Join-Path $env:LOCALAPPDATA 'Programs\InputPilot'
$exe = Join-Path $folder 'InputPilot.exe'
$old = Join-Path $built 'InputPilot.exe'   # where it ran before it had an installed folder
$running = Get-Process InputPilot -ErrorAction SilentlyContinue | Where-Object Path -in $exe, $old
if ($running | Where-Object Path -eq $old) { $running | Stop-Process -Force; $running | Wait-Process -Timeout 5; $running = $null }
# In administrator mode an elevated copy runs from Program Files. It cannot be stopped from here, but it exits when asked.
$admin = Test-Path "$env:ProgramFiles\InputPilot\users\$([Security.Principal.WindowsIdentity]::GetCurrent().User.Value)"
if ($admin) { $running = $null }
dotnet build $project -c Release -v q --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed; the installed version was not changed.' }
if ($running) { $running | Stop-Process -Force; $running | Wait-Process -Timeout 5 }
robocopy $built $folder /MIR /R:10 /W:1 /NJH /NJS /NDL /NFL /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Copying to $folder failed ($LASTEXITCODE)." }
if ($admin) {
  $exit = $null
  if ([Threading.EventWaitHandle]::TryOpenExisting('InputPilot.Exit', [ref]$exit)) { [void]$exit.Set(); $exit.Dispose() }
  # Asks for administrator rights, then puts the new build into Program Files and starts it.
  Start-Process $exe '--install', '--admin' -Verb RunAs -Wait
  if (-not (Get-Process InputPilot -ErrorAction SilentlyContinue)) { throw 'InputPilot did not start.' }
  "Running in administrator mode, built $((Get-Item "$env:ProgramFiles\InputPilot\app\InputPilot.dll").LastWriteTime)"
  exit 0
}
explorer.exe $exe   # started by the shell, so it does not depend on this console
Start-Sleep 3
$new = Get-Process InputPilot -ErrorAction SilentlyContinue | Where-Object Path -eq $exe
if (-not $new) { throw 'InputPilot did not start.' }
"Running: PID $($new.Id), built $((Get-Item (Join-Path $folder 'InputPilot.dll')).LastWriteTime)"
exit 0
