<#
.SYNOPSIS
    Installs Whisparr as a Windows service from an extracted release zip.

.DESCRIPTION
    Wraps the built-in "Whisparr.Console.exe /i" service installer and adds:
      * an optional service account (needed for network shares / mapped NAS paths)
      * automatic restart on failure
      * delayed automatic start, so the network is up before Whisparr starts

    The service is named "Whisparr" and keeps its data in C:\ProgramData\Whisparr.

.PARAMETER InstallPath
    Folder that contains Whisparr.Console.exe. Defaults to the folder this script is in,
    or its parent "Whisparr" folder when the script sits next to the release files.

.PARAMETER Credential
    Optional account to run the service as (for example DOMAIN\svc-whisparr or .\whisparr).
    When omitted, the service runs as NT AUTHORITY\LocalService, which cannot reach network shares.

.EXAMPLE
    .\Install-WhisparrService.ps1 -InstallPath 'C:\Whisparr'

.EXAMPLE
    .\Install-WhisparrService.ps1 -InstallPath 'C:\Whisparr' -Credential (Get-Credential)
#>
[CmdletBinding()]
param(
    [string] $InstallPath,
    [System.Management.Automation.PSCredential] $Credential
)

$ErrorActionPreference = 'Stop'
$ServiceName = 'Whisparr'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from an elevated PowerShell (Run as Administrator).'
}

if (-not $InstallPath) {
    $InstallPath = $PSScriptRoot
}

$candidates = @(
    (Join-Path $InstallPath 'Whisparr.Console.exe'),
    (Join-Path $InstallPath 'Whisparr\Whisparr.Console.exe'),
    (Join-Path $InstallPath 'bin\Whisparr.Console.exe')
)
$consoleExe = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $consoleExe) {
    throw "Whisparr.Console.exe not found under '$InstallPath'. Pass -InstallPath with the folder of the extracted release."
}

if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
    throw "A service named '$ServiceName' already exists. Run Uninstall-WhisparrService.ps1 first."
}

# Unblock files downloaded from the internet, otherwise Windows may refuse to load the DLLs.
Get-ChildItem -Path (Split-Path $consoleExe) -Recurse -File | Unblock-File

Write-Host "Registering service with $consoleExe"
$proc = Start-Process -FilePath $consoleExe -ArgumentList '/i', '/exitimmediately', '/nobrowser' -Wait -PassThru -WindowStyle Hidden
if ($proc.ExitCode -ne 0 -or -not (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue)) {
    throw "Whisparr service registration failed (exit code $($proc.ExitCode)). Check C:\ProgramData\Whisparr\logs."
}

# Whisparr starts the service right after registering it; stop it while we change its settings.
Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue

# Delayed auto start and restart on failure (after 1 min, 1 min, 5 min; reset counter after a day).
& sc.exe config $ServiceName start= delayed-auto | Out-Null
& sc.exe failure $ServiceName reset= 86400 actions= restart/60000/restart/60000/restart/300000 | Out-Null
& sc.exe failureflag $ServiceName 1 | Out-Null

if ($Credential) {
    $user = $Credential.UserName
    if ($user -notmatch '\\' -and $user -notmatch '@') {
        $user = ".\$user"
    }

    Write-Host "Setting service account to $user"
    $service = Get-CimInstance -ClassName Win32_Service -Filter "Name='$ServiceName'"
    $result = Invoke-CimMethod -InputObject $service -MethodName Change -Arguments @{
        StartName     = $user
        StartPassword = $Credential.GetNetworkCredential().Password
    }
    if ($result.ReturnValue -ne 0) {
        throw "Could not set the service account (Win32 error $($result.ReturnValue)). The account needs the 'Log on as a service' right."
    }

    # The account needs write access to the data folder.
    $dataDir = Join-Path $env:ProgramData 'Whisparr'
    if (Test-Path $dataDir) {
        & icacls.exe $dataDir /grant "${user}:(OI)(CI)M" /T /Q | Out-Null
    }
}

Start-Service -Name $ServiceName
Get-Service -Name $ServiceName | Format-Table -AutoSize Name, Status, StartType
Write-Host 'Whisparr is running as a Windows service: http://localhost:6969'
