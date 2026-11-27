<#
.SYNOPSIS
Validates and photographs the six production FBX characters in an isolated Unity fixture.
.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File Tools/Run-AuroraCharacterReview.ps1 -Label After
.NOTES
OutputDirectory contains a Before/After label subfolder. ReuseFixture refreshes source assets
and retains only the disposable import cache. CharacterSourceDirectory can point to a saved
04_NhanVat snapshot. No source scenes, source Library, or game PlayerPrefs are used.
#>
[CmdletBinding()]
param(
    [string]$UnityEditor,
    [string]$OutputDirectory,
    [ValidatePattern('^[A-Za-z0-9_-]+$')][string]$Label = 'After',
    [string]$FixtureDirectory,
    [switch]$ReuseFixture,
    [switch]$PlayMode,
    [string]$CharacterSourceDirectory,
    [ValidateSet('d3d11', 'd3d12')][string]$GraphicsApi = 'd3d11',
    [ValidateRange(60, 1800)][int]$TimeoutSeconds = 600
)

$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..')).TrimEnd('\')
$version = ((Get-Content -LiteralPath (Join-Path $project 'ProjectSettings\ProjectVersion.txt') |
    Select-String '^m_EditorVersion:').Line -split ': ', 2)[1]
if (!$UnityEditor) { $UnityEditor = Join-Path $env:ProgramFiles "Unity\Hub\Editor\$version\Editor\Unity.exe" }
if (!(Test-Path -LiteralPath $UnityEditor -PathType Leaf)) { throw "Unity editor not found: $UnityEditor" }
$temporaryRoot = Join-Path $env:LOCALAPPDATA 'Temp\opencode'
if (!$FixtureDirectory) { $FixtureDirectory = Join-Path $temporaryRoot ('Aurora-Character-Review-' + [guid]::NewGuid().ToString('N')) }
$fixture = [IO.Path]::GetFullPath($FixtureDirectory).TrimEnd('\')
function Assert-OutsideSource([string]$path) {
    if ($path.Equals($project, [StringComparison]::OrdinalIgnoreCase) -or
        $path.StartsWith($project + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "Review paths must be outside the source project: $path"
    }
}
Assert-OutsideSource $fixture
$marker = Join-Path $fixture '.aurora-character-fixture'
if (Test-Path -LiteralPath $fixture) {
    if (!$ReuseFixture -or !(Test-Path -LiteralPath $marker)) {
        throw 'Choose a new fixture directory, or use -ReuseFixture with a fixture created by this runner.'
    }
} elseif ($ReuseFixture) { throw "Fixture does not exist: $fixture" }
if (!$CharacterSourceDirectory) { $CharacterSourceDirectory = Join-Path $project 'Assets\04_NhanVat' }
$CharacterSourceDirectory = (Resolve-Path -LiteralPath $CharacterSourceDirectory).Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $temporaryRoot 'Aurora-Character-Captures-20261126' }
$output = [IO.Path]::GetFullPath((Join-Path $OutputDirectory $Label))
Assert-OutsideSource $output
$assets = Join-Path $fixture 'Assets'
$scripts = Join-Path $assets '02_MaNguon'
$editor = Join-Path $assets 'Editor\AuroraCharacterReview'
$settings = Join-Path $fixture 'ProjectSettings'
$packages = Join-Path $fixture 'Packages'
New-Item -ItemType Directory -Path $editor,$packages,$settings,$output -Force | Out-Null
[IO.File]::WriteAllText($marker, $project, [Text.UTF8Encoding]::new($false))

function Copy-Tree([string]$source, [string]$destination) {
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    Get-ChildItem -LiteralPath $source -Force | Copy-Item -Destination $destination -Recurse -Force
}
Copy-Tree (Join-Path $project 'ProjectSettings') $settings
# Copy only runtime source and small model/material/shader folders; never source Library or scenes.
$sourceScripts = Join-Path $project 'Assets\02_MaNguon'
Get-ChildItem -LiteralPath $sourceScripts -Filter '*.cs' -File -Recurse |
    Where-Object { $_.DirectoryName -notmatch '[\\/]Editor(?:[\\/]|$)' } |
    ForEach-Object {
        $relative = $_.FullName.Substring($sourceScripts.Length + 1)
        $destination = Join-Path $scripts $relative
        New-Item -ItemType Directory -Path (Split-Path $destination) -Force | Out-Null
        Copy-Item -LiteralPath $_.FullName -Destination $destination -Force
        if (Test-Path -LiteralPath ($_.FullName + '.meta')) {
            Copy-Item -LiteralPath ($_.FullName + '.meta') -Destination ($destination + '.meta') -Force
        }
    }
foreach ($folder in @('03_Xe', '07_VatLieu')) {
    Copy-Tree (Join-Path $project "Assets\$folder") (Join-Path $assets $folder)
}
Copy-Tree $CharacterSourceDirectory (Join-Path $assets '04_NhanVat')
$resourceImages = Join-Path $project 'Assets\09_HinhAnh\Resources'
if (Test-Path -LiteralPath $resourceImages) {
    Copy-Tree $resourceImages (Join-Path $assets '09_HinhAnh\Resources')
}
# Scenery authoring is intentionally absent; retain only independent production importers.
foreach ($name in @('RoadsterModelImporter.cs', 'AuroraModelImporter.cs', 'AuroraCharacterImporter.cs')) {
    $priorImporter = Join-Path $editor $name
    if (Test-Path -LiteralPath $priorImporter) { Remove-Item -LiteralPath $priorImporter }
}
Get-ChildItem -LiteralPath $sourceScripts -Filter '*.cs' -File -Recurse |
    Where-Object { $_.Name -in @('RoadsterModelImporter.cs', 'AuroraModelImporter.cs', 'AuroraCharacterImporter.cs') } |
    ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $editor $_.Name) -Force
    }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'AuroraCharacterReview.cs') -Destination $editor -Force

