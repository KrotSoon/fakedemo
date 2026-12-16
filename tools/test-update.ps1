param([Parameter(Mandatory=$true)][string]$Scratch)
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $Scratch){throw 'Scratch must not exist'}
$null=New-Item -ItemType Directory -Path $Scratch
$Scratch=(Resolve-Path -LiteralPath $Scratch).Path
$repo=Split-Path -Parent $PSScriptRoot
$env:FAKEDEMO_DATA=Join-Path $Scratch 'profile'
$null=New-Item -ItemType Directory $env:FAKEDEMO_DATA
. (Join-Path $repo 'fakedemo.ps1')
function Assert($truth,[string]$message){if(-not $truth){throw $message}}
function Fails([scriptblock]$do,[string]$re){$e='';try{& $do}catch{$e=$_.Exception.Message};Assert ($e -match $re) "expected $re, got $e"}
function Need-Closed {}
function Log($m){Write-Host $m}
function New-TestDir([string]$name){$p=Join-Path $Scratch $name;$null=New-Item -ItemType Directory $p;$p}
function Text([string]$path,[string]$text){[IO.File]::WriteAllText($path,$text)}
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$list=[IO.File]::ReadAllLines((Join-Path $PSScriptRoot 'package-files.txt'),[Text.Encoding]::UTF8) | Where-Object {$_ -and -not $_.StartsWith('#')}
function Make-Zip([string]$name,[string]$internalVersion,[switch]$Incomplete) {
 $path=Join-Path $Scratch "$name.zip"
 $z=[IO.Compression.ZipFile]::Open($path,[IO.Compression.ZipArchiveMode]::Create)
 try {
   $rows=@(foreach($p in $list){
     if($Incomplete -and $p -eq 'overlay/menu.html'){continue}
     $text=if($p -eq 'VERSION'){$internalVersion}else{"new bytes for $p"}
     [byte[]]$bytes=[Text.Encoding]::UTF8.GetBytes($text)
     $stream=$z.CreateEntry("FakeDemo/$p").Open()
     try{$stream.Write($bytes,0,$bytes.Length)}finally{$stream.Dispose()}
     @{path=$p;sha256=(Text-Digest $bytes)}
   })
   $m=@{schema=1;version=$internalVersion;files=$rows}|ConvertTo-Json -Depth 5
   $wr=[IO.StreamWriter]::new($z.CreateEntry('FakeDemo/package-manifest.json').Open())
   try{$wr.Write($m)}finally{$wr.Dispose()}
 }finally{$z.Dispose()}
 $path
}
function UseInstall([string]$n) {
 $script:Here=New-TestDir $n
 $null=New-Item -ItemType Directory (Join-Path $Here 'overlay')
 Text (Join-Path $Here 'VERSION') '0.13.0'
 Text (Join-Path $Here 'README.md') 'old readme'
 Text (Join-Path $Here 'FakeDemo.exe') 'old exe'
 Text (Join-Path $Here 'overlay/menu.html') 'old html'
 Text (Join-Path $Here 'local-note.txt') 'user file'
 Text (Join-Path $Data 'keys.json') '{"fm_menu":"j"}'
}
function OldFilesStillPresent {
 Assert ((Get-Content (Join-Path $Here 'VERSION') -Raw) -eq '0.13.0') 'old VERSION changed'
 Assert ((Get-Content (Join-Path $Here 'README.md') -Raw) -eq 'old readme') 'old README changed'
 Assert ((Get-Content (Join-Path $Here 'FakeDemo.exe') -Raw) -eq 'old exe') 'old EXE changed'
 Assert ((Get-Content (Join-Path $Here 'overlay/menu.html') -Raw) -eq 'old html') 'old HTML changed'
 Assert ((Get-Content (Join-Path $Here 'local-note.txt') -Raw) -eq 'user file') 'user file changed'
 Assert ((Get-Content (Join-Path $Data 'keys.json') -Raw) -eq '{"fm_menu":"j"}') 'profile changed'
 Assert (-not (Test-Path (Join-Path $Here 'game/cfg/fd.cfg'))) 'new CFG survived rollback'
 Assert (-not (Test-Path (Join-Path $Here '.fakedemo-update'))) 'unexpected recovery folder'
}
function UseRelease([string]$p,[string]$digest='') {
 $script:release=[pscustomobject]@{Version='0.13.1';Url=([uri]$p).AbsoluteUri;Sha256=$(if($digest){$digest}else{(Get-FileHash $p).Hash})}
}
$realLatest=(Get-Command Latest-Release).ScriptBlock
$repoName='KrotSoon/fakedemo'
$base="https://github.com/$repoName/releases/download/v0.13.1"
UseInstall 'asset-selection'
Text (Join-Path $Here 'deps.json') ('{"repo":"'+$repoName+'"}')
function Invoke-RestMethod {param($Uri,$Headers) $script:apiResult}
$script:apiResult=[pscustomobject]@{tag_name='v0.13.1';body='fixture';assets=@(
  [pscustomobject]@{name='FakeDemo-notes.zip';browser_download_url="$base/FakeDemo-notes.zip"},
  [pscustomobject]@{name='FakeDemo-0.13.1-full.zip';browser_download_url="$base/FakeDemo-0.13.1-full.zip"},
  [pscustomobject]@{name='FakeDemo-0.13.1.zip';browser_download_url="$base/FakeDemo-0.13.1.zip";digest=('sha256:'+('1'*64))}
)}
$a=& $realLatest
Assert ($a.Url -ceq "$base/FakeDemo-0.13.1.zip" -and $a.Sha256 -eq ('1'*64)) 'incorrect release asset'
$script:apiResult.assets+=,$script:apiResult.assets[-1]
Fails {& $realLatest} 'unambiguous'
function Latest-Release { $script:release }
$valid=Make-Zip 'complete' '0.13.1'
$partial=Make-Zip 'incomplete' '0.13.1' -Incomplete
$oldZip=Make-Zip 'wrong-version' '0.13.0'
UseInstall 'checksum'
UseRelease $valid ('0'*64)
Fails {Update} 'SHA-256 mismatch';OldFilesStillPresent
UseInstall 'incomplete';UseRelease $partial
Fails {Update} 'missing overlay/menu.html';OldFilesStillPresent
UseInstall 'wrong-version';UseRelease $oldZip
Fails {Update} 'VERSION does not match';OldFilesStillPresent
$realInstall=(Get-Command Install-UpdateFile).ScriptBlock
function Install-UpdateFile($source,$destination,$backup) {
 if($script:fault -and (Split-Path -Leaf $destination) -eq 'VERSION'){throw 'fixture forced write failure after EXE'}
 & $realInstall $source $destination $backup
}
UseInstall 'rollback';UseRelease $valid
$script:fault=$true
Fails {Update} 'forced write failure';OldFilesStillPresent
$script:fault=$false
UseInstall 'interrupted';UseRelease $valid
$work=Join-Path $Here '.fakedemo-update'
$null=New-Item -ItemType Directory (Join-Path $work 'backup') -Force
$null=New-Item -ItemType Directory (Join-Path $work 'stage') -Force
Text (Join-Path $work 'owner') 'FakeDemo-owned update workspace v1'
Text (Join-Path $work 'journal.json') '{"Schema":1,"Committed":false,"Files":[{"Path":"README.md","Existed":true},{"Path":"CHANGELOG.md","Existed":false}]}'
Text (Join-Path $work 'backup/README.md') 'old readme'
Text (Join-Path $Here 'README.md') 'interrupted readme'
Text (Join-Path $Here 'CHANGELOG.md') 'interrupted new file'
Repair-Update $work
Clear-UpdateWork $work
OldFilesStillPresent
Assert (-not (Test-Path (Join-Path $Here 'CHANGELOG.md'))) 'interrupted addition was not recovered'
UseInstall 'success';UseRelease $valid
$sw=[Diagnostics.Stopwatch]::StartNew()
Update
$sw.Stop()
Assert ((Get-Content (Join-Path $Here 'VERSION') -Raw) -eq '0.13.1') 'update did not commit'
Assert ((Get-Content (Join-Path $Here 'local-note.txt') -Raw) -eq 'user file') 'user file not kept'
Assert ((Get-Content (Join-Path $Data 'keys.json') -Raw) -eq '{"fm_menu":"j"}') 'keys not kept'
Assert (-not (Test-Path (Join-Path $Here '.fakedemo-update'))) 'transaction not removed'
UseInstall 'competing';UseRelease $valid
$syncFile=Join-Path $Scratch 'child-owns-mutex'
$job=Start-Job -ScriptBlock {param($name,$signal)
  $m=[Threading.Mutex]::new($false,$name);$null=$m.WaitOne()
  try{[IO.File]::WriteAllText($signal,'held');Start-Sleep -Seconds 10}finally{$m.ReleaseMutex();$m.Dispose()}
} -ArgumentList @("Local\FakeDemo.Update.$(Text-Digest ([Text.Encoding]::UTF8.GetBytes($Here.ToUpperInvariant())))",$syncFile)
try {
  $end=(Get-Date).AddSeconds(8)
  while(-not (Test-Path $syncFile) -and (Get-Date) -lt $end){Start-Sleep -Milliseconds 100}
  Assert (Test-Path $syncFile) 'mutex fixture did not start'
  Fails {Update} 'already running'
  Fails {Play (Default-Settings)} 'another Play session is in progress'
  OldFilesStillPresent
} finally { Stop-Job $job; Remove-Job $job }
$result=[ordered]@{exactAsset=$true;duplicateRejected=$true;shaMismatchPreserved=$true;incompletePreserved=$true;wrongVersionPreserved=$true;writeFailureRollback=$true;interruptionRecovery=$true;validUpdatePreservesUserFiles=$true;parallelBlocked=$true;fixtureUpdateMs=[int]$sw.Elapsed.TotalMilliseconds}
$result|ConvertTo-Json|Set-Content (Join-Path $Scratch 'results.json') -Encoding UTF8
$result|ConvertTo-Json
