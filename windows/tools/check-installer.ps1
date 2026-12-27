<#
.SYNOPSIS
  CI check of Pinch-<version>-setup.exe: silent install, self-test, upgrade over a running copy, uninstall.

.DESCRIPTION
  Everything happens under a fresh work folder: the app is installed there (/DIR), the data folder is NOTIFIER_ROOT
  and Claude Code's settings file is NOTIFIER_CLAUDE_SETTINGS (both set before anything runs), so a run never touches
  a real profile. Steps:
    1. silent install; the files and the "Installed apps" entry are there;
    2. Pinch.exe --self-test from the install folder;
    3. Pinch runs, then the same installer again over it (the upgrade path): the running copy is closed, the install
       succeeds, Restart Manager starts Pinch again; then --self-test again;
    4. the settings file gets Pinch's hooks and status line (--write-dev-settings) next to a setting of the "user's";
    5. uninstall with a settings file Pinch can't clean (bad JSON): it stops, the app and the file stay as they were;
    6. uninstall for real: the install folder, the data folder and the "Installed apps" entry are gone, the settings
       file has no Pinch entries left but keeps the user's setting, and a backup of it is there.
  Never run this on a PC with a real Pinch install: steps 3 and 5-6 close Pinch.exe copies started from the work folder.

  pwsh -NoProfile -File windows\tools\check-installer.ps1 -Setup build\win\installer\Pinch-<v>-setup.exe
#>
param([Parameter(Mandatory)][string]$Setup)
$ErrorActionPreference = 'Stop'

$Setup = (Resolve-Path $Setup).Path
$temp = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { $env:TEMP }
$work = Join-Path $temp 'pinch-installer-check'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Path $work | Out-Null
$dir = Join-Path $work 'app'
$root = Join-Path $work 'root'
$settings = Join-Path $work 'claude-settings.json'
$env:NOTIFIER_ROOT = $root
$env:NOTIFIER_CLAUDE_SETTINGS = $settings
$exe = Join-Path $dir 'Pinch.exe'
$uninstaller = Join-Path $dir 'unins000.exe'
$entry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{B8AECFB3-1877-4352-A547-F64BAC70A216}_is1'
$silent = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CLOSEAPPLICATIONS')
$silentUninstall = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART')

function Show-Logs {
  foreach ($log in Get-ChildItem $work -Filter *.log -Recurse -ErrorAction SilentlyContinue) {
    Write-Host "----- $($log.FullName)"
    Get-Content $log.FullName -Tail 60 | ForEach-Object { Write-Host $_ }
  }
}

function Fail([string]$message) {
  Show-Logs
  throw $message
}

# Start-Process -Wait would also wait for every process the installer starts (the Pinch it restarts): wait for it alone.
function Invoke-Program([string]$file, [string[]]$arguments) {
  $p = Start-Process -FilePath $file -ArgumentList $arguments -PassThru
  if (-not $p.WaitForExit(300000)) { Fail "$file $arguments did not finish in 5 minutes" }
  return $p.ExitCode
}

function Get-PinchCopies {
  @(Get-Process Pinch -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path -ieq $exe })
}

function Stop-PinchCopies {
  foreach ($p in Get-PinchCopies) { Stop-Process -Id $p.Id -Force; $p.WaitForExit(10000) | Out-Null }
}

function Wait-Until([scriptblock]$condition, [int]$seconds) {
  $deadline = (Get-Date).AddSeconds($seconds)
  while ((Get-Date) -lt $deadline) {
    if (& $condition) { return $true }
    Start-Sleep -Milliseconds 500
  }
  return [bool](& $condition)
}

function Test-SelfTest([string]$when) {
  $code = Invoke-Program $exe @('--self-test')
  if ($code -ne 0) { Fail "Pinch.exe --self-test $when exited with $code" }
  Write-Host "self-test $when`: ok"
}

# 1. Install.
$code = Invoke-Program $Setup ($silent + @("/DIR=$dir", "/LOG=$work\install.log"))
if ($code -ne 0) { Fail "the installer exited with $code" }
foreach ($file in $exe, $uninstaller, (Join-Path $dir 'notifier-hook.exe'), (Join-Path $dir 'Skins\clawd\skin.json'), (Join-Path $dir 'Skins\codex\skin.json')) {
  if (-not (Test-Path $file)) { Fail "not installed: $file" }
}
if (-not (Test-Path $entry)) { Fail 'no "Installed apps" entry' }
$installed = Get-ItemProperty $entry
Write-Host "installed $($installed.DisplayName) $($installed.DisplayVersion) by $($installed.Publisher) to $dir"

