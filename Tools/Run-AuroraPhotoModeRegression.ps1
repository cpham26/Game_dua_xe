param(
    [string]$UnityEditor,
    [ValidateSet('d3d11', 'd3d12')][string]$GraphicsApi = 'd3d11',
    [ValidateRange(120, 900)][int]$TimeoutSeconds = 600
)

# Always delegate to the isolated full-audit fixture; never open or mutate the source project.
$ErrorActionPreference = 'Stop'
$runner = Join-Path $PSScriptRoot 'Run-AuroraFullAudit.ps1'
$arguments = @{ Suites = @('Photo'); GraphicsApi = $GraphicsApi; TimeoutSeconds = $TimeoutSeconds }
if ($UnityEditor) { $arguments.UnityEditor = $UnityEditor }
& $runner @arguments
