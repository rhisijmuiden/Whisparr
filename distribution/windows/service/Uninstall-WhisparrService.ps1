<#
.SYNOPSIS
    Stops and removes the Whisparr Windows service. Data in C:\ProgramData\Whisparr is kept.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$ServiceName = 'Whisparr'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from an elevated PowerShell (Run as Administrator).'
}

if (-not (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue)) {
    Write-Host "No '$ServiceName' service found, nothing to do."
    return
}

Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
& sc.exe delete $ServiceName | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw "sc.exe delete failed with exit code $LASTEXITCODE."
}

Write-Host "Service '$ServiceName' removed. Your data in $env:ProgramData\Whisparr was not touched."
