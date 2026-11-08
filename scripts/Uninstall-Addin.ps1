[CmdletBinding()]
param([string]$AddinsDirectory = (Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2021'))
$ErrorActionPreference = 'Stop'
if (Get-Process -Name Revit -ErrorAction SilentlyContinue) { throw 'Cierra Revit antes de desinstalar.' }
$taskManifest = Join-Path $AddinsDirectory 'RevitMcp2021.addin'
if (Test-Path -LiteralPath $taskManifest) { Remove-Item -LiteralPath $taskManifest }
Write-Host 'Manifiesto retirado. Los binarios y registros se conservan.'
