# Parses a PowerShell script (and the hook script embedded in the probe) without running it.
# Exit 1 on any syntax error. Used by CI in Windows PowerShell 5.1 and PowerShell 7.
param([Parameter(Mandatory)][string]$File)
$src = [IO.File]::ReadAllText((Resolve-Path $File))
$errs = $null
$null = [System.Management.Automation.Language.Parser]::ParseInput($src, [ref]$null, [ref]$errs)
foreach ($e in $errs) { Write-Output "${File}: line $($e.Extent.StartLineNumber): $($e.Message)" }
$bad = [bool]$errs.Count
$m = [regex]::Match($src, "(?s)\`$HookSource = @'\r?\n(.*?)\r?\n'@")
if ($m.Success) {
  $herrs = $null
  $null = [System.Management.Automation.Language.Parser]::ParseInput($m.Groups[1].Value, [ref]$null, [ref]$herrs)
  foreach ($e in $herrs) { Write-Output "${File} (embedded hook): line $($e.Extent.StartLineNumber): $($e.Message)" }
  if ($herrs.Count) { $bad = $true }
}
if ($bad) { exit 1 }
Write-Output "${File}: syntax OK ($($PSVersionTable.PSVersion))"
