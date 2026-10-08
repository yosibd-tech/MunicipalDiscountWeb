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

#
# The database: the numbered scripts in MonicipalYBD\Database\Migrations go
# into <Output>\Database\Migrations; the installer creates / upgrades the
# database from them. BEFORE anything is published, every object in the
# development database (-DevServer / -DevDatabase, Windows login) must be
# created by one of those scripts - otherwise the build stops, so a package
# can never be missing a table, view, procedure or function. The list of
# expected objects (schema_objects.txt) is written fresh from that database.

param(
    [Parameter(Mandatory = $true)]
    [string]$Version,
    [string]$Output = "C:\MunicipalDiscountWeb\InstallPackage",
    [string]$DevServer = "DESKTOP-MUPUTRI\GORENSQLEXPRESS",
    [string]$DevDatabase = "MunicipalDiscount"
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
$migrations = Join-Path $repos 'MonicipalYBD\Database\Migrations'

# ── database completeness check (before anything is built) ──────────────
# Objects SSMS adds for database diagrams, and the installer's own record
# table, are not part of the system's scripts.
$notScripted = @('sysdiagrams', 'sp_alterdiagram', 'sp_creatediagram', 'sp_dropdiagram',
                 'sp_helpdiagramdefinition', 'sp_helpdiagrams', 'sp_renamediagram',
                 'sp_upgraddiagrams', 'fn_diagramobjects', 'tbDbSchemaVersions')

$scriptFiles = Get-ChildItem $migrations -Filter '*.sql' | Where-Object { $_.Name -match '^\d{4}_.+\.sql$' } | Sort-Object Name
if ($scriptFiles.Count -eq 0) { throw "No migration scripts in $migrations" }

$created = @{}
$createRx = [regex]'(?i)CREATE\s+(?:OR\s+ALTER\s+)?(TABLE|VIEW|PROCEDURE|PROC|FUNCTION)\s+(?:\[?dbo\]?\.)?\[?(\w+)\]?'
foreach ($f in $scriptFiles) {
    foreach ($m in $createRx.Matches([IO.File]::ReadAllText($f.FullName))) { $created[$m.Groups[2].Value.ToLowerInvariant()] = $true }
}

$typeName = @{ 'U' = 'TABLE'; 'V' = 'VIEW'; 'P' = 'PROCEDURE'; 'FN' = 'FUNCTION'; 'IF' = 'FUNCTION'; 'TF' = 'FUNCTION' }
$devConn = New-Object System.Data.SqlClient.SqlConnection("Server=$DevServer;Database=$DevDatabase;Integrated Security=True")
$devConn.Open()
$cmd = $devConn.CreateCommand()
$cmd.CommandText = "SELECT RTRIM(type), name FROM sys.objects WHERE is_ms_shipped = 0 AND type IN ('U','V','P','FN','IF','TF') AND SCHEMA_NAME(schema_id) = 'dbo' ORDER BY type, name"
$rd = $cmd.ExecuteReader()
$devObjects = @()
while ($rd.Read()) { if ($notScripted -notcontains $rd.GetString(1)) { $devObjects += ,@($typeName[$rd.GetString(0)], $rd.GetString(1)) } }
$devConn.Close()

$unscripted = $devObjects | Where-Object { -not $created.ContainsKey($_[1].ToLowerInvariant()) } | ForEach-Object { "$($_[0]) $($_[1])" }
if ($unscripted) {
    throw ("Database objects without a migration script (add a new numbered script to $migrations):`n  " + ($unscripted -join "`n  "))
}
Write-Host "Database check: all $($devObjects.Count) objects in $DevDatabase have a script ($($scriptFiles.Count) scripts)." -ForegroundColor Green

# Every app is told the last script it needs; at startup it refuses a database
# that hasn't had it (DbVersionCheck). Nobody has to update this by hand.
$requiredDbScript = ($scriptFiles | Select-Object -Last 1).Name
$versionArgs += "-p:RequiredDbScript=$requiredDbScript"
Write-Host "Apps require database script: $requiredDbScript" -ForegroundColor Green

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

# The database scripts, and the fresh list of objects the installer verifies.
$pkgMigrations = Join-Path $Output 'Database\Migrations'
if (Test-Path $pkgMigrations) { Remove-Item $pkgMigrations -Recurse -Force }
New-Item -ItemType Directory -Force $pkgMigrations | Out-Null
$scriptFiles | Copy-Item -Destination $pkgMigrations -Force
$devObjects | ForEach-Object { "$($_[0])`tdbo.$($_[1])" } |
    Set-Content -Path (Join-Path $pkgMigrations 'schema_objects.txt') -Encoding UTF8

Copy-Item (Join-Path $PSScriptRoot 'SETUP.md') $Output -Force

Set-Content -Path (Join-Path $Output 'VERSION.txt') -Encoding UTF8 -Value @(
    "Version: $Version",
    "Built:   $(Get-Date -Format 'dd/MM/yyyy HH:mm')"
)

Write-Host ""
Write-Host "Package ready: $Output (version $Version)" -ForegroundColor Green
