<#
.SYNOPSIS
  The user guide: generates the Reference pages from the app's data (tools/Clikstp.DocGen), then previews the site
  at http://localhost:8000 (rebuilding as you edit), or builds it with -Build (into artifacts\user-guide-site).

.NOTES
  Needs the .NET 10 SDK and Zensical:  pip install zensical==0.1.5   (the version the docs workflow uses)
  Edit the pages in user-guide\. The ones in user-guide\reference\ are generated: change the data instead
  (tools.json, data\avionics, the settings template), or tools\Clikstp.DocGen, and run this again.
#>
[CmdletBinding()]
param([switch] $Build)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Push-Location $repo
try {
    & dotnet run --project (Join-Path $repo 'tools\Clikstp.DocGen')
    if ($LASTEXITCODE -ne 0) { throw 'Generating the Reference pages failed.' }
    if (-not (Get-Command zensical -ErrorAction SilentlyContinue)) { throw 'Zensical not found: pip install zensical==0.1.5' }
    if ($Build) { & zensical build --clean } else { & zensical serve }
    if ($LASTEXITCODE -ne 0) { throw 'Zensical failed.' }
}
finally { Pop-Location }
