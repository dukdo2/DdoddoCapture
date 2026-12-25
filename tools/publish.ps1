param([switch]$Installer)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$proj = Join-Path $root 'src\DdoddoCapture\DdoddoCapture.csproj'
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
dotnet publish $proj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:PublishReadyToRun=true -p:DebugType=none -o $dist
if ($LASTEXITCODE -ne 0) { throw "publish failed ($LASTEXITCODE)" }
Write-Host "output: $dist\DdoddoCapture.exe (self-contained, win-x64)"
$ver = ([xml](Get-Content $proj -Raw -Encoding UTF8)).Project.PropertyGroup.Version
$zip = Join-Path $dist "DdoddoCapture-$ver-win-x64-portable.zip"
Compress-Archive -Path (Join-Path $dist 'DdoddoCapture.exe'), (Join-Path $root 'README.md'), (Join-Path $root 'LICENSE.txt') -DestinationPath $zip -Force
Write-Host "zip: $zip"
Write-Host "sha256: $((Get-FileHash $zip -Algorithm SHA256).Hash)"
if ($Installer) {
    $isccCandidates = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe')
    )
    $iscc = $null
    foreach ($candidate in $isccCandidates) {
        try { if (Test-Path -LiteralPath $candidate) { $iscc = $candidate; break } } catch { }
    }
    if (-not $iscc) { throw 'Inno Setup 6 ISCC.exe was not found in standard install locations.' }
    $iss = Join-Path $root 'installer\DdoddoCapture.iss'
    & $iscc $iss
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed ($LASTEXITCODE)" }
    $setup = Join-Path $dist "DdoddoCapture-$ver-setup.exe"
    Write-Host "installer: $setup"
    Write-Host "sha256: $((Get-FileHash $setup -Algorithm SHA256).Hash)"
}
