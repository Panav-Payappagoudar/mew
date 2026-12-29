param(
    [string]$PublishDir = "$PSScriptRoot\..\artifacts\publish\win-x64",
    [string]$OutputMsix = "$PSScriptRoot\..\artifacts\installer\MewBrowser-win-x64.msix",
    [string]$ExpectedPublisher = ""
)

$ErrorActionPreference = "Stop"
$manifestSource = Join-Path $PSScriptRoot "Package.appxmanifest"
[xml]$manifestXml = Get-Content -Path $manifestSource -Raw
$manifestPublisher = [string]$manifestXml.Package.Identity.Publisher

if (-not [string]::IsNullOrWhiteSpace($ExpectedPublisher) -and
    -not [string]::Equals($manifestPublisher, $ExpectedPublisher, [System.StringComparison]::Ordinal)) {
    throw "MSIX Package.appxmanifest Identity Publisher ('$manifestPublisher') does not match signing certificate Subject ('$ExpectedPublisher'). Update installer/Package.appxmanifest before building signed MSIX."
}
$kitsRoot = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
$makeappx = Get-ChildItem -Path $kitsRoot -Filter "makeappx.exe" -Recurse -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match '\\x64\\makeappx\.exe$' } |
    Sort-Object FullName -Descending |
    Select-Object -First 1 -ExpandProperty FullName

if (-not $makeappx -or -not (Test-Path $makeappx)) {
    throw "makeappx.exe not found under $kitsRoot"
}

$staging = Join-Path $PSScriptRoot "..\artifacts\msix-staging"
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
New-Item -ItemType Directory -Path $staging -Force | Out-Null

Copy-Item "$PublishDir\*" $staging -Recurse -Force
Get-ChildItem $staging -Filter "*.pdb" -Recurse | Remove-Item -Force
Copy-Item $manifestSource (Join-Path $staging "AppxManifest.xml") -Force

$outDir = Split-Path $OutputMsix -Parent
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
if (Test-Path $OutputMsix) { Remove-Item $OutputMsix -Force }

& $makeappx pack /d $staging /p $OutputMsix /o
if ($LASTEXITCODE -ne 0) {
    throw "makeappx failed with exit code $LASTEXITCODE"
}

$sizeMb = [math]::Round((Get-Item $OutputMsix).Length / 1MB, 2)
Write-Output "Built MSIX: $OutputMsix ($sizeMb MB)"
