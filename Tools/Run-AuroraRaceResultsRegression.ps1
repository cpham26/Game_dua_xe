[CmdletBinding()]
param(
    [string]$UnityEditor,
    [string]$FixtureDirectory,
    [ValidateSet('d3d11', 'd3d12')]
    [string]$GraphicsApi = 'd3d11',
    [ValidateRange(120, 1800)]
    [int]$TimeoutSeconds = 900
)

$ErrorActionPreference = 'Stop'
$source = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (!$UnityEditor) {
    $versionFile = Join-Path $source 'ProjectSettings\ProjectVersion.txt'
    $version = ((Get-Content -LiteralPath $versionFile | Select-String '^m_EditorVersion:').Line -split ': ', 2)[1].Trim()
    $UnityEditor = Join-Path $env:ProgramFiles "Unity\Hub\Editor\$version\Editor\Unity.exe"
}
if (!(Test-Path -LiteralPath $UnityEditor -PathType Leaf)) {
    throw "Unity editor not found: $UnityEditor"
}
if (!$FixtureDirectory) {
    $tempRoot = if (![string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) { Join-Path $env:LOCALAPPDATA 'Temp' } else { [IO.Path]::GetTempPath() }
    $temporaryRoot = Join-Path $tempRoot 'opencode'
    if (!(Test-Path -LiteralPath $temporaryRoot -PathType Container)) {
        New-Item -Path $temporaryRoot -ItemType Directory -Force | Out-Null
    }
    $FixtureDirectory = Join-Path $temporaryRoot ('Aurora-Race-Results-' + [guid]::NewGuid().ToString('N'))
}
$FixtureDirectory = [IO.Path]::GetFullPath($FixtureDirectory)
if ((Test-Path -LiteralPath $FixtureDirectory) -or
    $FixtureDirectory.StartsWith($source + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $FixtureDirectory.Equals($source, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Choose a new, empty fixture directory outside the source project: $FixtureDirectory"
}

New-Item -Path $FixtureDirectory -ItemType Directory | Out-Null
Copy-Item -LiteralPath (Join-Path $source 'Assets') -Destination $FixtureDirectory -Recurse
Copy-Item -LiteralPath (Join-Path $source 'ProjectSettings') -Destination $FixtureDirectory -Recurse
$editorScripts = Join-Path $FixtureDirectory 'Assets\Editor'
New-Item -Path $editorScripts -ItemType Directory -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'AuroraRaceResultsRegression.cs') -Destination $editorScripts

$projectSettingsFile = Join-Path $FixtureDirectory 'ProjectSettings\ProjectSettings.asset'
$playerSettings = [IO.File]::ReadAllText($projectSettingsFile)
$fixtureProductName = 'AuroraRaceResultsFixture-' + [guid]::NewGuid().ToString('N')
$playerSettings = [regex]::Replace($playerSettings, '(?m)^  companyName:.*$', '  companyName: AuroraRaceResultsFixture')
$playerSettings = [regex]::Replace($playerSettings, '(?m)^  productName:.*$', ('  productName: ' + $fixtureProductName))
[IO.File]::WriteAllText($projectSettingsFile, $playerSettings, [Text.UTF8Encoding]::new($false))

$dependencies = @{}
foreach ($module in @('animation', 'audio', 'imageconversion', 'imgui', 'particlesystem', 'physics', 'terrain', 'terrainphysics', 'ui', 'uielements', 'vehicles')) {
    $dependencies["com.unity.modules.$module"] = '1.0.0'
}
$packages = Join-Path $FixtureDirectory 'Packages'
New-Item -Path $packages -ItemType Directory -Force | Out-Null
$manifest = @{ dependencies = $dependencies } | ConvertTo-Json -Depth 4
[IO.File]::WriteAllText((Join-Path $packages 'manifest.json'), $manifest, [Text.UTF8Encoding]::new($false))

$log = Join-Path $FixtureDirectory 'aurora-race-results-regression.log'
$report = Join-Path $FixtureDirectory 'AuroraRaceResultsRegression.txt'
$arguments = "-batchmode -force-$GraphicsApi -projectPath `"$FixtureDirectory`" -executeMethod TeslaRoadster.EditorTools.AuroraRaceResultsRegression.RunBatch -logFile `"$log`""
Write-Output "Isolated fixture: $FixtureDirectory"
Write-Output 'Running MainScene -> AuroraIsland race result standings and finish regressions.'
$process = Start-Process -FilePath $UnityEditor -ArgumentList $arguments -WindowStyle Hidden -PassThru
$null = $process.Handle
if (!$process.WaitForExit($TimeoutSeconds * 1000)) {
    Stop-Process -Id $process.Id -Force
    throw "Unity regression timed out after $TimeoutSeconds seconds. Fixture retained: $FixtureDirectory"
}
if (Test-Path -LiteralPath $report -PathType Leaf) { Get-Content -LiteralPath $report }
if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $report)) {
    if (Test-Path -LiteralPath $log -PathType Leaf) {
        Select-String -LiteralPath $log -Pattern 'error CS[0-9]+','Exception:','Regression failed' |
            ForEach-Object { $_.Line }
    }
    throw "Race results regression failed. Unity exit code: $($process.ExitCode). Log: $log"
}
$reportText = [IO.File]::ReadAllText($report)
if ($reportText -notmatch '(?m)^Outcome: PASS\s*$' -or $reportText -match '(?m)^FAIL:') {
    throw "Unity exited without a passing race results report. Report: $report"
}
Write-Output "PASS: Play Mode report: $report"
