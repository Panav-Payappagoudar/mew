<#
.SYNOPSIS
    Generates a CycloneDX 1.5 JSON SBOM for the shipping Mew Browser application (Browser/Browser.csproj),
    including transitive .NET NuGet dependencies and documented external/native runtime components.
#>
param(
    [string]$ProjectPath = "Browser\Browser.csproj",
    [string]$OutputPath = "artifacts\installer\sbom-cyclonedx.json",
    [string]$AppVersion = "1.4.2",
    [string]$InnoSetupVersion = "6.7.1"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$rawJson = dotnet list $ProjectPath package --include-transitive --format json | Out-String
if ($LASTEXITCODE -ne 0) {
    throw "dotnet list package failed with exit code $LASTEXITCODE"
}

$graph = $rawJson | ConvertFrom-Json
$componentsByBomRef = [ordered]@{}
$rootDependsOn = New-Object System.Collections.Generic.List[string]

foreach ($proj in $graph.projects) {
    foreach ($fw in $proj.frameworks) {
        $allPkgs = @()
        if ($fw.PSObject.Properties["topLevelPackages"] -and $fw.topLevelPackages) {
            $allPkgs += $fw.topLevelPackages
        }
        if ($fw.PSObject.Properties["transitivePackages"] -and $fw.transitivePackages) {
            $allPkgs += $fw.transitivePackages
        }

        foreach ($pkg in $allPkgs) {
            $id = [string]$pkg.id
            $ver = [string]$pkg.resolvedVersion
            if ([string]::IsNullOrWhiteSpace($id) -or [string]::IsNullOrWhiteSpace($ver)) { continue }
            $purl = "pkg:nuget/$id@$ver"
            if (-not $componentsByBomRef.Contains($purl)) {
                $componentsByBomRef[$purl] = [ordered]@{
                    type      = "library"
                    "bom-ref" = $purl
                    name      = $id
                    version   = $ver
                    purl      = $purl
                    scope     = "required"
                }
            }
            if (-not $rootDependsOn.Contains($purl)) {
                $rootDependsOn.Add($purl)
            }
        }
    }
}

$eSqlitePkg = $componentsByBomRef.Values | Where-Object { $_.name -eq "SQLitePCLRaw.lib.e_sqlite3" } | Select-Object -First 1
if (-not $eSqlitePkg -or [string]::IsNullOrWhiteSpace($eSqlitePkg.version)) {
    throw "Required shipping package 'SQLitePCLRaw.lib.e_sqlite3' was not found in $ProjectPath dependency graph."
}
$eSqliteVer = [string]$eSqlitePkg.version

$webView2Pkg = $componentsByBomRef.Values | Where-Object { $_.name -eq "Microsoft.Web.WebView2" } | Select-Object -First 1
if (-not $webView2Pkg -or [string]::IsNullOrWhiteSpace($webView2Pkg.version)) {
    throw "Required shipping package 'Microsoft.Web.WebView2' was not found in $ProjectPath dependency graph."
}
$webView2Ver = [string]$webView2Pkg.version

# Document native / external runtime components outside NuGet transitive closure
$runtimeComponents = @(
    [ordered]@{
        type        = "application"
        "bom-ref"   = "runtime:microsoft-edge-webview2-evergreen"
        name        = "Microsoft Edge WebView2 Evergreen Runtime"
        version     = "evergreen-system"
        description = "System-installed Chromium/WebView2 Evergreen rendering runtime (prerequisite on target Windows 10/11 host)."
    },
    [ordered]@{
        type        = "library"
        "bom-ref"   = "native:webview2loader-$webView2Ver"
        name        = "WebView2Loader.dll"
        version     = $webView2Ver
        description = "Native WebView2 loader DLL bundled from Microsoft.Web.WebView2@$webView2Ver."
    },
    [ordered]@{
        type        = "framework"
        "bom-ref"   = "runtime:dotnet-10-desktop"
        name        = ".NET 10 Desktop Runtime (win-x64)"
        version     = "10.0.x"
        description = "Bundled in MewBrowserSetup-Standalone-win-x64.exe; system-installed prerequisite for Lightweight installer."
    },
    [ordered]@{
        type        = "framework"
        "bom-ref"   = "runtime:windows-app-sdk-2.7.2"
        name        = "Microsoft Windows App SDK Runtime"
        version     = "2.7.2"
        description = "Bundled in Standalone and MSIX dependency graph; system-installed prerequisite for Lightweight installer."
    },
    [ordered]@{
        type        = "library"
        "bom-ref"   = "native:e_sqlite3-$eSqliteVer"
        name        = "SQLite native engine (e_sqlite3)"
        version     = $eSqliteVer
        description = "Bundled native SQLite engine via SQLitePCLRaw.lib.e_sqlite3@$eSqliteVer."
    },
    [ordered]@{
        type        = "application"
        "bom-ref"   = "tooling:innosetup-$InnoSetupVersion"
        name        = "Inno Setup"
        version     = $InnoSetupVersion
        scope       = "excluded"
        description = "Installer packaging tool used in CI release build pipeline."
    }
)

foreach ($rc in $runtimeComponents) {
    $componentsByBomRef[$rc["bom-ref"]] = $rc
    $rootDependsOn.Add($rc["bom-ref"])
}

$rootRef = "pkg:generic/mew-browser@$AppVersion"
$bom = [ordered]@{
    bomFormat    = "CycloneDX"
    specVersion  = "1.5"
    serialNumber = "urn:uuid:" + ([guid]::NewGuid().ToString())
    version      = 1
    metadata     = [ordered]@{
        timestamp = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
        tools     = @(
            [ordered]@{
                vendor  = "Mew Project"
                name    = "generate-cyclonedx-sbom.ps1"
                version = "1.0.0"
            }
        )
        component = [ordered]@{
            type      = "application"
            "bom-ref" = $rootRef
            name      = "Mew Browser"
            version   = $AppVersion
            licenses  = @(
                [ordered]@{
                    license = [ordered]@{
                        id = "MIT"
                    }
                }
            )
        }
    }
    components   = @($componentsByBomRef.Values)
    dependencies = @(
        [ordered]@{
            ref       = $rootRef
            dependsOn = @($rootDependsOn)
        }
    )
}

$parentDir = Split-Path -Path $OutputPath -Parent
if (-not [string]::IsNullOrWhiteSpace($parentDir)) {
    New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
}
$bomJson = $bom | ConvertTo-Json -Depth 10
Set-Content -Path $OutputPath -Encoding UTF8 -Value $bomJson

# Validate generated SBOM integrity
if ($bom.bomFormat -ne "CycloneDX" -or $bom.specVersion -ne "1.5") {
    throw "Invalid CycloneDX header in generated SBOM."
}
if ($bom.metadata.component.licenses[0].license.id -ne "MIT") {
    throw "SBOM license metadata must remain MIT while LICENSE is MIT."
}
if ($bomJson -match 'xunit|Microsoft\.NET\.Test\.Sdk|Newtonsoft\.Json|coverlet') {
    throw "Test-only dependency leaked into shipping CycloneDX SBOM!"
}
if (-not ($componentsByBomRef.Contains("native:e_sqlite3-$eSqliteVer") -and $componentsByBomRef.Contains("native:webview2loader-$webView2Ver"))) {
    throw "Missing required native runtime entries in CycloneDX SBOM."
}

Write-Output "Generated & validated CycloneDX 1.5 SBOM with $($componentsByBomRef.Count) components (e_sqlite3=$eSqliteVer, WebView2Loader=$webView2Ver) at $OutputPath"
