# Packs and signs a release. Only -Publish puts it on GitHub. ASCII only.
# -KeyName, -Feed, -PublicKey and -Version are for testing an update without the real key and repository.
param([switch]$NewKey, [switch]$Publish, [string]$Out, [string]$KeyName = 'InputPilot update signing', [string]$Feed, [string]$PublicKey, [string]$Version, [string]$Iscc)
$ErrorActionPreference = 'Stop'
$repo = 'shuiandy/InputPilot'
$root = (Resolve-Path "$PSScriptRoot\..").Path
$project = Join-Path $root 'src\InputPilot\InputPilot.csproj'
if (-not $PublicKey) { $PublicKey = Join-Path $root 'src\InputPilot.Core\Update\update-key.pem' }
$PublicKey = [IO.Path]::GetFullPath($PublicKey, (Get-Location).Path)

if ($NewKey) {
  if (Test-Path $PublicKey) { throw "$PublicKey exists already. Installed versions only trust that key." }
  # Kept by Windows for this user and not exportable, which is the default.
  $key = [Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::ECDsaP256, $KeyName)
  Set-Content $PublicKey ([Security.Cryptography.ECDsaCng]::new($key).ExportSubjectPublicKeyInfoPem())
  "Created the signing key. Commit $PublicKey."
  return
}

if (-not (Test-Path $PublicKey)) { throw 'There is no update key yet. Run this with -NewKey once.' }
$signer = [Security.Cryptography.ECDsaCng]::new([Security.Cryptography.CngKey]::Open($KeyName))
if ($signer.ExportSubjectPublicKeyInfoPem().Trim() -ne ((Get-Content $PublicKey -Raw) -replace "`r").Trim()) { throw 'The signing key does not belong to the public key in the repository.' }
if ($Publish) {
  if ($Feed -or $Version -or $PSBoundParameters.ContainsKey('KeyName') -or $PSBoundParameters.ContainsKey('PublicKey')) { throw 'Test options cannot be published.' }
  git -C $root fetch -q origin main
  if ($LASTEXITCODE -ne 0) { throw 'Could not fetch origin/main.' }
  if ((git -C $root status --porcelain) -or (git -C $root rev-parse HEAD) -ne (git -C $root rev-parse origin/main)) { throw 'Only a clean checkout of origin/main can be published.' }
  dotnet test (Join-Path $root 'tests\InputPilot.Core.Tests') -v q --nologo
  if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}

if (-not $Iscc) {
  $Iscc = "$env:LOCALAPPDATA\Programs", $env:ProgramFiles, ${env:ProgramFiles(x86)} | ForEach-Object { "$_\Inno Setup 7\ISCC.exe" } | Where-Object { Test-Path $_ } | Select-Object -First 1
  if (-not $Iscc) { throw 'Inno Setup 7 is needed for the setup program: winget install -e --id JRSoftware.InnoSetup.7' }
}

$options = @('-c', 'Release', '-p:SelfContained=true', '-p:WindowsAppSDKSelfContained=true', "-p:InputPilotUpdateKey=$PublicKey")
if ($Feed) { $options += "-p:InputPilotUpdateFeed=$Feed" }
if ($Version) { $options += "-p:Version=$Version" }
else { $Version = (& dotnet msbuild $project -nologo -getProperty:Version).Trim() }
if (-not $Out) { $Out = Join-Path $root "artifacts\release\$Version" }
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
# Its own build folder, so nothing left from a normal build gets into the package.
$build = Join-Path $Out 'build'
if (Test-Path $build) { Remove-Item $build -Recurse -Force }
dotnet build $project @options "-p:InputPilotBuildRoot=$build\" -v q --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
$exe = @(Get-ChildItem "$build\InputPilot\bin" -Recurse -Filter InputPilot.exe)
if ($exe.Count -ne 1) { throw "Expected one InputPilot.exe, found $($exe.Count)." }

$zip = Join-Path $Out "InputPilot-$Version.zip"
if (Test-Path $zip) { Remove-Item $zip }
[IO.Compression.ZipFile]::CreateFromDirectory($exe[0].DirectoryName, $zip)
$manifest = Join-Path $Out 'update.json'
$json = [ordered]@{ product = 'InputPilot'; version = $Version; sha256 = (Get-FileHash $zip -Algorithm SHA256).Hash; size = (Get-Item $zip).Length } | ConvertTo-Json
$bytes = [Text.UTF8Encoding]::new($false).GetBytes($json)
[IO.File]::WriteAllBytes($manifest, $bytes)
[IO.File]::WriteAllBytes("$manifest.sig", $signer.SignData($bytes, [Security.Cryptography.HashAlgorithmName]::SHA256))
"Packed $zip ($([int]((Get-Item $zip).Length / 1MB)) MB)"

& $Iscc /Qp "/DAppVersion=$Version" "/DSource=$($exe[0].DirectoryName)" "/O$Out" (Join-Path $PSScriptRoot 'setup.iss')
if ($LASTEXITCODE -ne 0) { throw 'Building the setup program failed.' }
$setup = Join-Path $Out "InputPilot-Setup-$Version.exe"
"Packed $setup ($([int]((Get-Item $setup).Length / 1MB)) MB)"

if ($Publish) {
  gh release create "v$Version" $setup $zip $manifest "$manifest.sig" --repo $repo --target (git -C $root rev-parse HEAD) --title "InputPilot $Version" --generate-notes
  if ($LASTEXITCODE -ne 0) { throw 'Publishing failed.' }
}