# 2. Self-test from the install folder.
Test-SelfTest 'after install'

# 3. Upgrade over a running Pinch.
Start-Process -FilePath $exe | Out-Null
if (-not (Wait-Until { Test-Path (Join-Path $root '.lock') } 30)) { Fail 'Pinch did not start (no lock file)' }
$running = Get-PinchCopies
if ($running.Count -ne 1) { Fail "expected one running Pinch, found $($running.Count)" }
$before = $running[0].Id
Write-Host "Pinch runs (pid $before); installing over it"
$code = Invoke-Program $Setup ($silent + @("/DIR=$dir", "/LOG=$work\upgrade.log"))
if ($code -ne 0) { Fail "the upgrade exited with $code" }
if (Get-Process -Id $before -ErrorAction SilentlyContinue) { Fail "the upgrade left the old Pinch (pid $before) running" }
if (-not (Wait-Until { (Get-PinchCopies).Count -ge 1 } 30)) { Fail 'the upgrade did not start Pinch again' }
Write-Host "upgrade: the old copy was closed and Pinch started again (pid $((Get-PinchCopies)[0].Id))"
Stop-PinchCopies
Test-SelfTest 'after the upgrade'

# 4. Pinch's hooks and status line in the (test) settings file, next to a setting of the user's.
[IO.File]::WriteAllText($settings, '{"model":"opus"}')
$code = Invoke-Program $exe @('--write-dev-settings', $settings, (Join-Path $root 'bin\notifier-hook.exe'))
if ($code -ne 0) { Fail "--write-dev-settings exited with $code" }
$seeded = [IO.File]::ReadAllText($settings)
if ($seeded -notmatch 'notifier-hook') { Fail 'the settings file did not get Pinch''s hooks' }

# 5. A settings file Pinch can't clean stops the uninstall before anything is removed.
[IO.File]::WriteAllText($settings, '{ not json')
$code = Invoke-Program $uninstaller ($silentUninstall + @("/LOG=$work\uninstall-stopped.log"))
Write-Host "uninstall with a broken settings file exited with $code"
Start-Sleep -Seconds 3
if (-not (Test-Path $exe) -or -not (Test-Path $uninstaller)) { Fail 'the stopped uninstall removed the app anyway' }
if (-not (Test-Path $entry)) { Fail 'the stopped uninstall removed the "Installed apps" entry' }
if ([IO.File]::ReadAllText($settings) -ne '{ not json') { Fail 'the stopped uninstall changed the broken settings file' }
if (-not (Select-String -Path "$work\uninstall-stopped.log" -Pattern '--uninstall-quiet exit code 1' -Quiet)) { Fail 'the uninstaller did not report Pinch''s stop' }
Write-Host 'uninstall stopped at the broken settings file; nothing was removed'

# 6. Uninstall.
[IO.File]::WriteAllText($settings, $seeded)
$code = Invoke-Program $uninstaller ($silentUninstall + @("/LOG=$work\uninstall.log"))
if ($code -ne 0) { Fail "the uninstaller exited with $code" }
if (-not (Wait-Until { -not (Test-Path $dir) } 60)) { Fail "the install folder is still there: $(Get-ChildItem $dir -Recurse -Name)" }
if (Test-Path $entry) { Fail 'the "Installed apps" entry is still there' }
if (Test-Path $root) { Fail "the data folder is still there: $(Get-ChildItem $root -Recurse -Name)" }
$after = [IO.File]::ReadAllText($settings)
if ($after -match 'notifier-hook') { Fail "Pinch's entries are still in the settings file: $after" }
if ($after -notmatch '"model"') { Fail "the user's setting went too: $after" }
if (-not (Get-ChildItem $work -Filter 'claude-settings.json.bak-*')) { Fail 'no backup of the settings file' }
Write-Host 'uninstalled: app, data folder and "Installed apps" entry gone; settings cleaned, backup kept'
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
