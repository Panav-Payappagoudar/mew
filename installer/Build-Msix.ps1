param(
    [string]$PublishDir = "$PSScriptRoot\..\artifacts\publish\win-x64",
    [string]$OutputMsix = "$PSScriptRoot\..\artifacts\installer\MewBrowser-win-x64.msix"
)

$ErrorActionPreference = "Stop"
$winSdkBin = "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.0.19041.0\x64"
$makeappx = Join-Path $winSdkBin "makeappx.exe"

if (-not (Test-Path $makeappx)) {
    throw "makeappx.exe not found at $makeappx"
}

$staging = Join-Path $PSScriptRoot "..\artifacts\msix-staging"
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
New-Item -ItemType Directory -Path $staging -Force | Out-Null

Copy-Item "$PublishDir\*" $staging -Recurse -Force
Get-ChildItem $staging -Filter "*.pdb" -Recurse | Remove-Item -Force
Copy-Item "$PSScriptRoot\Package.appxmanifest" (Join-Path $staging "AppxManifest.xml") -Force

$outDir = Split-Path $OutputMsix -Parent
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
if (Test-Path $OutputMsix) { Remove-Item $OutputMsix -Force }

& $makeappx pack /d $staging /p $OutputMsix /o
if ($LASTEXITCODE -ne 0) {
    throw "makeappx failed with exit code $LASTEXITCODE"
}

$sizeMb = [math]::Round((Get-Item $OutputMsix).Length / 1MB, 2)
Write-Output "Built MSIX: $OutputMsix ($sizeMb MB)"
