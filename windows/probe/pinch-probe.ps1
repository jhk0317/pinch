<#
  Pinch probe: records how Claude Code runs hooks and the status line on this PC, so Pinch for
  Windows can be built against the real thing (docs/superpowers/specs/2026-12-04-windows-port-design.md, section 8).

  Nothing here changes your Claude Code settings. Claude Code is started with
  `claude --settings <file>`, which adds the probe's hooks for that one session only.

    powershell -NoProfile -ExecutionPolicy Bypass -File pinch-probe.ps1 setup
    ... run the sessions the setup prints ...
    powershell -NoProfile -ExecutionPolicy Bypass -File pinch-probe.ps1 report
    powershell -NoProfile -ExecutionPolicy Bypass -File pinch-probe.ps1 clean

  Works in Windows PowerShell 5.1 and PowerShell 7.
#>
param([Parameter(Position = 0)][ValidateSet('setup', 'report', 'clean')][string]$Command = 'setup')

$ErrorActionPreference = 'Stop'
$Dir = Join-Path $env:TEMP 'pinch-probe'
$HookScript = Join-Path $Dir 'probe-hook.ps1'
$Log = Join-Path $Dir 'log.jsonl'
$Utf8 = New-Object System.Text.UTF8Encoding($false)

# The hook script every probe hook runs. It appends one JSON line per call to log.jsonl.
$HookSource = @'
param([string]$Tag = 'unknown', [string]$Extra = '')
$ErrorActionPreference = 'SilentlyContinue'
$started = (Get-Process -Id $PID).StartTime
try { [Console]::InputEncoding = New-Object System.Text.UTF8Encoding($false) } catch {}
$stdin = ''
try { $stdin = [Console]::In.ReadToEnd() } catch {}

# Only these values are recorded; every other variable is recorded by name only.
$allow = 'TERM_PROGRAM','TERM_PROGRAM_VERSION','WT_SESSION','WT_PROFILE_ID','TERM','COLORTERM','CLAUDECODE',
  'CLAUDE_CODE_ENTRYPOINT','CLAUDE_CODE_SESSION_ATTENDED','CLAUDE_PID','CLAUDE_PROJECT_DIR','VSCODE_PID','VSCODE_INJECTION','WSL_DISTRO_NAME',
  'PINCH_WSL_DISTRO','PINCH_WSL_PID','PINCH_T0','WSLENV','CLAUDE_CODE_GIT_BASH_PATH','SHELL','MSYSTEM','ConEmuPID',
  'TERMINAL_EMULATOR'
$env_values = [ordered]@{}
foreach ($name in $allow) { $v = [Environment]::GetEnvironmentVariable($name); if ($v -ne $null) { $env_values[$name] = $v } }
$env_names = @(Get-ChildItem Env: | ForEach-Object { $_.Name } | Sort-Object)

# The process chain above this script, up to 8 levels.
$chain = @()
$cur = $PID
for ($i = 0; $i -lt 9 -and $cur; $i++) {
  $p = Get-CimInstance Win32_Process -Filter "ProcessId=$cur"
  if (-not $p) { break }
  $cmd = $null
  if ($p.Name -match '^(claude|node|bash|sh|pwsh|powershell|cmd|WindowsTerminal|OpenConsole|conhost|Code|wsl|wslhost|wslrelay)(\.exe)?$') {
    $cmd = [string]$p.CommandLine
    if ($cmd.Length -gt 160) { $cmd = $cmd.Substring(0, 160) + '...' }
  }
  $chain += [ordered]@{ name = $p.Name; pid = [int]$p.ProcessId; parent = [int]$p.ParentProcessId; cmd = $cmd }
  $cur = $p.ParentProcessId
}

