<#
.SYNOPSIS
    Builds the Whisparr Windows installer (Inno Setup) on a Windows machine.

.DESCRIPTION
    Without -Source the script builds Whisparr from this checkout first (.NET win-x64 publish + UI),
    assembles the package in _artifacts\win-x64\net10.0\Whisparr and then compiles whisparr.iss.
    Missing tools (.NET 10 SDK, Node 22 + yarn, Inno Setup) are downloaded into -ToolsDir.

.EXAMPLE
    .\build-installer.ps1 -Version 2.3.0.10

.EXAMPLE
    # Package already built (for example an extracted release zip)
    .\build-installer.ps1 -Version 2.3.0.10 -Source C:\temp\Whisparr

.EXAMPLE
    # Also write Whisparr.<version>.win-x64.zip, the package the built-in updater downloads
    .\build-installer.ps1 -Version 2.3.0.10 -Zip
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)] [ValidatePattern('^\d+\.\d+\.\d+\.\d+$')] [string] $Version,
    [string] $Source,
    [string] $OutputDir,
    [string] $ToolsDir = (Join-Path $env:ProgramData 'WhisparrBuild\tools'),
    [string] $InnoVersion = '7.1.1',
    # Default update channel of the build: v2 = production, v2-develop = test
    [ValidateSet('v2', 'v2-develop')] [string] $Branch = 'v2',
    [switch] $Zip,
    # Reuse _output\UI from an earlier run
    [switch] $SkipUi
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
if (-not $OutputDir) { $OutputDir = Join-Path $repo '_artifacts' }
New-Item -ItemType Directory -Force -Path $ToolsDir, $OutputDir | Out-Null
# ISCC resolves a relative output folder against the .iss file
$OutputDir = (Resolve-Path $OutputDir).Path
$start = Get-Date
function Step($name) { Write-Host ("STEP {0} {1:HH:mm:ss} (+{2}s)" -f $name, (Get-Date), [int]((Get-Date) - $start).TotalSeconds) }

function Test-InnoSetup6 {
    # whisparr.iss needs 6.7; ISCC.exe itself carries no usable version number.
    $key = 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1'
    $installed = (Get-ItemProperty $key -ErrorAction SilentlyContinue).DisplayVersion
    return [bool] ($installed -and ([version] ($installed -replace '[^\d.].*$', '') -ge [version] '6.7'))
}

function Get-Iscc {
    $candidates = @(
        $env:ISCC,
        (Join-Path $ToolsDir 'inno\ISCC.exe'),
        "${env:ProgramFiles}\Inno Setup 7\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
        $(if (Test-InnoSetup6) { "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" })
    ) | Where-Object { $_ -and (Test-Path $_) }
    if ($candidates) { return @($candidates)[0] }

    Step "inno $InnoVersion"
    $tag = 'is-' + ($InnoVersion -replace '\.', '_')
    $file = if ($InnoVersion -like '6.*') { "innosetup-$InnoVersion.exe" } else { "innosetup-$InnoVersion-x64.exe" }
    $exe = Join-Path $ToolsDir $file
    Invoke-WebRequest "https://github.com/jrsoftware/issrc/releases/download/$tag/$file" -OutFile $exe -UseBasicParsing
    $signature = Get-AuthenticodeSignature $exe
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'Pyrsys|Jordan Russell') {
        throw "Inno Setup download is not signed by its publisher ($($signature.Status), $($signature.SignerCertificate.Subject))"
    }
    $p = Start-Process $exe -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', '/CURRENTUSER', '/NOICONS', "/DIR=`"$(Join-Path $ToolsDir 'inno')`"" -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "Inno Setup install failed ($($p.ExitCode))" }
    return (Join-Path $ToolsDir 'inno\ISCC.exe')
}

