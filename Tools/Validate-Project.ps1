[CmdletBinding()]
param(
    [string]$UnityEditor,
    [string]$TestDirectory,
    [ValidateSet('d3d11', 'd3d12')]
    [string]$GraphicsApi = 'd3d11'
)

$ErrorActionPreference = 'Stop'
$project = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$versionFile = Join-Path $project 'ProjectSettings\ProjectVersion.txt'
$version = ((Get-Content -LiteralPath $versionFile | Select-String '^m_EditorVersion:').Line -split ': ', 2)[1]
if (!$UnityEditor) {
    $UnityEditor = Join-Path $env:ProgramFiles "Unity\Hub\Editor\$version\Editor\Unity.exe"
}
if (!(Test-Path -LiteralPath $UnityEditor -PathType Leaf)) {
    throw "Unity editor not found: $UnityEditor"
}

if (!$TestDirectory) {
    $TestDirectory = Join-Path ([IO.Path]::GetTempPath()) ('Roadster-Validation-' + [guid]::NewGuid().ToString('N'))
}
$TestDirectory = [IO.Path]::GetFullPath($TestDirectory)
if ((Test-Path -LiteralPath $TestDirectory) -or $TestDirectory.StartsWith($project + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw "Choose a new validation directory outside the source project: $TestDirectory"
}

New-Item -Path $TestDirectory -ItemType Directory | Out-Null
foreach ($folder in @('Assets', 'ProjectSettings')) {
    Copy-Item -LiteralPath (Join-Path $project $folder) -Destination $TestDirectory -Recurse
}
$packages = Join-Path $TestDirectory 'Packages'
New-Item -Path $packages -ItemType Directory | Out-Null
$dependencies = @{}
foreach ($module in @('animation', 'audio', 'imageconversion', 'imgui', 'particlesystem', 'physics', 'terrain', 'terrainphysics', 'ui', 'uielements', 'vehicles')) {
    $dependencies["com.unity.modules.$module"] = '1.0.0'
}
[IO.File]::WriteAllText((Join-Path $packages 'manifest.json'),
    (@{ dependencies = $dependencies } | ConvertTo-Json -Depth 3), [Text.UTF8Encoding]::new($false))

$log = Join-Path $TestDirectory 'showroom-playmode.log'
$arguments = "-batchmode -force-$GraphicsApi -projectPath `"$TestDirectory`" -executeMethod TeslaRoadster.EditorTools.RoadsterShowroomValidation.RunBatch -logFile `"$log`""
Write-Output "Validation project: $TestDirectory"
$process = Start-Process -FilePath $UnityEditor -ArgumentList $arguments -WindowStyle Hidden -PassThru
$null = $process.Handle
if (!$process.WaitForExit(240000)) {
    Stop-Process -Id $process.Id
    throw "Showroom validation timed out. Log: $log"
}
$report = Join-Path $TestDirectory 'Library\RoadsterShowroomValidation.txt'
if (Test-Path -LiteralPath $report) { Get-Content -LiteralPath $report }
if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $report)) {
    throw "Showroom validation failed. Log: $log"
}
