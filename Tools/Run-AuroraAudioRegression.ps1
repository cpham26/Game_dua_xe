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
function Get-ProductionScriptManifest([string]$ProjectDirectory) {
    @(Get-ChildItem -LiteralPath (Join-Path $ProjectDirectory 'Assets') -Filter '*.cs' -File -Recurse |
        Sort-Object FullName | ForEach-Object {
            $relativePath = $_.FullName.Substring($ProjectDirectory.Length + 1).Replace('\', '/')
            if ($relativePath -ne 'Assets/Editor/AuroraAudioRegression.cs') {
                [pscustomobject]@{
                    Path = $relativePath
                    SHA256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
                }
            }
        })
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
    $FixtureDirectory = Join-Path $temporaryRoot ('Aurora-Audio-Regression-' + [guid]::NewGuid().ToString('N'))
}
$FixtureDirectory = [IO.Path]::GetFullPath($FixtureDirectory)
if ((Test-Path -LiteralPath $FixtureDirectory) -or
    $FixtureDirectory.StartsWith($source + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $FixtureDirectory.Equals($source, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Choose a new, empty fixture directory outside the source project: $FixtureDirectory"
}

New-Item -Path $FixtureDirectory -ItemType Directory | Out-Null
$sourceScriptsBefore = @(Get-ProductionScriptManifest $source)
if ($sourceScriptsBefore.Count -eq 0) { throw 'No production C# scripts found to audit.' }
Copy-Item -LiteralPath (Join-Path $source 'Assets') -Destination $FixtureDirectory -Recurse
Copy-Item -LiteralPath (Join-Path $source 'ProjectSettings') -Destination $FixtureDirectory -Recurse

$fixtureAssets = Join-Path $FixtureDirectory 'Assets'
$editorScripts = Join-Path $fixtureAssets 'Editor'
New-Item -Path $editorScripts -ItemType Directory -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'AuroraAudioRegression.cs') -Destination $editorScripts

$projectSettingsFile = Join-Path $FixtureDirectory 'ProjectSettings\ProjectSettings.asset'
$playerSettings = [IO.File]::ReadAllText($projectSettingsFile)
# Give every fixture its own PlayerPrefs namespace, including simultaneous runs.
$fixtureProductName = 'AuroraAudioRegressionFixture-' + [guid]::NewGuid().ToString('N')
$playerSettings = [regex]::Replace($playerSettings, '(?m)^  companyName:.*$', '  companyName: AuroraRegressionFixture')
$playerSettings = [regex]::Replace($playerSettings, '(?m)^  productName:.*$', ('  productName: ' + $fixtureProductName))
[IO.File]::WriteAllText($projectSettingsFile, $playerSettings, [Text.UTF8Encoding]::new($false))

# Only built-in Unity modules are needed. This avoids restoring unrelated project packages
# while preserving the source scenes, models, metadata, settings, and their references.
$dependencies = @{}
foreach ($module in @(
    'animation', 'audio', 'imageconversion', 'imgui', 'particlesystem', 'physics',
    'terrain', 'terrainphysics', 'ui', 'uielements', 'vehicles'
)) {
    $dependencies["com.unity.modules.$module"] = '1.0.0'
}
$packages = Join-Path $FixtureDirectory 'Packages'
New-Item -Path $packages -ItemType Directory -Force | Out-Null
$manifest = @{ dependencies = $dependencies } | ConvertTo-Json -Depth 4
[IO.File]::WriteAllText((Join-Path $packages 'manifest.json'), $manifest, [Text.UTF8Encoding]::new($false))

$log = Join-Path $FixtureDirectory 'aurora-audio-regression.log'
$report = Join-Path $FixtureDirectory 'AuroraAudioRegression.txt'
$arguments = "-batchmode -force-$GraphicsApi -projectPath `"$FixtureDirectory`" -executeMethod TeslaRoadster.EditorTools.AuroraAudioRegression.RunBatch -logFile `"$log`""
Write-Output "Isolated fixture: $FixtureDirectory"
Write-Output "PlayerPrefs identity: AuroraRegressionFixture/$fixtureProductName"
Write-Output 'Running MainScene -> AuroraIsland Play Mode regressions; source project remains untouched.'
$process = Start-Process -FilePath $UnityEditor -ArgumentList $arguments -WindowStyle Hidden -PassThru
$null = $process.Handle
try {
    if (!$process.WaitForExit($TimeoutSeconds * 1000)) {
        Stop-Process -Id $process.Id -Force
        throw "Unity regression timed out after $TimeoutSeconds seconds. Fixture retained for inspection: $FixtureDirectory"
    }
} finally {
    $sourceScriptsAfter = @(Get-ProductionScriptManifest $source)
    $fixtureScripts = @(Get-ProductionScriptManifest $FixtureDirectory)
    $sourceDifferences = @(Compare-Object -ReferenceObject $sourceScriptsBefore -DifferenceObject $sourceScriptsAfter -Property Path,SHA256)
    $fixtureDifferences = @(Compare-Object -ReferenceObject $sourceScriptsBefore -DifferenceObject $fixtureScripts -Property Path,SHA256)
    $hashAudit = Join-Path $FixtureDirectory 'production-source-hash-audit.json'
    [ordered]@{
        SourceScriptCount = $sourceScriptsBefore.Count
        SourceUnchanged = $sourceDifferences.Count -eq 0
        FixtureMatchesSource = $fixtureDifferences.Count -eq 0
        SourceDifferences = $sourceDifferences
        FixtureDifferences = $fixtureDifferences
        ProductionScripts = $sourceScriptsBefore
        HarnessSHA256 = (Get-FileHash -LiteralPath (Join-Path $editorScripts 'AuroraAudioRegression.cs') -Algorithm SHA256).Hash
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $hashAudit -Encoding UTF8
    Write-Output "Production script hash audit: $hashAudit"
    Write-Output "Source scripts: $($sourceScriptsBefore.Count); source unchanged: $($sourceDifferences.Count -eq 0); fixture matches source: $($fixtureDifferences.Count -eq 0)"
}

if (Test-Path -LiteralPath $report -PathType Leaf) {
    Get-Content -LiteralPath $report
} else {
    if (Test-Path -LiteralPath $log -PathType Leaf) {
        Select-String -LiteralPath $log -Pattern 'error CS[0-9]+','Exception:','Regression failed' |
            ForEach-Object { $_.Line }
    }
    throw "Regression report was not produced. Unity exit code: $($process.ExitCode). Log: $log"
}

if ($process.ExitCode -ne 0) {
    throw "Play Mode regression failed with exit code $($process.ExitCode). Log: $log"
}
if ($sourceDifferences.Count -ne 0 -or $fixtureDifferences.Count -ne 0) {
    throw "Production script hashes changed or fixture did not match source. Audit: $hashAudit"
}
$reportText = [IO.File]::ReadAllText($report)
if ($reportText -notmatch '(?m)^Outcome: PASS\s*$' -or $reportText -match '(?m)^FAIL:') {
    throw "Unity exited successfully without a passing regression report. Report: $report"
}
Write-Output "PASS: Play Mode report: $report"
