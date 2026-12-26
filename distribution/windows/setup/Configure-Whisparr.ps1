<#
.SYNOPSIS
    Applies the choices made in the Whisparr setup wizard. Started by whisparr.iss after the files are copied.

.DESCRIPTION
    * writes Port, BindAddress, UrlBase, Branch and UpdateAutomatically into config.xml (other keys are kept)
    * limits the program and data folders to administrators and the account Whisparr runs as (-Phase Lock,
      started before the files are copied). Whoever can write there, or read the API key in config.xml, can
      run code as that account.
    * creates or removes the "Whisparr" inbound firewall rule
    * creates, reconfigures or removes the "Whisparr" Windows service (account, data folder, delayed start,
      restart on failure, start/stop rights for the updater) and starts it

    The password of a custom service account is read from the WHISPARR_SERVICE_PASSWORD environment variable,
    so it never appears on a command line. Output goes to <DataFolder>\logs\setup.log.
#>
[CmdletBinding()]
param(
    [ValidateSet('Lock', 'Configure')] [string] $Phase = 'Configure',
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
$AppFolder = Split-Path $BinFolder

function Test-OwnFolder([string] $path) {
    # Never take over a folder that also holds other things, such as D:\ or D:\Media.
    if ($path -eq (Join-Path $env:ProgramData 'Whisparr')) { return $true }
    if ([IO.Path]::GetPathRoot($path).TrimEnd('\') -eq $path) { return $false }
    if (-not (Test-Path -LiteralPath $path)) { return $true }
    $known = '^(config\.xml.*|whisparr2?\.(db.*|restore)|nlog\.config|whisparr\.pid|logs\.db.*|update_required|logs|UpdateLogs|Backups|MediaCover|asp|Sentry|bin(\..+)?|uninstall|unins\d+\..+)$'
    return -not (Get-ChildItem -LiteralPath $path -Force | Where-Object { $_.Name -notmatch $known } | Select-Object -First 1)
}

# Look before the log folder is created below
$ownData = Test-OwnFolder $DataFolder
$ownApp = Test-OwnFolder $AppFolder
if ($Phase -eq 'Lock') {
    # The data folder can not be trusted yet, so log next to this script (the private folder of the setup).
    $log = Join-Path $PSScriptRoot 'lock.log'
} else {
    New-Item -ItemType Directory -Force -Path (Join-Path $DataFolder 'logs') | Out-Null
    $log = Join-Path $DataFolder 'logs\setup.log'
}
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

function Get-RunAccountSid {
    # The account Whisparr runs as, or nothing when administrators and SYSTEM cover it.
    if ($StartMode -eq 'service') {
        $name = $ServiceAccount
        if ($name -eq 'Keep') {
            $service = Get-CimInstance -ClassName Win32_Service -Filter "Name='$ServiceName'"
            $name = if ($service) { $service.StartName } else { 'LocalService' }
        }
        switch -Regex ($name) {
            '^(NT AUTHORITY\\)?(LocalSystem|SYSTEM)$'     { return }
            '^(NT AUTHORITY\\)?Local ?Service$'          { return 'S-1-5-19' }
            '^(NT AUTHORITY\\)?Network ?Service$'        { return 'S-1-5-20' }
        }
        return ([Security.Principal.NTAccount] (Resolve-AccountName $name)).Translate([Security.Principal.SecurityIdentifier]).Value
    }

    # Started by the signed-in user, who is not always the administrator that approved the setup.
    $session = (Get-Process -Id $PID).SessionId
    $explorer = Get-CimInstance -ClassName Win32_Process -Filter "Name='explorer.exe' AND SessionId=$session" | Select-Object -First 1
    if ($explorer) {
        $owner = Invoke-CimMethod -InputObject $explorer -MethodName GetOwnerSid
        if ($owner.Sid) { return $owner.Sid }
    }
    $current = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    if ($current -ne 'S-1-5-18') { return $current }
    Write-Warning 'No signed-in user found: only administrators can run Whisparr.'
}

function Get-LinkType([IO.FileSystemInfo] $item) {
    # Only real links: deduplicated and cloud files are reparse points as well.
    if (-not ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { return }
    $type = (Get-Item -LiteralPath $item.FullName -Force).LinkType
    if ($type -in 'Junction', 'SymbolicLink') { return $type }
}

function Remove-Links([IO.DirectoryInfo] $folder) {
    # Somebody could have pointed a sub folder at a place they control. Removes the link, never its target.
    foreach ($item in @($folder.EnumerateFileSystemInfos())) {
        if (Get-LinkType $item) {
            Write-Warning "Removing the link $($item.FullName); the files it points to are kept."
            if ($item -is [IO.DirectoryInfo]) { [IO.Directory]::Delete($item.FullName, $false) } else { [IO.File]::Delete($item.FullName) }
        } elseif ($item -is [IO.DirectoryInfo]) {
            Remove-Links $item
        }
    }
}

function Assert-NoLink([string] $path) {
    if ((Test-Path -LiteralPath $path) -and (Get-LinkType (Get-Item -LiteralPath $path -Force))) {
        throw "$path is a link to another folder. Choose the real folder instead, or remove the link."
    }
}

function Assert-TrustedOwner([string] $path, [string] $writer, [string] $filter = '*') {
    # A new install must not adopt a configuration (with a known API key) that another user prepared.
    $trusted = @('S-1-5-18', 'S-1-5-19', 'S-1-5-32-544', [Security.Principal.WindowsIdentity]::GetCurrent().User.Value, $writer)
    foreach ($item in @(Get-ChildItem -LiteralPath $path -Filter $filter -Force)) {
        $owner = $item.GetAccessControl('Owner').GetOwner([Security.Principal.SecurityIdentifier]).Value
        if ($owner -notin $trusted) {
            $name = try { ([Security.Principal.SecurityIdentifier] $owner).Translate([Security.Principal.NTAccount]).Value } catch { $owner }
            throw "$($item.FullName) was made by another user ($name). Check it, then remove it or make Administrators its owner, and run the setup again."
        }
    }
}

function Enable-OwnershipPrivileges {
    # Needed for files whose owner denied access to administrators; icacls.exe inherits them.
    if (-not ('WhisparrSetup.Privileges' -as [type])) {
        Add-Type -Namespace WhisparrSetup -Name Privileges -MemberDefinition '[DllImport("ntdll.dll")] public static extern int RtlAdjustPrivilege(int privilege, bool enable, bool currentThread, out bool wasEnabled);'
    }
    $before = $false
    foreach ($privilege in 9, 17, 18) { # take ownership, backup, restore
        [void] [WhisparrSetup.Privileges]::RtlAdjustPrivilege($privilege, $true, $false, [ref] $before)
    }
}

function Assert-Inherits([IO.DirectoryInfo] $folder, [bool] $files) {
    # Every folder, and the files next to config.xml, must have lost their own permissions and owner.
    foreach ($item in $folder.EnumerateFileSystemInfos()) {
        $isFolder = $item -is [IO.DirectoryInfo]
        if (-not $isFolder -and -not $files) { continue }
        $acl = $item.GetAccessControl('Access, Owner')
        if ($acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -ne 'S-1-5-32-544' -or $acl.AreAccessRulesProtected -or
            $acl.GetAccessRules($true, $false, [Security.Principal.SecurityIdentifier]).Count -gt 0 -or (Get-LinkType $item)) {
            throw "The permissions of $($item.FullName) could not be set."
        }
        if ($isFolder) { Assert-Inherits $item $false }
    }
}

function Protect-Folder([string] $path, [string] $writer, [switch] $UsersRead, [switch] $CheckOwners) {
    Step "Protecting $path (writer: $(if ($writer) { $writer } else { 'administrators only' }))"
    Assert-NoLink $path
    New-Item -ItemType Directory -Force -Path $path | Out-Null

    $sddl = 'O:BAG:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)'
    if ($writer) {
        # Modify on everything inside, but no right to delete or rename the folder itself.
        $sddl += "(A;;0x1201bf;;;$writer)(A;OICIIO;0x1301bf;;;$writer)"
    }
    if ($UsersRead) { $sddl += '(A;OICI;0x1200a9;;;BU)' }
    $security = New-Object System.Security.AccessControl.DirectorySecurity
    $security.SetSecurityDescriptorSddlForm($sddl)
    $folder = New-Object IO.DirectoryInfo $path
    # Ownership first: an owner can always change the permissions back.
    & icacls.exe $path /setowner '*S-1-5-32-544' /L /Q | Out-Null
    $folder.SetAccessControl($security)

    # From here on nobody else can change the folder, so look (again) at what it is and what is in it.
    Assert-NoLink $path
    $acl = $folder.GetAccessControl('Access, Owner')
    if (-not $acl.AreAccessRulesProtected -or $acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -ne 'S-1-5-32-544') {
        throw "The permissions of $path could not be set."
    }
    if ($CheckOwners) { Assert-TrustedOwner $path $writer }

    Remove-Links $folder
    if (@($folder.EnumerateFileSystemInfos()).Count -gt 0) {
        & icacls.exe "$path\*" /setowner '*S-1-5-32-544' /T /C /L /Q | Out-Null
        & icacls.exe "$path\*" /reset /T /C /L /Q | Out-Null
        Assert-Inherits $folder $true
    }
}

function New-EmptyFolder([string] $path, [string] $writer) {
    # Nothing in here needs to survive, and it may hold a planted program or uninstall log.
    if (Test-Path -LiteralPath $path) {
        if (Get-LinkType (Get-Item -LiteralPath $path -Force)) {
            [IO.Directory]::Delete($path, $false) # the link, not its target
        } else {
            Remove-Links (New-Object IO.DirectoryInfo $path)
            Remove-Item -LiteralPath $path -Recurse -Force -ErrorAction Continue
        }
        if (Test-Path -LiteralPath $path) { throw "$path could not be emptied. Close the programs that use it and run the setup again." }
    }
    Protect-Folder $path $writer -UsersRead
}

function Protect-WhisparrFolders {
    $writer = Get-RunAccountSid
    Assert-NoLink $DataFolder
    Assert-NoLink $AppFolder
    $upgrade = [bool] ((Test-Path 'HKLM:\Software\Whisparr\Setup') -or (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) -or
        (Test-Path 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{56C1065D-3523-4025-B76D-6F73F67F7F69}_is1'))
    Enable-OwnershipPrivileges

    # Outer folders first: protecting a folder resets everything below it.
    $folders = @(@{ Path = $DataFolder; Own = $ownData; Writer = $writer; Read = $false })
    if ($AppFolder -ne $DataFolder) {
        $folders += @{ Path = $AppFolder; Own = $ownApp; Writer = ''; Read = $true }
    }
    foreach ($folder in ($folders | Sort-Object { $_.Path.Length })) {
        if ($folder.Own) {
            Protect-Folder $folder.Path $folder.Writer -UsersRead:$folder.Read -CheckOwners:(-not $upgrade -and $folder.Path -eq $DataFolder)
        } else {
            Write-Warning "$($folder.Path) also holds other files, so its permissions are kept. Other users of this computer may be able to change Whisparr's files there."
            New-Item -ItemType Directory -Force -Path $folder.Path | Out-Null
            if (-not $upgrade -and $folder.Path -eq $DataFolder) {
                foreach ($filter in 'config.xml', 'whisparr2.db*') { Assert-TrustedOwner $folder.Path $folder.Writer $filter }
            }
            if ($folder.Writer) { & icacls.exe $folder.Path /grant "*$($folder.Writer):(OI)(CI)M" /Q | Out-Null }
        }
    }

    # The updater replaces the files in bin, so the account needs to write there. The uninstaller runs
    # elevated and is for administrators only.
    New-EmptyFolder (Join-Path $AppFolder 'uninstall') ''
    New-EmptyFolder $BinFolder $writer # last: until here a failure leaves the old version working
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
    Step "Bin folder: $BinFolder"
    Step "Data folder: $DataFolder (custom: $customData)"

    if ($Phase -eq 'Lock') {
        Protect-WhisparrFolders
        Step 'Folders are protected'
        return # runs the finally block below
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
    if ($Phase -eq 'Lock') { [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'lock-error.txt'), $_.Exception.Message) }
    $exitCode = 1
} finally {
    Stop-Transcript | Out-Null
    if ($Phase -eq 'Lock' -and $exitCode -eq 0) {
        New-Item -ItemType Directory -Force -Path (Join-Path $DataFolder 'logs') | Out-Null
        Get-Content $log | Add-Content (Join-Path $DataFolder 'logs\setup.log')
    }
}
exit $exitCode
