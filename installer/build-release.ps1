<#
.SYNOPSIS
  Builds a CLIKSTP release: publishes the app and ClikstpRecon (self-contained, win-x64), gathers the MSFS add-on
  packages, the licences and the optional firmware into artifacts\stage, then compiles the Inno Setup installer and
  zips the same files for people who'd rather not run an installer.

.EXAMPLE
  .\installer\build-release.ps1 -Version 0.9.0 -Bridge C:\Downloads\clikstp-bridge-0.6.0.zip -XPlanePlugin C:\Downloads\ClikstpPanel_v0.2.0_win.zip -Firmware C:\qmk\doio_kb16_clikstp.bin

.NOTES
  Needs, on Windows:
    - the .NET 10 SDK
    - the MSFS 2024 SDK (SimConnect: found through MSFS2024_SDK or C:\MSFS 2024 SDK, as for any build); both SimConnect
      DLLs go out with the release and are checked for below
    - Inno Setup 7 (6.3 or later also works): ISCC.exe on PATH or in its default folder; -NoInstaller skips it
  The WASM bridge is built in its own repository (clikstp-wasm); pass its package (the folder with manifest.json, or
  the release zip) with -Bridge, or put it in wasm\community-export\Community\. The toolbar panel comes from
  community-export\Community\clikstp-panel.zip (the MSFS package export), or -Panel. The X-Plane 12 panel plugin
  is also built in its own repository (clikstp-xplane-panel): pass its Windows release zip (ClikstpPanel_v*_win.zip)
  or its CLIKSTP folder with -XPlanePlugin, or -NoXPlane.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)] [string] $Version,
    [string] $Bridge,
    [string] $Panel,
    [string] $XPlanePlugin,
    [string] $Firmware,
    [string] $SourceUrl = 'https://github.com/dishboy3947/CLIKSTP',
    [switch] $NoBridge,
    [switch] $NoXPlane,
    [switch] $NoInstaller
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $repo 'artifacts'
$stage = Join-Path $artifacts 'stage'
$msfs = Join-Path $stage 'msfs'

function Step($text) { Write-Host "== $text" -ForegroundColor Cyan }

if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3 (got '$Version')." }

Step "Clean $stage"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage, $msfs | Out-Null

# ---- the app and ClikstpRecon --------------------------------------------------------------------------------------
$publish = @('-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', "-p:Version=$Version",
             '-p:DebugType=None', '-p:DebugSymbols=false', '-o', $stage)
foreach ($project in 'src\Clikstp.App', 'src\Clikstp.Recon') {
    Step "Publish $project"
    & dotnet publish (Join-Path $repo $project) @publish
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish $project failed." }
}

foreach ($dll in 'SimConnect.dll', 'Microsoft.FlightSimulator.SimConnect.dll') {
    if (-not (Test-Path (Join-Path $stage $dll))) {
        throw "$dll isn't in the published app. Install the MSFS 2024 SDK (or set SimConnectLibDir) and build again."
    }
}

# ---- MSFS add-on packages ------------------------------------------------------------------------------------------
# A package is a folder with a manifest.json; it may come as that folder, a zip of it, or a folder holding it.
function Add-Package([string] $from, [string] $what) {
    $tmp = $null
    if ($from -like '*.zip') {
        $tmp = Join-Path $artifacts ("unzip-" + [guid]::NewGuid().ToString('N'))
        # .NET's extractor, which also takes the backslash paths some MSFS tools write into zips.
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [System.IO.Compression.ZipFile]::ExtractToDirectory($from, $tmp)
        $from = $tmp
    }
    $manifests = @(Get-ChildItem -Path $from -Filter manifest.json -Recurse -File)
    if ($manifests.Count -ne 1) { throw "$what`: expected one package (one manifest.json) in $from, found $($manifests.Count)." }
    $package = $manifests[0].Directory
    $version = (Get-Content $manifests[0].FullName -Raw | ConvertFrom-Json).package_version
    Copy-Item $package.FullName (Join-Path $msfs $package.Name) -Recurse
    Write-Host "   $what`: $($package.Name) $version"
    if ($tmp) { Remove-Item $tmp -Recurse -Force }
}

Step 'MSFS add-on packages'
if (-not $Panel) { $Panel = Join-Path $repo 'community-export\Community\clikstp-panel.zip' }
if (-not (Test-Path $Panel)) { throw "No toolbar panel package at ${Panel}: export it from the MSFS project, or pass -Panel." }
Add-Package $Panel 'toolbar panel'
if (-not $NoBridge) {
    if (-not $Bridge) {
        $Bridge = Get-ChildItem (Join-Path $repo 'wasm\community-export\Community') -ErrorAction SilentlyContinue |
                  Select-Object -First 1 -ExpandProperty FullName
    }
    if (-not $Bridge) { throw 'No WASM bridge package: pass -Bridge (folder or zip from the clikstp-wasm release), or -NoBridge.' }
    Add-Package $Bridge 'WASM bridge'
}

