[CmdletBinding()]
param([string]$RevitInstallDir = 'C:\Program Files\Autodesk\Revit 2021')
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskArtifacts = Join-Path $taskRoot 'artifacts'
New-Item -ItemType Directory -Force -Path $taskArtifacts | Out-Null
$taskLogPath = Join-Path $taskArtifacts 'prepare-official.log'
$taskTranscript = $false
try {
    Start-Transcript -LiteralPath $taskLogPath -Force | Out-Null
    $taskTranscript = $true
    Write-Host '1/4 Comprobando NuGet...'
    $taskNuget = Invoke-WebRequest -UseBasicParsing -Uri 'https://api.nuget.org/v3/index.json' -TimeoutSec 30
    if ($taskNuget.StatusCode -ne 200) { throw 'NuGet no respondio con HTTP 200.' }
    . (Join-Path $PSScriptRoot 'Resolve-Dotnet.ps1')
    $taskDotnet = $null
    try {
        $taskCandidate = Resolve-RevitMcpDotnet -PreferLocal
        $taskSdks = @(& $taskCandidate --list-sdks)
        if ($LASTEXITCODE -eq 0 -and ($taskSdks | Where-Object { $_.StartsWith('10.') })) { $taskDotnet = $taskCandidate }
    }
    catch { Write-Host 'Se preparara una instalacion local del SDK.' }
    if (!$taskDotnet) {
        Write-Host '2/4 Descargando SDK .NET 10 para este proyecto. Puede tardar varios minutos...'
        $taskTools = Join-Path $taskRoot '.tools'
        $taskSdkDirectory = Join-Path $taskTools 'dotnet'
        New-Item -ItemType Directory -Force -Path $taskTools | Out-Null
        $taskInstaller = Join-Path $taskTools 'dotnet-install.ps1'
        Invoke-WebRequest -UseBasicParsing -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $taskInstaller -TimeoutSec 120
        # Microsoft's installer can call exit; isolate it from this setup session.
        $taskPowerShell = (Get-Process -Id $PID).Path
        & $taskPowerShell -NoProfile -File $taskInstaller -Channel '10.0' -Quality 'GA' -Architecture 'x64' -InstallDir $taskSdkDirectory -NoPath
        if ($LASTEXITCODE -ne 0) { throw 'Fallo la instalacion local del SDK .NET 10.' }
        $taskDotnet = Join-Path $taskSdkDirectory 'dotnet.exe'
        if (!(Test-Path -LiteralPath $taskDotnet)) { throw 'El instalador no genero dotnet.exe.' }
        $taskSdks = @(& $taskDotnet --list-sdks)
        if ($LASTEXITCODE -ne 0 -or !($taskSdks | Where-Object { $_.StartsWith('10.') })) { throw 'No se detecta SDK .NET 10 despues de la instalacion.' }
    }
    else { Write-Host "2/4 SDK .NET 10 disponible: $taskDotnet" }
    Write-Host '3/4 Restaurando dependencias y compilando con el SDK oficial MCP...'
    & (Join-Path $PSScriptRoot 'Build.ps1') -DotnetPath $taskDotnet -RevitInstallDir $RevitInstallDir
    Write-Host '4/4 Ejecutando pruebas...'
    & (Join-Path $PSScriptRoot 'Test.ps1') -SkipBuild -DotnetPath $taskDotnet
    Write-Host 'LISTO: variante oficial compilada y pruebas completadas.' -ForegroundColor Green
    Write-Host 'Esta comprobacion valida protocolo y puente mediante un simulador. La prueba dentro de Revit sigue siendo independiente.'
    Write-Host "Registro: $taskLogPath"
}
catch {
    Write-Host "No se completo la preparacion: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "Registro para revisar: $taskLogPath"
    throw
}
finally { if ($taskTranscript) { Stop-Transcript | Out-Null } }
