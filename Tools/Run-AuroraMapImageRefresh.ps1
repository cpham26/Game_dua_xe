[CmdletBinding()]
param(
    [string]$UnityEditor,
    [ValidateRange(60, 1800)]
    [int]$TimeoutSeconds = 1800
)

$ErrorActionPreference = 'Stop'
$source = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..')).TrimEnd('\')
if (!$UnityEditor) {
    $versionFile = Join-Path $source 'ProjectSettings\ProjectVersion.txt'
    $version = ((Get-Content -LiteralPath $versionFile | Select-String '^m_EditorVersion:').Line -split ': ', 2)[1].Trim()
    $UnityEditor = Join-Path $env:ProgramFiles "Unity\Hub\Editor\$version\Editor\Unity.exe"
}
$tempRoot = if (![string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) { Join-Path $env:LOCALAPPDATA 'Temp' } else { [IO.Path]::GetTempPath() }
$fixture = [IO.Path]::GetFullPath((Join-Path $tempRoot 'opencode\Aurora-FullAudit-20261127-Review')).TrimEnd('\')
$fixtureMarker = Join-Path $fixture 'AuroraFullAudit.fixture'
$sourceSnapshotPath = Join-Path $fixture 'AuroraMapImageRefresh-SourceSnapshot.json'
$lockPath = Join-Path $fixture 'Temp\UnityLockfile'
$unityHarness = Join-Path $fixture 'Assets\Editor\AuroraMapImageRefresh\AuroraMapImageRefresh.cs'
$outputDirectory = Join-Path $fixture ('MapImageRefreshOutput-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss'))
$resourceDirectory = Join-Path $source 'Assets\09_HinhAnh\Resources\AuroraMap'
$resourceNames = @('Town.png', 'Pass.png', 'Circuit.png', 'Harbour.png', 'Overview.png', 'Airport.png')
$generatedOutputsByPath = @{}
foreach ($name in $resourceNames) { $generatedOutputsByPath["Assets/09_HinhAnh/Resources/AuroraMap/$name"] = $name }
$inputRoots = @('Assets', 'Packages', 'ProjectSettings')
$sourceHarness = Join-Path $PSScriptRoot 'AuroraMapImageRefresh.cs'

if (!(Test-Path -LiteralPath $UnityEditor -PathType Leaf)) { throw "Unity editor not found: $UnityEditor" }
if (!(Test-Path -LiteralPath $fixtureMarker -PathType Leaf) -or
    [IO.File]::ReadAllText($fixtureMarker).Trim() -ne $source) {
    throw "The named isolated fixture is not marked as a copy of this source project: $fixture"
}
if ($fixture.Equals($source, [StringComparison]::OrdinalIgnoreCase) -or
    $fixture.StartsWith($source + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'The Unity fixture must remain outside the source project.'
}

function Get-UnityProcessesForFixture {
    $normalizedFixture = $fixture.Replace('/', '\')
    @(Get-CimInstance Win32_Process -Filter "name = 'Unity.exe'" -ErrorAction SilentlyContinue |
        Where-Object { $_.CommandLine -and $_.CommandLine.Replace('/', '\').IndexOf($normalizedFixture, [StringComparison]::OrdinalIgnoreCase) -ge 0 })
}

function Get-SourceInputPaths {
    foreach ($root in $inputRoots) {
        $directory = Join-Path $source $root
        if (!(Test-Path -LiteralPath $directory -PathType Container)) { throw "Source input directory is missing: $directory" }
        Get-ChildItem -LiteralPath $directory -File -Recurse -Force | ForEach-Object {
            $_.FullName.Substring($source.Length + 1).Replace('\', '/')
        }
    }
}

function Get-BytesSha256([byte[]]$Bytes) {
    $algorithm = [Security.Cryptography.SHA256]::Create()
    try { [BitConverter]::ToString($algorithm.ComputeHash($Bytes)).Replace('-', '') }
    finally { $algorithm.Dispose() }
}

function Assert-SourceInputsUnchanged {
    if ((Get-FileHash -LiteralPath $sourceSnapshotPath -Algorithm SHA256).Hash -ne $snapshotManifestHash) {
        throw 'The frozen source snapshot changed during this run; no image bytes were copied.'
    }
    if ((Get-FileHash -LiteralPath $sourceHarness -Algorithm SHA256).Hash -ne $harnessHash) {
        throw 'The render harness changed during this run; no image bytes were copied.'
    }
    $currentPaths = @(Get-SourceInputPaths)
    foreach ($path in $currentPaths) {
        if (!$snapshotByPath.ContainsKey($path)) {
            throw "Source input is absent from the frozen snapshot: $path. Prepare a new complete source/fixture snapshot after the full audit."
        }
    }
    if ($currentPaths.Count -ne $snapshotByPath.Count) {
        throw 'The source input inventory differs from the frozen snapshot; prepare a new complete source/fixture snapshot after the full audit.'
    }
    foreach ($path in $snapshotByPath.Keys) {
        $sourcePath = Join-Path $source ($path.Replace('/', '\'))
        $expectedHash = $snapshotByPath[$path]
        if ($generatedOutputsByPath.ContainsKey($path)) {
            # These six PNGs are destinations, not scene-render inputs. Track their startup
            # hashes for concurrent changes; an earlier successful render must not stale itself.
            # Their .meta files, and every other source input including scripts, stay frozen.
            $expectedHash = $imageHashesBefore[$generatedOutputsByPath[$path]]
        }
        if (!(Test-Path -LiteralPath $sourcePath -PathType Leaf) -or
            (Get-FileHash -LiteralPath $sourcePath -Algorithm SHA256).Hash -ne $expectedHash) {
            throw "Source input differs from the frozen snapshot: $path. No image bytes were copied; prepare a new source/fixture snapshot after the full audit."
        }
    }
}

$fixtureProcesses = @(Get-UnityProcessesForFixture)
if ($fixtureProcesses.Count -gt 0) {
    throw "A Unity process owns the isolated fixture; leaving it untouched: $($fixtureProcesses.ProcessId -join ', ')"
}
if (!(Test-Path -LiteralPath $sourceSnapshotPath -PathType Leaf)) {
    throw "The current source fixture snapshot has not been captured: $sourceSnapshotPath"
}
$snapshotBytes = [IO.File]::ReadAllBytes($sourceSnapshotPath)
$snapshotManifestHash = Get-BytesSha256 $snapshotBytes
$sourceSnapshot = [Text.Encoding]::UTF8.GetString($snapshotBytes).TrimStart([char]0xFEFF) | ConvertFrom-Json
if ($sourceSnapshot.SourceRoot -ne $source -or $sourceSnapshot.ScenePath -ne 'Assets/01_Canh/AuroraIsland.unity') {
    throw 'The frozen source snapshot belongs to a different project or scene.'
}
$snapshotByPath = @{}
foreach ($entry in $sourceSnapshot.Files) {
    $path = [string]$entry.Path
    if ($path -cnotmatch '^(Assets|Packages|ProjectSettings)/' -or $path -match '[\\:]' -or
        @($path.Split('/') | Where-Object { $_ -in @('', '.', '..') }).Count -gt 0 -or
        $entry.SHA256 -notmatch '^[0-9A-Fa-f]{64}$' -or $snapshotByPath.ContainsKey($path)) {
        throw "Invalid or duplicate frozen snapshot input: $path"
    }
    $snapshotByPath[$path] = $entry.SHA256
}
if (!$snapshotByPath.ContainsKey('Assets/01_Canh/AuroraIsland.unity') -or
    $snapshotByPath['Assets/01_Canh/AuroraIsland.unity'] -ne $sourceSnapshot.SceneSHA256) {
    throw 'The frozen scene hash is missing or inconsistent in the source snapshot.'
}
$harnessHash = (Get-FileHash -LiteralPath $sourceHarness -Algorithm SHA256).Hash
$metadataBefore = @{}
$imageHashesBefore = @{}
foreach ($name in $resourceNames) {
    $imagePath = Join-Path $resourceDirectory $name
    $metaPath = $imagePath + '.meta'
    if (!(Test-Path -LiteralPath $imagePath -PathType Leaf) -or !(Test-Path -LiteralPath $metaPath -PathType Leaf)) {
        throw "Expected existing runtime image and metadata: $imagePath"
    }
    $metadataBefore[$name] = (Get-FileHash -LiteralPath $metaPath -Algorithm SHA256).Hash
    $imageHashesBefore[$name] = (Get-FileHash -LiteralPath $imagePath -Algorithm SHA256).Hash
}
# Preparation is external: freeze every file under Assets, Packages and ProjectSettings,
# then synchronize those exact bytes into an idle fixture. The six generated PNG destinations
# may already contain newer output; no render dependency may silently reuse older source bytes.
Assert-SourceInputsUnchanged
foreach ($entry in $sourceSnapshot.Files) {
    $fixturePath = Join-Path $fixture ($entry.Path.Replace('/', '\'))
    if (!(Test-Path -LiteralPath $fixturePath -PathType Leaf) -or
        (Get-FileHash -LiteralPath $fixturePath -Algorithm SHA256).Hash -ne $entry.SHA256) {
        throw "Isolated fixture no longer matches the frozen source snapshot: $($entry.Path)"
    }
}

if (Test-Path -LiteralPath $lockPath -PathType Leaf) {
    # The exact fixture marker and process-command-line check above establish that this one lock is stale.
    [IO.File]::Delete($lockPath)
}

$harnessDirectory = Split-Path -Parent $unityHarness
New-Item -Path $harnessDirectory -ItemType Directory -Force | Out-Null
Copy-Item -LiteralPath $sourceHarness -Destination $unityHarness -Force
if ((Get-FileHash -LiteralPath $unityHarness -Algorithm SHA256).Hash -ne $harnessHash) {
    throw 'The copied render harness differs from the verified source harness.'
}
Assert-SourceInputsUnchanged
New-Item -Path $outputDirectory -ItemType Directory | Out-Null
$logPath = Join-Path $outputDirectory 'Unity.log'
$manifestPath = Join-Path $outputDirectory 'AuroraMapImageRefresh.json'
$oldOutput = $env:AURORA_MAP_IMAGE_OUTPUT
$oldSource = $env:AURORA_MAP_SOURCE_ROOT
$env:AURORA_MAP_IMAGE_OUTPUT = $outputDirectory
$env:AURORA_MAP_SOURCE_ROOT = $source

try {
    $arguments = "-batchmode -force-d3d11 -projectPath `"$fixture`" -executeMethod TeslaRoadster.EditorTools.AuroraMapImageRefresh.RunBatch -logFile `"$logPath`""
    Write-Output "Isolated Unity fixture: $fixture"
    Write-Output 'Rendering current saved AuroraIsland scene...'
    $process = Start-Process -FilePath $UnityEditor -ArgumentList $arguments -WorkingDirectory $fixture -WindowStyle Hidden -PassThru
    $null = $process.Handle
    $timedOut = !$process.WaitForExit($TimeoutSeconds * 1000)
    if ($timedOut) {
        foreach ($owned in @(Get-UnityProcessesForFixture)) {
            Stop-Process -Id $owned.ProcessId -Force -ErrorAction SilentlyContinue
        }
        throw "Isolated Unity render exceeded $TimeoutSeconds seconds; source Unity and other projects were not touched."
    }
    $process.Refresh()
    if ($process.ExitCode -ne 0) {
        if (Test-Path -LiteralPath $logPath) {
            Select-String -LiteralPath $logPath -Pattern 'error CS[0-9]+', 'Exception:', 'Aborting batchmode' |
                Select-Object -Last 30 | ForEach-Object { Write-Output $_.Line }
        }
        throw "Isolated Unity rendering failed with exit code $($process.ExitCode). See $logPath"
    }
}
finally {
    if ($null -eq $oldOutput) { Remove-Item Env:AURORA_MAP_IMAGE_OUTPUT -ErrorAction SilentlyContinue }
    else { $env:AURORA_MAP_IMAGE_OUTPUT = $oldOutput }
    if ($null -eq $oldSource) { Remove-Item Env:AURORA_MAP_SOURCE_ROOT -ErrorAction SilentlyContinue }
    else { $env:AURORA_MAP_SOURCE_ROOT = $oldSource }
}

if (!(Test-Path -LiteralPath $manifestPath -PathType Leaf)) { throw "Render manifest is missing: $manifestPath" }
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
if ($manifest.scenePath -ne 'Assets/01_Canh/AuroraIsland.unity' -or $manifest.sceneSha256 -ne $sourceSnapshot.SceneSHA256 -or
    $manifest.snapshotManifestSha256 -ne $snapshotManifestHash -or $manifest.renderHarnessSha256 -ne $harnessHash -or
    (Get-FileHash -LiteralPath $unityHarness -Algorithm SHA256).Hash -ne $harnessHash) {
    throw 'The render manifest does not match the verified scene, source snapshot and render harness.'
}
if (@($manifest.images).Count -ne $resourceNames.Count) { throw 'Manifest does not contain all six requested images.' }

# Require the complete frozen dependency set, not just the entries a manifest happens to report.
if (@($manifest.inputSnapshot).Count -ne $snapshotByPath.Count) { throw 'The render manifest input inventory is incomplete.' }
$seenInputs = @{}
foreach ($inputFile in $manifest.inputSnapshot) {
    $path = [string]$inputFile.path
    if (!$snapshotByPath.ContainsKey($path) -or $seenInputs.ContainsKey($path) -or
        $inputFile.sha256 -ne $snapshotByPath[$path]) {
        throw "Unexpected, duplicate or changed render input: $path"
    }
    $seenInputs[$path] = $true
}

Add-Type -AssemblyName System.Drawing
$validated = @{}
foreach ($image in $manifest.images) {
    $name = [IO.Path]::GetFileName($image.resourcePath)
    if ($name -cnotin $resourceNames -or $validated.ContainsKey($name) -or
        $image.resourcePath -cne "Assets/09_HinhAnh/Resources/AuroraMap/$name") {
        throw "Unexpected or duplicate render path: $($image.resourcePath)"
    }
    $imagePath = [IO.Path]::GetFullPath($image.path)
    if (!$imagePath.StartsWith($outputDirectory + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "Image is not outside the source tree in the isolated output directory: $imagePath"
    }
    if (!(Test-Path -LiteralPath $imagePath -PathType Leaf)) { throw "Rendered image is missing: $imagePath" }
    $bytes = [IO.File]::ReadAllBytes($imagePath)
    $newHash = Get-BytesSha256 $bytes
    if ($newHash -ne $image.sha256) { throw "Rendered image hash did not verify: $imagePath" }
    $pngHeader = [byte[]](137, 80, 78, 71, 13, 10, 26, 10)
    $validHeader = $bytes.Length -ge 33
    for ($i = 0; $validHeader -and $i -lt $pngHeader.Length; $i++) {
        if ($bytes[$i] -ne $pngHeader[$i]) { $validHeader = $false }
    }
    if (!$validHeader -or [Text.Encoding]::ASCII.GetString($bytes, 12, 4) -ne 'IHDR') {
        throw "Invalid PNG output: $imagePath"
    }
    $stream = [IO.MemoryStream]::new($bytes, $false)
    $decodedImage = $null
    try {
        $decodedImage = [Drawing.Image]::FromStream($stream, $false, $true)
        if ($decodedImage.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Png.Guid -or
            $decodedImage.Width -ne 1400 -or $decodedImage.Height -ne 900 -or
            $image.width -ne 1400 -or $image.height -ne 900) {
            throw "Unexpected screenshot format or dimensions: $name"
        }
    }
    finally {
        if ($null -ne $decodedImage) { $decodedImage.Dispose() }
        $stream.Dispose()
    }
    # Hold the exact validated bytes in memory so a later output-file change cannot alter the copy.
    $validated[$name] = @{ Bytes = $bytes; Hash = $newHash }
}
if (@($validated.Keys).Count -ne $resourceNames.Count) { throw 'Not all six images passed validation.' }

# Check every source dependency (including .cs files), destination and metadata before the first write.
Assert-SourceInputsUnchanged
foreach ($name in $resourceNames) {
    $destination = Join-Path $resourceDirectory $name
    if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne $imageHashesBefore[$name] -or
        (Get-FileHash -LiteralPath ($destination + '.meta') -Algorithm SHA256).Hash -ne $metadataBefore[$name]) {
        throw "Runtime image or metadata changed during rendering; no image bytes were copied: $name"
    }
}

# All six are valid. Preserve metadata and treat an identical render as a successful no-op.
$copiedCount = 0
foreach ($name in $resourceNames) {
    $destination = Join-Path $resourceDirectory $name
    $newHash = $validated[$name].Hash
    if ($newHash -eq $imageHashesBefore[$name]) {
        Write-Output "$name  $newHash  unchanged (no-op)"
        continue
    }
    [IO.File]::WriteAllBytes($destination, $validated[$name].Bytes)
    if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne $newHash) {
        throw "Copied image bytes failed hash verification: $destination"
    }
    if ((Get-FileHash -LiteralPath ($destination + '.meta') -Algorithm SHA256).Hash -ne $metadataBefore[$name]) {
        throw "Unity metadata changed unexpectedly: $destination.meta"
    }
    $copiedCount++
    Write-Output "$name  $newHash"
}

Write-Output "Images copied: $copiedCount; unchanged: $($resourceNames.Count - $copiedCount)"
Write-Output "Manifest: $manifestPath"
Write-Output "Render log: $logPath"