# ---- X-Plane 12 panel plugin: the CLIKSTP folder (with 64\win.xpl) goes to stage\xplane\CLIKSTP -----------------
if (-not $NoXPlane) {
    Step 'X-Plane plugin'
    if (-not $XPlanePlugin) { throw 'No X-Plane plugin: pass -XPlanePlugin (ClikstpPanel_v*_win.zip, or its CLIKSTP folder), or -NoXPlane.' }
    $from = $XPlanePlugin
    $tmp = $null
    if ($from -like '*.zip') {
        $tmp = Join-Path $artifacts ("unzip-" + [guid]::NewGuid().ToString('N'))
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [System.IO.Compression.ZipFile]::ExtractToDirectory($from, $tmp)
        $from = $tmp
    }
    $xpl = @(Get-ChildItem -Path $from -Filter win.xpl -Recurse -File | Where-Object { $_.Directory.Name -eq '64' })
    if ($xpl.Count -ne 1) { throw "Expected one 64\win.xpl in $XPlanePlugin, found $($xpl.Count)." }
    $plugin = $xpl[0].Directory.Parent
    $xplane = Join-Path $stage 'xplane'
    New-Item -ItemType Directory -Force -Path $xplane | Out-Null
    Copy-Item $plugin.FullName (Join-Path $xplane 'CLIKSTP') -Recurse
    Write-Host "   $($plugin.Name) from $XPlanePlugin"
    if ($tmp) { Remove-Item $tmp -Recurse -Force }
}

# ---- licences ------------------------------------------------------------------------------------------------------
Step 'Licences'
Copy-Item (Join-Path $repo 'LICENSE') (Join-Path $stage 'LICENSE.txt')
Copy-Item (Join-Path $repo 'THIRD-PARTY-NOTICES.md') $stage
Copy-Item (Join-Path $repo 'licenses') (Join-Path $stage 'licenses') -Recurse
# The .NET runtime ships inside a self-contained app, so its licence and notices go with it.
$dotnetRoot = Split-Path -Parent (Get-Command dotnet).Source
$dotnetLicences = Join-Path $stage 'licenses\dotnet'
New-Item -ItemType Directory -Force -Path $dotnetLicences | Out-Null
foreach ($file in 'LICENSE.txt', 'ThirdPartyNotices.txt') {
    $path = Join-Path $dotnetRoot $file
    if (-not (Test-Path $path)) { throw ".NET's $file wasn't found in $dotnetRoot." }
    Copy-Item $path $dotnetLicences
}

# ---- firmware (GPL-2.0-or-later: its source goes with it, or a written offer of where it is) ------------------------
if ($Firmware) {
    Step 'Firmware'
    $fw = Join-Path $stage 'firmware'
    New-Item -ItemType Directory -Force -Path $fw | Out-Null
    Copy-Item $Firmware $fw
    Copy-Item (Join-Path $repo 'firmware\LICENSE') (Join-Path $fw 'LICENSE.txt')
    Copy-Item (Join-Path $repo 'firmware\README.md') (Join-Path $fw 'README.md')
    # The keymap's own source, and where QMK's is.
    Compress-Archive -Path (Join-Path $repo 'firmware\*') -DestinationPath (Join-Path $fw 'clikstp-firmware-source.zip')
    @"
CLIKSTP firmware $Version for the DOIO KB16 rev2
================================================

$(Split-Path -Leaf $Firmware) is QMK firmware, licensed under the GNU General Public License, version 2 or later
(LICENSE.txt). The CLIKSTP keymap's source is in clikstp-firmware-source.zip, and at
$SourceUrl (tag v$Version, folder firmware). QMK itself is at https://github.com/qmk/qmk_firmware.
How to build and flash it: README.md.
"@ | Set-Content -Encoding UTF8 (Join-Path $fw 'SOURCE.txt')
}

# ---- installer and zip ---------------------------------------------------------------------------------------------
if (-not $NoInstaller) {
    Step 'Inno Setup'
    $iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
    if (-not $iscc) {
        # Inno Setup 7 first (it installs beside 6), then 6; per machine or per user.
        $iscc = foreach ($v in '7', '6') {
                    "$env:ProgramFiles\Inno Setup $v\ISCC.exe"
                    "${env:ProgramFiles(x86)}\Inno Setup $v\ISCC.exe"
                    "$env:LOCALAPPDATA\Programs\Inno Setup $v\ISCC.exe"
                }
        $iscc = $iscc | Where-Object { Test-Path $_ } | Select-Object -First 1
    }
    if (-not $iscc) { throw 'ISCC.exe (Inno Setup 7, or 6.3 or later) not found. Install it, or use -NoInstaller.' }
    & $iscc "/DAppVersion=$Version" "/DStageDir=$stage" "/DOutDir=$artifacts" (Join-Path $PSScriptRoot 'clikstp.iss')
    if ($LASTEXITCODE -ne 0) { throw 'ISCC failed.' }
}

Step 'Zip'
$zip = Join-Path $artifacts "CLIKSTP-$Version-win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip

Step 'Done'
Get-ChildItem $artifacts -File | Where-Object { $_.Name -like "*$Version*" } | ForEach-Object { Write-Host "   $($_.FullName)" }
