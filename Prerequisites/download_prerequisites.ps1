# Downloads the package prerequisites into one folder, to be copied onto the
# USB drive next to the installation package. On the new computer, run
# check_prerequisites.bat from that folder: it checks each item and installs
# what is missing from these files.
#
#   powershell -ExecutionPolicy Bypass -File download_prerequisites.ps1 [-Output C:\MunicipalDiscountWeb\Prerequisites]
#
# Python is 3.13 x64 to match the libraries downloaded here (pip wheels are
# per Python version). Links checked 2026-11-22; ODBC 17 = 17.11.1.1.

param([string]$Output = 'C:\MunicipalDiscountWeb\Prerequisites')

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # Invoke-WebRequest is very slow with the progress bar
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

New-Item -ItemType Directory -Force $Output | Out-Null

$files = @(
    @{ Name = 'dotnet-hosting-8-win.exe';                Url = 'https://aka.ms/dotnet/8.0/dotnet-hosting-win.exe' },
    @{ Name = 'windowsdesktop-runtime-8-win-x64.exe';    Url = 'https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe' },
    @{ Name = 'python-3.13.5-amd64.exe';                 Url = 'https://www.python.org/ftp/python/3.13.5/python-3.13.5-amd64.exe' },
    @{ Name = 'vc_redist.x64.exe';                       Url = 'https://aka.ms/vc14/vc_redist.x64.exe' },
    @{ Name = 'msodbcsql17_x64.msi';                     Url = 'https://go.microsoft.com/fwlink/?linkid=2361646' }
)

foreach ($f in $files) {
    $target = Join-Path $Output $f.Name
    Write-Host "Downloading $($f.Name) ..." -ForegroundColor Cyan
    Invoke-WebRequest -Uri $f.Url -OutFile $target -UseBasicParsing
    Write-Host ("  {0:N1} MB" -f ((Get-Item $target).Length / 1MB)) -ForegroundColor Green
}

# Python libraries as wheels for Python 3.13 / 64-bit Windows, so the new
# computer installs them without internet. Pinned to the versions the scripts
# run with on the development machine (pandas 3 changed behaviour); update
# these together with the development machine.
$pinned = @('pandas==2.3.0', 'numpy==2.3.1', 'openpyxl==3.1.5', 'pyodbc==5.2.0', 'xlrd==2.0.2')
$pkgDir = Join-Path $Output 'python-packages'
if (Test-Path $pkgDir) { Remove-Item $pkgDir -Recurse -Force }
New-Item -ItemType Directory -Force $pkgDir | Out-Null
Write-Host "Downloading Python libraries ($($pinned -join ', ')) ..." -ForegroundColor Cyan
& py -m pip download @pinned -d $pkgDir `
    --only-binary=:all: --platform win_amd64 --python-version 3.13 --implementation cp --quiet
if ($LASTEXITCODE -ne 0) { throw 'pip download failed' }
Write-Host ("  {0} files" -f (Get-ChildItem $pkgDir -File).Count) -ForegroundColor Green

# The check / install scripts travel with the files.
Copy-Item (Join-Path $PSScriptRoot 'check_prerequisites.bat') $Output -Force
Copy-Item (Join-Path $PSScriptRoot 'check_prerequisites.ps1') $Output -Force

Write-Host ''
Write-Host "Ready: $Output  - copy this folder to the USB drive." -ForegroundColor Green
