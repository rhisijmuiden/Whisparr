<#
.SYNOPSIS
    End-to-end test of the Windows installer and the built-in updater. For disposable machines only.

.DESCRIPTION
    1. installs the old version silently, as a service
    2. serves the new package from a local stand-in for api.github.com and starts "Install update"
       through the API, exactly as the Info screen does
    3. runs the new installer over it, also with the loose permissions of older versions and as Local System
    4. uninstalls

    After every step it checks that no other Windows user can change the program or read the API key.

    It installs and removes the "Whisparr" service, and temporarily edits the hosts file and trusts a
    self-signed certificate for api.github.com. It refuses to run outside CI unless -Force is given.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)] [string] $OldInstaller,
    [Parameter(Mandatory = $true)] [string] $OldVersion,
    [Parameter(Mandatory = $true)] [string] $NewInstaller,
    [Parameter(Mandatory = $true)] [string] $NewPackage,
    [Parameter(Mandatory = $true)] [string] $NewVersion,
    [int] $Port = 6970,
    [switch] $Force
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
if (-not $env:CI -and -not $Force) { throw 'This test changes the machine; use a disposable one and pass -Force.' }
if (Get-Service Whisparr -ErrorAction SilentlyContinue) { throw 'Whisparr is already installed here.' }

$OldInstaller, $NewInstaller, $NewPackage = $OldInstaller, $NewInstaller, $NewPackage | ForEach-Object { (Resolve-Path $_).Path }
$app = Join-Path $env:ProgramData 'Whisparr'
$data = Join-Path $env:SystemDrive 'WhisparrTestData'
$work = Join-Path ([IO.Path]::GetTempPath()) "whisparr-test-$PID"
New-Item -ItemType Directory -Force $work | Out-Null
$hosts = "$env:SystemRoot\System32\drivers\etc\hosts"
$hostsBefore = [IO.File]::ReadAllBytes($hosts)
$appId = '{8c1d2a6e-6a0c-4d4e-9a34-0d6f3b1c7e55}'
$cert = $null
$server = $null

function Step($text) { Write-Host ('[{0:HH:mm:ss}] {1}' -f (Get-Date), $text) }
function Assert($condition, $text) { if (-not $condition) { throw "FAILED: $text" }; Write-Host "  ok: $text" }

