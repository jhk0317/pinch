<#
.SYNOPSIS
  Runs a development copy of Pinch for Windows that never touches the real data or Claude Code settings.

.DESCRIPTION
  Data goes to %TEMP%\pinch-dev\root (NOTIFIER_ROOT) and the hooks and status line go into
  %TEMP%\pinch-dev\claude-settings.json (NOTIFIER_CLAUDE_SETTINGS). Start Claude Code with the printed
  `claude --settings ...` command to send that copy events. Codex's files are looked for in %TEMP%\pinch-dev\codex
  (NOTIFIER_CODEX_HOME), so the real ~\.codex is never touched; run Codex with CODEX_HOME set to that folder (it needs
  its own sign-in there), or pass -CodexHome for another one. Running the script again replaces the copy it
  started before (found by the PID it saved, and only if that process is this Pinch.exe).
  With PINCH_SNAPSHOT=<folder> set, the copy renders its own windows to PNGs there (with -Open settings, every
  Settings tab as settings-<n>.png; with -Open onboarding, every first-run step as onboarding-<n>.png).
  -FirstRun makes it a first run: the copy's preferences are forgotten (so the first-run window shows) and the
  development settings file and Codex folder start without Pinch's hooks or status line, for the first run to add them.
  -Wsl lets the copy see the WSL distros, with each distro's settings file redirected to
  %TEMP%\pinch-dev\wsl\<distro>\settings.json (NOTIFIER_WSL_SETTINGS_DIR); without it a development copy leaves WSL out.
  -Open uninstall shows "Uninstall Pinch…"; -Open uninstall:auto also presses each dialog's first button (saving the
  dialogs' text and PNGs to PINCH_SNAPSHOT, else %TEMP%\pinch-uninstall-dialogs).

  powershell -NoProfile -ExecutionPolicy Bypass -File windows\tools\dev-run.ps1 [-Build] [-Style detailed|compact|trayOnly] [-TestAlert] [-Open menu|settings|settings:<tab 0-4>|onboarding|onboarding:<step 1-4>|activate:<session id>|uninstall|uninstall:auto] [-Fresh] [-FirstRun] [-Wsl] [-CodexHome <folder>] [-Stop]
#>
param(
  [switch]$Build,
  [ValidateSet('detailed', 'compact', 'trayOnly')][string]$Style,
  [switch]$TestAlert,
  [switch]$Stop,
  [ValidatePattern('^(menu|settings(:[0-4])?|onboarding(:[1-4])?|activate:.+|uninstall(:auto)?)$')][string]$Open,
  [switch]$Fresh,
  [switch]$FirstRun,
  [switch]$Wsl,
  [string]$CodexHome
)
$ErrorActionPreference = 'Stop'

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$appDir = Join-Path $repo 'build\win\app'
$hookDir = Join-Path $repo 'build\win\hook'
$app = Join-Path $appDir 'Pinch.exe'
$hook = Join-Path $hookDir 'notifier-hook.exe'
$dev = Join-Path $env:TEMP 'pinch-dev'
$root = Join-Path $dev 'root'
$settings = Join-Path $dev 'claude-settings.json'
$pidFile = Join-Path $dev 'pinch.pid'
$codex = if ($CodexHome) { $CodexHome } else { Join-Path $dev 'codex' }

function Stop-DevCopy {
  if (-not (Test-Path $pidFile)) { return }
  $old = Get-Content $pidFile -ErrorAction SilentlyContinue | Select-Object -First 1
  Remove-Item $pidFile -Force
  if (-not $old) { return }
  $process = Get-Process -Id ([int]$old) -ErrorAction SilentlyContinue
  if ($process -and $process.Path -and ((Resolve-Path $process.Path).Path -eq $app)) {
    Stop-Process -Id $process.Id -Force
    $process.WaitForExit(5000) | Out-Null
  }
}

Stop-DevCopy
if ($Stop) { Write-Host 'Stopped the development copy.'; return }

