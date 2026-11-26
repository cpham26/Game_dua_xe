[CmdletBinding()]
param(
    [string]$UnityEditor,
    [string]$OutputDirectory,
    [string]$Label = 'After',
    [ValidateSet('d3d11', 'd3d12')]
    [string]$GraphicsApi = 'd3d12'
)

$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$version = ((Get-Content (Join-Path $project 'ProjectSettings\ProjectVersion.txt') |
    Select-String '^m_EditorVersion:').Line -split ': ', 2)[1]
if (!$UnityEditor) { $UnityEditor = Join-Path $env:ProgramFiles "Unity\Hub\Editor\$version\Editor\Unity.exe" }
if (!(Test-Path -LiteralPath $UnityEditor)) { throw "Unity editor not found: $UnityEditor" }
$temporaryRoot = Join-Path ([IO.Path]::GetTempPath()) 'opencode'
if (!(Test-Path -LiteralPath $temporaryRoot)) { $temporaryRoot = [IO.Path]::GetTempPath() }
$fixture = Join-Path $temporaryRoot ('Roadster-Review-' + [guid]::NewGuid().ToString('N'))
$assets = Join-Path $fixture 'Assets'
$sourceAssets = Join-Path $project 'Assets'
$scripts = Join-Path $assets '02_MaNguon'
$editor = Join-Path $scripts 'Xe/Editor'
$packages = Join-Path $fixture 'Packages'
$settings = Join-Path $fixture 'ProjectSettings'
New-Item -ItemType Directory -Path $editor,$packages,$settings | Out-Null
$sourceScripts = Join-Path $sourceAssets '02_MaNguon'
Get-ChildItem -LiteralPath $sourceScripts -Filter '*.cs' -File -Recurse |
    Where-Object { $_.DirectoryName -notmatch '[\\/]Editor(?:[\\/]|$)' } |
    ForEach-Object {
        $relative = $_.DirectoryName.Substring($sourceScripts.Length + 1)
        $destination = Join-Path $scripts $relative
        New-Item -ItemType Directory -Path $destination -Force | Out-Null
        Copy-Item -LiteralPath $_.FullName, ($_.FullName + '.meta') -Destination $destination
    }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Review-Roadster.cs') -Destination $editor
Copy-Item -LiteralPath (Join-Path $sourceScripts 'Xe/Editor/RoadsterModelImporter.cs') -Destination $editor
Copy-Item -LiteralPath (Join-Path $sourceAssets '03_Xe'), (Join-Path $sourceAssets '07_VatLieu') -Destination $assets -Recurse
$images = Join-Path $assets '09_HinhAnh'
New-Item -ItemType Directory -Path $images | Out-Null
Copy-Item -LiteralPath (Join-Path $sourceAssets '09_HinhAnh/Resources'), (Join-Path $sourceAssets '09_HinhAnh/AuroraIsland') -Destination $images -Recurse
Copy-Item -LiteralPath (Join-Path $project 'ProjectSettings\ProjectVersion.txt') -Destination $settings
# Match the player's linear rendering. Give the fixture its own preferences key.
$playerSettings = [IO.File]::ReadAllText((Join-Path $project 'ProjectSettings\ProjectSettings.asset'))
$playerSettings = [regex]::Replace($playerSettings, '(?m)^  companyName:.*$', '  companyName: AuroraDesignReview')
$playerSettings = [regex]::Replace($playerSettings, '(?m)^  productName:.*$', '  productName: RoadsterIsolatedReview')
[IO.File]::WriteAllText((Join-Path $settings 'ProjectSettings.asset'), $playerSettings, [Text.UTF8Encoding]::new($false))
$dependencies = @{}
foreach ($module in @('audio','imageconversion','imgui','particlesystem','physics','terrain','ui','uielements','vehicles')) {
    $dependencies["com.unity.modules.$module"] = '1.0.0'
}
[IO.File]::WriteAllText((Join-Path $packages 'manifest.json'),
    (@{dependencies=$dependencies} | ConvertTo-Json -Depth 4), [Text.UTF8Encoding]::new($false))
if (!$OutputDirectory) { $OutputDirectory = Join-Path $fixture 'Library\RoadsterReview' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$log = Join-Path $fixture 'review.log'
$arguments = "-batchmode -force-$GraphicsApi -projectPath `"$fixture`" -executeMethod TeslaRoadster.EditorTools.RoadsterModelReview.RunBatch -roadsterOutput `"$OutputDirectory`" -roadsterLabel `"$Label`" -logFile `"$log`""
Write-Output "Review project: $fixture"
Write-Output "Captures: $OutputDirectory"
$process = Start-Process -FilePath $UnityEditor -ArgumentList $arguments -WindowStyle Hidden -PassThru
$null = $process.Handle
$process.WaitForExit()
$process.Refresh()
if ($process.ExitCode -ne 0) {
    Select-String -LiteralPath $log -Pattern 'error CS','Exception:','Error:' | ForEach-Object { $_.Line }
    throw "Roadster review failed with exit code $($process.ExitCode). Log: $log"
}
Write-Output "PASS: $Label. Report: $(Join-Path $OutputDirectory ($Label + '-Review.txt'))"
