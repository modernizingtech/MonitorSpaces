[CmdletBinding()]
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\packaging\Assets')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$output = [System.IO.Path]::GetFullPath($OutputDirectory)
[System.IO.Directory]::CreateDirectory($output) | Out-Null

function New-BrandBitmap {
    param(
        [int]$Width,
        [int]$Height,
        [switch]$Wide,
        [switch]$Splash
    )

    $bitmap = [System.Drawing.Bitmap]::new($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $graphics.Clear([System.Drawing.Color]::Transparent)

    if ($Wide -or $Splash) {
        $background = [System.Drawing.Color]::FromArgb(255, 33, 28, 65)
        $graphics.Clear($background)
        $markSize = [Math]::Min($Height * 0.62, $Width * 0.30)
        $markX = if ($Splash) { ($Width - $markSize) / 2 } else { $Width * 0.11 }
        $markY = if ($Splash) { $Height * 0.13 } else { ($Height - $markSize) / 2 }
        Draw-BrandMark -Graphics $graphics -X $markX -Y $markY -Size $markSize

        if (-not $Splash) {
            $fontSize = [Math]::Max(14, $Height * 0.15)
            $font = [System.Drawing.Font]::new('Segoe UI Variable Display', $fontSize, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
            $brush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::White)
            $graphics.DrawString('MonitorSpaces', $font, $brush, [single]($markX + $markSize + $Width * 0.055), [single]($Height * 0.36))
            $brush.Dispose()
            $font.Dispose()
        }
    }
    else {
        $padding = [Math]::Max(1, [Math]::Round([Math]::Min($Width, $Height) * 0.07))
        Draw-BrandMark -Graphics $graphics -X $padding -Y $padding -Size ([Math]::Min($Width, $Height) - (2 * $padding))
    }

    $graphics.Dispose()
    return $bitmap
}

function Draw-RoundedRectangle {
    param(
        [System.Drawing.Graphics]$Graphics,
        [System.Drawing.Brush]$Brush,
        [single]$X,
        [single]$Y,
        [single]$Width,
        [single]$Height,
        [single]$Radius
    )

    $diameter = $Radius * 2
    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddArc($X, $Y, $diameter, $diameter, 180, 90)
    $path.AddArc($X + $Width - $diameter, $Y, $diameter, $diameter, 270, 90)
    $path.AddArc($X + $Width - $diameter, $Y + $Height - $diameter, $diameter, $diameter, 0, 90)
    $path.AddArc($X, $Y + $Height - $diameter, $diameter, $diameter, 90, 90)
    $path.CloseFigure()
    $Graphics.FillPath($Brush, $path)
    $path.Dispose()
}

function Draw-BrandMark {
    param(
        [System.Drawing.Graphics]$Graphics,
        [single]$X,
        [single]$Y,
        [single]$Size
    )

    $purple = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 91, 76, 210))
    $screen = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 247, 245, 255))
    $inactive = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 202, 193, 248))
    $active = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 111, 82, 237))
    $white = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::White)
    $shadow = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(90, 25, 18, 72))

    Draw-RoundedRectangle $Graphics $purple $X $Y $Size $Size ($Size * 0.21)

    # Back display: active cell is upper-left.
    $backX = $X + ($Size * 0.13)
    $backY = $Y + ($Size * 0.20)
    $backW = $Size * 0.53
    $backH = $Size * 0.40
    Draw-RoundedRectangle $Graphics $shadow ($backX + ($Size * 0.025)) ($backY + ($Size * 0.035)) $backW $backH ($Size * 0.07)
    Draw-RoundedRectangle $Graphics $white $backX $backY $backW $backH ($Size * 0.07)
    Draw-RoundedRectangle $Graphics $inactive ($backX + ($Size * 0.045)) ($backY + ($Size * 0.045)) ($backW - ($Size * 0.09)) ($backH - ($Size * 0.09)) ($Size * 0.025)
    $cell = $Size * 0.105
    Draw-RoundedRectangle $Graphics $active ($backX + ($Size * 0.075)) ($backY + ($Size * 0.075)) $cell $cell ($Size * 0.018)
    Draw-RoundedRectangle $Graphics $screen ($backX + ($Size * 0.205)) ($backY + ($Size * 0.075)) $cell $cell ($Size * 0.018)
    Draw-RoundedRectangle $Graphics $screen ($backX + ($Size * 0.075)) ($backY + ($Size * 0.205)) $cell $cell ($Size * 0.018)
    Draw-RoundedRectangle $Graphics $screen ($backX + ($Size * 0.205)) ($backY + ($Size * 0.205)) $cell $cell ($Size * 0.018)

    # Front display: active cell is lower-right, making independence visible.
    $frontX = $X + ($Size * 0.39)
    $frontY = $Y + ($Size * 0.39)
    $frontW = $Size * 0.48
    $frontH = $Size * 0.38
    Draw-RoundedRectangle $Graphics $shadow ($frontX + ($Size * 0.025)) ($frontY + ($Size * 0.035)) $frontW $frontH ($Size * 0.065)
    Draw-RoundedRectangle $Graphics $white $frontX $frontY $frontW $frontH ($Size * 0.065)
    Draw-RoundedRectangle $Graphics $inactive ($frontX + ($Size * 0.045)) ($frontY + ($Size * 0.045)) ($frontW - ($Size * 0.09)) ($frontH - ($Size * 0.09)) ($Size * 0.025)
    $frontCell = $Size * 0.095
    Draw-RoundedRectangle $Graphics $screen ($frontX + ($Size * 0.072)) ($frontY + ($Size * 0.072)) $frontCell $frontCell ($Size * 0.016)
    Draw-RoundedRectangle $Graphics $screen ($frontX + ($Size * 0.19)) ($frontY + ($Size * 0.072)) $frontCell $frontCell ($Size * 0.016)
    Draw-RoundedRectangle $Graphics $screen ($frontX + ($Size * 0.072)) ($frontY + ($Size * 0.19)) $frontCell $frontCell ($Size * 0.016)
    Draw-RoundedRectangle $Graphics $active ($frontX + ($Size * 0.19)) ($frontY + ($Size * 0.19)) $frontCell $frontCell ($Size * 0.016)

    $purple.Dispose()
    $screen.Dispose()
    $inactive.Dispose()
    $active.Dispose()
    $white.Dispose()
    $shadow.Dispose()
}

