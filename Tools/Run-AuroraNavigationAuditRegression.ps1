param([string]$Project = (Split-Path $PSScriptRoot -Parent))

# Managed tests only: compile the actual navigation sources with small Unity API
# substitutes. This does not start Unity or write scenes, resources, or map data.
$ErrorActionPreference = 'Stop'
$sdk = @(& dotnet --list-sdks)[-1]
if ($LASTEXITCODE -ne 0 -or $sdk -notmatch '^(\d+)\.') { throw 'A .NET SDK is required.' }
$framework = "net$($Matches[1]).0"
$fixture = Join-Path (Join-Path ([IO.Path]::GetTempPath()) 'opencode') ("aurora-navigation-audit-" + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($fixture) | Out-Null
$sources = @(
    'Assets/02_MaNguon/DiaHinh/AuroraNavigationMap.cs',
    'Assets/02_MaNguon/GiaoDien/AuroraNavigationHud.cs',
    'Tools/AuroraNavigationAuditRegression.cs'
)
$compile = ($sources | ForEach-Object {
    $source = [Security.SecurityElement]::Escape((Join-Path $Project $_))
    "<Compile Include=`"$source`" />"
}) -join [Environment]::NewLine
$projectFile = Join-Path $fixture 'NavigationAudit.csproj'
[IO.File]::WriteAllText($projectFile, @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>$framework</TargetFramework>
    <LangVersion>9.0</LangVersion>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <DefineConstants>AURORA_NAVIGATION_AUDIT_STANDALONE</DefineConstants>
    <NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
  <ItemGroup>$compile</ItemGroup>
</Project>
"@)
& dotnet run --project $projectFile --verbosity quiet -- (Join-Path $Project 'Assets/09_HinhAnh/Resources/AuroraMap/Roads.bytes')
if ($LASTEXITCODE -ne 0) { throw "Navigation regression failed (fixture: $fixture)." }
