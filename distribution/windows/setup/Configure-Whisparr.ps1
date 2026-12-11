<#
.SYNOPSIS
    Applies the choices made in the Whisparr setup wizard. Started by whisparr.iss after the files are copied.

.DESCRIPTION
    * writes Port, BindAddress, UrlBase, Branch and UpdateAutomatically into config.xml (other keys are kept)
    * gives Users (and a custom service account) modify rights on the data folder
    * creates or removes the "Whisparr" inbound firewall rule
    * creates, reconfigures or removes the "Whisparr" Windows service (account, data folder, delayed start,
      restart on failure, start/stop rights for the updater) and starts it

    The password of a custom service account is read from the WHISPARR_SERVICE_PASSWORD environment variable,
    so it never appears on a command line. Output goes to <DataFolder>\logs\setup.log.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)] [string] $BinFolder,
    [Parameter(Mandatory = $true)] [string] $DataFolder,
    [ValidateRange(1, 65535)] [int] $Port = 6969,
    [string] $BindAddress = '*',
    [string] $UrlBase = '',
    [ValidateSet('v2', 'v2-develop')] [string] $Branch = 'v2',
    [ValidateSet('true', 'false')] [string] $UpdateAutomatically = 'false',
    [ValidateSet('service', 'startup', 'none')] [string] $StartMode = 'service',
    # LocalService, LocalSystem, Keep (leave the existing service account alone) or an account such as .\user or DOMAIN\user
    [string] $ServiceAccount = 'LocalService',
    [ValidateSet('true', 'false')] [string] $Firewall = 'true'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$ServiceName = 'Whisparr'
$FirewallGroup = 'Whisparr'

$password = $env:WHISPARR_SERVICE_PASSWORD
Remove-Item Env:WHISPARR_SERVICE_PASSWORD -ErrorAction SilentlyContinue