function Invoke-Setup($exe, $arguments, $name, [switch] $Refused) {
    $log = Join-Path $work "$name.log"
    $p = Start-Process $exe -ArgumentList (@('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"") + $arguments) -Wait -PassThru
    if ($Refused) {
        Assert ($p.ExitCode -ne 0) "$name is refused (exit code $($p.ExitCode))"
        return
    }
    Assert ($p.ExitCode -eq 0) "$name finished (exit code $($p.ExitCode))"
}

function Get-Config([string] $name) {
    ([xml] (Get-Content (Join-Path $data 'config.xml') -Raw)).Config.$name
}

function Invoke-Api([string] $path, [string] $method = 'Get', $body) {
    $request = @{ Uri = "http://127.0.0.1:$Port/api/v3/$path"; Method = $method; Headers = @{ 'X-Api-Key' = (Get-Config 'ApiKey') }; TimeoutSec = 30 }
    if ($body) { $request.Body = ($body | ConvertTo-Json); $request.ContentType = 'application/json' }
    Invoke-RestMethod @request
}

function Wait-Version([string] $version, [int] $seconds) {
    $seen = 'no answer'
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        try { $seen = (Invoke-Api 'system/status').version } catch { }
        if ($seen -eq $version) { break }
        Start-Sleep -Seconds 2
    }
    Assert ($seen -eq $version) "Whisparr $version answers on port $Port (last seen: $seen)"
}

function Assert-Service([string] $account = 'LocalService') {
    $service = Get-CimInstance Win32_Service -Filter "Name='Whisparr'"
    Assert ($service.State -eq 'Running') 'service is running'
    Assert ($service.StartName -like "*$account") "service account is $account ($($service.StartName))"
}

function Assert-Permissions([string] $writer) {
    # Only administrators, SYSTEM and the service account may change anything, and only they may read the API key.
    $trusted = @('S-1-5-18', 'S-1-5-32-544', $writer)
    $writeRights = 0x2 -bor 0x4 -bor 0x40 -bor 0x10000 -bor 0x40000 -bor 0x80000 # write, append, delete child, delete, change permissions, take ownership
    $uninstaller = (Get-ChildItem "$app\uninstall" -Filter 'unins*.exe' | Select-Object -First 1).FullName
    foreach ($path in $app, "$app\bin", "$app\bin\Whisparr.Console.exe", "$app\bin\UI\index.html", "$app\uninstall", $uninstaller, $data, "$data\config.xml", "$data\whisparr2.db") {
        $acl = Get-Acl -LiteralPath $path
        $secret = $path.StartsWith($data)
        $wrong = @($acl.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]) | Where-Object {
                $_.AccessControlType -eq 'Allow' -and $_.IdentityReference.Value -notin $trusted -and
                ($secret -or ([int] $_.FileSystemRights -band $writeRights))
            } | ForEach-Object { "$($_.IdentityReference) $($_.FileSystemRights)" })
        $owner = $acl.GetOwner([Security.Principal.SecurityIdentifier]).Value
        if ($owner -notin $trusted) { $wrong += "owner $owner" }
        Assert (-not $wrong) "no other user can $(if ($secret) { 'read or ' })change $path $($wrong -join ', ')"
    }
    foreach ($path in "$app\uninstall", $uninstaller) {
        $rules = (Get-Acl -LiteralPath $path).GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])
        Assert (-not ($rules | Where-Object { $_.IdentityReference.Value -eq 'S-1-5-19' })) "the service account can not change $path"
    }
}

$install = @("/PORT=$Port", '/BIND=local', '/FIREWALL=no', '/STARTMODE=service', '/CHANNEL=production', '/AUTOUPDATE=no')
$elsewhere = Join-Path $env:SystemDrive 'WhisparrTestElsewhere'
$shared = Join-Path $env:SystemDrive 'WhisparrTestShared'

