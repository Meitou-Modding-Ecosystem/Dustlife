# Dustlife for Meitou: builds the mod folder mod\out\DustlifeMeitou. Author: PZA. GPLv3 or later.
#   .\mod\build.ps1 -MeitouDir <an unpacked Meitou 0.40.0 or newer> [-Check]
# Both DLLs are compiled against the given release. Use the oldest supported one for a release (0.40.0): the references then bind to it
# and to every newer Meitou. -Check also runs the tests, which need the build/gutenstructure submodule. Needs the .NET SDK and Python 3.
param(
    [string]$MeitouDir = "",
    [switch]$Check
)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $here
if (-not $MeitouDir -or -not (Test-Path (Join-Path $MeitouDir "MeitouClient.dll"))) { throw "-MeitouDir must be an unpacked Meitou release (the folder with MeitouClient.dll)" }
$md = [System.IO.Path]::GetFullPath($MeitouDir).TrimEnd('\', '/')

& dotnet build (Join-Path $root "Dustlife\Dustlife.csproj") -c Release -nologo "-p:MeitouDir=$md"
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }
& dotnet build (Join-Path $root "Dustlife.Net\Dustlife.Net.csproj") -c Release -nologo "-p:MeitouDir=$md" "-p:MeitouNetDir=$($md.Replace('\', '/'))/"
if ($LASTEXITCODE -ne 0) { throw "dotnet build of Dustlife.Net failed ($LASTEXITCODE)" }

$stage = Join-Path $here "out\DustlifeMeitou"
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item (Join-Path $root "Dustlife\bin\Release\net11.0\Dustlife.dll") $stage
Copy-Item (Join-Path $root "Dustlife.Net\bin\Release\net11.0\Dustlife.Net.dll") $stage
Copy-Item (Join-Path $root "Dustlife\meitou.json") $stage
& python -I (Join-Path $root "tools\make_data_mod.py") (Join-Path $stage "DustlifeMeitou.mod")
if ($LASTEXITCODE -ne 0) { throw "make_data_mod.py failed ($LASTEXITCODE)" }

Write-Host "staged $stage :"
Get-ChildItem $stage -File | ForEach-Object { Write-Host ("  {0,-24} {1,8} bytes" -f $_.Name, $_.Length) }

if ($Check) {
    if (-not (Test-Path (Join-Path $root "build\gutenstructure\msbuild\Meitou.Frameworks.targets"))) { throw "the tests need: git submodule update --init build/gutenstructure" }
    & dotnet test (Join-Path $root "Dustlife.Tests") -c Release -nologo "-p:MeitouDir=$md"
    if ($LASTEXITCODE -ne 0) { throw "tests failed ($LASTEXITCODE)" }
}