if ($Build -or -not (Test-Path $app) -or -not (Test-Path $hook)) {
  # NativeAOT's linker finds Visual Studio through vswhere.exe, which isn't on PATH by default.
  $installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
  if (Test-Path $installer) { $env:Path = "$installer;$env:Path" }
  $sounds = Join-Path $repo 'build\win\Sounds'
  if (-not (Test-Path $sounds)) {
    Push-Location (Join-Path $repo 'tools\sounds')
    try { npm ci; node render.mjs --wav $sounds } finally { Pop-Location }
  }
  dotnet publish (Join-Path $repo 'windows\src\Pinch.Hook') -c Release -r win-x64 -o $hookDir
  if ($LASTEXITCODE) { throw 'notifier-hook.exe did not build' }
  dotnet build (Join-Path $repo 'windows\src\Pinch.App') -c Release -o $appDir
  if ($LASTEXITCODE) { throw 'Pinch.exe did not build' }
}

# -Fresh: forget the development copy's sessions, alerts and usage (only inside %TEMP%\pinch-dev).
if ($Fresh) {
  foreach ($name in 'state.json', 'usage.json', 'events') { Remove-Item (Join-Path $root $name) -Recurse -Force -ErrorAction SilentlyContinue }
}
# -FirstRun: no preferences (onboardingDone false) and a settings file with only a setting of the "user's" own.
if ($FirstRun) {
  Remove-Item (Join-Path $root 'preferences.json'), (Join-Path $root 'statusline.json') -Force -ErrorAction SilentlyContinue
  New-Item -ItemType Directory -Force -Path $dev | Out-Null
  if (-not $CodexHome) { Remove-Item (Join-Path $codex 'hooks.json') -Force -ErrorAction SilentlyContinue }
  [IO.File]::WriteAllText($settings, "{`n  `"env`": {`n    `"PINCH_DEV`": `"1`"`n  }`n}`n", (New-Object Text.UTF8Encoding $false))
}
New-Item -ItemType Directory -Force -Path (Join-Path $root 'bin') | Out-Null
$helper = Join-Path $root 'bin\notifier-hook.exe'
Copy-Item $hook $helper -Force

if ($Style) {
  $prefsPath = Join-Path $root 'preferences.json'
  $prefs = if (Test-Path $prefsPath) { Get-Content $prefsPath -Raw | ConvertFrom-Json } else { New-Object PSObject }
  if (-not $prefs.PSObject.Properties['windows']) { $prefs | Add-Member -NotePropertyName windows -NotePropertyValue (New-Object PSObject) }
  $prefs.windows | Add-Member -NotePropertyName taskbarStyle -NotePropertyValue $Style -Force
  [IO.File]::WriteAllText($prefsPath, ($prefs | ConvertTo-Json -Depth 10), (New-Object Text.UTF8Encoding $false))
}

if (-not $FirstRun) {
  $write = Start-Process $app -ArgumentList @('--write-dev-settings', "`"$settings`"", "`"$helper`"") -Wait -PassThru -NoNewWindow
  if ($write.ExitCode) { throw 'could not write the development settings' }
}

$saved = @{ NOTIFIER_ROOT = $env:NOTIFIER_ROOT; NOTIFIER_CLAUDE_SETTINGS = $env:NOTIFIER_CLAUDE_SETTINGS; NOTIFIER_OPEN = $env:NOTIFIER_OPEN; NOTIFIER_WSL_SETTINGS_DIR = $env:NOTIFIER_WSL_SETTINGS_DIR; NOTIFIER_CODEX_HOME = $env:NOTIFIER_CODEX_HOME }
try {
  $env:NOTIFIER_WSL_SETTINGS_DIR = if ($Wsl) { Join-Path $dev 'wsl' } else { $null }
  $env:NOTIFIER_ROOT = $root
  $env:NOTIFIER_CLAUDE_SETTINGS = $settings
  $env:NOTIFIER_CODEX_HOME = $codex
  $env:NOTIFIER_OPEN = if ($TestAlert) { 'test-alert' } elseif ($Open) { $Open } else { $null }
  $started = Start-Process $app -PassThru
} finally {
  foreach ($name in $saved.Keys) { Set-Item -Path "env:$name" -Value $saved[$name] -ErrorAction SilentlyContinue; if (-not $saved[$name]) { Remove-Item "env:$name" -ErrorAction SilentlyContinue } }
}
Set-Content -Path $pidFile -Value $started.Id

Write-Host "Pinch (development copy) is running, PID $($started.Id). Data: $root"
Write-Host 'Start Claude Code against it with:'
Write-Host "  claude --settings `"$settings`""
Write-Host "Codex folder: $codex"
Write-Host 'Stop it with: dev-run.ps1 -Stop'
