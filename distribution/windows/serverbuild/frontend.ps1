# Frontend build for the plex-server build kit. Started by build.ps1 in parallel with the .NET build.
# Expects PATH (node, yarn) and cache variables to be set by the caller; runs in the source folder.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
try {
  $t = Get-Date
  Write-Host "UI yarn install $($t.ToString('HH:mm:ss'))"
  & yarn install --frozen-lockfile --network-timeout 120000 --prefer-offline --non-interactive
  if ($LASTEXITCODE -ne 0) { throw "yarn install failed $LASTEXITCODE" }
  Write-Host "UI yarn install done in $([int]((Get-Date) - $t).TotalSeconds)s"
  $t = Get-Date
  if (Test-Path '_output\UI') { Remove-Item '_output\UI' -Recurse -Force }
  # Call webpack directly: 'yarn run build' first runs a rimraf glob over node_modules, which only costs time here.
  & node node_modules\webpack\bin\webpack.js --config frontend\build\webpack.config.js --env production
  if ($LASTEXITCODE -ne 0) { throw "webpack failed $LASTEXITCODE" }
  Write-Host "UI webpack done in $([int]((Get-Date) - $t).TotalSeconds)s"
  Write-Host 'UI OK'
  exit 0
} catch {
  Write-Host "UI FAILED: $_"
  exit 1
}