# The payload's shape, not its content: tool inputs and outputs can hold whole files.
$payload = [ordered]@{ bytes = $stdin.Length }
try {
  $o = $stdin | ConvertFrom-Json
  $payload.keys = @($o.PSObject.Properties | ForEach-Object { $_.Name })
  foreach ($k in 'hook_event_name','session_id','cwd','transcript_path','notification_type','tool_name','source','reason','stop_hook_active','permission_mode') {
    if ($o.PSObject.Properties[$k]) { $payload[$k] = $o.$k }
  }
  foreach ($k in 'background_tasks','session_crons') {
    if ($o.PSObject.Properties[$k]) { $payload[$k] = (ConvertTo-Json -InputObject @($o.$k) -Depth 4 -Compress) }
  }
  if ($o.PSObject.Properties['prompt']) { $t = [string]$o.prompt; if ($t.Length -gt 60) { $t = $t.Substring(0, 60) + '...' }; $payload.prompt = $t }
  if ($o.PSObject.Properties['rate_limits']) { $payload.rate_limits = (ConvertTo-Json -InputObject $o.rate_limits -Depth 4 -Compress) }
} catch { $payload.parse_error = $_.Exception.Message }

$wsl_latency_ms = $null
if ($env:PINCH_T0) { try { $wsl_latency_ms = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - [long]$env:PINCH_T0 } catch {} }
$line = [ordered]@{
  tag = $Tag; extra = $Extra; time = (Get-Date).ToString('o')
  startup_ms = [int]((Get-Date) - $started).TotalMilliseconds
  wsl_latency_ms = $wsl_latency_ms
  args = @($args); cwd = (Get-Location).Path
  env = $env_values; env_names = $env_names; chain = $chain; payload = $payload
} | ConvertTo-Json -Depth 6 -Compress

$log = Join-Path $env:TEMP 'pinch-probe\log.jsonl'
$m = New-Object System.Threading.Mutex($false, 'PinchProbeLog')
try { [void]$m.WaitOne(3000); [IO.File]::AppendAllText($log, $line + "`n", (New-Object System.Text.UTF8Encoding($false))) } finally { $m.ReleaseMutex() }

if ($Tag -like '*statusline*') { Write-Output "pinch-probe: status line OK ($Tag)" }
exit 0
'@

function Write-Json([string]$Path, $Object) {
  [IO.File]::WriteAllText($Path, ($Object | ConvertTo-Json -Depth 12), $Utf8)
}

function Hook-Groups([scriptblock]$Entries) {
  $hooks = [ordered]@{}
  foreach ($evt in 'SessionStart', 'UserPromptSubmit', 'PreToolUse', 'PostToolUse', 'PermissionRequest', 'Notification', 'Stop', 'SessionEnd') {
    $group = [ordered]@{}
    if ($evt -in 'PreToolUse', 'PostToolUse', 'PermissionRequest') { $group.matcher = '*' }
    $group.hooks = @(& $Entries $evt)
    $hooks[$evt] = @($group)
  }
  $hooks
}

# A tiny program in a folder whose name has a space and Hangul, registered exactly the way Pinch registers
# its helper: exec form, a forward-slash path as the command, empty args. It only logs that it ran.
$ExecSource = @'
using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
public static class ProbeExec
{
    public static int Main(string[] args)
    {
        try
        {
            string input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)).ReadToEnd();
            Match m = Regex.Match(input, "\"hook_event_name\"\\s*:\\s*\"([A-Za-z]*)\"");
            string self = System.Reflection.Assembly.GetExecutingAssembly().Location;
            string log = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(self)), "log.jsonl");
            string line = "{\"tag\":\"exec-shape\",\"extra\":\"" + (m.Success ? m.Groups[1].Value : "") + "\",\"time\":\""
                + DateTime.Now.ToString("o") + "\",\"args\":" + args.Length + ",\"bytes\":" + input.Length + "}";
            using (Mutex mutex = new Mutex(false, "PinchProbeLog"))
            {
                bool owned = mutex.WaitOne(3000);
                try { File.AppendAllText(log, line + "\n", new UTF8Encoding(false)); }
                finally { if (owned) mutex.ReleaseMutex(); }
            }
        }
        catch { }
        return 0;
    }
}
'@

function Build-ExecProbe {
  # "pinch probe <Hong Gil-dong in Hangul>", built from code points so the script itself stays ASCII.
  $name = 'pinch probe ' + [string][char]0xD64D + ' ' + [string][char]0xAE38 + [string][char]0xB3D9
  $folder = Join-Path $Dir $name
  New-Item -ItemType Directory -Force -Path $folder | Out-Null
  $exe = Join-Path $folder 'probe-exec.exe'
  try {
    Add-Type -TypeDefinition $ExecSource -OutputAssembly $exe -OutputType ConsoleApplication -ErrorAction Stop
    return $exe
  } catch {
    Write-Warning "Could not build the exec-form test program: $($_.Exception.Message)"
    return $null
  }
}

