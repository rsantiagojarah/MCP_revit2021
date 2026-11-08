[CmdletBinding()]
param(
    [switch]$StageOnly,
    [switch]$StageUpdate,
    [string]$AddinsDirectory = (Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2021'),
    [string]$BinaryDirectory = (Join-Path $env:LOCALAPPDATA 'RevitMcp2021\addin')
)
$ErrorActionPreference = 'Stop'
if ($StageOnly -and $StageUpdate) { throw 'Elige -StageOnly o -StageUpdate, no ambos.' }
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskPackage = Join-Path $taskRoot 'artifacts\package\addin'
if (!(Test-Path -LiteralPath (Join-Path $taskPackage 'RevitMcp.Addin.dll'))) { throw 'Ejecuta scripts\Build.ps1 primero.' }
if ($StageOnly) {
    $AddinsDirectory = Join-Path $taskRoot 'artifacts\install'
    $BinaryDirectory = $taskPackage
}
else {
    if ((Get-Process -Name Revit -ErrorAction SilentlyContinue) -and !$StageUpdate) { throw 'Cierra Revit antes de instalar o actualizar el complemento. -StageUpdate prepara una DLL nueva para el proximo inicio.' }
    if ($StageUpdate) {
        $taskHash = (Get-FileHash -LiteralPath (Join-Path $taskPackage 'RevitMcp.Addin.dll') -Algorithm SHA256).Hash.Substring(0, 12)
        $taskContractsHash = (Get-FileHash -LiteralPath (Join-Path $taskPackage 'RevitMcp.Contracts.dll') -Algorithm SHA256).Hash.Substring(0, 8)
        $BinaryDirectory = Join-Path $BinaryDirectory ('build-' + $taskHash + '-' + $taskContractsHash)
    }
    New-Item -ItemType Directory -Path $BinaryDirectory -Force | Out-Null
    foreach ($taskName in @('RevitMcp.Addin.dll', 'RevitMcp.Contracts.dll')) {
        $taskSource = Join-Path $taskPackage $taskName
        $taskTarget = Join-Path $BinaryDirectory $taskName
        if (!(Test-Path -LiteralPath $taskTarget) -or (Get-FileHash -LiteralPath $taskSource).Hash -ne (Get-FileHash -LiteralPath $taskTarget).Hash) {
            Copy-Item -LiteralPath $taskSource -Destination $taskTarget -Force
        }
    }
}
New-Item -ItemType Directory -Path $AddinsDirectory -Force | Out-Null
$taskXml = New-Object System.Xml.XmlDocument
$taskXml.AppendChild($taskXml.CreateXmlDeclaration('1.0', 'utf-8', $null)) | Out-Null
$taskTop = $taskXml.CreateElement('RevitAddIns')
$taskXml.AppendChild($taskTop) | Out-Null
$taskEntry = $taskXml.CreateElement('AddIn')
$taskEntry.SetAttribute('Type', 'Application')
$taskTop.AppendChild($taskEntry) | Out-Null
$taskValues = [ordered]@{ Name = 'Revit MCP 2021'; Assembly = (Join-Path $BinaryDirectory 'RevitMcp.Addin.dll');
    AddInId = '22BDA964-B54C-4B7E-AED4-891564142458'; FullClassName = 'RevitMcp.Addin.App'; VendorId = 'RMC1';
    VendorDescription = 'Puente local MCP para Revit 2021' }
foreach ($taskKey in $taskValues.Keys) {
    $taskElement = $taskXml.CreateElement($taskKey)
    $taskElement.InnerText = $taskValues[$taskKey]
    $taskEntry.AppendChild($taskElement) | Out-Null
}
$taskManifest = Join-Path $AddinsDirectory 'RevitMcp2021.addin'
$taskXml.Save($taskManifest)
Write-Host "Manifiesto: $taskManifest"
if ($StageUpdate) { Write-Host 'Actualizacion preparada en una carpeta versionada. Guarda tus documentos y reinicia Revit para cargarla.' }
elseif (!$StageOnly) { Write-Host 'Complemento instalado. Abre Revit 2021 y consulta Complementos > MCP 2021 > Estado MCP.' }
