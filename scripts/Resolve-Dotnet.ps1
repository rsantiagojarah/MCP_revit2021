function Resolve-RevitMcpDotnet {
    param([string]$ExplicitPath = '', [switch]$PreferLocal)
    $taskProjectRoot = Split-Path -Parent $PSScriptRoot
    if ($ExplicitPath) {
        if (!(Test-Path -LiteralPath $ExplicitPath -PathType Leaf)) { throw "No se encontro dotnet: $ExplicitPath" }
        return (Resolve-Path -LiteralPath $ExplicitPath).Path
    }
    $taskLocalDotnet = Join-Path $taskProjectRoot '.tools\dotnet\dotnet.exe'
    if ($PreferLocal -and (Test-Path -LiteralPath $taskLocalDotnet)) { return $taskLocalDotnet }
    $taskCommand = Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue
    if (!$taskCommand) { throw 'No se encontro dotnet. Ejecuta scripts\Prepare-Official.ps1 desde PowerShell.' }
    return $taskCommand.Source
}
