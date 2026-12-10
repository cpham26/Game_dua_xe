[CmdletBinding()]
param(
    [string]$UnityEditor,
    [string]$OutputDirectory,
    [string]$FixtureDirectory,
    [switch]$ReuseFixture,
    [ValidateSet('d3d11', 'd3d12')]
    [string]$GraphicsApi = 'd3d11',
    [ValidateRange(120, 1800)]
    [int]$TimeoutSeconds = 900
)

$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..')).TrimEnd('\')

if (!$UnityEditor) {
    $versionFile = Join-Path $project 'ProjectSettings\ProjectVersion.txt'
    $version = ((Get-Content -LiteralPath $versionFile | Select-String '^m_EditorVersion:').Line -split ': ', 2)[1].Trim()
    $UnityEditor = Join-Path $env:ProgramFiles "Unity\Hub\Editor\$version\Editor\Unity.exe"
}
if (!(Test-Path -LiteralPath $UnityEditor -PathType Leaf)) {
    throw "Unity editor not found: $UnityEditor"
}

$tempRoot = if (![string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) { Join-Path $env:LOCALAPPDATA 'Temp' } else { [IO.Path]::GetTempPath() }
if (!$FixtureDirectory) {
    $FixtureDirectory = Join-Path $tempRoot ('opencode\Aurora-TrafficVisualReview-' + [guid]::NewGuid().ToString('N'))
}
$fixture = [IO.Path]::GetFullPath($FixtureDirectory).TrimEnd('\')

function Assert-OutsideSource([string]$path) {
    if ($path.Equals($project, [StringComparison]::OrdinalIgnoreCase) -or
        $path.StartsWith($project + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "Path must be outside source project: $path"
    }
}
Assert-OutsideSource $fixture

if (!$OutputDirectory) {
    $OutputDirectory = Join-Path $tempRoot 'opencode\Aurora-TrafficVisualCaptures'
}
$output = [IO.Path]::GetFullPath($OutputDirectory).TrimEnd('\')
Assert-OutsideSource $output
New-Item -ItemType Directory -Path $output -Force | Out-Null

$marker = Join-Path $fixture '.aurora-traffic-visual-fixture'
if (Test-Path -LiteralPath $fixture) {
    if (!$ReuseFixture -or !(Test-Path -LiteralPath $marker) -or ([IO.File]::ReadAllText($marker).Trim() -ne $project)) {
        throw 'Reuse requires a fixture created by this runner for this source project.'
    }
} else {
    if ($ReuseFixture) { throw "Fixture does not exist: $fixture" }
    New-Item -ItemType Directory -Path $fixture -Force | Out-Null
    [IO.File]::WriteAllText($marker, $project, [Text.UTF8Encoding]::new($false))
}

$lockFile = Join-Path $fixture 'Temp\UnityLockfile'
if (Test-Path -LiteralPath $lockFile) {
    try {
        Remove-Item -LiteralPath $lockFile -Force -ErrorAction Stop
    } catch {
        throw "Fixture is already open in Unity: $fixture"
    }
}

# Sync Assets & ProjectSettings cleanly without touching Library import cache when reusing.
function Sync-Folder([string]$src, [string]$dst, [string[]]$excludeDirs = @()) {
    New-Item -ItemType Directory -Path $dst -Force | Out-Null
    $rcArgs = @($src, $dst, '/MIR', '/FFT', '/R:2', '/W:1', '/NDL', '/NFL', '/NJH', '/NJS', '/NP')
    if ($excludeDirs.Count -gt 0) {
        $rcArgs += '/XD'
        $rcArgs += $excludeDirs
    }
    & robocopy @rcArgs | Out-Null
    if ($LASTEXITCODE -ge 8) {
        throw "robocopy failed ($LASTEXITCODE) syncing $src -> $dst"
    }
}

Write-Output "Syncing isolated Unity fixture: $fixture"
Sync-Folder (Join-Path $project 'Assets') (Join-Path $fixture 'Assets') @('AuroraTrafficVisualReview')
Sync-Folder (Join-Path $project 'ProjectSettings') (Join-Path $fixture 'ProjectSettings')

# Unique fixture preferences so real game PlayerPrefs remain untouched.
$settingsFile = Join-Path $fixture 'ProjectSettings\ProjectSettings.asset'
$settings = [IO.File]::ReadAllText($settingsFile)
$fixtureId = (Split-Path $fixture -Leaf) -replace '[^A-Za-z0-9]', ''
$settings = [regex]::Replace($settings, '(?m)^  companyName:.*$', '  companyName: AuroraTrafficVisualReview')
$settings = [regex]::Replace($settings, '(?m)^  productName:.*$', "  productName: VisualReview$fixtureId")
[IO.File]::WriteAllText($settingsFile, $settings, [Text.UTF8Encoding]::new($false))

$packages = Join-Path $fixture 'Packages'
New-Item -ItemType Directory -Path $packages -Force | Out-Null
$dependencies = @{}
foreach ($module in @('animation', 'audio', 'imageconversion', 'imgui', 'particlesystem', 'physics', 'screencapture', 'terrain', 'terrainphysics', 'ui', 'uielements', 'vehicles')) {
    $dependencies["com.unity.modules.$module"] = '1.0.0'
}
[IO.File]::WriteAllText((Join-Path $packages 'manifest.json'),
    (@{ dependencies = $dependencies } | ConvertTo-Json -Depth 4), [Text.UTF8Encoding]::new($false))

$harnessDir = Join-Path $fixture 'Assets\Editor\AuroraTrafficVisualReview'
New-Item -ItemType Directory -Path $harnessDir -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'AuroraTrafficVisualReview.cs') -Destination (Join-Path $harnessDir 'AuroraTrafficVisualReview.cs') -Force

$reportPath = Join-Path $output 'AuroraTrafficVisualReview.txt'
if (Test-Path -LiteralPath $reportPath) { Remove-Item -LiteralPath $reportPath -Force }
$logPath = Join-Path $output 'AuroraTrafficVisualReview-Unity.log'

$unityArgs = "-batchmode -force-$GraphicsApi -projectPath `"$fixture`" -executeMethod TeslaRoadster.EditorTools.AuroraTrafficVisualReview.RunBatch -auroraTrafficOutput `"$output`" -logFile `"$logPath`""
Write-Output "Launching Unity 6 batchmode visual verification..."
Write-Output "Output: $output"
$proc = Start-Process -FilePath $UnityEditor -ArgumentList $unityArgs -WindowStyle Hidden -PassThru
$null = $proc.Handle
$timedOut = !$proc.WaitForExit($TimeoutSeconds * 1000)
if ($timedOut) {
    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    $proc.WaitForExit()
    throw "Unity visual verification timed out after $TimeoutSeconds seconds. Log: $logPath"
}
$proc.Refresh()

$reportText = if (Test-Path -LiteralPath $reportPath) { [IO.File]::ReadAllText($reportPath) } else { '' }
if ($reportText) { Write-Output $reportText }

$passed = ($proc.ExitCode -eq 0) -and ($reportText -match '(?m)^Outcome: PASS\s*$')
if (!$passed) {
    if (Test-Path -LiteralPath $logPath) {
        Write-Output "--- Unity log excerpts ---"
        Select-String -LiteralPath $logPath -Pattern 'error CS[0-9]+', 'Exception:', 'FAIL:', 'Aborting batchmode' |
            Select-Object -First 25 | ForEach-Object { Write-Output $_.Line }
    }
    Write-Output "Fixture kept for reuse: $fixture"
    exit 1
}

Write-Output "PASS: Traffic visual verification succeeded. Fixture: $fixture"
exit 0
