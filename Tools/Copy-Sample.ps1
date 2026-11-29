[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$source = Join-Path $project 'Assets/Basic Dialogue'
$target = Join-Path $project 'Packages/scenarioengine/Samples~/Basic Dialogue'
if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
New-Item -ItemType Directory -Path $target -Force | Out-Null
Copy-Item -Path (Join-Path $source '*') -Destination $target -Recurse
Get-ChildItem -LiteralPath $target -Recurse -File -Filter '*.asset' | ForEach-Object {
    $text = [IO.File]::ReadAllText($_.FullName)
    $withoutIdentity = $text -replace '(?m)^(\s*_databaseIdentity:)[^\r\n]*', '$1 '
    if ($withoutIdentity -ne $text) { [IO.File]::WriteAllText($_.FullName, $withoutIdentity) }
}
Write-Host "Copied the sample to $target"
