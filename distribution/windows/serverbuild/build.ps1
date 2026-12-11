$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$w = 'C:\ProgramData\WhisparrBuild'
$sha = '__SHA__'
$ver = '__VER__'
# Speed-ups (2026-12-11):
# - node_modules survives between builds (moved aside while the source is replaced), so yarn install is incremental.
# - The built UI is cached in $w\uicache with a hash of all frontend inputs; when nothing changed the cached UI is reused.
# - When the UI must be built, it runs in parallel with the .NET build (frontend.ps1, log frontend.log).
# Set $env:WHISPARR_FORCE_UI = '1' to ignore the UI cache.
$start = Get-Date
# Fast folder delete/copy: Remove-Item and Copy-Item are slow on folders with thousands of files.
function Remove-Dir($path) { if (Test-Path $path) { cmd /c "rd /s /q `"$path`" 2>nul" | Out-Null; if (Test-Path $path) { Remove-Item $path -Recurse -Force } } }
function Copy-Dir($from, $to) { & robocopy $from $to /E /MT:16 /NFL /NDL /NJH /NJS /NP | Out-Null; if ($LASTEXITCODE -ge 8) { throw "robocopy $from -> $to failed $LASTEXITCODE" } }
function Step($name) { Write-Host ("STEP {0} {1:HH:mm:ss} (+{2}s)" -f $name, (Get-Date), [int]((Get-Date) - $start).TotalSeconds) }
Start-Transcript "$w\build.log" -Force
try {
  if (!(Test-Path "$w\dotnet\dotnet.exe")) {
    Step 'sdk'
    Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile "$w\dotnet-install.ps1" -UseBasicParsing
    & "$w\dotnet-install.ps1" -Channel 10.0 -InstallDir "$w\dotnet" -NoPath
  }
  if (!(Test-Path "$w\node\node.exe")) {
    Step 'node'
    $idx = Invoke-RestMethod https://nodejs.org/dist/index.json
    $nv = ($idx | Where-Object { $_.version -like 'v22.*' } | Select-Object -First 1).version
    Invoke-WebRequest "https://nodejs.org/dist/$nv/node-$nv-win-x64.zip" -OutFile "$w\node.zip" -UseBasicParsing
    Expand-Archive "$w\node.zip" "$w\nodetmp" -Force
    Move-Item (Get-ChildItem "$w\nodetmp" -Directory | Select-Object -First 1).FullName "$w\node"
  }
  $env:PATH = "$w\dotnet;$w\node;$env:PATH"
  $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
  $env:DOTNET_NOLOGO = '1'
  $env:npm_config_cache = "$w\npmcache"
  $env:YARN_CACHE_FOLDER = "$w\yarncache"
  if (!(Test-Path "$w\node\yarn.cmd")) {
    Step 'yarn tool'
    & npm install -g --prefix "$w\node" yarn@1.22.22
    if ($LASTEXITCODE -ne 0) { throw "yarn tool install failed $LASTEXITCODE" }
  }

  Step 'source'
  $keep = "$w\node_modules_keep"
  if (Test-Path "$w\src\node_modules") {
    Remove-Dir $keep
    Move-Item "$w\src\node_modules" $keep
  }
  Remove-Dir "$w\src"
  Remove-Dir "$w\srctmp"
  Invoke-WebRequest "https://codeload.github.com/rhisijmuiden/Whisparr/zip/$sha" -OutFile "$w\src.zip" -UseBasicParsing
  New-Item -ItemType Directory "$w\srctmp" | Out-Null
  & tar.exe -xf "$w\src.zip" -C "$w\srctmp"
  if ($LASTEXITCODE -ne 0) { throw "tar extract failed $LASTEXITCODE" }
  Move-Item (Get-ChildItem "$w\srctmp" -Directory | Select-Object -First 1).FullName "$w\src"
  Remove-Dir "$w\srctmp"
  if (Test-Path $keep) { Move-Item $keep "$w\src\node_modules" }
  Set-Location "$w\src"
  $props = 'src\Directory.Build.props'
  (Get-Content $props -Raw) -replace '<AssemblyVersion>[0-9.*]+</AssemblyVersion>', "<AssemblyVersion>$ver</AssemblyVersion>" | Set-Content $props -Encoding UTF8

  Step 'ui hash'
  $src = (Get-Location).Path
  $files = @(Get-ChildItem frontend -Recurse -File) + @(Get-Item package.json, yarn.lock, tsconfig.json, .yarnrc -ErrorAction SilentlyContinue)
  $sb = New-Object System.Text.StringBuilder
  foreach ($f in ($files | Sort-Object FullName)) {
    [void]$sb.AppendLine($f.FullName.Substring($src.Length).ToLowerInvariant() + ' ' + (Get-FileHash $f.FullName -Algorithm SHA256).Hash)
  }
  $sha256 = [Security.Cryptography.SHA256]::Create()
  $uiHash = -join ($sha256.ComputeHash([Text.Encoding]::UTF8.GetBytes($sb.ToString())) | ForEach-Object { $_.ToString('x2') })
  $uiCache = "$w\uicache"
  $cached = (Test-Path "$uiCache\hash.txt") -and (Test-Path "$uiCache\UI\index.html") -and ((Get-Content "$uiCache\hash.txt" -Raw).Trim() -eq $uiHash) -and ($env:WHISPARR_FORCE_UI -ne '1')
  $ui = $null
  if ($cached) {
    Write-Host "UI unchanged ($($uiHash.Substring(0, 12))), reusing cached UI"
  } else {
    Write-Host "UI changed ($($uiHash.Substring(0, 12))), building in parallel"
    $ui = Start-Process powershell.exe -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "$w\frontend.ps1" -WorkingDirectory $src -RedirectStandardOutput "$w\frontend.log" -RedirectStandardError "$w\frontend.err.log" -NoNewWindow -PassThru
    $null = $ui.Handle  # keeps ExitCode readable after the process ends
  }

  Step 'dotnet'
  & dotnet msbuild -restore src\Whisparr.sln -p:SelfContained=True -p:Configuration=Release -p:Platform=Windows -p:RuntimeIdentifiers=win-x64 -t:PublishAllRids -v:m -nologo -nodeReuse:false -tl:off
  $dotnetExit = $LASTEXITCODE
  Step 'dotnet done'

  if ($ui) {
    Step 'ui wait'
    $ui.WaitForExit()
    Get-Content "$w\frontend.log" | Select-Object -Last 15 | ForEach-Object { Write-Host "  $_" }
    if ($ui.ExitCode -ne 0) { Get-Content "$w\frontend.err.log" -ErrorAction SilentlyContinue | Select-Object -Last 30 | ForEach-Object { Write-Host "  $_" } }
    if ($ui.ExitCode -ne 0 -or !(Test-Path '_output\UI\index.html')) { throw "frontend build failed (see frontend.log)" }
    Remove-Dir "$uiCache\UI"
    Copy-Dir '_output\UI' "$uiCache\UI"
    Set-Content "$uiCache\hash.txt" $uiHash
  } else {
    Remove-Dir '_output\UI'
    Copy-Dir "$uiCache\UI" '_output\UI'
  }
  if ($dotnetExit -ne 0) { throw "dotnet build failed $dotnetExit" }

  Step 'package'
  $pkg = "$w\package"
  Remove-Dir $pkg
  Copy-Dir "_output\net10.0\win-x64\publish" $pkg
  Copy-Dir "_output\Whisparr.Update\net10.0\win-x64\publish" "$pkg\Whisparr.Update"
  Copy-Dir "_output\UI" "$pkg\UI"
  Copy-Item LICENSE $pkg
  Copy-Dir "_output\net10.0-windows\win-x64\publish" $pkg
  Remove-Item "$pkg\Whisparr.Mono.*","$pkg\Mono.Posix.NETStandard.*","$pkg\libMonoPosixHelper.*" -ErrorAction SilentlyContinue
  Copy-Item "$pkg\Whisparr.Windows.*" "$pkg\Whisparr.Update"
  $n = (Get-ChildItem $pkg -Recurse -File).Count
  Write-Host "PACKAGE files=$n version=$((Get-Item "$pkg\Whisparr.Core.dll").VersionInfo.FileVersion)"
  Step 'done'
  Write-Host 'BUILD OK'
} catch {
  if ($ui -and !$ui.HasExited) { $ui.Kill() }
  Write-Host "BUILD FAILED: $_"
} finally {
  Stop-Transcript
}
