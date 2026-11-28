# Checks the prerequisites of the installation package on this computer and,
# for each one that is missing, offers to install it from the installers that
# sit in this same folder (copied onto the USB drive next to the package).
#
#   check_prerequisites.bat   - double-click; asks for administrator rights
#
# Checked, in install order:
#   1. .NET 8 Hosting Bundle      (ASP.NET Core runtime - the web site)
#   2. .NET 8 Desktop Runtime x64 (both desktop apps)
#   3. Python 3.13, for all users (import / processing buttons, scheduled imports)
#   4. Python libraries pandas, openpyxl, pyodbc, xlrd
#   5. Visual C++ Redistributable x64 (needed by the ODBC driver)
#   6. ODBC Driver 17 for SQL Server (the Python scripts connect through it)
#   7. SQL Server service - only reported, never installed here
#
# Installer files expected in this folder (any version matching the pattern):
#   dotnet-hosting-8*.exe, windowsdesktop-runtime-8*-win-x64.exe,
#   python-3.13*-amd64.exe, python-packages\ (pip download), vc_redist.x64.exe,
#   msodbcsql*.msi

$ErrorActionPreference = 'Continue'
$here = $PSScriptRoot
$packages = @('pandas', 'openpyxl', 'pyodbc', 'xlrd')
$dotnetShared = Join-Path $env:ProgramFiles 'dotnet\shared'

function Find-Installer([string]$pattern) {
    Get-ChildItem -Path $here -Filter $pattern -File -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | Select-Object -First 1
}

function Test-Runtime([string]$name) {
    $dir = Join-Path $dotnetShared $name
    [bool](Get-ChildItem -Path $dir -Directory -Filter '8.*' -ErrorAction SilentlyContinue)
}

# The real python.exe for all users (not the Store shortcut, not a per-user install).
function Get-Python {
    $py = Join-Path $env:WINDIR 'py.exe'
    $exe = $null
    if (Test-Path $py) {
        $exe = & $py -3.13 -c "import sys; print(sys.executable)" 2>$null
    }
    if (-not $exe) {
        $candidate = Join-Path $env:ProgramFiles 'Python313\python.exe'
        if (Test-Path $candidate) { $exe = $candidate }
    }
    if ($exe -and (Test-Path $exe)) { return $exe.Trim() }
    return $null
}

function Test-PythonAllUsers([string]$exe) {
    $exe -and -not $exe.StartsWith($env:USERPROFILE, [StringComparison]::OrdinalIgnoreCase)
}

function Test-Packages([string]$exe) {
    if (-not $exe) { return $false }
    & $exe -c "import $($packages -join ', ')" 2>$null
    return $LASTEXITCODE -eq 0
}

function Test-VcRedist {
    $key = 'HKLM:\SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64'
    $v = Get-ItemProperty -Path $key -ErrorAction SilentlyContinue
    [bool]($v -and $v.Installed -eq 1)
}

function Test-Odbc17 {
    Test-Path 'HKLM:\SOFTWARE\ODBC\ODBCINST.INI\ODBC Driver 17 for SQL Server'
}

function Run-Installer([string]$file, [string]$arguments) {
    Write-Host "    Installing $([IO.Path]::GetFileName($file)) ..." -ForegroundColor Cyan
    $p = Start-Process -FilePath $file -ArgumentList $arguments -Wait -PassThru
    # 3010 = success, restart needed
    if ($p.ExitCode -eq 0 -or $p.ExitCode -eq 3010) {
        Write-Host "    Done." -ForegroundColor Green
        if ($p.ExitCode -eq 3010) { $script:restartNeeded = $true }
        return $true
    }
    Write-Host "    FAILED (exit code $($p.ExitCode))." -ForegroundColor Red
    return $false
}

$script:restartNeeded = $false

