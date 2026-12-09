# Builds a single-file exe into <project>\dist (framework-dependent, needs .NET 10 Desktop Runtime).
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$proj = Join-Path $root 'src\DdoddoCapture\DdoddoCapture.csproj'
$dist = Join-Path $root 'dist'
dotnet publish $proj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o $dist
if ($LASTEXITCODE -ne 0) { throw "publish failed ($LASTEXITCODE)" }
Write-Host "output: $dist\DdoddoCapture.exe"

# Portable zip for distribution
$ver = ([xml](Get-Content $proj -Raw -Encoding UTF8)).Project.PropertyGroup.Version
$zip = Join-Path $dist "DdoddoCapture-$ver-win-x64-portable.zip"
Compress-Archive -Path (Join-Path $dist 'DdoddoCapture.exe'), (Join-Path $root 'README.md'), (Join-Path $root 'LICENSE.txt') -DestinationPath $zip -Force
Write-Host "zip: $zip"
Write-Host "sha256: $((Get-FileHash $zip -Algorithm SHA256).Hash)"