try {
    Step 'Installing over a configuration that another user prepared'
    New-Item -ItemType Directory $data | Out-Null
    Set-Content "$data\config.xml" '<Config><ApiKey>0123456789abcdef0123456789abcdef</ApiKey></Config>'
    & icacls.exe "$data\config.xml" /setowner '*S-1-5-32-545' /Q | Out-Null
    Invoke-Setup $OldInstaller (@("/DATADIR=`"$data`"") + $install) 'planted' -Refused
    Assert (-not (Get-Service Whisparr -ErrorAction SilentlyContinue)) 'nothing was installed'
    Remove-Item $data -Recurse -Force

    Step "Installing $OldVersion"
    Invoke-Setup $OldInstaller (@("/DATADIR=`"$data`"") + $install) 'install'
    Wait-Version $OldVersion 120
    Assert-Service
    Assert-Permissions 'S-1-5-19'

    Step 'Starting the api.github.com stand-in'
    $cert = New-SelfSignedCertificate -DnsName 'api.github.com' -CertStoreLocation Cert:\LocalMachine\My -NotAfter (Get-Date).AddDays(1)
    $root = New-Object Security.Cryptography.X509Certificates.X509Store 'Root', 'LocalMachine'
    $root.Open('ReadWrite')
    $root.Add((New-Object Security.Cryptography.X509Certificates.X509Certificate2 (, $cert.RawData)))
    $root.Close()
    & netsh http add sslcert ipport=0.0.0.0:443 certhash=$($cert.Thumbprint) "appid=$appId" | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Binding the certificate failed' }

    $name = Split-Path $NewPackage -Leaf
    # ConvertTo-Json unwraps a one-element array in Windows PowerShell, hence the literal brackets.
    $releases = '[' + (@{
            tag_name     = "v$NewVersion"
            draft        = $false
            prerelease   = $false
            body         = 'Update test'
            published_at = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
            assets       = @(@{
                    name                 = $name
                    digest               = 'sha256:' + (Get-FileHash $NewPackage -Algorithm SHA256).Hash.ToLowerInvariant()
                    browser_download_url = "https://api.github.com/download/$name"
                })
        } | ConvertTo-Json -Depth 5) + ']'

    $server = Start-Job -ArgumentList $releases, $NewPackage -ScriptBlock {
        param($releases, $package)
        $listener = New-Object Net.HttpListener
        $listener.Prefixes.Add('https://api.github.com:443/')
        $listener.Start()
        while ($true) {
            $context = $listener.GetContext()
            Write-Output "$($context.Request.HttpMethod) $($context.Request.Url.PathAndQuery)"
            $response = $context.Response
            try {
                if ($context.Request.Url.AbsolutePath -eq '/repos/rhisijmuiden/Whisparr/releases') {
                    $bytes = [Text.Encoding]::UTF8.GetBytes($releases)
                    $response.ContentType = 'application/json'
                    $response.ContentLength64 = $bytes.Length
                    $response.OutputStream.Write($bytes, 0, $bytes.Length)
                } elseif ($context.Request.Url.AbsolutePath -like '/download/*') {
                    $file = [IO.File]::OpenRead($package)
                    try {
                        $response.ContentType = 'application/octet-stream'
                        $response.ContentLength64 = $file.Length
                        $file.CopyTo($response.OutputStream)
                    } finally { $file.Close() }
                } else {
                    $response.StatusCode = 404
                }
            } catch { Write-Output "ERROR $_" } finally { $response.Close() }
        }
    }
    Add-Content $hosts "`r`n127.0.0.1 api.github.com"
    Clear-DnsClientCache

    Step "Updating to $NewVersion from inside the app"
    $status = $null
    for ($i = 0; $i -lt 10 -and -not $status; $i++) {
        try { $status = Invoke-Api 'update/status/check' 'Post' } catch { Write-Host "  $($_.Exception.Message)"; Start-Sleep -Seconds 2 }
    }
    Write-Host ($status | ConvertTo-Json -Depth 5)
    Invoke-Api 'command' 'Post' @{ name = 'ApplicationUpdate' } | Out-Null
    Wait-Version $NewVersion 300
    Assert-Service
    Assert ((Get-Config 'Port') -eq "$Port") 'settings were kept'
    # The updater falls back to a console process when it may not start the service.
    $servicePid = (Get-CimInstance Win32_Service -Filter "Name='Whisparr'").ProcessId
    $owner = (Get-NetTCPConnection -LocalPort $Port -State Listen | Select-Object -First 1).OwningProcess
    Assert ($owner -eq $servicePid) 'the service itself serves the web interface'
    Assert-Permissions 'S-1-5-19'

    Step "Running the $NewVersion installer over it"
    $apiKey = Get-Config 'ApiKey'
    # The rights that versions up to 2.3.0.12 gave, plus a file somebody left behind.
    foreach ($folder in $app, $data) { & icacls.exe $folder /inheritance:e /grant '*S-1-5-32-545:(OI)(CI)M' '*S-1-1-0:(OI)(CI)(IO)M' /Q | Out-Null }
    Set-Content "$app\bin\planted.dll" 'x'
    # Links to a folder that somebody else controls
    New-Item -ItemType Directory $elsewhere | Out-Null
    Set-Content "$elsewhere\unins000.dat" 'x'
    Remove-Item "$app\uninstall" -Recurse -Force
    New-Item -ItemType Junction -Path "$app\uninstall" -Target $elsewhere | Out-Null
    New-Item -ItemType Directory -Force "$data\MediaCover" | Out-Null
    New-Item -ItemType Junction -Path "$data\MediaCover\planted" -Target $elsewhere | Out-Null
    Invoke-Setup $NewInstaller @() 'upgrade'
    Wait-Version $NewVersion 120
    Assert-Service
    Assert ((Get-Config 'ApiKey') -eq $apiKey) 'the existing data folder is reused'
    Assert (-not (Test-Path "$app\bin\planted.dll")) 'unknown program files are removed'
    Assert (-not (Get-Item "$app\uninstall" -Force).LinkType) 'the uninstaller is not behind a link'
    Assert (-not (Test-Path "$data\MediaCover\planted")) 'links in the data folder are removed'
    Assert ((Get-ChildItem $elsewhere).Name -eq 'unins000.dat') 'the target of the links is untouched'
    Assert-Permissions 'S-1-5-19'

    Step 'Switching to Local System'
    # This account is allowed to change permissions, so it shows that Whisparr leaves them alone.
    Invoke-Setup $NewInstaller @('/SERVICEACCOUNT=LocalSystem') 'localsystem'
    Wait-Version $NewVersion 120
    Assert-Service 'LocalSystem'
    Assert-Permissions

    Step 'Uninstalling'
    Invoke-Setup (Get-ChildItem "$app\uninstall" -Filter 'unins*.exe' | Select-Object -First 1).FullName @() 'uninstall'
    # The uninstaller continues in a copy of itself.
    for ($i = 0; $i -lt 60 -and (Test-Path "$app\bin\Whisparr.exe"); $i++) { Start-Sleep -Seconds 1 }
    Assert (-not (Get-Service Whisparr -ErrorAction SilentlyContinue)) 'service is removed'
    Assert (-not (Test-Path "$app\bin\Whisparr.exe")) 'program files are removed'
    Assert (Test-Path (Join-Path $data 'whisparr2.db')) 'the database is kept'

    Step 'Sharing a data folder with other files, twice'
    New-Item -ItemType Directory "$shared\Films" | Out-Null
    Set-Content "$shared\Films\film.mkv" 'x'
    $before = (Get-Acl "$shared\Films").GetSecurityDescriptorSddlForm('Owner')
    foreach ($round in 1, 2) {
        Invoke-Setup $NewInstaller (@("/DATADIR=`"$shared`"") + $install) "shared$round"
        Assert (-not (Get-Acl $shared).AreAccessRulesProtected) 'the shared folder keeps inheriting its permissions'
        Assert ((Get-Acl "$shared\Films").GetSecurityDescriptorSddlForm('Owner') -eq $before) 'the other files keep their owner'
        Assert ((Get-Service Whisparr).Status -eq 'Running') 'service is running'
    }
    Invoke-Setup (Get-ChildItem "$app\uninstall" -Filter 'unins*.exe' | Select-Object -First 1).FullName @() 'uninstall-shared'
    Step 'All tests passed'
} catch {
    Write-Host "::error::$($_.Exception.Message)"
    if ($server) { Write-Host '--- requests to the stand-in'; Receive-Job $server -ErrorAction Continue | Out-Host }
    $logs = @(Get-ChildItem $work, (Join-Path $data 'logs'), (Join-Path $data 'UpdateLogs') -File -Recurse -ErrorAction SilentlyContinue | Where-Object { $_.Extension -in '.log', '.txt' })
    foreach ($log in $logs) {
        Write-Host "--- $($log.FullName)"
        Get-Content $log.FullName -Tail 80 | Out-Host
    }
    throw
} finally {
    [IO.File]::WriteAllBytes($hosts, $hostsBefore)
    if ($server) { Stop-Job $server; Remove-Job $server -Force }
    if ($cert) {
        & netsh http delete sslcert ipport=0.0.0.0:443 | Out-Null
        Remove-Item "Cert:\LocalMachine\My\$($cert.Thumbprint)", "Cert:\LocalMachine\Root\$($cert.Thumbprint)" -ErrorAction SilentlyContinue
    }
}
