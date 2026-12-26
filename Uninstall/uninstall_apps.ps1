# Removes the three apps from this computer: MonicipalYBD, MunicipalDiscount
# and the MunicipalDiscountWeb site. Undoes what MunicipalDiscountWeb.Setup made.
#
#   Start it with uninstall_apps.cmd. It lists what it found and removes
#   nothing until YES is typed.   -ListOnly : show the list and stop.
#
# KEPT, always: the database and SQL Server, backups, the work folders (imports,
# reports, legal files), the population registry file, the license, Python.
#
# A program folder is deleted only when it is called "app" and holds the app's
# exe; anything under \source\repos\ (the development computer) is left alone.
# The names below must match MunicipalDiscountWeb.Setup (Installer.cs,
# YbdAgentJobs.cs, YbdRunnerAccount.cs).

param([switch]$ListOnly)

$ErrorActionPreference = 'Stop'
$ServiceName = 'MunicipalDiscountWeb'
$TaskPrefix  = 'MonicipalYBD - '
$Runner      = 'MonicipalYBD-Runner'
$Proxy       = 'MonicipalYBD'
$Credential  = 'MonicipalYBD_Runner'
$UserListKey = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon\SpecialAccounts\UserList'
$WebNames    = 'גביה והנחות', 'בדיקת זכאות להנחה', 'מבחן הכנסה'
$Apps = @(
    @{ Exe = 'MonicipalYBD.exe';         Folder = 'C:\MonicipalYBD\app' }
    @{ Exe = 'MunicipalDiscount.exe';    Folder = 'C:\MunicipalDiscount\app' }
    @{ Exe = 'MunicipalDiscountWeb.exe'; Folder = 'C:\MunicipalDiscountWeb\app' }
)

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
           ).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin -and -not $ListOnly) {
    Start-Process powershell.exe -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    exit
}

function Test-DevPath([string]$path) { return $path -like '*\source\repos\*' }

