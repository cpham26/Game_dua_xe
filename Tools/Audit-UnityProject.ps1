[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
$project = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
$report = New-Object 'System.Collections.Generic.List[string]'
$missingMeta = New-Object 'System.Collections.Generic.List[string]'
$duplicateGuidGroups = New-Object 'System.Collections.Generic.List[object]'
$brokenLinks = New-Object 'System.Collections.Generic.List[string]'

function Add-ReportLine {
    param([string]$Text)
    [void]$script:report.Add($Text)
}

function Format-Bytes {
    param([long]$Bytes)
    if ($Bytes -ge 1GB) { return "{0:N2} GiB" -f ($Bytes / 1GB) }
    if ($Bytes -ge 1MB) { return "{0:N2} MiB" -f ($Bytes / 1MB) }
    if ($Bytes -ge 1KB) { return "{0:N2} KiB" -f ($Bytes / 1KB) }
    return "$Bytes bytes"
}

Add-ReportLine "Unity project health audit (read-only)"
Add-ReportLine "Project: $project"
Add-ReportLine "Unity version"
$versionFile = Join-Path $project "ProjectSettings\ProjectVersion.txt"
$unityVersion = "not found"
if (Test-Path -LiteralPath $versionFile -PathType Leaf) {
    $versionMatch = Select-String -LiteralPath $versionFile -Pattern '^m_EditorVersion:\s*(.+)$' | Select-Object -First 1
    if ($versionMatch) { $unityVersion = $versionMatch.Matches[0].Groups[1].Value.Trim() }
}
Add-ReportLine "  $unityVersion"

$assets = Join-Path $project "Assets"
$scriptsRoot = Join-Path $assets "02_MaNguon"
$csFiles = @()
if (Test-Path -LiteralPath $scriptsRoot -PathType Container) {
    $csFiles = @(Get-ChildItem -LiteralPath $scriptsRoot -Filter '*.cs' -File -Recurse -Force)
}
Add-ReportLine "C# source: $($csFiles.Count) files under Assets/02_MaNguon"
$domainCounts = @{}
$scriptsPrefix = [System.IO.Path]::GetFullPath($scriptsRoot).TrimEnd(
    [System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar
) + [System.IO.Path]::DirectorySeparatorChar
foreach ($file in $csFiles) {
    $relative = $file.FullName.Substring($scriptsPrefix.Length)
    $domain = $relative.Split([System.IO.Path]::DirectorySeparatorChar)[0]
    if ($relative -notmatch '[\\/]') { $domain = '(root)' }
    if (-not $domainCounts.ContainsKey($domain)) { $domainCounts[$domain] = 0 }
    $domainCounts[$domain]++
}
foreach ($domain in ($domainCounts.Keys | Sort-Object)) {
    Add-ReportLine ("  {0}: {1}" -f $domain, $domainCounts[$domain])
}
$largeSources = @($csFiles | Sort-Object Length -Descending | Select-Object -First 5)
Add-ReportLine "Largest C# source files (top 5 by size)"
foreach ($file in $largeSources) {
    $relative = $file.FullName.Substring($project.Length).TrimStart([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    $sizeText = Format-Bytes -Bytes $file.Length
    Add-ReportLine ("  {0} - {1}" -f $relative, $sizeText)
}

Add-ReportLine "Assets metadata"
$assetEntries = @()
if (Test-Path -LiteralPath $assets -PathType Container) {
    $assetEntries = @(Get-ChildItem -LiteralPath $assets -Force -Recurse)
}
foreach ($entry in $assetEntries) {
    if ($entry.Name -eq '.gitkeep') { continue }
    if ($entry.Name.EndsWith('.meta', [System.StringComparison]::OrdinalIgnoreCase)) { continue }
    $metaPath = $entry.FullName + '.meta'
    if (-not (Test-Path -LiteralPath $metaPath -PathType Leaf)) {
        $relative = $entry.FullName.Substring($project.Length).TrimStart([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
        [void]$missingMeta.Add($relative)
    }
}
Add-ReportLine "  Missing .meta files: $($missingMeta.Count)"
foreach ($path in ($missingMeta | Select-Object -First 20)) { Add-ReportLine "    $path" }
if ($missingMeta.Count -gt 20) { Add-ReportLine "    ... and $($missingMeta.Count - 20) more" }

$guidPaths = @()
if (Test-Path -LiteralPath $assets -PathType Container) {
    $guidPaths = @(Get-ChildItem -LiteralPath $assets -Filter '*.meta' -File -Recurse -Force)
}
$guidOwners = [System.Collections.Generic.Dictionary[string,System.Collections.Generic.List[string]]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($meta in $guidPaths) {
    $guidMatch = Select-String -LiteralPath $meta.FullName -Pattern '^\s*guid:\s*([0-9a-fA-F]{32})\s*$' | Select-Object -First 1
    if (-not $guidMatch) { continue }
    $guid = $guidMatch.Matches[0].Groups[1].Value
    if (-not $guidOwners.ContainsKey($guid)) {
        $guidOwners[$guid] = New-Object 'System.Collections.Generic.List[string]'
    }
    $relative = $meta.FullName.Substring($project.Length).TrimStart([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    [void]$guidOwners[$guid].Add($relative)
}
foreach ($guid in $guidOwners.Keys) {
    if ($guidOwners[$guid].Count -gt 1) {
        [void]$duplicateGuidGroups.Add([pscustomobject]@{ Guid = $guid; Paths = @($guidOwners[$guid]) })
    }
}
Add-ReportLine "  Duplicate GUID groups (Assets .meta only): $($duplicateGuidGroups.Count)"
foreach ($group in $duplicateGuidGroups) {
    Add-ReportLine "    $($group.Guid): $($group.Paths -join ', ')"
}

Add-ReportLine "Local Markdown links"
$markdownFiles = [System.Collections.Generic.Dictionary[string,System.IO.FileInfo]]::new([System.StringComparer]::OrdinalIgnoreCase)
$rootMarkdown = @(Get-ChildItem -LiteralPath $project -Filter '*.md' -File -Force)
foreach ($file in $rootMarkdown) { $markdownFiles[$file.FullName] = $file }
foreach ($folder in @('Documentation', 'Tools', 'Art')) {
    $scanRoot = Join-Path $project $folder
    if (Test-Path -LiteralPath $scanRoot -PathType Container) {
        foreach ($file in (Get-ChildItem -LiteralPath $scanRoot -Filter '*.md' -File -Recurse -Force)) {
            $markdownFiles[$file.FullName] = $file
        }
    }
}
$linkPattern = '\[[^\]]*\]\((?<destination>[^)]+)\)'
foreach ($markdown in $markdownFiles.Values) {
    $text = [System.IO.File]::ReadAllText($markdown.FullName)
    foreach ($match in [regex]::Matches($text, $linkPattern)) {
        $destination = $match.Groups['destination'].Value.Trim()
        if ($destination -match '^<([^>]+)>') { $destination = $Matches[1] }
        else { $destination = ($destination -split '\s+', 2)[0] }
        if (-not $destination -or $destination.StartsWith('#')) { continue }
        if ($destination -match '^[a-zA-Z][a-zA-Z0-9+.-]*:' -or $destination.StartsWith('//')) { continue }
        $destination = [System.Uri]::UnescapeDataString($destination)
        $linkPath = ($destination -split '[?#]', 2)[0].Replace('/', [System.IO.Path]::DirectorySeparatorChar)
        if (-not $linkPath) { continue }
        if ($linkPath.StartsWith([System.IO.Path]::DirectorySeparatorChar)) {
            $target = Join-Path $project $linkPath.TrimStart([System.IO.Path]::DirectorySeparatorChar)
        } else {
            $target = Join-Path $markdown.DirectoryName $linkPath
        }
        if (-not (Test-Path -LiteralPath $target)) {
            $source = $markdown.FullName.Substring($project.Length).TrimStart([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
            [void]$brokenLinks.Add("$source -> $destination")
        }
    }
}
Add-ReportLine "  Markdown files checked: $($markdownFiles.Count)"
Add-ReportLine "  Broken local links: $($brokenLinks.Count)"
foreach ($link in ($brokenLinks | Select-Object -First 20)) { Add-ReportLine "    $link" }
if ($brokenLinks.Count -gt 20) { Add-ReportLine "    ... and $($brokenLinks.Count - 20) more" }

Add-ReportLine "Ignored generated-cache presence/size (top-level files only; no recursive Library size scan)"
$cacheNames = @('Library', 'Temp', 'Logs', 'Obj', 'Build', 'Builds', 'UserSettings', 'MemoryCaptures', 'ProfilerCaptures', 'Recordings', 'Backups', '.vs', '.graphics-validation', 'graphics-validation', 'Tests\UnityValidation')
foreach ($name in $cacheNames) {
    $path = Join-Path $project $name
    if (-not (Test-Path -LiteralPath $path)) {
        Add-ReportLine "  ${name}: absent"
        continue
    }
    $bytes = 0L
    $directFiles = @(Get-ChildItem -LiteralPath $path -File -Force -ErrorAction SilentlyContinue)
    foreach ($file in $directFiles) { $bytes += $file.Length }
    $children = @(Get-ChildItem -LiteralPath $path -Force -ErrorAction SilentlyContinue)
    $sizeText = Format-Bytes -Bytes $bytes
    Add-ReportLine ("  {0}: present; direct files={1}; direct-file size={2}; child entries={3}" -f $name, $directFiles.Count, $sizeText, $children.Count)
}

Add-ReportLine "Saved documentation artifacts"
$validationDir = Join-Path $project 'Documentation\Validation'
$previewDir = Join-Path $project 'Documentation\Previews'
$reportFiles = @()
$captureFiles = @()
if (Test-Path -LiteralPath $validationDir -PathType Container) { $reportFiles = @(Get-ChildItem -LiteralPath $validationDir -Filter '*.txt' -File -Recurse) }
if (Test-Path -LiteralPath $previewDir -PathType Container) { $captureFiles = @(Get-ChildItem -LiteralPath $previewDir -Filter '*.png' -File -Recurse) }
Add-ReportLine "  Validation report snapshots: $($reportFiles.Count)"
Add-ReportLine "  Preview captures: $($captureFiles.Count)"

Add-ReportLine "Repeated model filenames (informational only)"
$modelExtensions = @('.obj', '.fbx', '.blend', '.glb', '.gltf', '.dae', '.stl')
$modelFiles = @()
$modelsRoot = Join-Path $assets '03_Xe'
if (Test-Path -LiteralPath $modelsRoot -PathType Container) {
    $modelFiles = @(Get-ChildItem -LiteralPath $modelsRoot -File -Recurse | Where-Object { $modelExtensions -contains $_.Extension.ToLowerInvariant() })
}
$modelNameGroups = @($modelFiles | Group-Object { [System.IO.Path]::GetFileNameWithoutExtension($_.Name).ToLowerInvariant() } | Where-Object Count -gt 1)
Add-ReportLine "  Repeated basenames: $($modelNameGroups.Count) (informational; does not affect exit status)"
foreach ($group in $modelNameGroups) {
    $paths = @($group.Group | ForEach-Object { $_.FullName.Substring($project.Length).TrimStart([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar) })
    Add-ReportLine "    $($group.Name): $($paths -join ', ')"
}

Add-ReportLine "Exit status"
if ($missingMeta.Count -or $duplicateGuidGroups.Count -or $brokenLinks.Count) {
    Add-ReportLine "  FAIL: missing metadata, duplicate Assets GUID, or broken local Markdown link found."
    $report | Write-Output
    exit 1
}
Add-ReportLine "  PASS: no exit-gating findings. Repeated model names are informational."
$report | Write-Output
exit 0