function Use-BuildTools {
    $hasSdk = (Get-Command dotnet -ErrorAction SilentlyContinue) -and ((& dotnet --list-sdks 2>$null) -match '^10\.')
    if (-not $hasSdk -and -not (Test-Path "$ToolsDir\dotnet\dotnet.exe")) {
        Step 'dotnet sdk'
        Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile "$ToolsDir\dotnet-install.ps1" -UseBasicParsing
        & "$ToolsDir\dotnet-install.ps1" -Channel 10.0 -InstallDir "$ToolsDir\dotnet" -NoPath
    }
    $hasNode = (Get-Command node -ErrorAction SilentlyContinue) -and ([int]((& node --version) -replace '^v(\d+).*', '$1') -ge 20)
    if (-not $hasNode -and -not (Test-Path "$ToolsDir\node\node.exe")) {
        Step 'node'
        $nv = ((Invoke-RestMethod https://nodejs.org/dist/index.json) | Where-Object { $_.version -like 'v22.*' } | Select-Object -First 1).version
        Invoke-WebRequest "https://nodejs.org/dist/$nv/node-$nv-win-x64.zip" -OutFile "$ToolsDir\node.zip" -UseBasicParsing
        Expand-Archive "$ToolsDir\node.zip" "$ToolsDir\nodetmp" -Force
        Move-Item (Get-ChildItem "$ToolsDir\nodetmp" -Directory | Select-Object -First 1).FullName "$ToolsDir\node"
        Remove-Item "$ToolsDir\nodetmp", "$ToolsDir\node.zip" -Recurse -Force
    }
    $env:PATH = "$ToolsDir\dotnet;$ToolsDir\node;$env:PATH"
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    if (-not (Get-Command yarn -ErrorAction SilentlyContinue)) {
        Step 'yarn'
        & npm install -g --prefix "$ToolsDir\node" yarn@1.22.22
        if ($LASTEXITCODE -ne 0) { throw "yarn install failed ($LASTEXITCODE)" }
    }
}

function Build-Package {
    Use-BuildTools
    Push-Location $repo
    try {
        if (-not $SkipUi) {
            Step 'ui'
            & yarn install --frozen-lockfile --network-timeout 120000 --non-interactive
            if ($LASTEXITCODE -ne 0) { throw "yarn install failed ($LASTEXITCODE)" }
            & node node_modules\webpack\bin\webpack.js --config frontend\build\webpack.config.js --env production
            if ($LASTEXITCODE -ne 0) { throw "webpack failed ($LASTEXITCODE)" }
        }

        Step 'dotnet'
        & dotnet msbuild -restore src\Whisparr.sln -p:SelfContained=True -p:Configuration=Release -p:Platform=Windows `
            -p:RuntimeIdentifiers=win-x64 -p:AssemblyVersion=$Version -p:AssemblyConfiguration=$Branch -t:PublishAllRids -v:m -nologo -nodeReuse:false
        if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }

        Step 'package'
        $pkg = Join-Path $repo '_artifacts\win-x64\net10.0\Whisparr'
        if (Test-Path $pkg) { Remove-Item $pkg -Recurse -Force }
        New-Item -ItemType Directory -Force $pkg | Out-Null
        Copy-Item '_output\net10.0\win-x64\publish\*' $pkg -Recurse -Force
        Copy-Item '_output\Whisparr.Update\net10.0\win-x64\publish' "$pkg\Whisparr.Update" -Recurse -Force
        Copy-Item '_output\UI' "$pkg\UI" -Recurse -Force
        Copy-Item LICENSE $pkg
        Copy-Item '_output\net10.0-windows\win-x64\publish\*' $pkg -Recurse -Force
        Remove-Item "$pkg\Whisparr.Mono.*", "$pkg\Mono.Posix.NETStandard.*", "$pkg\libMonoPosixHelper.*" -ErrorAction SilentlyContinue
        Copy-Item "$pkg\Whisparr.Windows.*" "$pkg\Whisparr.Update"
    } finally {
        Pop-Location
    }
}

if (-not $Source) {
    # Native tools write to the pipeline; keep that out of the function result.
    Build-Package | Out-Host
    $Source = Join-Path $repo '_artifacts\win-x64\net10.0\Whisparr'
}
$Source = (Resolve-Path $Source).Path
if (-not (Test-Path (Join-Path $Source 'Whisparr.Console.exe'))) { throw "Whisparr.Console.exe not found in $Source" }

if ($Zip) {
    # Same layout as the other release packages: one Whisparr folder in the root.
    Step 'zip'
    $zipFile = Join-Path $OutputDir "Whisparr.$Version.win-x64.zip"
    if (Test-Path $zipFile) { Remove-Item $zipFile -Force }
    & "$env:SystemRoot\System32\tar.exe" -a -c -f $zipFile -C (Split-Path $Source) (Split-Path $Source -Leaf)
    if ($LASTEXITCODE -ne 0) { throw "Creating $zipFile failed ($LASTEXITCODE)" }
}

$iscc = Get-Iscc
Step 'installer'
& $iscc /Q "/DAppVersion=$Version" "/DSource=$Source" "/DOutputDir=$OutputDir" (Join-Path $PSScriptRoot 'whisparr.iss')
if ($LASTEXITCODE -ne 0) { throw "ISCC failed ($LASTEXITCODE)" }
$out = Join-Path $OutputDir "Whisparr.$Version.win-x64-installer.exe"
Step 'done'
Write-Host "INSTALLER $out $([math]::Round((Get-Item $out).Length / 1MB, 1)) MB"
