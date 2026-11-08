[CmdletBinding()]
param([switch]$Diagnose)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskServer = Join-Path $taskRoot 'artifacts\package\server\RevitMcp.Server.dll'
if (!(Test-Path -LiteralPath $taskServer)) { throw 'Ejecuta scripts\Build.ps1 primero.' }
. (Join-Path $PSScriptRoot 'Resolve-Dotnet.ps1')
$taskMetadataPath = Join-Path $taskRoot 'artifacts\package\build-info.json'
$taskDotnetPath = ''
if (Test-Path -LiteralPath $taskMetadataPath) { $taskDotnetPath = (Get-Content -Raw -LiteralPath $taskMetadataPath | ConvertFrom-Json).dotnetPath }
$taskDotnet = Resolve-RevitMcpDotnet -ExplicitPath $taskDotnetPath
if ($Diagnose) { & $taskDotnet $taskServer --diagnose }
else { & $taskDotnet $taskServer }
exit $LASTEXITCODE
