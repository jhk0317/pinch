# CI check (Windows): `pinch-probe.ps1 setup` must write settings that try the hook shape Pinch itself
# installs - an exec-form hook whose command is a forward-slash path with a space and Hangul - and that
# hook's program must run and log. Run with Windows PowerShell 5.1, which the probe's README uses.
param([Parameter(Mandatory)][string]$Probe)
$ErrorActionPreference = 'Stop'
$temp = Join-Path ([IO.Path]::GetTempPath()) ('probe-check-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $temp | Out-Null
$env:TEMP = $temp
& powershell -NoProfile -ExecutionPolicy Bypass -File $Probe setup | Out-Null
if ($LASTEXITCODE) { throw "setup exited $LASTEXITCODE" }
$dir = Join-Path $temp 'pinch-probe'
$settings = [IO.File]::ReadAllText((Join-Path $dir 'settings.json')) | ConvertFrom-Json
$shaped = @($settings.hooks.Stop[0].hooks | Where-Object { $null -ne $_.args -and $_.command -like '*/*' -and $_.command -match ' ' -and $_.command -match '[\uAC00-\uD7A3]' })
if ($shaped.Count -ne 1) {
  $seen = ($settings.hooks.Stop[0].hooks | ForEach-Object { $_.command }) -join ' | '
  throw "no exec-form hook with a forward-slash path containing a space and Hangul; Stop hooks: $seen"
}
$exe = $shaped[0].command
if (-not (Test-Path -LiteralPath $exe)) { throw "the hook's program is missing: $exe" }
'{"session_id":"s","hook_event_name":"Stop"}' | & $exe
if ($LASTEXITCODE) { throw "the hook's program exited $LASTEXITCODE" }
$log = [IO.File]::ReadAllText((Join-Path $dir 'log.jsonl'))
if ($log -notmatch '"tag":"exec-shape"') { throw "the hook's program logged nothing: $log" }
foreach ($name in 'CLAUDE_PID') { if (([IO.File]::ReadAllText($Probe)) -notmatch $name) { throw "$name is not recorded" } }
Write-Output 'probe setup: OK (exec-form shape with space + Hangul runs and logs)'
Remove-Item -Recurse -Force $temp
