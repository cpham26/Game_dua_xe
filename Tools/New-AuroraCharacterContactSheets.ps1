[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BeforeDirectory,
    [Parameter(Mandatory)][string]$AfterDirectory,
    [ValidatePattern('^[A-Za-z0-9_-]+$')][string]$AfterLabel = 'After',
    [Parameter(Mandatory)][string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null

function New-Sheet([string]$Name, [array]$Items, [int]$Columns = 3, [int]$Width = 600, [int]$Height = 750) {
    foreach ($item in $Items) {
        if (!(Test-Path -LiteralPath $item.Path -PathType Leaf)) { throw "Missing Unity capture: $($item.Path)" }
    }
    $rows = [int][Math]::Ceiling($Items.Count / [double]$Columns)
    $canvas = New-Object Drawing.Bitmap ($Columns * $Width), ($rows * $Height)
    $graphics = [Drawing.Graphics]::FromImage($canvas)
    $font = New-Object Drawing.Font 'Segoe UI', 18
    try {
        $graphics.Clear([Drawing.Color]::FromArgb(33, 43, 55))
        $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        for ($i = 0; $i -lt $Items.Count; $i++) {
            $x = ($i % $Columns) * $Width
            $y = [Math]::Floor($i / $Columns) * $Height
            $graphics.DrawString($Items[$i].Label, $font, [Drawing.Brushes]::White, $x + 15, $y + 8)
            $image = [Drawing.Image]::FromFile($Items[$i].Path)
            try {
                $scale = [Math]::Min(($Width - 16) / [double]$image.Width, ($Height - 48) / [double]$image.Height)
                $w = [int]($image.Width * $scale)
                $h = [int]($image.Height * $scale)
                $rectangle = New-Object Drawing.Rectangle ([int]($x + ($Width - $w) / 2)), ([int]($y + 44)), $w, $h
                $graphics.DrawImage($image, $rectangle)
            } finally { $image.Dispose() }
        }
        $canvas.Save((Join-Path $OutputDirectory $Name), [Drawing.Imaging.ImageFormat]::Png)
    } finally { $font.Dispose(); $graphics.Dispose(); $canvas.Dispose() }
}

$drivers = @('Driver_Minh', 'Driver_Linh', 'Driver_Khai')
$residents = @('NPC_Duy', 'NPC_Lan', 'NPC_Khoa')
foreach ($group in @($drivers, $residents)) {
    $items = @()
    foreach ($actor in $group) {
        $items += @{Label = "BEFORE - $actor"; Path = Join-Path $BeforeDirectory "Before-$actor-Portrait.png"}
    }
    foreach ($actor in $group) {
        $items += @{Label = "AFTER - $actor"; Path = Join-Path $AfterDirectory "$AfterLabel-$actor-Portrait.png"}
    }
    $name = if ($group[0].StartsWith('Driver')) { 'Drivers' } else { 'NPCs' }
    New-Sheet "$name-Portrait-BeforeAfter.png" $items
}
foreach ($view in @('', '-Walking')) {
    $items = @()
    foreach ($group in @('Drivers', 'NPCs')) {
        $items += @{Label = "BEFORE - $group$view"; Path = Join-Path $BeforeDirectory "Before-$group$view-Lineup.png"}
        $items += @{Label = "AFTER - $group$view"; Path = Join-Path $AfterDirectory "$AfterLabel-$group$view-Lineup.png"}
    }
    $name = if ($view) { 'Walking-BeforeAfter.png' } else { 'FullBody-BeforeAfter.png' }
    New-Sheet $name $items 2 1000 690
}
$items = @()
foreach ($detail in @('HandDetail', 'ShoeDetail')) {
    foreach ($actor in ($drivers + $residents)) {
        $items += @{Label = "$actor - $detail"; Path = Join-Path $AfterDirectory "$AfterLabel-$actor-$detail.png"}
    }
}
New-Sheet 'Hands-And-Shoes.png' $items 3 550 550
$items = @()
foreach ($detail in @('SeatedCockpit', 'SteeringHands')) {
    foreach ($actor in $drivers) {
        $items += @{Label = "$actor - $detail"; Path = Join-Path $AfterDirectory "$AfterLabel-$actor-$detail.png"}
    }
}
New-Sheet 'Cockpit-And-Hands.png' $items 3 720 580
Write-Output "Contact sheets saved: $OutputDirectory"