$DataFolder = $DataFolder.TrimEnd('\')
$BinFolder = $BinFolder.TrimEnd('\')
New-Item -ItemType Directory -Force -Path (Join-Path $DataFolder 'logs') | Out-Null
$log = Join-Path $DataFolder 'logs\setup.log'
Start-Transcript -Path $log -Append | Out-Null

function Step($text) { Write-Host ("[{0:HH:mm:ss}] {1}" -f (Get-Date), $text) }

function Resolve-AccountName([string] $name) {
    if ($name.StartsWith('.\')) { return "$env:COMPUTERNAME\$($name.Substring(2))" }
    return $name
}

function Grant-ServiceLogonRight([string] $account) {
    # sc.exe grants "Log on as a service" itself, but Win32_Service.Change does not.
    if (-not ('WhisparrSetup.Lsa' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Security.Principal;
namespace WhisparrSetup {
    public static class Lsa {
        [StructLayout(LayoutKind.Sequential)] struct LSA_UNICODE_STRING { public ushort Length; public ushort MaximumLength; public IntPtr Buffer; }
        [StructLayout(LayoutKind.Sequential)] struct LSA_OBJECT_ATTRIBUTES { public int Length; public IntPtr RootDirectory; public IntPtr ObjectName; public uint Attributes; public IntPtr SecurityDescriptor; public IntPtr SecurityQualityOfService; }
        [DllImport("advapi32.dll")] static extern uint LsaOpenPolicy(IntPtr SystemName, ref LSA_OBJECT_ATTRIBUTES ObjectAttributes, uint DesiredAccess, out IntPtr PolicyHandle);
        [DllImport("advapi32.dll")] static extern uint LsaAddAccountRights(IntPtr PolicyHandle, byte[] AccountSid, LSA_UNICODE_STRING[] UserRights, uint CountOfRights);
        [DllImport("advapi32.dll")] static extern uint LsaClose(IntPtr PolicyHandle);
        [DllImport("advapi32.dll")] static extern int LsaNtStatusToWinError(uint Status);
        public static void Grant(string account, string right) {
            var sid = (SecurityIdentifier)new NTAccount(account).Translate(typeof(SecurityIdentifier));
            var bytes = new byte[sid.BinaryLength];
            sid.GetBinaryForm(bytes, 0);
            var attributes = new LSA_OBJECT_ATTRIBUTES();
            IntPtr policy;
            uint status = LsaOpenPolicy(IntPtr.Zero, ref attributes, 0x00000811, out policy);
            if (status != 0) throw new System.ComponentModel.Win32Exception(LsaNtStatusToWinError(status));
            try {
                var rights = new LSA_UNICODE_STRING[1];
                rights[0].Buffer = Marshal.StringToHGlobalUni(right);
                rights[0].Length = (ushort)(right.Length * 2);
                rights[0].MaximumLength = (ushort)((right.Length + 1) * 2);
                try {
                    status = LsaAddAccountRights(policy, bytes, rights, 1);
                    if (status != 0) throw new System.ComponentModel.Win32Exception(LsaNtStatusToWinError(status));
                } finally { Marshal.FreeHGlobal(rights[0].Buffer); }
            } finally { LsaClose(policy); }
        }
    }
}
'@
    }
    [WhisparrSetup.Lsa]::Grant((Resolve-AccountName $account), 'SeServiceLogonRight')
}

function Set-ConfigValue([xml] $xml, [string] $name, [string] $value) {
    $node = $xml.DocumentElement.SelectSingleNode($name)
    if (-not $node) {
        $node = $xml.CreateElement($name)
        [void] $xml.DocumentElement.AppendChild($node)
    }
    $node.InnerText = $value
}

$exitCode = 0
try {
    $customData = $DataFolder -ne (Join-Path $env:ProgramData 'Whisparr')
    $userAccount = $ServiceAccount -notin @('LocalService', 'LocalSystem', 'Keep')
    Step "Bin folder: $BinFolder"
    Step "Data folder: $DataFolder (custom: $customData)"

    # --- Folder rights --------------------------------------------------------------------------
    # Same as the classic installer: Users may modify the data folder, so the updater and a service
    # running as LocalService can write there. Inheritable entries reach existing sub folders without /T.
    Step 'Setting folder permissions'
    & icacls.exe $DataFolder /grant '*S-1-5-32-545:(OI)(CI)M' /Q | Out-Null
    if ($StartMode -eq 'service' -and $userAccount) {
        $acct = Resolve-AccountName $ServiceAccount
        & icacls.exe $DataFolder /grant "${acct}:(OI)(CI)M" /Q | Out-Null
        & icacls.exe (Split-Path $BinFolder) /grant "${acct}:(OI)(CI)M" /Q | Out-Null
    }

    # --- config.xml ---------------------------------------------------------------------------
    $configPath = Join-Path $DataFolder 'config.xml'
    $xml = New-Object System.Xml.XmlDocument
    $xml.PreserveWhitespace = $false
    if (Test-Path $configPath) {
        Step "Updating $configPath"
        Copy-Item $configPath "$configPath.setup-backup" -Force
        $xml.Load($configPath)
    } else {
        Step "Creating $configPath"
        $xml.LoadXml('<Config></Config>')
    }
    $base = $UrlBase.Trim().Trim('/')
    Set-ConfigValue $xml 'Port' $Port
    Set-ConfigValue $xml 'BindAddress' $BindAddress
    Set-ConfigValue $xml 'UrlBase' $(if ($base) { "/$base" } else { '' })
    Set-ConfigValue $xml 'Branch' $Branch
    Set-ConfigValue $xml 'UpdateAutomatically' $(if ($UpdateAutomatically -eq 'true') { 'True' } else { 'False' })
    if ($StartMode -eq 'service') {
        # A service has no desktop to open a browser on.
        Set-ConfigValue $xml 'LaunchBrowser' 'False'
    }
    $settings = New-Object System.Xml.XmlWriterSettings
    $settings.Indent = $true
    $settings.OmitXmlDeclaration = $false
    $settings.Encoding = New-Object System.Text.UTF8Encoding($false)
    $writer = [System.Xml.XmlWriter]::Create($configPath, $settings)
    try { $xml.Save($writer) } finally { $writer.Close() }

    # --- Firewall -----------------------------------------------------------------------------
    Get-NetFirewallRule -Group $FirewallGroup -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    if ($Firewall -eq 'true' -and $BindAddress -ne '127.0.0.1') {
        Step "Allowing TCP $Port through Windows Firewall (domain and private networks)"
        New-NetFirewallRule -DisplayName "Whisparr (TCP $Port)" -Group $FirewallGroup -Direction Inbound -Action Allow `
            -Protocol TCP -LocalPort $Port -Profile Domain, Private -Description 'Whisparr web interface and API' | Out-Null
    }

    # --- Windows service ------------------------------------------------------------------------
    $exe = Join-Path $BinFolder 'Whisparr.Console.exe'
    $pathName = '"' + $exe + '"'
    if ($customData) { $pathName += ' "-data=' + $DataFolder + '"' }
    $svc = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue

    if ($StartMode -eq 'service') {
        if (-not $svc) {
            Step 'Creating Windows service'
            New-Service -Name $ServiceName -BinaryPathName $pathName -DisplayName 'Whisparr' `
                -Description 'Whisparr Application Server' -StartupType Automatic -DependsOn 'EventLog', 'Tcpip' | Out-Null
            if ($ServiceAccount -eq 'Keep') { $ServiceAccount = 'LocalService' }
        }

        $wmi = Get-CimInstance -ClassName Win32_Service -Filter "Name='$ServiceName'"
        $change = @{ PathName = $pathName }
        switch ($ServiceAccount) {
            'Keep'         { }
            'LocalService' { $change.StartName = 'NT AUTHORITY\LocalService'; $change.StartPassword = '' }
            'LocalSystem'  { $change.StartName = 'LocalSystem'; $change.StartPassword = '' }
            default {
                Step "Granting 'Log on as a service' to $ServiceAccount"
                Grant-ServiceLogonRight $ServiceAccount
                $change.StartName = $ServiceAccount
                $change.StartPassword = [string] $password
            }
        }
        Step "Configuring service (account: $ServiceAccount)"
        $result = Invoke-CimMethod -InputObject $wmi -MethodName Change -Arguments $change
        if ($result.ReturnValue -ne 0) { throw "Changing the service failed (Win32_Service.Change returned $($result.ReturnValue))" }

        & sc.exe config $ServiceName start= delayed-auto | Out-Null
        & sc.exe failure $ServiceName reset= 86400 actions= restart/60000/restart/60000/restart/300000 | Out-Null
        & sc.exe failureflag $ServiceName 1 | Out-Null

        # Let authenticated users start and stop the service, as "Whisparr.Console.exe /i" does,
        # so the built-in updater can restart it.
        $ace = '(A;;CCLCSWRPWPLOCRRC;;;AU)'
        $sddl = (& sc.exe sdshow $ServiceName | Where-Object { $_ -and $_.Trim() }) -join ''
        if ($sddl -and -not $sddl.Contains($ace)) {
            $i = $sddl.IndexOf('S:')
            $sddl = if ($i -ge 0) { $sddl.Insert($i, $ace) } else { $sddl + $ace }
            & sc.exe sdset $ServiceName $sddl | Out-Null
        }

        # The very first start can exceed the 30 s service start timeout (virus scan of the new files plus
        # creating the database), so try again; each attempt gets further.
        for ($attempt = 1; $attempt -le 4; $attempt++) {
            Step "Starting service (attempt $attempt)"
            try {
                Start-Service -Name $ServiceName
                break
            } catch {
                if ($attempt -eq 4) { throw }
                Write-Host "  $($_.Exception.Message)"
                Get-Process -Name 'Whisparr.Console' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
                Start-Sleep -Seconds 3
            }
        }
    } elseif ($svc) {
        Step 'Removing Windows service (Whisparr will not run as a service)'
        Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
        & sc.exe delete $ServiceName | Out-Null
    }

    if ($StartMode -eq 'service') {
        $host_ = if ($BindAddress -eq '*' -or $BindAddress -eq '127.0.0.1') { '127.0.0.1' } else { $BindAddress }
        $url = "http://${host_}:$Port" + $(if ($base) { "/$base" } else { '' }) + '/ping'
        Step "Waiting for $url"
        $ok = $false
        for ($i = 0; $i -lt 90 -and -not $ok; $i++) {
            try { $ok = (Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200 } catch { Start-Sleep -Seconds 1 }
        }
        if ($ok) { Step 'Whisparr is running' } else { Write-Warning 'Whisparr did not answer within 90 seconds; check the logs folder.' }
    }
    Step 'Done'
} catch {
    Write-Host "ERROR: $($_.Exception.Message)"
    $exitCode = 1
} finally {
    Stop-Transcript | Out-Null
}
exit $exitCode
