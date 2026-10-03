# Builds the folder that is carried to the server and installed from.
#
#   <Output>\Setup\MunicipalDiscountWeb.Setup.exe   the installer - self-contained,
#                                                   runs on a machine with no .NET at all
#   <Output>\app\                                   the web app (dotnet publish)
#   <Output>\desktop\                               the manager's desktop app
#   <Output>\ybd\                                   the collection app (MonicipalYBD) + its Python scripts
#   <Output>\SETUP.md                               the install steps
#
# The installer finds app\ and desktop\ by itself, because they sit beside its
# own folder. Nothing here touches the database or installs anything.
#
#   powershell -ExecutionPolicy Bypass -File build_install_package.ps1 -Version 2026.10.1
#
# -Version is the ONE version of the whole package (all three apps + the
# installer), date-based: YYYY.M.N - year, month, and the package number in
# that month. Every app is published with it and shows it; the installer
# records it in the database (tbGAppSettings: InstalledVersion). The package
# lands in <Output>_<Version>, with a VERSION.txt, so two packages never mix.

param(
    [Parameter(Mandatory = $true)]
    [string]$Version,
    [string]$Output = "C:\MunicipalDiscountWeb\InstallPackage"
)

$ErrorActionPreference = 'Stop'

if ($Version -notmatch '^\d{4}\.(1[0-2]|[1-9])\.\d{1,4}$') {
    throw "Version must be YYYY.M.N (e.g. 2026.10.1) - got '$Version'."
}
$Output = "${Output}_$Version"
$versionArgs = @("-p:Version=$Version")

$repos   = Split-Path $PSScriptRoot -Parent
$web     = Join-Path $PSScriptRoot 'MunicipalDiscountWeb\MunicipalDiscountWeb.csproj'
$setup   = Join-Path $PSScriptRoot 'MunicipalDiscountWeb.Setup\MunicipalDiscountWeb.Setup.csproj'
$desktop = Join-Path $repos 'MunicipalDiscount\MunicipalDiscount.csproj'
$ybd     = Join-Path $repos 'MonicipalYBD\MonicipalYBD.csproj'

function Publish([string]$title, [string]$project, [string]$target, [string[]]$extra) {
    Write-Host ""
    Write-Host "=== $title ===" -ForegroundColor Cyan

    # Only the folder this script owns is replaced, never $Output as a whole.
    if (Test-Path $target) { Remove-Item $target -Recurse -Force }

    & dotnet publish $project -c Release -o $target @versionArgs @extra
    if ($LASTEXITCODE -ne 0) { throw "$title - publish failed" }
}

Write-Host "Package version: $Version -> $Output" -ForegroundColor Cyan
New-Item -ItemType Directory -Force $Output | Out-Null

Publish 'Web app' $web (Join-Path $Output 'app') @()

# Self-contained single file: a clean machine has no .NET Desktop Runtime, and
# a framework-dependent installer would not even open there.
Publish 'Installer' $setup (Join-Path $Output 'Setup') @(
    '-r', 'win-x64',
    '--self-contained', 'true',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true',
    '-p:DebugType=none')

Publish 'Desktop app' $desktop (Join-Path $Output 'desktop') @()

Publish 'Collection app (MonicipalYBD)' $ybd (Join-Path $Output 'ybd') @()

# MonicipalYBD's build output does not carry its Python scripts - it looks for
# them at PythonScripts\PythonScripts\Scripts beside its exe, so they go there.
$ybdScripts = Join-Path $Output 'ybd\PythonScripts\PythonScripts\Scripts'
New-Item -ItemType Directory -Force $ybdScripts | Out-Null
Copy-Item (Join-Path $repos 'MonicipalYBD\PythonScripts\PythonScripts\Scripts\*.py') $ybdScripts -Force

Copy-Item (Join-Path $PSScriptRoot 'SETUP.md') $Output -Force

Set-Content -Path (Join-Path $Output 'VERSION.txt') -Encoding UTF8 -Value @(
    "Version: $Version",
    "Built:   $(Get-Date -Format 'dd/MM/yyyy HH:mm')"
)

Write-Host ""
Write-Host "Package ready: $Output (version $Version)" -ForegroundColor Green
