[CmdletBinding()]
param([switch]$Offline, [switch]$SkipBuild, [string]$DotnetPath = '')
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
if (!$SkipBuild) { & (Join-Path $PSScriptRoot 'Build.ps1') -Offline:$Offline -DotnetPath $DotnetPath }
$taskMetadata = Get-Content -Raw -LiteralPath (Join-Path $taskRoot 'artifacts\package\build-info.json') | ConvertFrom-Json
$taskAssembly = Join-Path $taskRoot "tests\RevitMcp.Tests\bin\$($taskMetadata.configuration)\$($taskMetadata.serverFramework)\RevitMcp.Tests.dll"
$env:DOTNET_CLI_HOME = Join-Path $taskRoot 'artifacts\dotnet-home'
. (Join-Path $PSScriptRoot 'Resolve-Dotnet.ps1')
if (!$DotnetPath) { $DotnetPath = $taskMetadata.dotnetPath }
$taskDotnet = Resolve-RevitMcpDotnet -ExplicitPath $DotnetPath
& $taskDotnet $taskAssembly $taskRoot | Tee-Object -FilePath (Join-Path $taskRoot 'artifacts\test-results.txt')
if ($LASTEXITCODE -ne 0) { throw 'Las pruebas fallaron. Revisa artifacts\test-results.txt.' }