function Test-AppFolder([string]$folder, [string]$exe) {
    return (Split-Path $folder -Leaf) -eq 'app' -and -not (Test-DevPath "$folder\") -and
           (Test-Path -LiteralPath (Join-Path $folder $exe))
}

# Runs SQL on the apps' own server as the Windows user running this script.
function Invoke-Sql([string]$server, [string]$sql) {
    $conn = New-Object System.Data.SqlClient.SqlConnection "Server=$server;Database=msdb;Integrated Security=True;Connect Timeout=8"
    try {
        $conn.Open()
        $cmd = $conn.CreateCommand(); $cmd.CommandText = $sql
        $table = New-Object System.Data.DataTable
        $table.Load($cmd.ExecuteReader())
        return , $table
    } finally { $conn.Dispose() }
}

function Find-Installed {
    $others = 0
    $r = @{ Service = $null; Folders = @(); ByHand = @(); Links = @(); Tasks = @(); Jobs = @()
            Rules = @(); Runner = $null; Server = $null; SqlError = $null; Objects = $false }

    # --- shortcuts, and the program folders they and the service point to
    $candidates = @{}
    foreach ($a in $Apps) { $candidates[$a.Exe] = @($a.Folder) }

    $svc = Get-CimInstance Win32_Service -Filter "Name='$ServiceName'"
    if ($svc) {
        $exePath = ($svc.PathName -replace '^"([^"]+)".*$', '$1')
        if (-not (Test-DevPath $exePath)) {
            $r.Service = $svc
            $candidates['MunicipalDiscountWeb.exe'] += (Split-Path $exePath -Parent)
        }
    }

    $desktops = @([Environment]::GetFolderPath('CommonDesktopDirectory'))
    $menus    = @([Environment]::GetFolderPath('CommonPrograms'))
    foreach ($p in Get-ChildItem 'C:\Users' -Directory -ErrorAction SilentlyContinue) {
        $desktops += "$($p.FullName)\Desktop", "$($p.FullName)\OneDrive\Desktop"
        $menus    += "$($p.FullName)\AppData\Roaming\Microsoft\Windows\Start Menu\Programs"
    }
    $links  = @($desktops | ForEach-Object { Get-ChildItem -LiteralPath $_ -Filter *.lnk -File -ErrorAction SilentlyContinue })
    $links += @($menus    | ForEach-Object { Get-ChildItem -LiteralPath $_ -Filter *.lnk -File -Recurse -ErrorAction SilentlyContinue })
    # Shell.Application reads Hebrew shortcut names; WScript.Shell may not.
    $shell = New-Object -ComObject Shell.Application
    foreach ($l in $links) {
        try { $target = $shell.NameSpace($l.DirectoryName).ParseName($l.Name).GetLink.Path } catch { continue }
        if (-not $target -or (Test-DevPath $target)) { continue }
        $exe = Split-Path $target -Leaf
        if ($candidates.ContainsKey($exe)) {
            $r.Links += $l.FullName
            $candidates[$exe] += (Split-Path $target -Parent)
        }
    }

    foreach ($exe in $candidates.Keys) {
        foreach ($f in ($candidates[$exe] | Sort-Object -Unique)) {
            if (Test-AppFolder $f $exe) { $r.Folders += $f }
            elseif (Test-Path -LiteralPath (Join-Path $f $exe)) { $r.ByHand += $f }
        }
    }

    # --- the site's .url shortcuts: on the desktops and beside the site's folder
    $urlFolders = $desktops + 'C:\MunicipalDiscountWeb' + @($candidates['MunicipalDiscountWeb.exe'] | ForEach-Object { Split-Path $_ -Parent })
    foreach ($f in ($urlFolders | Sort-Object -Unique)) {
        foreach ($n in $WebNames) {
            $u = Join-Path $f "$n.url"
            if (Test-Path -LiteralPath $u) { $r.Links += $u }
        }
    }

    # --- scheduled runs: Windows tasks, or SQL Server Agent jobs
    $r.Tasks = @(Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object {
        $_.TaskName.StartsWith($TaskPrefix) -and
        ($_.Actions | Where-Object { $_.Execute -like '*MonicipalYBD.exe*' -and -not (Test-DevPath $_.Execute) }) })

    foreach ($f in $r.Folders) {
        $settings = Join-Path $f 'appsettings.json'
        if ($r.Server -or -not (Test-Path -LiteralPath $settings)) { continue }
        try { $r.Server = (Get-Content -LiteralPath $settings -Raw -Encoding UTF8 | ConvertFrom-Json).ConnectionString.Server } catch { }
    }
    if (-not $r.Server) {   # program folder already gone: look on this computer's own SQL Server
        $key = Get-Item 'HKLM:\SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL' -ErrorAction SilentlyContinue
        $inst = if ($key) { $key.GetValueNames() | Select-Object -First 1 }
        if ($inst) { $r.Server = if ($inst -eq 'MSSQLSERVER') { '.' } else { ".\$inst" } }
    }
    if ($r.Server) {
        try {
            $jobs = Invoke-Sql $r.Server @"
SELECT DISTINCT j.name FROM dbo.sysjobs j JOIN dbo.sysjobsteps s ON s.job_id = j.job_id
WHERE LEFT(j.name, LEN(N'$TaskPrefix')) = N'$TaskPrefix'
  AND s.command LIKE N'%MonicipalYBD.exe%' AND s.command NOT LIKE N'%\source\repos\%'
"@
            $r.Jobs = @($jobs.Rows | ForEach-Object { $_.name })
            # The login is ours to remove only when no other job still runs under it.
            $o = Invoke-Sql $r.Server @"
SELECT (SELECT COUNT(*) FROM dbo.sysproxies WHERE name = N'$Proxy')
     + (SELECT COUNT(*) FROM sys.credentials WHERE name = N'$Credential') AS n,
       (SELECT COUNT(*) FROM dbo.sysjobsteps s JOIN dbo.sysproxies p ON p.proxy_id = s.proxy_id JOIN dbo.sysjobs j ON j.job_id = s.job_id
        WHERE p.name = N'$Proxy'
          AND NOT (LEFT(j.name, LEN(N'$TaskPrefix')) = N'$TaskPrefix'
                   AND s.command LIKE N'%MonicipalYBD.exe%' AND s.command NOT LIKE N'%\source\repos\%')) AS others
"@
            $others = $o.Rows[0].others
            $r.Objects = $o.Rows[0].n -gt 0 -and $others -eq 0
        } catch { $r.SqlError = $_.Exception.GetBaseException().Message }
    }

    $r.Rules  = @(Get-NetFirewallRule -DisplayName "$ServiceName *" -ErrorAction SilentlyContinue)
    if (-not $others) { $r.Runner = Get-LocalUser -Name $Runner -ErrorAction SilentlyContinue }
    $r.Links  = @($r.Links | Sort-Object -Unique)
    return $r
}

function Get-Lines($r) {
    if ($r.Service) { "Windows service   $ServiceName" }
    $r.Folders | ForEach-Object { "Program folder    $_" }
    $r.Links   | ForEach-Object { "Shortcut          $_" }
    $r.Tasks   | ForEach-Object { "Windows task      $($_.TaskName)" }
    $r.Jobs    | ForEach-Object { "SQL Agent job     $_" }
    if ($r.Objects) { "SQL Agent login   $Proxy / $Credential (used only by these jobs)" }
    $r.Rules   | ForEach-Object { "Firewall rule     $($_.DisplayName)" }
    if ($r.Runner)  { "Windows account   $Runner (used only by the scheduled runs)" }
}

function Show-Notes($r) {
    $r.ByHand | ForEach-Object { Write-Host "NOT removed - unusual folder, check it and delete by hand: $_" -ForegroundColor Yellow }
    if ($r.SqlError) {
        Write-Host "SQL Server ($($r.Server)) could not be checked for scheduled jobs: $($r.SqlError)" -ForegroundColor Yellow
        Write-Host "Jobs named '$TaskPrefix...' may remain in SQL Server Agent. Delete them there, or run this as the SQL administrator." -ForegroundColor Yellow
    }
}

$found = Find-Installed
$lines = @(Get-Lines $found)
Write-Host ''
if ($lines.Count -eq 0) {
    Write-Host 'Nothing to remove: the apps were not found on this computer.'
    Show-Notes $found
    if (-not $ListOnly) { Read-Host 'Press Enter to close' | Out-Null }
    exit
}
Write-Host 'WILL BE REMOVED:' -ForegroundColor Cyan
$lines | ForEach-Object { Write-Host "  $_" }
Write-Host ''
Write-Host 'WILL BE KEPT: the database and SQL Server, backups, work folders, population registry file, license, Python.' -ForegroundColor Green
Show-Notes $found
if ($ListOnly) { exit }

Write-Host ''
if ((Read-Host 'Type YES to remove, anything else to cancel') -cne 'YES') { Write-Host 'Cancelled - nothing was removed.'; Read-Host 'Press Enter to close' | Out-Null; exit }

while (Get-Process MonicipalYBD, MunicipalDiscount -ErrorAction SilentlyContinue) {
    Read-Host 'An app is still open. Close it (or wait for a scheduled run to end), then press Enter' | Out-Null
}

$script:failed = 0
function Invoke-Step([string]$what, [scriptblock]$action) {
    try { & $action; Write-Host "Removed: $what" }
    catch { $script:failed++; Write-Host "FAILED:  $what - $($_.Exception.GetBaseException().Message)" -ForegroundColor Red }
}

# Scheduled runs first, so none starts halfway through.
foreach ($t in $found.Tasks) { Invoke-Step $t.TaskName { $t | Unregister-ScheduledTask -Confirm:$false } }
foreach ($j in $found.Jobs) {
    Invoke-Step $j { Invoke-Sql $found.Server "EXEC dbo.sp_delete_job @job_name = N'$($j.Replace("'", "''"))'" | Out-Null }
}
if ($found.Objects -and $script:failed -eq 0) {
    Invoke-Step 'SQL Agent login' { Invoke-Sql $found.Server @"
IF EXISTS (SELECT 1 FROM dbo.sysproxies WHERE name=N'$Proxy') EXEC dbo.sp_delete_proxy @proxy_name=N'$Proxy';
IF EXISTS (SELECT 1 FROM sys.credentials WHERE name=N'$Credential') DROP CREDENTIAL [$Credential];
"@ | Out-Null }
}

if ($found.Service) {
    Invoke-Step "service $ServiceName" {
        Stop-Service $ServiceName -Force
        (Get-Service $ServiceName).WaitForStatus('Stopped', '00:00:30')
        & sc.exe delete $ServiceName | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "sc.exe delete returned $LASTEXITCODE" }
    }
    Start-Sleep -Seconds 2   # the exe is released a moment after the service stops
}
foreach ($x in $found.Rules) { Invoke-Step $x.DisplayName { $x | Remove-NetFirewallRule } }
foreach ($l in $found.Links) { Invoke-Step $l { Remove-Item -LiteralPath $l -Force } }
foreach ($f in $found.Folders) { Invoke-Step $f { Remove-Item -LiteralPath $f -Recurse -Force } }

# The account goes last, and only when no scheduled job can still need it.
if ($found.Runner -and $script:failed -eq 0 -and -not $found.SqlError) {
    Invoke-Step "account $Runner" {
        Remove-LocalUser -Name $Runner
        Remove-ItemProperty -Path $UserListKey -Name $Runner -ErrorAction SilentlyContinue
    }
}

Write-Host ''
$left = @(Get-Lines (Find-Installed))
if ($left.Count -eq 0) { Write-Host 'Done. The apps were removed; the database and your files were kept.' -ForegroundColor Green }
else {
    Write-Host 'Still on this computer:' -ForegroundColor Yellow
    $left | ForEach-Object { Write-Host "  $_" }
    Write-Host 'Restart the computer and run this again.'
}
Show-Notes $found
Read-Host 'Press Enter to close' | Out-Null
