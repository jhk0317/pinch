# Runs the published notifier-hook (NativeAOT) the way Claude Code does: a fresh process per event,
# the event JSON on stdin. Checks it writes one event per call, always exits 0, stays fast, and prints
# the status line. Used by CI on windows-latest; works on macOS too (pass the osx build).
param(
  [Parameter(Mandatory)][string]$Exe,
  [Parameter(Mandatory)][string]$Payload,
  [int]$Runs = 20,
  [double]$MedianLimitMs = 150
)
$ErrorActionPreference = 'Stop'
$root = Join-Path ([IO.Path]::GetTempPath()) ("pinch-it-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $root | Out-Null

function Invoke-Helper([string]$Text, [string[]]$Arguments = @()) {
  $start = New-Object System.Diagnostics.ProcessStartInfo (Resolve-Path $Exe).Path
  foreach ($a in $Arguments) { $start.ArgumentList.Add($a) }
  $start.RedirectStandardInput = $true
  $start.RedirectStandardOutput = $true
  $start.UseShellExecute = $false
  $start.Environment['NOTIFIER_ROOT'] = $root
  $clock = [System.Diagnostics.Stopwatch]::StartNew()
  $process = [System.Diagnostics.Process]::Start($start)
  $bytes = [Text.Encoding]::UTF8.GetBytes($Text)
  $process.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length)
  $process.StandardInput.Close()
  $out = $process.StandardOutput.ReadToEnd()
  $process.WaitForExit()
  $clock.Stop()
  [pscustomobject]@{ Code = $process.ExitCode; Out = $out; Ms = $clock.Elapsed.TotalMilliseconds }
}

try {
  $payload = [IO.File]::ReadAllText((Resolve-Path $Payload).Path)
  $times = @()
  for ($i = 0; $i -lt $Runs; $i++) {
    $r = Invoke-Helper $payload
    if ($r.Code -ne 0) { throw "run $i exited $($r.Code)" }
    $times += $r.Ms
  }
  $events = @(Get-ChildItem (Join-Path $root 'events') -Filter '*.json')
  if ($events.Count -ne $Runs) { throw "expected $Runs events, found $($events.Count)" }
  $sorted = $times | Sort-Object
  $median = $sorted[[int][math]::Floor($Runs / 2)]
  Write-Output ("{0} events; median {1:N1} ms, slowest {2:N1} ms" -f $events.Count, $median, $sorted[-1])
  if ($median -gt $MedianLimitMs) { throw "median $median ms is over $MedianLimitMs ms" }

  foreach ($bad in @('', 'not json', ('a' * 100000))) {
    $r = Invoke-Helper $bad
    if ($r.Code -ne 0) { throw "bad input exited $($r.Code)" }
  }
  $after = @(Get-ChildItem (Join-Path $root 'events') -Filter '*.json').Count
  if ($after -ne $Runs) { throw "bad input wrote events ($after)" }

  $status = Invoke-Helper '{"session_id":"s","rate_limits":{"five_hour":{"used_percentage":42,"resets_at":4102444800}}}' @('statusline')
  if ($status.Code -ne 0 -or $status.Out -notmatch 'Session 42%') { throw "status line printed '$($status.Out)'" }
  if (-not (Test-Path (Join-Path $root 'usage.json'))) { throw 'usage.json was not written' }
  Write-Output 'notifier-hook integration: OK'
}
finally {
  Remove-Item -Recurse -Force $root -ErrorAction SilentlyContinue
}
