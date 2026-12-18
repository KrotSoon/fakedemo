param([Parameter(Mandatory=$true)][string]$Scratch, [string]$FullPackage)
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $Scratch) { throw 'Scratch must be a new directory' }
$null = New-Item -ItemType Directory -Path $Scratch
$Scratch = (Resolve-Path -LiteralPath $Scratch).Path
$repo = Split-Path -Parent $PSScriptRoot
$env:FAKEDEMO_DATA = Join-Path $Scratch 'initial'
. (Join-Path $repo 'fakedemo.ps1')
function Assert($truth, [string]$why) { if (-not $truth) { throw $why } }
function ExpectError([scriptblock]$fn, [string]$re) {
  $errorText = $null
  try { $null = & $fn } catch { $errorText = $_.Exception.Message }
  Assert ($errorText -match $re) "Expected '$re', got '$errorText'"
}
function SetText([string]$path,[string]$text) { [IO.File]::WriteAllText($path,$text) }
function TestDir([string]$rel) {
  $p = [IO.Path]::GetFullPath((Join-Path $Scratch $rel))
  Assert ($p.StartsWith($Scratch+'\',[StringComparison]::OrdinalIgnoreCase)) 'scratch containment failed'
  $null = New-Item -ItemType Directory -Force -Path $p
  $p
}
function UseProfile([string]$label) {
  $script:Data=TestDir "$label/profile"
  $script:SettingsFile=Join-Path $Data 'settings.json'
  $script:LogFile=Join-Path $Data 'last.log'
  $script:ManifestFile=Join-Path $Data 'installed.json'
  $script:UserCfgDir=Join-Path $Data 'configs'
  $script:KeysFile=Join-Path $Data 'keys.json'
}
$nl=[Environment]::NewLine
$normalGi=@('SearchPaths {',' Game_LowViolence csgo_lv',' Game csgo','}') -join $nl
$origCfg = '// original mode outside FakeDemo' + $nl
function Game([string]$label) {
  $g=TestDir "$label/game"
  $cfg=TestDir "$label/game/game/csgo/cfg"
  $csgo=Split-Path -Parent $cfg
  SetText (Join-Path $csgo 'gameinfo.gi') ($normalGi+$nl)
  SetText (Join-Path $cfg 'gamemode_custom_server.cfg') $origCfg
  $s=Default-Settings
  $s.Cs2Path=$g; $s.MapId='de_mirage'; $s.MapKind='official'
  $s
}
$script:accounts=@()
$script:active='42'
$script:running=$false
$script:scenario='normal'
$script:eventLog=[Collections.Generic.List[string]]::new()
function InitAccounts([string]$label) {
  $script:accounts=@(foreach($id in '42','43'){
    $keys=Join-Path (TestDir "$label/steam/$id") 'cs2_user_keys_0_slot0.vcfg'
    SetText $keys ('"h" "+inspect'+$id+'"'+$nl)
    [pscustomobject]@{Id=$id;SteamId64=("765611979602657"+$id); Keys=$keys}
  })
  $script:active='42'
}
function Steam-Accounts { $script:accounts }
function Steam-RecentLogin {}
function Get-ItemProperty { param($Path,$ErrorAction) [pscustomobject]@{ActiveUser=$script:active} }
function Find-Cs2 { '' }
function Cs2-Running { $script:running }
function Dep-Newest {}
function Build-SkinsList {throw 'fixture omits game item data'}
function Start-Sleep { param($Seconds,$Milliseconds) }
function Wait-Cs2Start { Assert $script:running 'game never started in stub' }
function Wait-Process {
  param($Name,$ErrorAction)
  $script:eventLog.Add('wait')
  $script:running=$false
}
function Start-Overlay($s) {
  $script:eventLog.Add('overlay')
  if ($script:scenario -eq 'overlay-fail') { throw 'synthetic overlay failure' }
}
function Start-Cs2($s,[string[]]$a,[string]$hlae) {
  Assert ($s.Cs2Path.StartsWith($Scratch+'\',[StringComparison]::OrdinalIgnoreCase)) 'refusing non-fixture game'
  Assert ($a -contains '-insecure') 'launch did not request insecure'
  $script:eventLog.Add('start')
  if ($script:scenario -eq 'fail-start') { throw 'synthetic start failure' }
  if ($s.Plugins) {
    $csgo=Csgo $s
    Assert (Patched (Join-Path $csgo 'gameinfo.gi')) 'game mount missing at start'
    Assert ((Get-Content -Raw (Join-Path $csgo 'cfg/fd_user.cfg')) -match 'bind "j" "fm_menu"') 'saved J bind missing'
    foreach ($name in 'FakeMimic','FakeDirector','FakeWallhack') {
      Assert (Test-Path -LiteralPath (Join-Path $csgo "addons/counterstrikesharp/plugins/$name/$name.dll")) "module absent: $name"
    }
    $dir=Join-Path $csgo 'addons/counterstrikesharp/logs'
    $null=New-Item -ItemType Directory -Force $dir
    SetText (Join-Path $dir 'css-test.log') 'diagnostic fixture'
    if ($script:scenario -eq 'runtime-files') {
      SetText (Join-Path $dir 'log-FakeMimic20261217.txt') 'CSS actual filename'
      SetText (Join-Path $dir 'log-FakeMimic20261217_001.txt') 'CSS rotation filename'
      $null = New-Item -ItemType Directory -Force (Join-Path $csgo 'addons\BotController\logs')
      SetText (Join-Path $csgo 'addons\BotController\logs\BotController_2026-12-17.log') 'BC actual filename'
      $null = New-Item -ItemType Directory -Force (Join-Path $csgo 'addons\counterstrikesharp\gamedata')
      SetText (Join-Path $csgo 'addons\counterstrikesharp\gamedata\gamedata.etag') 'CSS updater marker'
      $null = New-Item -ItemType Directory -Force (Join-Path $csgo 'addons\metamod\empty\runtime')
    }
  }
  $script:running=$true
  SetText $script:accounts[0].Keys '"j" "fm_menu"'
  $script:active='43'
}
function CustomPath($s) { Join-Path (Csgo $s) 'cfg/gamemode_custom_server.cfg' }
function AssertRestored($s,[string]$label) {
  Assert ((Get-Content -LiteralPath (CustomPath $s) -Raw) -ceq $origCfg) "original CFG not restored: $label"
  Assert (-not (Patched (Join-Path (Csgo $s) 'gameinfo.gi'))) "mount not restored: $label"
  Assert (-not (Test-Path -LiteralPath $ManifestFile)) "manifest remains: $label"
  Assert (-not (Test-Path -LiteralPath (Join-Path (Csgo $s) 'addons'))) "plugin tree remains: $label"
  Assert (-not (Test-Path -LiteralPath (Join-Path $Data 'custom-cfg-lease.json'))) "custom CFG receipt remains: $label"
}
if ($FullPackage) {
  $script:Here=(Resolve-Path -LiteralPath $FullPackage).Path
  Assert ((Get-Content -LiteralPath (Join-Path $script:Here 'VERSION') -Raw).Trim() -eq '0.13.1') 'expected 0.13.1 assets'
  foreach($d in (Get-Content -Raw (Join-Path $script:Here 'deps.json') | ConvertFrom-Json).items) {
    Assert ((Get-FileHash -LiteralPath (Join-Path $script:Here ('deps/'+$d.file))).Hash -eq $d.sha256) 'local bundled dependency mismatch'
  }
} else {
$script:Here=TestDir 'package'
$base=Join-Path $Scratch 'package'
Copy-Item -LiteralPath (Join-Path $repo 'game') -Destination $base -Recurse
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$dep=Join-Path (TestDir 'package/deps') 'synthetic.zip'
$zip=[IO.Compression.ZipFile]::Open($dep,[IO.Compression.ZipArchiveMode]::Create)
try {
  foreach($entry in 'addons/metamod/fixture.txt','addons/counterstrikesharp/configs/core.example.json','addons/metamod.vdf'){
    $writer=[IO.StreamWriter]::new($zip.CreateEntry($entry).Open())
    try {$writer.Write('{"FollowCS2ServerGuidelines":true}')} finally { $writer.Dispose() }
  }
} finally { $zip.Dispose() }
foreach($name in 'FakeMimic','FakeMimicApi','FakeDirector','FakeWallhack'){
  SetText (Join-Path (TestDir "package/plugins/$name") "$name.dll") "not runnable: $name fixture"
}
SetText (Join-Path $base 'deps.json') (ConvertTo-Json -Depth 4 @{repo='fixture/local-only';items=@(@{name='fixture'; file='synthetic.zip';sha256=(Get-FileHash $dep).Hash})})
}
$result=[ordered]@{package=$(if ($FullPackage) {"bundle"} else {"synthetic"})}
UseProfile 'foreign'
InitAccounts 'foreign'
$s=Game 'foreign'
$foreign=Join-Path (TestDir 'foreign/game/game/csgo/addons/metamod') 'unrelated.txt'
SetText $foreign 'unrelated addon'
ExpectError { Plugins-Off $s } 'not confirmed'
ExpectError { Play $s } 'not confirmed'
Assert ((Get-Content $foreign -Raw) -eq 'unrelated addon') 'off removed foreign file'
Assert ((Get-Content (CustomPath $s) -Raw) -ceq $origCfg) 'failed preflight changed CFG'
$result.foreignPreserved=$true
UseProfile 'owner'
InitAccounts 'owner'
$s=Game 'owner'
Plugins-On $s
$other=Game 'other'
$foreign=Join-Path (TestDir 'other/game/game/csgo/addons/metamod') 'unrelated.txt'
SetText $foreign 'another installation'
ExpectError { Plugins-Off $other } 'another CS2 folder'
Assert (Test-Path $foreign) 'wrong-game cleanup touched other game'
Assert (Patched (Join-Path (Csgo $s) 'gameinfo.gi')) 'wrong-game cleanup touched owner'
Plugins-Off $s
Plugins-Off $s
AssertRestored $s 'repeat off'
$result.ownerMismatchAndIdempotence=$true
UseProfile 'corrupt'
$s=Game 'corrupt'
SetText $ManifestFile '{'
$state=Status $s
Assert ($state.PluginsOn -and $state.CleanupWarning -and -not $state.CleanupAvailable -and $state.Cs2Path) 'damaged receipt status'
$before=(Get-FileHash (CustomPath $s)).Hash
ExpectError { Plugins-Off $s } '.+'
Assert ((Get-FileHash (CustomPath $s)).Hash -eq $before) 'corrupt receipt cleanup touched CFG'
SetText $ManifestFile '["addons/metamod/old.txt"]'
ExpectError { Plugins-Off $s } 'trusted installation path'
$result.corruptAndLegacyPreserved=$true
UseProfile 'normal'
InitAccounts 'normal'
$s=Game 'normal'
SetText $KeysFile '{"fm_menu":"j"}'
$kA=(Get-FileHash $script:accounts[0].Keys).Hash
$kB=(Get-FileHash $script:accounts[1].Keys).Hash
$script:scenario='overlay-fail'
$timer=[Diagnostics.Stopwatch]::StartNew()
Play $s
$timer.Stop()
AssertRestored $s 'overlay failure'
Assert ($script:eventLog -contains 'wait') 'did not wait after overlay error'
Assert ((Get-FileHash $script:accounts[0].Keys).Hash -eq $kA) 'origin account binds not restored'
Assert ((Get-FileHash $script:accounts[1].Keys).Hash -eq $kB) 'other account binds modified'
Assert (@(Get-ChildItem (Join-Path $Data 'logs') -File -Recurse).Count -eq 1) 'CSS runtime log not retained'
$s.SteamAccount='404'
ExpectError { Pick-Account $s } 'selected Steam account not found'
$result.overlayFailureRestoresPinnedAccount=$true
$result.overlaySessionMs=[int]$timer.Elapsed.TotalMilliseconds
UseProfile 'config-only'
InitAccounts 'config-only'
$s=Game 'config-only';$s.Plugins=$false;$script:scenario='normal'
Play $s
AssertRestored $s 'config-only'
$result.configOnlyRestores=$true

UseProfile 'runtime-files'
InitAccounts 'runtime-files'
$s=Game 'runtime-files';$script:scenario='runtime-files'
SetText $KeysFile '{"fm_menu":"j"}'
Remove-Item -LiteralPath (CustomPath $s) -Force
Play $s
Assert (-not (Test-Path -LiteralPath (CustomPath $s))) 'a CFG absent before Play must remain absent'
Assert (-not (Test-Path -LiteralPath (Join-Path $Data 'custom-cfg-lease.json'))) 'absent CFG lease not cleared'
Assert (-not (Test-Path -LiteralPath (Join-Path (Csgo $s) 'addons'))) 'runtime directories not removed'
Assert (@(Get-ChildItem (Join-Path $Data 'logs') -File -Recurse).Count -eq 5) 'runtime diagnostics were not preserved'
$result.absentCfgAndRuntimeFiles=$true
UseProfile 'start-failure'
InitAccounts 'start-failure'
$s=Game 'start-failure';$script:scenario='fail-start'
ExpectError { Play $s } 'synthetic start failure'
AssertRestored $s 'start failure'
$result.startFailureRestores=$true
UseProfile 'external-edit'
InitAccounts 'external-edit'
$s=Game 'external-edit'
Install-Cfg $s
SetText (CustomPath $s) '// other edit while active'
ExpectError { Plugins-Off $s } 'custom mode config changed'
Assert ((Get-Content -LiteralPath (CustomPath $s) -Raw) -ceq '// other edit while active') 'new CFG edit lost'
Assert (Test-Path -LiteralPath (Join-Path $Data 'custom-cfg-lease.json')) 'original backup lost'
$result.externalCfgEditPreserved=$true
UseProfile 'settings'
SetText $SettingsFile '{"Plugins":"false","Hlae":false,"Cs2Path":{"bad":1},"NetconPort":99999,"LaunchOptions":"-novid"}'
$s=Load-Settings
Assert ($s.Plugins -is [bool] -and $s.Hlae -eq $false -and $s.Cs2Path -eq '' -and $s.NetconPort -eq 0) 'invalid settings were not isolated'
Assert (Test-Path -LiteralPath (Join-Path $Data 'settings.broken.json')) 'invalid file not preserved'
SetText $SettingsFile '{'
$s=Load-Settings
Assert (@(Get-ChildItem -LiteralPath $Data -Filter 'settings.broken*.json').Count -eq 2) 'earlier invalid settings backup overwritten'
SetText $SettingsFile '{"Plugins":false,"NetconPort":2121}'
$s=Load-Settings
Assert ($s.Plugins -eq $false -and $s.NetconPort -eq 2121) 'valid settings changed'
$result.settingsTypeValidation=$true
UseProfile 'migration'
$legacy=TestDir 'migration/legacy'
$null=TestDir 'migration/legacy/recordings/map'
$null=TestDir 'migration/legacy/director/map'
SetText "$legacy/recordings/map/m1.fmr" 'first'
SetText "$legacy/director/map/takes.json" '[]'
Import-OldData $legacy $s
Import-OldData $legacy $s
SetText "$Data/takes/map/takes.json" '[{"Demo":"new"}]'
SetText "$legacy/recordings/map/m2.fmr" 'second'
ExpectError { Import-OldData $legacy $s } 'migration conflict'
Assert (-not (Test-Path "$Data/recordings/map/m2.fmr")) 'partial import before conflict'
Assert ([IO.File]::ReadAllText("$Data/takes/map/takes.json") -eq '[{"Demo":"new"}]') 'journal overwritten'
$result.migrationPreserved=$true
$result | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $Scratch 'results.json') -Encoding UTF8
$result | ConvertTo-Json -Depth 5
