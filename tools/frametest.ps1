# Development only. Read-only single scenario, or a reversible FPS-cap comparison.
# To compare overlays/plugins/actors, start a fresh disposable game for each scenario.
param(
  [ValidatePattern('\A[A-Za-z0-9_-]{1,32}\z')][string]$Session = "baseline",
  [ValidateRange(5,300)][int]$StageSeconds = 60,
  [string]$PresentMon = "$env:USERPROFILE\Downloads\PresentMon-2.6.0-x64.exe"
)

function Frame-Read([string]$csv, [int]$gamePid, $windows) {
  if (-not [IO.File]::Exists($csv) -or (Get-Item -LiteralPath $csv).Length -le 0) { throw 'PresentMon produced no frames' }
  $rows = @(Import-Csv -LiteralPath $csv | Where-Object {
    $_.Application -eq 'cs2.exe' -and $_.ProcessID -eq [string]$gamePid -and $_.SwapChainAddress
  })
  if ($rows.Count -lt 3) { throw 'PresentMon produced no usable CS2 process/swap-chain rows' }
  $chain = ($rows | Group-Object SwapChainAddress | Sort-Object Count -Descending | Select-Object -First 1).Name
  $samples = @(foreach ($r in $rows) {
    if ($r.SwapChainAddress -ne $chain) { continue }
    $value = Perf-Number $r.msBetweenPresents
    $tick = 0L
    if ($null -ne $value -and $value -gt 0 -and [long]::TryParse($r.QPCTime, [ref]$tick) -and $tick -gt 0) {
      [pscustomobject]@{ Tick=$tick; Ms=$value }
    }
  })
  foreach ($w in $windows) {
    $values = @($samples | Where-Object { $_.Tick -ge $w.StartQpc -and $_.Tick -lt $w.EndQpc } | ForEach-Object Ms | Sort-Object)
    if ($values.Count -lt 3) { throw "Too few valid frames for stage $($w.Name) on the main CS2 swap chain" }
    [pscustomobject]@{ Stage=$w.Name; Pid=$gamePid; Chain=$chain; Frames=$values.Count
      P95Ms=$values[[int][math]::Ceiling($values.Count * 0.95)-1]; MaxMs=$values[-1] }
  }
}

function Frame-Fps($s, [int]$set = -1) {
  $nc = Netcon-Of $s
  $client = [Net.Sockets.TcpClient]::new()
  try {
    $client.Connect("127.0.0.1", $nc.Port)
    $stream = $client.GetStream()
    if ($nc.Pass) { Netcon-Send $stream "PASS $($nc.Pass)" }
    if ($set -ge 0) { Netcon-Send $stream "fps_max $set" }
    Netcon-Send $stream 'fps_max'
    $reply = Netcon-Read $stream 600 2000
    if ($reply -notmatch '(?im)^\s*fps_max\s*=\s*(\d+)(?:\s|$)') { throw 'CS2 did not confirm fps_max' }
    $actual = [int]$Matches[1]
    if ($set -ge 0 -and $actual -ne $set) { throw "CS2 did not apply fps_max $set" }
    $actual
  } finally { $client.Dispose() }
}

# Stage runner is also exercised without PresentMon or a live game on the local stand.
function Frame-Stages($s, $stages, [int]$seconds, [scriptblock]$focus) {
  $windows = @()
  $changed = $false
  $original = if (@($stages | Where-Object { $null -ne $_.Cap }).Count) { Frame-Fps $s } else { $null }
  try {
    foreach ($st in $stages) {
      & $focus
      if ($null -ne $st.Cap) { $changed = $true; $null = Frame-Fps $s $st.Cap }
      Start-Sleep -Seconds 2
      $start = [Diagnostics.Stopwatch]::GetTimestamp()
      for ($elapsed = 0; $elapsed -lt $seconds; $elapsed++) {
        & $focus
        Start-Sleep -Seconds 1
      }
      $windows += [pscustomobject]@{ Name=$st.Name; StartQpc=$start; EndQpc=[Diagnostics.Stopwatch]::GetTimestamp(); Frequency=[Diagnostics.Stopwatch]::Frequency }
    }
  } finally {
    if ($changed) { $null = Frame-Fps $s $original }
  }
  $windows
}

if ($MyInvocation.InvocationName -eq '.') { return }
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'perfwatch.ps1')
if ($Session -in 's1','wh','respawn','deaths') {
  throw 'Use an independently prepared disposable CS2 session per scenario, then capture each under a different name. The collector does not unload plugins, kill bots or change their state.'
}
$game = @(Get-Process cs2 -ErrorAction SilentlyContinue)
if ($game.Count -ne 1) { throw 'Expected one running CS2 process' }
$gamePid = $game[0].Id
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class FdFrameFocus {
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
  public static uint ForegroundPid() { uint pid; GetWindowThreadProcessId(GetForegroundWindow(),out pid); return pid; }
}
"@
$focus = { if ([FdFrameFocus]::ForegroundPid() -ne $gamePid) { throw 'CS2 is not foreground; the sample was not accepted' } }
$s = Load-Settings
$null = Frame-Fps $s
New-Item -ItemType Directory -Force $PerfDir | Out-Null
if (-not (Test-Path -LiteralPath $PresentMon -PathType Leaf)) { throw 'PresentMon executable not found' }
$label = "$Session-$([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss'))-$([guid]::NewGuid().ToString('n'))"
$csv = Join-Path $PerfDir "frames_$label.csv"
$log = Join-Path $PerfDir "stages_$label.json"
$stages = if ($Session -eq 'fps') {
  @(@{Name='fps120';Cap=120},@{Name='fps144';Cap=144},@{Name='fps0';Cap=0})
} else { @(@{Name=$Session}) }
$duration = $stages.Count * ($StageSeconds + 5) + 10
$capture = Start-Process $PresentMon -Verb RunAs -WindowStyle Hidden -PassThru -ArgumentList @(
  '--process_id', $gamePid, '--qpc_time', '--v1_metrics', '--no_console_stats', '--session_name', "FakeDemo-$label",
  '--timed', $duration, '--terminate_after_timed', '--terminate_on_proc_exit',
  '--output_file', ('"{0}"' -f $csv))
$deadline = (Get-Date).AddSeconds(15)
while (-not (Test-Path -LiteralPath $csv) -and -not $capture.HasExited -and (Get-Date) -lt $deadline) {
  Start-Sleep -Milliseconds 250
}
if ($capture.HasExited -or -not (Test-Path -LiteralPath $csv)) { throw 'PresentMon did not start a capture' }
$windows = @(Frame-Stages $s $stages $StageSeconds $focus)
$windows | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $log -Encoding UTF8
if (-not $capture.WaitForExit(35000)) { throw 'PresentMon did not exit; sample not accepted' }
if ($capture.ExitCode -ne 0) { throw "PresentMon exited with code $($capture.ExitCode)" }
$data = @(Frame-Read $csv $gamePid $windows)
$data | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $PerfDir "verified_$label.json") -Encoding UTF8
Write-Host "Verified: $csv"