# Each item: name, check, installer pattern, install action.
$items = @(
    @{ Name = '.NET 8 Hosting Bundle (web site)';
       Check = { Test-Runtime 'Microsoft.AspNetCore.App' };
       Pattern = 'dotnet-hosting-8*.exe';
       Install = { param($f) Run-Installer $f '/install /quiet /norestart' } },
    @{ Name = '.NET 8 Desktop Runtime x64 (desktop apps)';
       Check = { Test-Runtime 'Microsoft.WindowsDesktop.App' };
       Pattern = 'windowsdesktop-runtime-8*-win-x64.exe';
       Install = { param($f) Run-Installer $f '/install /quiet /norestart' } },
    @{ Name = 'Python 3.13 for all users';
       Check = { $e = Get-Python; Test-PythonAllUsers $e };
       Pattern = 'python-3.13*-amd64.exe';
       Install = { param($f) Run-Installer $f '/quiet InstallAllUsers=1 PrependPath=1 Include_launcher=1 InstallLauncherAllUsers=1 Include_test=0' } },
    @{ Name = "Python libraries ($($packages -join ', '))";
       Check = { Test-Packages (Get-Python) };
       Pattern = 'python-packages';
       Install = {
           param($f)
           $exe = Get-Python
           if (-not $exe) { Write-Host '    Python is not installed - install it first.' -ForegroundColor Red; return $false }
           Write-Host '    Installing the libraries from python-packages ...' -ForegroundColor Cyan
           & $exe -m pip install --no-index --find-links (Join-Path $here 'python-packages') @packages
           $ok = $LASTEXITCODE -eq 0
           Write-Host ($(if ($ok) { '    Done.' } else { '    FAILED.' })) -ForegroundColor ($(if ($ok) { 'Green' } else { 'Red' }))
           return $ok } },
    @{ Name = 'Visual C++ Redistributable x64';
       Check = { Test-VcRedist };
       Pattern = 'vc_redist.x64.exe';
       Install = { param($f) Run-Installer $f '/install /quiet /norestart' } },
    @{ Name = 'ODBC Driver 17 for SQL Server';
       Check = { Test-Odbc17 };
       Pattern = 'msodbcsql*.msi';
       Install = { param($f) Run-Installer 'msiexec.exe' "/i `"$f`" /qn IACCEPTMSODBCSQLLICENSETERMS=YES" } }
)

function Show-Status {
    Write-Host ''
    Write-Host '=== Prerequisites on this computer ===' -ForegroundColor White
    $missing = @()
    foreach ($it in $items) {
        if (& $it.Check) {
            Write-Host ('  [OK]      ' + $it.Name) -ForegroundColor Green
        } else {
            $file = if ($it.Pattern -eq 'python-packages') {
                if (Test-Path (Join-Path $here 'python-packages')) { Get-Item (Join-Path $here 'python-packages') }
            } else { Find-Installer $it.Pattern }
            $note = if ($file) { "  -> installer here: $($file.Name)" } else { "  -> NO installer in this folder ($($it.Pattern))" }
            Write-Host ('  [MISSING] ' + $it.Name + $note) -ForegroundColor Yellow
            $missing += @{ Item = $it; File = $file }
        }
    }

    $sql = Get-Service -Name 'MSSQL*' -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '^MSSQL(SERVER|\$.+)$' }
    if ($sql) {
        foreach ($s in $sql) {
            $color = if ($s.Status -eq 'Running') { 'Green' } else { 'Yellow' }
            Write-Host ("  [INFO]    SQL Server service $($s.Name): $($s.Status)") -ForegroundColor $color
        }
    } else {
        Write-Host '  [MISSING] SQL Server (not installed here - see "4 - SQL Server preparation" in the package''s Installation Guides folder)' -ForegroundColor Yellow
    }
    return ,$missing
}

$missing = Show-Status

$installable = @($missing | Where-Object { $_.File })
if ($installable.Count -gt 0) {
    Write-Host ''
    $answer = Read-Host "Install the $($installable.Count) missing item(s) that have an installer here? (Y/N)"
    if ($answer -match '^[Yy]') {
        foreach ($m in $installable) {
            Write-Host ''
            Write-Host ('-- ' + $m.Item.Name) -ForegroundColor White
            [void](& $m.Item.Install $m.File.FullName)
        }
        $missing = Show-Status
    }
}

Write-Host ''
if ($missing.Count -eq 0) {
    Write-Host 'Everything is in place. Next: run Setup\MunicipalDiscountWeb.Setup.exe from the package.' -ForegroundColor Green
} else {
    Write-Host 'Some items are still missing (see above).' -ForegroundColor Yellow
}
if ($script:restartNeeded) {
    Write-Host 'Restart the computer before running the installer.' -ForegroundColor Yellow
}
