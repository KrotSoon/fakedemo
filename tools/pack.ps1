# Package only the listed release files from a clean Git checkout.
param([string]$OutputDir)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$head = (git -C $root rev-parse --verify HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $head -notmatch '\A[0-9a-f]{40}\z') { throw 'not a Git checkout' }
$dirty = @(git -C $root status --porcelain=v1 --untracked-files=normal)
if ($LASTEXITCODE -ne 0 -or $dirty.Count) { throw 'build the release from a clean dedicated checkout' }
$ver = (Get-Content (Join-Path $root 'VERSION') -Raw).Trim()
if ($ver -notmatch '\A\d+\.\d+\.\d+\z') { throw 'invalid VERSION' }
$deps = Get-Content (Join-Path $root 'deps.json') -Raw | ConvertFrom-Json
$archives = @(
  foreach ($item in $deps.items) {
    if ($item.file -notmatch '\A[A-Za-z0-9._+-]+\.zip\z') { throw 'invalid dependency filename' }
    $f = Join-Path $root "deps/$($item.file)"
    if ((Get-FileHash -LiteralPath $f).Hash -ne $item.sha256) { throw "$($item.file): checksum mismatch" }
    $f
  }
)
if (-not $OutputDir) { $OutputDir = Join-Path (Join-Path $root 'dist') ('build-'+$head.Substring(0,8)+'-'+[guid]::NewGuid().ToString('N').Substring(0,8)) }
if (Test-Path -LiteralPath $OutputDir) { throw 'release output directory must be new; no old artifacts were removed' }
$list = @([IO.File]::ReadAllLines((Join-Path $PSScriptRoot 'package-files.txt'),[Text.Encoding]::UTF8) | Where-Object { $_ -and -not $_.StartsWith('#') })
$set = @{}
$generated = @('FakeDemo.exe','overlay/FakeDemoOverlay.exe','overlay/FakeDemoOverlay.exe.config','overlay/menu.html','overlay/WebView2Loader.dll','overlay/Microsoft.Web.WebView2.Core.dll','overlay/Microsoft.Web.WebView2.WinForms.dll','overlay/WebView2-LICENSE.txt',
  'plugins/FakeMimic/FakeMimic.dll','plugins/FakeMimicApi/FakeMimicApi.dll','plugins/FakeDirector/FakeDirector.dll','plugins/FakeWallhack/FakeWallhack.dll')
foreach ($rel in $list) {
  if ($rel -notmatch '\A[^\\:*?"<>|\x00]+\z' -or $rel.StartsWith('/') -or ($rel.Split('/') | Where-Object { $_ -in '', '.', '..' }) -or
      $set.ContainsKey($rel)) { throw "invalid or untracked release entry: $rel" }
  if ($rel -notin $generated) {
    & git -C $root ls-files --error-unmatch -- $rel 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "untracked release input: $rel" }
  }
  $set[$rel]=$true
}
if ($list.Count -lt 64 -or (@($generated | Where-Object { -not $set.ContainsKey($_) })).Count) { throw 'incomplete package whitelist' }
[string[]]$paths = $list
[Array]::Sort($paths,[StringComparer]::Ordinal)
& (Join-Path $PSScriptRoot 'build.ps1')
$products = @(foreach ($rel in $paths) {
  $f = Get-Item -LiteralPath (Join-Path $root $rel) -Force
  if ($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "not a regular build file: $rel" }
  [ordered]@{path=$rel; sha256=(Get-FileHash -LiteralPath $f.FullName).Hash.ToLowerInvariant()}
})
$manifest = ConvertTo-Json -Depth 4 ([ordered]@{schema=1;version=$ver;files=$products})
$null = New-Item -ItemType Directory -Force $OutputDir
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$epoch = [DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
function Add-PackageFile($zip,[string]$source,[string]$name) {
  $e = $zip.CreateEntry($name,'Optimal')
  $e.LastWriteTime = $epoch
  $inputFile = [IO.File]::OpenRead($source)
  try {
    $stream = $e.Open()
    try { $inputFile.CopyTo($stream) } finally { $stream.Dispose() }
  } finally { $inputFile.Dispose() }
}
function New-Package([string]$name,[switch]$Full) {
  $path = Join-Path $OutputDir $name
  $z = [IO.Compression.ZipFile]::Open($path,[IO.Compression.ZipArchiveMode]::Create,[Text.Encoding]::UTF8)
  try {
    foreach ($rel in $paths) {
      Add-PackageFile $z (Join-Path $root $rel) "FakeDemo/$rel"
    }
    $e = $z.CreateEntry('FakeDemo/package-manifest.json','Optimal')
    $e.LastWriteTime = $epoch
    $writer = [IO.StreamWriter]::new($e.Open(),[Text.UTF8Encoding]::new($false))
    try { $writer.Write($manifest.Replace([Environment]::NewLine,"`n")+"`n") } finally { $writer.Dispose() }
    if ($Full) {
      foreach ($f in ($archives | Sort-Object)) {
        Add-PackageFile $z $f "FakeDemo/deps/$(Split-Path -Leaf $f)"
      }
    }
  } finally { $z.Dispose() }
  $path
}
$light = New-Package "FakeDemo-$ver.zip"
$full = New-Package "FakeDemo-$ver-full.zip" -Full
$checks = @(foreach ($a in $light,$full) { "$( (Get-FileHash -LiteralPath $a).Hash.ToLowerInvariant() )  $(Split-Path -Leaf $a)" })
[IO.File]::WriteAllLines((Join-Path $OutputDir 'SHA256SUMS.txt'),[string[]]$checks,[Text.Encoding]::ASCII)
$sdk = (dotnet --version).Trim()
$dotnet = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$csc = Join-Path (Split-Path -Parent $dotnet) "sdk/$sdk/Roslyn/bincore/csc.dll"
$provenance = [ordered]@{
  schema=1; git=$head; version=$ver; dotnet=(dotnet --version); powershell=$PSVersionTable.PSVersion.ToString();
  launcherCompilerHash=(Get-FileHash -LiteralPath $csc).Hash; launcherAutomationHash=(Get-FileHash -LiteralPath ([PSObject].Assembly.Location)).Hash; frameworkReferencePackage='microsoft.netframework.referenceassemblies.net48/1.0.3'; inputs=(Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'package-files.txt')).Hash;
  pinnedDependencies=@($deps.items | Select-Object file,sha256); files=$products; archives=$checks;
}
[IO.File]::WriteAllText((Join-Path $OutputDir 'build-provenance.json'),(ConvertTo-Json -Depth 6 $provenance))
$light
$full
