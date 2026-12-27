<#
.SYNOPSIS
  Builds Pinch-<version>-setup.exe (the per-user Windows installer) and its .sha256.

.DESCRIPTION
  1. Renders the sounds as WAV into build\win\Sounds if they aren't there (tools\sounds, needs Node).
  2. Publishes notifier-hook.exe (NativeAOT) to build\win\hook; Pinch.App ships it next to Pinch.exe.
  3. Publishes Pinch.App self-contained for win-x64 to build\win\publish (Pinch.exe, the .NET runtime, skins, strings,
     sounds and notifier-hook.exe in one folder).
  4. Runs Inno Setup 6's ISCC.exe on windows\installer\Pinch.iss -> <Output>\Pinch-<version>-setup.exe, then writes
     <Output>\Pinch-<version>-setup.exe.sha256 ("<hash>  <file name>", like shasum).
  -PublishOnly stops after step 3 (for a PC without Inno Setup; CI installs it with Chocolatey).
  -SkipPublish skips steps 1-3 and packs the publish folder as it is (the release signs its exes in between).

  powershell -NoProfile -ExecutionPolicy Bypass -File windows\tools\build-installer.ps1 [-Version <v>] [-Output build\win\installer] [-PublishOnly | -SkipPublish]
#>
param(
  [string]$Version,
  [string]$Output,
  [switch]$PublishOnly,
  [switch]$SkipPublish
)
$ErrorActionPreference = 'Stop'

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if (-not $Version) {
  $line = Get-Content (Join-Path $repo 'Config\app.env') | Where-Object { $_ -match '^VERSION=' } | Select-Object -First 1
  if (-not $line) { throw 'no VERSION= in Config\app.env' }
  $Version = $line.Substring('VERSION='.Length).Trim()
}
if ($Version -notmatch '^[0-9]+(\.[0-9]+){1,3}([-+][0-9A-Za-z.+-]+)?$') { throw "not a version: $Version" }
# The exe-style version (numbers only) for the installer's file properties.
$numeric = ($Version -split '[-+]')[0]
if (-not $Output) { $Output = Join-Path $repo 'build\win\installer' }
$Output = [IO.Path]::GetFullPath($Output)
$publish = Join-Path $repo 'build\win\publish'
$hookDir = Join-Path $repo 'build\win\hook'

# NativeAOT's linker finds Visual Studio through vswhere.exe, which isn't on PATH by default.
$vsInstaller = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if (Test-Path $vsInstaller) { $env:Path = "$vsInstaller;$env:Path" }

if ($PublishOnly -and $SkipPublish) { throw '-PublishOnly and -SkipPublish exclude each other' }

if (-not $SkipPublish) {
  $sounds = Join-Path $repo 'build\win\Sounds'
  if (-not (Test-Path $sounds) -or -not (Get-ChildItem $sounds -Recurse -Filter *.wav | Select-Object -First 1)) {
    Write-Host "Rendering the sounds into $sounds"
    Push-Location (Join-Path $repo 'tools\sounds')
    try {
      if (-not (Test-Path 'node_modules')) { npm ci; if ($LASTEXITCODE) { throw 'npm ci failed' } }
      node render.mjs --wav $sounds
      if ($LASTEXITCODE) { throw 'the sounds did not render' }
    } finally { Pop-Location }
  }

  dotnet publish (Join-Path $repo 'windows\src\Pinch.Hook') -c Release -r win-x64 -o $hookDir
  if ($LASTEXITCODE) { throw 'notifier-hook.exe did not build' }

  if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
  dotnet publish (Join-Path $repo 'windows\src\Pinch.App') -c Release -r win-x64 --self-contained -p:PublishSingleFile=false -o $publish
  if ($LASTEXITCODE) { throw 'Pinch.exe did not publish' }
  # The hook comes along as the app's content (Pinch.App.csproj); copied again in case that ever changes.
  Copy-Item (Join-Path $hookDir 'notifier-hook.exe') $publish -Force
}
foreach ($needed in 'Pinch.exe', 'notifier-hook.exe', 'Skins\clawd\skin.json', 'Skins\codex\skin.json', 'en.lproj\Localizable.strings', 'ko.lproj\Localizable.strings') {
  if (-not (Test-Path (Join-Path $publish $needed))) { throw "the publish folder has no $needed" }
}
if (-not (Get-ChildItem (Join-Path $publish 'Sounds') -Recurse -Filter *.wav -ErrorAction SilentlyContinue | Select-Object -First 1)) { throw 'the publish folder has no sounds' }
Write-Host "Published Pinch $Version to $publish"
if ($PublishOnly) { return }

$iscc = Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -First 1
if (-not $iscc) {
  $places = @(
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
  )
  $iscc = $places | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $iscc) { throw 'Inno Setup 6 (ISCC.exe) is not installed: https://jrsoftware.org/isinfo.php, or choco install innosetup' }

New-Item -ItemType Directory -Force -Path $Output | Out-Null
& $iscc /Qp "/DAppVersion=$Version" "/DNumericVersion=$numeric" "/DPublishDir=$publish" "/DOutputDir=$Output" (Join-Path $repo 'windows\installer\Pinch.iss')
if ($LASTEXITCODE) { throw "ISCC failed (exit $LASTEXITCODE)" }

$name = "Pinch-$Version-setup.exe"
$setup = Join-Path $Output $name
if (-not (Test-Path $setup)) { throw "ISCC made no $setup" }
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$setup.sha256", "$hash  $name`n")
Write-Host "$setup ($([Math]::Round((Get-Item $setup).Length / 1MB, 1)) MB)"
Write-Host "sha256 $hash"
