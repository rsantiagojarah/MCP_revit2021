[CmdletBinding()]
param(
    [switch]$Offline,
    [string]$RevitInstallDir = 'C:\Program Files\Autodesk\Revit 2021',
    [string]$DotnetPath = '',
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release'
)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskArtifacts = Join-Path $taskRoot 'artifacts'
. (Join-Path $PSScriptRoot 'Resolve-Dotnet.ps1')
$taskDotnet = Resolve-RevitMcpDotnet -ExplicitPath $DotnetPath -PreferLocal:(!$Offline)
$env:DOTNET_CLI_HOME = Join-Path $taskArtifacts 'dotnet-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
$env:MSBUILDDISABLENODEREUSE = '1'
$taskFramework = if ($Offline) { 'net8.0' } else { 'net10.0' }
$taskSdkMajor = if ($Offline) { '8.' } else { '10.' }
$taskSdks = @(& $taskDotnet --list-sdks)
if ($LASTEXITCODE -ne 0 -or !($taskSdks | Where-Object { $_.StartsWith($taskSdkMajor) })) {
    throw "Se requiere SDK $taskSdkMajor para este modo. El modo -Offline utiliza SDK 8; el modo principal utiliza SDK 10."
}
if (!(Test-Path -LiteralPath (Join-Path $RevitInstallDir 'RevitAPI.dll'))) { throw 'No se encontro Revit 2021. Indica -RevitInstallDir.' }
$taskProperties = @("-p:ServerTargetFramework=$taskFramework", '-p:UseSharedCompilation=false', '-m:1')
$taskRestore = @()
if ($Offline) {
    $taskFeed = Join-Path $taskArtifacts 'empty-feed'
    New-Item -ItemType Directory -Force -Path $taskFeed | Out-Null
    $taskProperties += '-p:UseOfficialMcpSdk=false'
    $taskProperties += '-p:UseLocalFrameworkReferences=true'
    $taskRestore = @('--source', $taskFeed)
}
$taskProjects = @('src\RevitMcp.Addin\RevitMcp.Addin.csproj', 'src\RevitMcp.Server\RevitMcp.Server.csproj',
    'tests\RevitMcp.BridgeHarness\RevitMcp.BridgeHarness.csproj', 'tests\RevitMcp.Tests\RevitMcp.Tests.csproj')
foreach ($taskProject in $taskProjects) {
    & $taskDotnet build (Join-Path $taskRoot $taskProject) -c $Configuration @taskProperties "-p:RevitInstallDir=$RevitInstallDir" @taskRestore -v:minimal
    if ($LASTEXITCODE -ne 0) { throw "Fallo al compilar $taskProject." }
}
$taskPackage = Join-Path $taskArtifacts 'package'
$taskAddin = Join-Path $taskPackage 'addin'
$taskServer = Join-Path $taskPackage 'server'
New-Item -ItemType Directory -Force -Path $taskAddin, $taskServer | Out-Null
foreach ($taskName in @('RevitMcp.Addin.dll', 'RevitMcp.Contracts.dll')) {
    Copy-Item -LiteralPath (Join-Path $taskRoot "src\RevitMcp.Addin\bin\$Configuration\net48\$taskName") -Destination $taskAddin -Force
}
& $taskDotnet publish (Join-Path $taskRoot 'src\RevitMcp.Server\RevitMcp.Server.csproj') -c $Configuration -o $taskServer --no-restore @taskProperties -v:minimal
if ($LASTEXITCODE -ne 0) { throw 'Fallo al publicar servidor.' }
$taskMetadata = [ordered]@{ serverFramework = $taskFramework; officialMcpSdk = !$Offline.IsPresent; configuration = $Configuration;
    builtUtc = [DateTime]::UtcNow.ToString('O'); addinFramework = 'net48'; revitVersion = '2021'; dotnetPath = $taskDotnet }
$taskUtf8 = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText((Join-Path $taskPackage 'build-info.json'), ($taskMetadata | ConvertTo-Json), $taskUtf8)
$taskConfig = @{ mcpServers = @{ 'revit-2021' = @{ command = $taskDotnet; args = @((Join-Path $taskServer 'RevitMcp.Server.dll')) } } }
[System.IO.File]::WriteAllText((Join-Path $taskPackage 'mcp.config.json'), ($taskConfig | ConvertTo-Json -Depth 8), $taskUtf8)
& (Join-Path $PSScriptRoot 'Install-Addin.ps1') -StageOnly
Write-Host "Paquete preparado: $taskPackage"
if ($Offline) { Write-Host 'Modo local verificado: .NET 8 sin SDK MCP externo. El modo principal .NET 10 se compila sin -Offline.' }
