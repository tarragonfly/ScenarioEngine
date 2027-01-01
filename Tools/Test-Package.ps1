[CmdletBinding()]
param(
    [string] $EditorPath = $env:UNITY_EDITOR_PATH,
    [ValidateRange(60, 7200)] [int] $TimeoutSeconds = 1800,
    [switch] $Player
)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$versionText = [IO.File]::ReadAllText((Join-Path $project 'ProjectSettings/ProjectVersion.txt'))
if ($versionText -notmatch '(?m)^m_EditorVersion: (\S+)') { throw 'ProjectVersion.txt has no editor version.' }
$version = $Matches[1]
if (-not $EditorPath) { $EditorPath = "C:\Program Files\Unity\Hub\Editor\$version\Editor\Unity.exe" }
if (-not (Test-Path -LiteralPath $EditorPath -PathType Leaf)) { throw "Unity $version not found. Pass -EditorPath or set UNITY_EDITOR_PATH." }

function Get-FileHashes([string] $folder) {
    $hashes = @{}
    Get-ChildItem -LiteralPath $folder -Recurse -File | ForEach-Object {
        $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
        if ($_.Extension -eq '.asset') {
            $text = [IO.File]::ReadAllText($_.FullName) -replace '(?m)^(\s*_databaseIdentity:)[^\r\n]*', '$1 '
            $hash = [BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($text)))
        }
        $hashes[$_.FullName.Substring($folder.Length).Replace('\', '/')] = $hash
    }
    return $hashes
}

$sample = Get-FileHashes (Join-Path $project 'Assets/Basic Dialogue')
$packaged = Get-FileHashes (Join-Path $project 'Packages/scenarioengine/Samples~/Basic Dialogue')
$differences = @($sample.Keys + $packaged.Keys | Sort-Object -Unique | Where-Object { $sample[$_] -ne $packaged[$_] })
if ($differences.Count -gt 0) {
    throw "Samples~/Basic Dialogue differs from Assets/Basic Dialogue ($($differences -join ', ')). Run Tools/Copy-Sample.ps1."
}

$logs = Join-Path $project 'Logs'
[IO.Directory]::CreateDirectory($logs) | Out-Null

function Invoke-UnityTests([string] $platform, [string[]] $assemblies, [string[]] $platformArguments = @()) {
    $results = Join-Path $logs "$($platform.ToLowerInvariant())-results.xml"
    $log = Join-Path $logs "$($platform.ToLowerInvariant()).log"
    if (Test-Path -LiteralPath $results) { Remove-Item -LiteralPath $results }
    $arguments = @('-batchmode', '-projectPath', $project, '-runTests', '-testPlatform', $platform, '-testResults', $results, '-logFile', $log) + $platformArguments | ForEach-Object { '"' + $_ + '"' }
    $process = Start-Process -FilePath $EditorPath -ArgumentList $arguments -PassThru
    if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
        $process.Kill()
        throw "The $platform run exceeded $TimeoutSeconds seconds. See $log."
    }

    if (-not (Test-Path -LiteralPath $results)) { throw "No $platform test results were written. See $log." }
    [xml] $xml = Get-Content -LiteralPath $results -Raw
    $run = $xml.'test-run'
    if ($run.result -ne 'Passed' -or [int]$run.failed -ne 0 -or [int]$run.total -le 0) {
        throw "$platform tests failed: $($run.failed) of $($run.total). See $results."
    }
    foreach ($assembly in $assemblies) {
        $suite = $xml.SelectSingleNode("//test-suite[@type='Assembly' and @name='$assembly.dll']")
        if (-not $suite -or [int]$suite.total -le 0 -or $suite.result -ne 'Passed') { throw "$assembly is missing, empty or failed in the $platform run." }
    }
    Write-Host "$platform tests passed: $($run.passed) of $($run.total)."
}

$samplePlayModeTests = 'ScenarioEngine.Samples.BasicDialogue.PlayModeTests'
Invoke-UnityTests 'EditMode' @('ScenarioEngine.Tests', 'ScenarioEngine.Editor.Tests')
Invoke-UnityTests 'PlayMode' @($samplePlayModeTests)
if ($Player) {
    $projectSettings = Join-Path $project 'ProjectSettings'
    $projectSettingsBeforePlayerBuild = Join-Path ([IO.Path]::GetTempPath()) ("ScenarioEngineProjectSettings-" + [Guid]::NewGuid().ToString('N'))
    Copy-Item -LiteralPath $projectSettings -Destination $projectSettingsBeforePlayerBuild -Recurse
    try {
        Invoke-UnityTests 'StandaloneWindows64' @($samplePlayModeTests) @('-testSettingsFile', (Join-Path $PSScriptRoot 'il2cpp-player-test-settings.json'))
    }
    finally {
        Get-ChildItem -LiteralPath $projectSettings -Recurse -File |
            Where-Object { -not (Test-Path -LiteralPath (Join-Path $projectSettingsBeforePlayerBuild $_.FullName.Substring($projectSettings.Length))) } |
            Remove-Item
        Copy-Item -Path (Join-Path $projectSettingsBeforePlayerBuild '*') -Destination $projectSettings -Recurse -Force
        Remove-Item -LiteralPath $projectSettingsBeforePlayerBuild -Recurse
    }
}
