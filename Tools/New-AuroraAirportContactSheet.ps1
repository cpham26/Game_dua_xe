[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$airport = Join-Path $project 'Art\AuroraIsland\Airport'
$views = @(
    @('03-Airliner-Hero.png','AURORA ISLAND AIR / AIRLINER'),
    @('04-Airliner-Nose-Engine.png','FUSELAGE / COCKPIT / ENGINES'),
    @('02-Terminal-Apron.png','PASSENGER TERMINAL / APRON'),
    @('01-Airport-Overview.png','RUNWAY / TAXIWAY LAYOUT'),
    @('06-Tower-Hangar.png','CONTROL TOWER / MAINTENANCE'),
    @('11-Engine-Gear-Detail.png','TURBOFAN INTAKE / LANDING GEAR')
)
$width = 2400
$cellWidth = 1164
$imageHeight = 710
$cellHeight = 770
$bitmap = [Drawing.Bitmap]::new($width, (120 + 3*$cellHeight))
$graphics = [Drawing.Graphics]::FromImage($bitmap)
$graphics.Clear([Drawing.ColorTranslator]::FromHtml('#142832'))
$graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$graphics.TextRenderingHint = [Drawing.Text.TextRenderingHint]::AntiAliasGridFit
$font = [Drawing.Font]::new('Segoe UI', 18, [Drawing.FontStyle]::Bold)
$titleFont = [Drawing.Font]::new('Segoe UI', 30, [Drawing.FontStyle]::Bold)
$brush = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#EAF2F2'))
try {
    $graphics.DrawString('AURORA  /  AIRPORT & AIRLINER', $titleFont, $brush, 30, 25)
    for ($i=0; $i -lt $views.Count; $i++) {
        $path = Join-Path $airport ('Preview\' + $views[$i][0])
        $image = [Drawing.Image]::FromFile($path)
        try {
            $x = 24 + ($i % 2)*1188
            $y = 120 + [math]::Floor($i/2)*$cellHeight
            $scale = [math]::Min($cellWidth/$image.Width, $imageHeight/$image.Height)
            $drawWidth = [int]($image.Width*$scale)
            $drawHeight = [int]($image.Height*$scale)
            $rectangle = [Drawing.Rectangle]::new([int]($x+($cellWidth-$drawWidth)/2),[int]$y,$drawWidth,$drawHeight)
            $graphics.DrawImage($image,$rectangle)
            $graphics.DrawString($views[$i][1],$font,$brush,$x,($y+$imageHeight+9))
        } finally { $image.Dispose() }
    }
    $destination = Join-Path $airport 'Airport-Contact-Sheet.png'
    $bitmap.Save($destination,[Drawing.Imaging.ImageFormat]::Png)
    Write-Output $destination
} finally {
    $brush.Dispose()
    $font.Dispose()
    $titleFont.Dispose()
    $graphics.Dispose()
    $bitmap.Dispose()
}
