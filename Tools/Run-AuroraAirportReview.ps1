[CmdletBinding()]
param(
    [string]$FixtureDirectory,
    [int]$TimeoutSeconds = 900
)
$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$tempRoot = Join-Path $env:LOCALAPPDATA 'Temp\opencode'
if (!$FixtureDirectory) { $FixtureDirectory = Join-Path $tempRoot ('Aurora-Airport-' + [guid]::NewGuid().ToString('N')) }
$fixture = [IO.Path]::GetFullPath($FixtureDirectory)
if (Test-Path -LiteralPath $fixture) { throw 'Use a new, isolated fixture directory.' }
if ($fixture.StartsWith($project, [StringComparison]::OrdinalIgnoreCase)) { throw 'Fixture must be outside source.' }
$output = Join-Path $project 'Art\AuroraIsland\Airport\Unity-Preview'
$editor = Join-Path $fixture 'Assets\Editor'
$settings = Join-Path $fixture 'ProjectSettings'
$packages = Join-Path $fixture 'Packages'
$kitRelative = 'Assets\05_DiaHinh\AuroraAirport'
$kit = Join-Path $fixture $kitRelative
New-Item -ItemType Directory -Path $editor,$settings,$packages,$output,$kit -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $project 'ProjectSettings\ProjectVersion.txt') -Destination $settings
# Match the game's linear/gamma setting from startup, rather than photographing
# the assets under a new project's unrelated default color space.
Copy-Item -LiteralPath (Join-Path $project 'ProjectSettings\ProjectSettings.asset') -Destination $settings
Copy-Item -LiteralPath (Join-Path $project 'Assets\02_MaNguon\DiaHinh\Editor\AuroraAirportAssets.cs') -Destination $editor
Get-ChildItem -LiteralPath (Join-Path $project $kitRelative) -Force | Copy-Item -Destination $kit -Recurse -Force
$manifest = @{dependencies=@{'com.unity.modules.physics'='1.0.0';'com.unity.modules.imageconversion'='1.0.0';'com.unity.modules.jsonserialize'='1.0.0'}}
[IO.File]::WriteAllText((Join-Path $packages 'manifest.json'),($manifest | ConvertTo-Json -Depth 4),[Text.UTF8Encoding]::new($false))
$version = ((Get-Content (Join-Path $settings 'ProjectVersion.txt') | Select-String '^m_EditorVersion:').Line -split ': ',2)[1]
$unity = Join-Path $env:ProgramFiles "Unity\Hub\Editor\$version\Editor\Unity.exe"
$log = Join-Path $output 'Unity-Airport.log'
$arguments = "-batchmode -force-d3d11 -projectPath `"$fixture`" -executeMethod TeslaRoadster.EditorTools.AuroraAirportAssets.RunBatch -auroraAirportOutput `"$output`" -logFile `"$log`""
Write-Output "Airport review fixture: $fixture"
$process = Start-Process -FilePath $unity -ArgumentList $arguments -WindowStyle Hidden -PassThru
$null = $process.Handle
if (!$process.WaitForExit($TimeoutSeconds*1000)) {
    Stop-Process -Id $process.Id -ErrorAction SilentlyContinue
    throw "Airport review exceeded $TimeoutSeconds seconds; see $log"
}
$process.Refresh()
if ($process.ExitCode -ne 0 -or !(Test-Path (Join-Path $output 'Unity-Airport-Review.txt'))) {
    Get-Content $log -Tail 90
    throw "Airport Unity review failed: $($process.ExitCode)"
}
# All references retain their .meta GUIDs. Only this new kit's output is installed.
Get-ChildItem -LiteralPath $kit -Force | Copy-Item -Destination (Join-Path $project $kitRelative) -Recurse -Force
Get-Content (Join-Path $output 'Unity-Airport-Review.txt')
Write-Output 'Prepared materials, prefabs and separate preview scene installed.'
