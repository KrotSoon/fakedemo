# Deterministic launcher build with the same SDK as the other managed binaries.
# Run this under Windows PowerShell 5.1 so the application targets its SMA.
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Desktop') { throw 'build FakeDemo.exe with Windows PowerShell 5.1' }
$root = Split-Path -Parent $PSScriptRoot
$ver = (Get-Content -LiteralPath (Join-Path $root 'VERSION') -Raw).Trim()
if ($ver -notmatch '\A\d+\.\d+\.\d+\z') { throw 'invalid launcher version' }
$sdk = (dotnet --version).Trim()
if ($LASTEXITCODE -ne 0) { throw 'pinned .NET SDK not found' }
$dotnet = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$csc = Join-Path (Split-Path -Parent $dotnet) "sdk/$sdk/Roslyn/bincore/csc.dll"
$sma = [PSObject].Assembly.Location
$cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget/packages' }
$framework = Join-Path $cache 'microsoft.netframework.referenceassemblies.net48/1.0.3/build/.NETFramework/v4.8'
if (-not (Test-Path -LiteralPath $csc -PathType Leaf) -or -not (Test-Path -LiteralPath (Join-Path $framework 'mscorlib.dll') -PathType Leaf)) {
  throw 'restore the pinned SDK and .NET Framework 4.8 reference assemblies first'
}
$obj = Join-Path $root 'src/Launcher/obj/fakedemo-build'
$null = New-Item -ItemType Directory -Force $obj
$info = Join-Path $obj 'FakeDemo.AssemblyInfo.cs'
@"
[assembly: System.Reflection.AssemblyTitle("FakeDemo")]
[assembly: System.Reflection.AssemblyProduct("FakeDemo")]
[assembly: System.Reflection.AssemblyDescription("FakeDemo launcher for CS2")]
[assembly: System.Reflection.AssemblyVersion("$ver.0")]
[assembly: System.Reflection.AssemblyFileVersion("$ver.0")]
"@ | Set-Content -LiteralPath $info -Encoding UTF8
$refs = foreach ($assembly in 'mscorlib.dll','System.dll','System.Core.dll','System.Windows.Forms.dll') {
  "/reference:$(Join-Path $framework $assembly)"
}
$flags = @('/nologo','/noconfig','/nostdlib+','/target:winexe','/langversion:5','/optimize+','/deterministic+',
    "/pathmap:$root=/_/FakeDemo", "/out:$(Join-Path $root 'FakeDemo.exe')",
    "/win32icon:$(Join-Path $root 'assets/FakeDemo.ico')", "/reference:$sma") + @($refs)
& $dotnet exec $csc @flags (Join-Path $root 'src/Launcher/FakeDemo.cs') $info
if ($LASTEXITCODE) { throw 'FakeDemo.exe build failed' }
Write-Host 'FakeDemo.exe built deterministically'