$assets = @(
    @{ Name = 'Square44x44Logo.png'; Width = 44; Height = 44 },
    @{ Name = 'Square71x71Logo.png'; Width = 71; Height = 71 },
    @{ Name = 'Square150x150Logo.png'; Width = 150; Height = 150 },
    @{ Name = 'Square310x310Logo.png'; Width = 310; Height = 310 },
    @{ Name = 'StoreLogo.png'; Width = 50; Height = 50 },
    @{ Name = 'Square44x44Logo.targetsize-16_altform-unplated.png'; Width = 16; Height = 16 },
    @{ Name = 'Square44x44Logo.targetsize-20_altform-unplated.png'; Width = 20; Height = 20 },
    @{ Name = 'Square44x44Logo.targetsize-24_altform-unplated.png'; Width = 24; Height = 24 },
    @{ Name = 'Square44x44Logo.targetsize-32_altform-unplated.png'; Width = 32; Height = 32 },
    @{ Name = 'Square44x44Logo.targetsize-48_altform-unplated.png'; Width = 48; Height = 48 },
    @{ Name = 'Square44x44Logo.targetsize-256_altform-unplated.png'; Width = 256; Height = 256 },
    @{ Name = 'Wide310x150Logo.png'; Width = 310; Height = 150; Wide = $true },
    @{ Name = 'SplashScreen.png'; Width = 620; Height = 300; Splash = $true }
)

foreach ($asset in $assets) {
    $bitmap = New-BrandBitmap -Width $asset.Width -Height $asset.Height -Wide:([bool]$asset.Wide) -Splash:([bool]$asset.Splash)
    $path = Join-Path $output $asset.Name
    $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    Write-Host "Generated $path"
}

$iconSizes = @(16, 20, 24, 32, 48, 64, 128, 256)
$iconImages = foreach ($size in $iconSizes) {
    $iconBitmap = New-BrandBitmap -Width $size -Height $size
    $iconStream = [System.IO.MemoryStream]::new()
    $iconBitmap.Save($iconStream, [System.Drawing.Imaging.ImageFormat]::Png)
    $iconBitmap.Dispose()
    $bytes = $iconStream.ToArray()
    $iconStream.Dispose()
    [pscustomobject]@{ Size = $size; Bytes = $bytes }
}

$iconPath = Join-Path $output 'MonitorSpaces.ico'
$file = [System.IO.File]::Open($iconPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
$writer = [System.IO.BinaryWriter]::new($file)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$iconImages.Count)
$offset = 6 + (16 * $iconImages.Count)
foreach ($image in $iconImages) {
    $dimension = if ($image.Size -eq 256) { 0 } else { $image.Size }
    $writer.Write([byte]$dimension)
    $writer.Write([byte]$dimension)
    $writer.Write([byte]0)
    $writer.Write([byte]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([uint32]$image.Bytes.Length)
    $writer.Write([uint32]$offset)
    $offset += $image.Bytes.Length
}
foreach ($image in $iconImages) {
    $writer.Write($image.Bytes)
}
$writer.Dispose()
$file.Dispose()
Write-Host "Generated $iconPath"
