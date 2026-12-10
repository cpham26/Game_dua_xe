[CmdletBinding()]
param(
    [string]$UnityEditor,
    [string]$FixtureDirectory,
    [switch]$ReuseFixture,
    [switch]$StopOnFailure,
    [ValidateSet('MapRepair', 'Map', 'Race', 'Audio', 'Traffic', 'TrafficLifecycle', 'UiLifecycle', 'Vehicle', 'Braking', 'BrakingProbe', 'Traction', 'Showroom', 'Hud', 'Photo', 'Build', 'Walkaround', 'Weather', 'Lobby', 'Export', 'Realism')]
    [string[]]$Suites = @('Realism', 'UiLifecycle', 'Photo', 'Weather', 'Lobby', 'Hud', 'Walkaround', 'Vehicle', 'Audio', 'Traffic', 'TrafficLifecycle', 'Race', 'Map', 'Showroom', 'Build', 'Export'),
    [ValidateSet('d3d11', 'd3d12')]
    [string]$GraphicsApi = 'd3d11',
    [ValidateRange(120, 7200)]
    [int]$ImportTimeoutSeconds = 3600,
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
if (!(Test-Path -LiteralPath $UnityEditor -PathType Leaf)) { throw "Unity editor not found: $UnityEditor" }
if (!$FixtureDirectory) {
    $tempRoot = if (![string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) { Join-Path $env:LOCALAPPDATA 'Temp' } else { [IO.Path]::GetTempPath() }
    $FixtureDirectory = Join-Path $tempRoot ('opencode\Aurora-FullAudit-' + [guid]::NewGuid().ToString('N'))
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
foreach ($module in @('animation', 'audio', 'imageconversion', 'imgui', 'particlesystem', 'physics', 'screencapture', 'terrain', 'terrainphysics', 'ui', 'uielements', 'vehicles')) {
    $dependencies["com.unity.modules.$module"] = '1.0.0'
}
[IO.File]::WriteAllText((Join-Path $packages 'manifest.json'),
    (@{ dependencies = $dependencies } | ConvertTo-Json -Depth 4), [Text.UTF8Encoding]::new($false))

$definitions = @{
    Realism = @('AuroraAnimationLightingRegression.cs', 'AuroraAnimationLightingRegression', 'AuroraAnimationLightingRegression.txt')
    MapRepair = @('AuroraPassJunctionRepair.cs', 'AuroraPassJunctionRepair', 'AuroraPassJunctionRepair.txt')
    Map = @('AuroraMapAudit.cs', 'AuroraMapAudit', 'AuroraMapAudit.txt')
    Race = @('AuroraRaceResultsRegression.cs', 'AuroraRaceResultsRegression', 'AuroraRaceResultsRegression.txt')
    Audio = @('AuroraAudioRegression.cs', 'AuroraAudioRegression', 'AuroraAudioRegression.txt')
    Traffic = @('AuroraTrafficAvoidanceRegression.cs', 'AuroraTrafficAvoidanceRegression', 'AuroraTrafficAvoidanceRegression.txt')
    TrafficLifecycle = @('AuroraTrafficLifecycleAuditRegression.cs', 'AuroraTrafficLifecycleAuditRegression', 'AuroraTrafficLifecycleAuditRegression.txt')
    UiLifecycle = @('AuroraUiLifecycleAuditRegression.cs', 'AuroraUiLifecycleAuditRegression', 'AuroraUiLifecycleAuditRegression.txt')
    Vehicle = @('AuroraVehiclePlayModeAudit.cs', 'AuroraVehiclePlayModeAudit', 'AuroraVehiclePlayModeAudit.txt')
    Braking = @('AuroraVehiclePlayModeAudit.cs', 'AuroraVehiclePlayModeAudit', 'AuroraVehiclePlayModeAudit.txt')
    BrakingProbe = @('AuroraVehiclePlayModeAudit.cs', 'AuroraVehiclePlayModeAudit', 'AuroraVehiclePlayModeAudit.txt')
    Traction = @('AuroraVehiclePlayModeAudit.cs', 'AuroraVehiclePlayModeAudit', 'AuroraVehiclePlayModeAudit.txt')
    Showroom = @('', 'RoadsterShowroomValidation', 'Library\RoadsterShowroomValidation.txt')
    Hud = @('AuroraHudVisualReview.cs', 'AuroraHudVisualReview', 'AuroraHudVisualReview.txt')
    Photo = @('AuroraPhotoModeRegression.cs', 'AuroraPhotoModeRegression', 'AuroraPhotoModeRegression.txt')
    Walkaround = @('AuroraWalkaroundRegression.cs', 'AuroraWalkaroundRegression', 'AuroraWalkaroundRegression.txt')
    Weather = @('AuroraHudVisualReview.cs', 'AuroraHudVisualReview', 'AuroraWeatherVisualReview.txt')
    Lobby = @('AuroraHudVisualReview.cs', 'AuroraHudVisualReview', 'AuroraLobbyVisualReview.txt')
    Build = @('AuroraMapAudit.cs', 'AuroraMapAudit', 'AuroraBuildAudit.txt')
    Export = @('AuroraMapAudit.cs', 'AuroraMapAudit', 'AuroraExportAudit.txt')
}
# Freeze test code alongside the runtime snapshot; edits during a long run must
# not install a newer harness against older production code.
$toolSnapshot = Join-Path $FixtureDirectory 'AuroraFullAuditTools'
New-Item -Path $toolSnapshot -ItemType Directory -Force | Out-Null
$auditFiles = @($Suites | ForEach-Object { $definitions[$_][0] } | Where-Object { $_ })
$auditFiles += 'AuroraImportPreflight.cs'
if ($Suites -contains 'Map' -or $Suites -contains 'Build') { $auditFiles += 'AuroraRoadbedCoverageRegression.cs' }
if ($Suites -contains 'Map') { $auditFiles += 'AuroraPassJunctionRegression.cs' }
if ($Suites -contains 'UiLifecycle') { $auditFiles += 'AuroraCameraQueryRegression.cs' }
if ($Suites | Where-Object { $_ -in @('UiLifecycle', 'Hud', 'Weather', 'Lobby') }) { $auditFiles += 'AuroraHudLayoutRegression.cs' }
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
$preflightHarness = Join-Path $harnessDirectory 'ImportPreflight.cs'
Copy-Item -LiteralPath (Join-Path $toolSnapshot 'AuroraImportPreflight.cs') -Destination $preflightHarness -Force
$preflightReport = Join-Path $FixtureDirectory 'AuroraImportPreflight.txt'
if (Test-Path -LiteralPath $preflightReport) { Remove-Item -LiteralPath $preflightReport -Force }
$preflightLog = Join-Path $FixtureDirectory 'aurora-import-preflight.log'
Write-Output "Running scenery import preflight (timeout: $ImportTimeoutSeconds seconds)..."
$preflightArguments = "-batchmode -force-$GraphicsApi -projectPath `"$FixtureDirectory`" -executeMethod TeslaRoadster.EditorTools.AuroraImportPreflight.RunBatch -logFile `"$preflightLog`""
$preflightProcess = Start-Process -FilePath $UnityEditor -ArgumentList $preflightArguments -WindowStyle Hidden -PassThru
$null = $preflightProcess.Handle
$preflightTimedOut = !$preflightProcess.WaitForExit($ImportTimeoutSeconds * 1000)
if ($preflightTimedOut) {
    Stop-Process -Id $preflightProcess.Id -Force
    $preflightProcess.WaitForExit()
    throw "Scenery import preflight timed out. See $preflightLog"
}
$preflightProcess.Refresh()
$preflightText = if (Test-Path -LiteralPath $preflightReport) { [IO.File]::ReadAllText($preflightReport) } else { '' }
if ($preflightProcess.ExitCode -ne 0 -or $preflightText -notmatch '(?m)^Outcome: PASS\s*$') {
    if (Test-Path -LiteralPath $preflightLog) {
        Select-String -LiteralPath $preflightLog -Pattern 'error CS[0-9]+', 'Exception:', 'FAIL:', 'Aborting batchmode' |
            Select-Object -First 20 | ForEach-Object { Write-Output $_.Line }
    }
    throw "Scenery import preflight failed. See $preflightReport and $preflightLog"
}
Write-Output $preflightText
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
    if ($suite -in @('Hud', 'Weather', 'Lobby')) {
        Copy-Item -LiteralPath (Join-Path $toolSnapshot 'AuroraHudLayoutRegression.cs') -Destination $companionHarness -Force
    }
    $report = Join-Path $FixtureDirectory $definition[2]
    if (Test-Path -LiteralPath $report) { Remove-Item -LiteralPath $report -Force }
    $log = Join-Path $FixtureDirectory ("audit-$suite.log")
    $method = switch ($suite) { 'Build' { 'RunBuildBatch' } 'Export' { 'RunExportBatch' } { $_ -in @('Braking', 'BrakingProbe') } { 'RunBrakingBatch' } 'Traction' { 'RunTractionBatch' } default { 'RunBatch' } }
    # HUD acceptance needs a rendered GameView, including IMGUI, in a graphics-enabled editor.
    $batchArgument = if ($suite -in @('Hud', 'Weather', 'Lobby', 'Photo')) { '' } else { '-batchmode ' }
    $reviewArgument = switch ($suite) { 'Weather' { ' -aurora-weather-review' } 'Lobby' { ' -aurora-lobby-review' } 'BrakingProbe' { ' -aurora-brake-probe' } default { '' } }
    $arguments = "${batchArgument}-force-$GraphicsApi -projectPath `"$FixtureDirectory`" -executeMethod TeslaRoadster.EditorTools.$($definition[1]).$method -logFile `"$log`"$reviewArgument"
    Write-Output "Running $suite..."
    $process = Start-Process -FilePath $UnityEditor -ArgumentList $arguments -WindowStyle Hidden -PassThru
    $null = $process.Handle
    $timedOut = !$process.WaitForExit($TimeoutSeconds * 1000)
    if ($timedOut) { Stop-Process -Id $process.Id -Force; $process.WaitForExit() }
    $text = if (Test-Path -LiteralPath $report) { [IO.File]::ReadAllText($report) } else { '' }
    $passed = !$timedOut -and $process.ExitCode -eq 0 -and $text.Length -gt 0 -and
        $text -notmatch '(?m)^(FAIL:|Outcome: (FAIL|FAILED))'
    if ($suite -ne 'Showroom') { $passed = $passed -and $text -match '(?m)^Outcome: PASS\s*$' }
    # Vehicle/Braking/Traction share a harness output name; retain each suite's
    # report so a later suite cannot silently overwrite the prior measurements.
    if ($text -and $suite -in @('Vehicle', 'Braking', 'BrakingProbe', 'Traction')) {
        $suiteReport = Join-Path $FixtureDirectory ("audit-$suite.txt")
        [IO.File]::WriteAllText($suiteReport, $text, [Text.UTF8Encoding]::new($false))
        $report = $suiteReport
    }
    $results += [pscustomobject]@{ Suite = $suite; Passed = [bool]$passed; ExitCode = $process.ExitCode; TimedOut = $timedOut; Report = $report; Log = $log }
    if ($text) { Write-Output $text }
    if (!$passed -and (Test-Path -LiteralPath $log)) {
        Select-String -LiteralPath $log -Pattern 'error CS[0-9]+', 'Exception:', 'FAIL:', 'Aborting batchmode' |
            Select-Object -First 15 | ForEach-Object { Write-Output $_.Line }
    }
    Write-Output "$suite passed: $passed"
    if (!$passed -and $StopOnFailure) { break }
}
$summary = Join-Path $FixtureDirectory 'AuroraFullAudit.json'
$results | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $summary -Encoding UTF8
Write-Output "Summary: $summary"
if (@($results | Where-Object { !$_.Passed }).Count -gt 0) { exit 1 }
exit 0