# Unique fixture preferences ensure the game's selected driver and settings are untouched.
$playerSettingsPath = Join-Path $settings 'ProjectSettings.asset'
$playerSettings = [IO.File]::ReadAllText($playerSettingsPath)
$fixtureId = (Split-Path $fixture -Leaf) -replace '[^A-Za-z0-9]', ''
$playerSettings = [regex]::Replace($playerSettings, '(?m)^  companyName:.*$', '  companyName: AuroraCharacterReview')
$playerSettings = [regex]::Replace($playerSettings, '(?m)^  productName:.*$', "  productName: Isolated$fixtureId")
[IO.File]::WriteAllText($playerSettingsPath, $playerSettings, [Text.UTF8Encoding]::new($false))
$dependencies = @{}
foreach ($module in @('animation','audio','imageconversion','imgui','particlesystem','physics','terrain','terrainphysics','ui','uielements','vehicles')) {
    $dependencies["com.unity.modules.$module"] = '1.0.0'
}
[IO.File]::WriteAllText((Join-Path $packages 'manifest.json'),
    (@{dependencies=$dependencies} | ConvertTo-Json -Depth 4), [Text.UTF8Encoding]::new($false))
$hashes = Get-ChildItem -LiteralPath (Join-Path $assets '04_NhanVat') -Filter '*.fbx' -Recurse -File |
    Sort-Object FullName | ForEach-Object { '{0}  {1}' -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash, $_.Name }
[IO.File]::WriteAllLines((Join-Path $output ($Label + '-SourceSHA256.txt')), [string[]]$hashes, [Text.UTF8Encoding]::new($false))
$log = Join-Path $output ($Label + '-Unity.log')
$method = if ($PlayMode) { 'RunPlayModeBatch' } else { 'RunBatch' }
$arguments = "-batchmode -force-$GraphicsApi -projectPath `"$fixture`" -executeMethod TeslaRoadster.EditorTools.AuroraCharacterReview.$method -auroraCharacterOutput `"$output`" -auroraCharacterLabel `"$Label`" -logFile `"$log`""
Write-Output "Review fixture: $fixture"
Write-Output "Captures: $output"
$process = Start-Process -FilePath $UnityEditor -ArgumentList $arguments -WindowStyle Hidden -PassThru
$null = $process.Handle
if (!$process.WaitForExit($TimeoutSeconds * 1000)) {
    Stop-Process -Id $process.Id -ErrorAction SilentlyContinue
    throw "Character review exceeded $TimeoutSeconds seconds. Log: $log"
}
$process.Refresh()
$report = Join-Path $output ($Label + '-Review.txt')
if (Test-Path -LiteralPath $report) { Get-Content -LiteralPath $report -Encoding UTF8 | Select-Object -Last 12 }
if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $report)) {
    Select-String -LiteralPath $log -Pattern 'error CS','Exception:','Error:' | Select-Object -First 15 | ForEach-Object { $_.Line }
    throw "Character review failed with exit $($process.ExitCode). Report: $report; log: $log"
}
Write-Output "PASS: $Label. Report: $report"