function Setup {
  New-Item -ItemType Directory -Force -Path $Dir | Out-Null
  [IO.File]::WriteAllText($HookScript, $HookSource, $Utf8)
  if (Test-Path $Log) { Remove-Item $Log }
  $fwd = $HookScript.Replace('\', '/')
  $execProbe = Build-ExecProbe

  # Windows: the same script as an exec-form hook (no shell) and a shell-form hook (Git Bash or
  # PowerShell, whichever Claude Code picks). The status line passes `~/x` to see who expands `~`.
  $windows = [ordered]@{
    hooks = Hook-Groups {
      param($evt)
      [ordered]@{ type = 'command'; command = 'powershell.exe'; args = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $HookScript, 'exec', $evt); async = $true }
      [ordered]@{ type = 'command'; command = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File '$fwd' shellform $evt"; async = $true }
      if ($execProbe) { [ordered]@{ type = 'command'; command = $execProbe.Replace('\', '/'); args = @(); async = $true } }
    }
    statusLine = [ordered]@{ type = 'command'; command = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File '$fwd' statusline ~/tilde-check" }
  }
  Write-Json (Join-Path $Dir 'settings.json') $windows

  # WSL: a Linux shell runs the hook and hands the distro name and claude's PID to the Windows side.
  $ps = '/mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe'
  $pass = 'PINCH_T0="$(date +%s%3N)" PINCH_WSL_DISTRO="$WSL_DISTRO_NAME" PINCH_WSL_PID="$PPID" WSLENV="PINCH_T0:PINCH_WSL_DISTRO:PINCH_WSL_PID:$WSLENV"'
  $wsl = [ordered]@{
    hooks = Hook-Groups {
      param($evt)
      [ordered]@{ type = 'command'; command = "$pass $ps -NoProfile -ExecutionPolicy Bypass -File '$HookScript' wsl $evt"; async = $true }
    }
    statusLine = [ordered]@{ type = 'command'; command = "$pass $ps -NoProfile -ExecutionPolicy Bypass -File '$HookScript' wsl-statusline" }
  }
  Write-Json (Join-Path $Dir 'settings-wsl.json') $wsl

  $winSettings = Join-Path $Dir 'settings.json'
  $drive = $Dir.Substring(0, 1).ToLower()
  $wslSettings = '/mnt/' + $drive + ($Dir.Substring(2).Replace('\', '/')) + '/settings-wsl.json'
  Write-Host ''
  Write-Host 'Pinch probe is ready. Run these, then: pinch-probe.ps1 report' -ForegroundColor Green
  Write-Host ''
  Write-Host '1) Windows Terminal (PowerShell tab):'
  Write-Host "     claude --settings `"$winSettings`""
  Write-Host '   Ask: "run echo hi in the shell", approve it once, let it finish, open a 2nd tab, then /exit.'
  Write-Host '2) VS Code terminal: the same command and the same steps.'
  Write-Host '3) If you use Claude Code inside WSL, in the WSL terminal:'
  Write-Host "     claude --settings '$wslSettings'"
  Write-Host ''
}

function Section([System.Text.StringBuilder]$sb, [string]$title) { [void]$sb.AppendLine(''); [void]$sb.AppendLine("== $title") }

function Report {
  $sb = New-Object System.Text.StringBuilder
  [void]$sb.AppendLine("Pinch probe report $((Get-Date).ToString('o'))")

  Section $sb 'Windows'
  $os = Get-CimInstance Win32_OperatingSystem
  $cv = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
  [void]$sb.AppendLine("$($os.Caption) $($cv.DisplayVersion) build $($os.BuildNumber).$($cv.UBR) $($env:PROCESSOR_ARCHITECTURE)")
  [void]$sb.AppendLine("User folder: $env:USERPROFILE")
  $adv = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced' -ErrorAction SilentlyContinue
  [void]$sb.AppendLine("TaskbarAl (0 left, 1 or missing center): $($adv.TaskbarAl)")
  $sac = Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\CI\Policy' -ErrorAction SilentlyContinue
  [void]$sb.AppendLine("Smart App Control (0 off, 1 on, 2 evaluation): $($sac.VerifiedAndReputablePolicyState)")
  $dpi = Get-ItemProperty 'HKCU:\Control Panel\Desktop\WindowMetrics' -ErrorAction SilentlyContinue
  [void]$sb.AppendLine("AppliedDPI: $($dpi.AppliedDPI)")
  try {
    Add-Type -AssemblyName System.Windows.Forms
    foreach ($s in [System.Windows.Forms.Screen]::AllScreens) { [void]$sb.AppendLine("Screen: $($s.DeviceName) bounds $($s.Bounds) work $($s.WorkingArea) primary=$($s.Primary)") }
  } catch { [void]$sb.AppendLine("Screens: $($_.Exception.Message)") }

  Section $sb 'Tools'
  foreach ($tool in 'git', 'bash', 'claude') {
    try { [void]$sb.AppendLine("where $($tool): " + ((& where.exe $tool 2>$null) -join ' | ')) } catch {}
  }
  $bash = $env:CLAUDE_CODE_GIT_BASH_PATH
  if (-not $bash) { $bash = Join-Path $env:ProgramFiles 'Git\bin\bash.exe' }
  [void]$sb.AppendLine("Git Bash: $bash exists=$(Test-Path $bash)")
  foreach ($c in (Get-Command claude -All -ErrorAction SilentlyContinue)) { [void]$sb.AppendLine("claude: $($c.Source) ($($c.CommandType))") }
  try { [void]$sb.AppendLine("claude --version: $(& claude --version 2>&1)") } catch {}
  try {
    foreach ($p in (Get-AppxPackage Microsoft.WindowsTerminal* -ErrorAction SilentlyContinue)) { [void]$sb.AppendLine("Windows Terminal: $($p.Name) $($p.Version)") }
  } catch { [void]$sb.AppendLine("Windows Terminal: $($_.Exception.Message)") }
  try {
    $raw = & wsl.exe -l -v 2>&1 | Out-String
    [void]$sb.AppendLine("wsl -l -v:"); [void]$sb.AppendLine(($raw -replace "`0", ''))
  } catch { [void]$sb.AppendLine("wsl: $($_.Exception.Message)") }

  Section $sb 'Windows Terminal tabs (UI Automation)'
  try {
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $byClass = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, 'CASCADIA_HOSTING_WINDOW_CLASS')
    $tabCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::TabItem)
    foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, $byClass)) {
      [void]$sb.AppendLine("Window: '$($w.Current.Name)' pid $($w.Current.ProcessId) hwnd $($w.Current.NativeWindowHandle)")
      foreach ($t in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $tabCond)) {
        $sel = $null
        try { $sel = $t.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected } catch {}
        [void]$sb.AppendLine("  tab '$($t.Current.Name)' selected=$sel")
      }
    }
  } catch { [void]$sb.AppendLine("UIA: $($_.Exception.Message)") }

  Section $sb 'Hook and status line calls (log.jsonl)'
  if (Test-Path $Log) { [void]$sb.Append([IO.File]::ReadAllText($Log)) } else { [void]$sb.AppendLine('(no calls were recorded)') }

  $out = Join-Path ([Environment]::GetFolderPath('Desktop')) 'pinch-probe-report.txt'
  [IO.File]::WriteAllText($out, $sb.ToString(), $Utf8)
  Write-Host "Report written to $out" -ForegroundColor Green
  Write-Host 'It contains: your user folder path; Windows Terminal tab titles; the folder of each session; the first'
  Write-Host '60 characters of each prompt; the command lines of the processes above each hook (claude, node, shells,'
  Write-Host 'terminals; first 160 characters); background task and loop lists; and the values of terminal-related'
  Write-Host 'environment variables (other variables by name only). Read it before sending it.'
}

switch ($Command) {
  'setup' { Setup }
  'report' { Report }
  'clean' { if (Test-Path $Dir) { Remove-Item -Recurse -Force $Dir }; Write-Host 'Removed the probe files.' }
}
