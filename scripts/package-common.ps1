<#
.SYNOPSIS
The packaging steps both apps' package.ps1 share; each dot-sources it.

.DESCRIPTION
The product's logo, the M.m.N.0 package version and the build-time stamp of
Package.appxmanifest.
#>

# The mark of ../server/docs/logo.svg, in its coordinates, centered on its tile or, when not Plated, on
# transparency. Mark is the mark's height as a share of the shorter side. Rounded gives the tile the
# logo's corners, for where Windows shows the image as it is.
function New-Logo(
    [string] $Path, [int] $Width, [int] $Height, [double] $Mark = 0.6, [bool] $Plated = $true, [switch] $Rounded
) {
    Add-Type -AssemblyName System.Drawing
    $bitmap = [System.Drawing.Bitmap]::new($Width, $Height)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $ground = [System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml('#1c1c1e'))
    $pen = [System.Drawing.Pen]::new([System.Drawing.ColorTranslator]::FromHtml('#f2b33d'), 2)
    $tile = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $body = [System.Drawing.Drawing2D.GraphicsPath]::new()
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)
        if ($Plated -and $Rounded) {
            Add-RoundedRectangle $tile 0 0 $Width $Height ([Math]::Min($Width, $Height) * 5 / 24)
            $g.FillPath($ground, $tile)
        }
        elseif ($Plated) { $g.Clear($ground.Color) }
        # With its stroke the mark is 20 units high, centered on 12,12.
        $unit = [float]([Math]::Min($Width, $Height) * $Mark / 20)
        $g.TranslateTransform($Width / 2, $Height / 2)
        $g.ScaleTransform($unit, $unit)
        $g.TranslateTransform(-12, -12)
        $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
        $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        $g.DrawLine($pen, 12, 13, 6, 3)
        $g.DrawLine($pen, 12, 13, 18, 3)
        Add-RoundedRectangle $body 4 13 16 8 2
        $g.DrawPath($pen, $body)
        $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $body, $tile, $pen, $ground, $g, $bitmap | ForEach-Object { $_.Dispose() }
    }
}

function Add-RoundedRectangle($To, [float] $X, [float] $Y, [float] $Width, [float] $Height, [float] $Radius) {
    $d = 2 * $Radius
    $To.AddArc($X, $Y, $d, $d, 180, 90)
    $To.AddArc($X + $Width - $d, $Y, $d, $d, 270, 90)
    $To.AddArc($X + $Width - $d, $Y + $Height - $d, $d, $d, 0, 90)
    $To.AddArc($X, $Y + $Height - $d, $d, $d, 90, 90)
    $To.CloseFigure()
}

# M.m.N.0: M.m from version.json, N the commit count.
function Get-PackageVersion([string] $Root) {
    $package = Get-Content (Join-Path $Root 'version.json') -Raw | ConvertFrom-Json
    $majorMinor = ($package.version -split '\.')[0..1] -join '.'
    $commits = (git -C $Root rev-list --count HEAD).Trim()
    "$majorMinor.$commits.0"
}

# Runs $Build with the manifest stamped with $Version and, given a $Certificate, its Publisher. The
# committed manifest keeps its placeholders: the stamped copy lives only while $Build runs.
function Use-StampedManifest([string] $Manifest, [string] $Version, $Certificate, [scriptblock] $Build) {
    $original = Get-Content $Manifest -Raw
    try {
        [xml]$xml = $original
        $xml.Package.Identity.Version = $Version
        if ($Certificate) { $xml.Package.Identity.Publisher = $Certificate.Publisher }
        $xml.Save($Manifest)
        & $Build
    }
    finally {
        Set-Content $Manifest $original -NoNewline
    }
}
