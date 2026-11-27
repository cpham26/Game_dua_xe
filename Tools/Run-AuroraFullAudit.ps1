[CmdletBinding()]
param(
    [string]$UnityEditor = 'C:\Program Files\Unity\Hub\Editor\6000.6.5f1\Editor\Unity.exe',
    [string]$FixtureDirectory,
    [switch]$ReuseFixture,
    [ValidateSet('MapRepair', 'Map', 'Race', 'Audio', 'Traffic', 'TrafficLifecycle', 'UiLifecycle', 'Vehicle', 'Showroom', 'Hud', 'Build')]
    [string[]]$Suites = @('Map', 'Race', 'Audio', 'Traffic', 'TrafficLifecycle', 'UiLifecycle', 'Vehicle', 'Showroom', 'Hud', 'Build'),
    [ValidateRange(120, 1800)]
    [int]$TimeoutSeconds = 900
)

$ErrorActionPreference = 'Stop'
$source = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (!(Test-Path -LiteralPath $UnityEditor -PathType Leaf)) { throw "Unity editor not found: $UnityEditor" }
if (!$FixtureDirectory) {
    $FixtureDirectory = Join-Path $env:LOCALAPPDATA ('Temp\opencode\Aurora-FullAudit-' + [guid]::NewGuid().ToString('N'))
}
$FixtureDirectory = [IO.Path]::GetFullPath($FixtureDirectory).TrimEnd('\')
if ($FixtureDirectory.Equals($source, [StringComparison]::OrdinalIgnoreCase) -or
    $FixtureDirectory.StartsWith($source + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'An audit fixture must be outside the source project.'
}
$marker = Join-Path $FixtureDirectory 'AuroraFullAudit.fixture'
if (Test-Path -LiteralPath $FixtureDirectory) {
    if (!$ReuseFixture -or !(Test-Path -LiteralPath $marker) -or
        [IO.File]::ReadAllText($marker).Trim() -ne $source) {
        throw 'Reuse requires a fixture created by this script for this source project.'
    }
} else {
    if ($ReuseFixture) { throw 'Cannot reuse a fixture that does not exist.' }
    New-Item -Path $FixtureDirectory -ItemType Directory | Out-Null
    [IO.File]::WriteAllText($marker, $source)
}
if (Test-Path -LiteralPath (Join-Path $FixtureDirectory 'Temp\UnityLockfile')) {
    throw "The fixture is already open in Unity: $FixtureDirectory"
}

foreach ($folder in @('Assets', 'ProjectSettings')) {
    Copy-Item -LiteralPath (Join-Path $source $folder) -Destination $FixtureDirectory -Recurse -Force
}
$sourceHashes = @(Get-ChildItem -LiteralPath (Join-Path $FixtureDirectory 'Assets\02_MaNguon') -Filter '*.cs' -File -Recurse |
    ForEach-Object {
        [pscustomobject]@{ Path = $_.FullName.Substring($FixtureDirectory.Length + 1); Hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
    })
$sourceHashes | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $FixtureDirectory 'AuroraFullAuditSourceHashes.json') -Encoding UTF8
$settingsFile = Join-Path $FixtureDirectory 'ProjectSettings\ProjectSettings.asset'
$settings = [IO.File]::ReadAllText($settingsFile)
$settings = [regex]::Replace($settings, '(?m)^  companyName:.*$', '  companyName: AuroraFullAudit')
$settings = [regex]::Replace($settings, '(?m)^  productName:.*$', '  productName: AuroraFullAudit-' + (Split-Path $FixtureDirectory -Leaf))
[IO.File]::WriteAllText($settingsFile, $settings, [Text.UTF8Encoding]::new($false))
$packages = Join-Path $FixtureDirectory 'Packages'
New-Item -Path $packages -ItemType Directory -Force | Out-Null
$dependencies = @{}
foreach ($module in @('animation', 'audio', 'imageconversion', 'imgui', 'physics', 'screencapture', 'terrain', 'terrainphysics', 'ui', 'uielements', 'vehicles')) {
    $dependencies["com.unity.modules.$module"] = '1.0.0'
}
[IO.File]::WriteAllText((Join-Path $packages 'manifest.json'),
    (@{ dependencies = $dependencies } | ConvertTo-Json -Depth 4), [Text.UTF8Encoding]::new($false))

$definitions = @{
    MapRepair = @('AuroraPassJunctionRepair.cs', 'AuroraPassJunctionRepair', 'AuroraPassJunctionRepair.txt')
    Map = @('AuroraMapAudit.cs', 'AuroraMapAudit', 'AuroraMapAudit.txt')
    Race = @('AuroraRaceResultsRegression.cs', 'AuroraRaceResultsRegression', 'AuroraRaceResultsRegression.txt')
    Audio = @('AuroraAudioRegression.cs', 'AuroraAudioRegression', 'AuroraAudioRegression.txt')
    Traffic = @('AuroraTrafficAvoidanceRegression.cs', 'AuroraTrafficAvoidanceRegression', 'AuroraTrafficAvoidanceRegression.txt')
    TrafficLifecycle = @('AuroraTrafficLifecycleAuditRegression.cs', 'AuroraTrafficLifecycleAuditRegression', 'AuroraTrafficLifecycleAuditRegression.txt')
    UiLifecycle = @('AuroraUiLifecycleAuditRegression.cs', 'AuroraUiLifecycleAuditRegression', 'AuroraUiLifecycleAuditRegression.txt')
    Vehicle = @('AuroraVehiclePlayModeAudit.cs', 'AuroraVehiclePlayModeAudit', 'AuroraVehiclePlayModeAudit.txt')
    Showroom = @('', 'RoadsterShowroomValidation', 'Library\RoadsterShowroomValidation.txt')
    Hud = @('AuroraHudVisualReview.cs', 'AuroraHudVisualReview', 'AuroraHudVisualReview.txt')
    Build = @('AuroraMapAudit.cs', 'AuroraMapAudit', 'AuroraBuildAudit.txt')
}
# Freeze test code alongside the runtime snapshot; edits during a long run must
# not install a newer harness against older production code.
$toolSnapshot = Join-Path $FixtureDirectory 'AuroraFullAuditTools'
New-Item -Path $toolSnapshot -ItemType Directory -Force | Out-Null
$auditFiles = @($Suites | ForEach-Object { $definitions[$_][0] } | Where-Object { $_ })
if ($Suites -contains 'Map' -or $Suites -contains 'Build') { $auditFiles += 'AuroraRoadbedCoverageRegression.cs' }
if ($Suites -contains 'Map') { $auditFiles += 'AuroraPassJunctionRegression.cs' }
if ($Suites -contains 'UiLifecycle') { $auditFiles += 'AuroraCameraQueryRegression.cs' }
if ($Suites -contains 'UiLifecycle' -or $Suites -contains 'Hud') { $auditFiles += 'AuroraHudLayoutRegression.cs' }
if ($Suites -contains 'MapRepair') { $auditFiles += 'AuroraRoadbedTerrainRepair.cs' }
foreach ($file in ($auditFiles | Sort-Object -Unique)) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $toolSnapshot -Force
}
$auditHashes = @($auditFiles | Sort-Object -Unique | ForEach-Object {
    [pscustomobject]@{ Path = ('Tools/' + $_); Hash = (Get-FileHash -LiteralPath (Join-Path $toolSnapshot $_) -Algorithm SHA256).Hash }
})
$auditHashes | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $FixtureDirectory 'AuroraFullAuditHarnessHashes.json') -Encoding UTF8
$harnessDirectory = Join-Path $FixtureDirectory 'Assets\Editor\AuroraFullAudit'
New-Item -Path $harnessDirectory -ItemType Directory -Force | Out-Null
$currentHarness = Join-Path $harnessDirectory 'CurrentAudit.cs'
$companionHarness = Join-Path $harnessDirectory 'CompanionAudit.cs'
$junctionHarness = Join-Path $harnessDirectory 'JunctionAudit.cs'
$results = @()
Write-Output "Isolated fixture: $FixtureDirectory"
foreach ($suite in $Suites) {
    $definition = $definitions[$suite]
    # These legacy harnesses subscribe to Play Mode globally: install only one at a time.
    if (Test-Path -LiteralPath $currentHarness) { Remove-Item -LiteralPath $currentHarness -Force }
    if (Test-Path -LiteralPath $companionHarness) { Remove-Item -LiteralPath $companionHarness -Force }
    if (Test-Path -LiteralPath $junctionHarness) { Remove-Item -LiteralPath $junctionHarness -Force }
    if ($definition[0]) {
        Copy-Item -LiteralPath (Join-Path $toolSnapshot $definition[0]) -Destination $currentHarness -Force
    }
    if ($suite -eq 'Map' -or $suite -eq 'Build') {
        Copy-Item -LiteralPath (Join-Path $toolSnapshot 'AuroraRoadbedCoverageRegression.cs') -Destination $companionHarness -Force
    }
    if ($suite -eq 'MapRepair') {
        Copy-Item -LiteralPath (Join-Path $toolSnapshot 'AuroraRoadbedTerrainRepair.cs') -Destination $companionHarness -Force
    }
    if ($suite -eq 'Map') {
        Copy-Item -LiteralPath (Join-Path $toolSnapshot 'AuroraPassJunctionRegression.cs') -Destination $junctionHarness -Force
    }
    if ($suite -eq 'UiLifecycle') {
        Copy-Item -LiteralPath (Join-Path $toolSnapshot 'AuroraCameraQueryRegression.cs') -Destination $companionHarness -Force
        Copy-Item -LiteralPath (Join-Path $toolSnapshot 'AuroraHudLayoutRegression.cs') -Destination $junctionHarness -Force
    }
    if ($suite -eq 'Hud') {
        Copy-Item -LiteralPath (Join-Path $toolSnapshot 'AuroraHudLayoutRegression.cs') -Destination $companionHarness -Force
    }
    $report = Join-Path $FixtureDirectory $definition[2]
    if (Test-Path -LiteralPath $report) { Remove-Item -LiteralPath $report -Force }
    $log = Join-Path $FixtureDirectory ("audit-$suite.log")
    $method = if ($suite -eq 'Build') { 'RunBuildBatch' } else { 'RunBatch' }
    # HUD acceptance needs a rendered GameView, including IMGUI, in a graphics-enabled editor.
    $batchArgument = if ($suite -eq 'Hud') { '' } else { '-batchmode ' }
    $arguments = "${batchArgument}-force-d3d11 -projectPath `"$FixtureDirectory`" -executeMethod TeslaRoadster.EditorTools.$($definition[1]).$method -logFile `"$log`""
    Write-Output "Running $suite..."
    $process = Start-Process -FilePath $UnityEditor -ArgumentList $arguments -WindowStyle Hidden -PassThru
    $null = $process.Handle
    $timedOut = !$process.WaitForExit($TimeoutSeconds * 1000)
    if ($timedOut) { Stop-Process -Id $process.Id -Force; $process.WaitForExit() }
    $text = if (Test-Path -LiteralPath $report) { [IO.File]::ReadAllText($report) } else { '' }
    $passed = !$timedOut -and $process.ExitCode -eq 0 -and $text.Length -gt 0 -and
        $text -notmatch '(?m)^(FAIL:|Outcome: (FAIL|FAILED))'
    if ($suite -ne 'Showroom') { $passed = $passed -and $text -match '(?m)^Outcome: PASS\s*$' }
    $results += [pscustomobject]@{ Suite = $suite; Passed = [bool]$passed; ExitCode = $process.ExitCode; TimedOut = $timedOut; Report = $report; Log = $log }
    if ($text) { Write-Output $text }
    if (!$passed -and (Test-Path -LiteralPath $log)) {
        Select-String -LiteralPath $log -Pattern 'error CS[0-9]+', 'Exception:', 'FAIL:', 'Aborting batchmode' |
            Select-Object -First 15 | ForEach-Object { Write-Output $_.Line }
    }
    Write-Output "$suite passed: $passed"
}
$summary = Join-Path $FixtureDirectory 'AuroraFullAudit.json'
$results | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $summary -Encoding UTF8
Write-Output "Summary: $summary"
if (@($results | Where-Object { !$_.Passed }).Count -gt 0) { exit 1 }
exit 0
