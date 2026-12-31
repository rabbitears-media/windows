<#
.SYNOPSIS
The packaging steps both shells' package.ps1 share; each dot-sources it.

.DESCRIPTION
The product's logo, the M.m.N.0 package version, the copy of dist/ into a
shell's web/ folder, and the build-time stamp of Package.appxmanifest.
#>

# The product's TV mark, a screen with antennas from its top center, in the brand's gold on the
# ground #1c1c1e, or on transparency when not Plated. Mark is its share of the shorter side.
function New-Logo([string] $Path, [int] $Width, [int] $Height, [double] $Mark = 0.6, [bool] $Plated = $true) {
    Add-Type -AssemblyName System.Drawing
    $ground = [System.Drawing.ColorTranslator]::FromHtml('#1c1c1e')
    $gold = [System.Drawing.ColorTranslator]::FromHtml('#f2b33d')
    $bitmap = [System.Drawing.Bitmap]::new($Width, $Height)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $pen = $null
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.Clear($(if ($Plated) { $ground } else { [System.Drawing.Color]::Transparent }))
        $size = [Math]::Min($Width, $Height) * $Mark
        $pen = [System.Drawing.Pen]::new($gold, [float][Math]::Max(1, $size * 0.07))
        $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
        $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
        $x = $Width / 2
        $top = ($Height - $size) / 2
        $screen = $top + $size * 0.38
        $g.DrawRectangle($pen, [float]($x - $size / 2), [float]$screen, [float]$size, [float]($size * 0.62))
        $g.DrawLine($pen, [float]$x, [float]$screen, [float]($x - $size * 0.28), [float]$top)
        $g.DrawLine($pen, [float]$x, [float]$screen, [float]($x + $size * 0.28), [float]$top)
        $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        if ($pen) { $pen.Dispose() }
        $g.Dispose()
        $bitmap.Dispose()
    }
}

# M.m.N.0: M.m from package.json, N the commit count.
function Get-PackageVersion([string] $Root) {
    $package = Get-Content (Join-Path $Root 'package.json') -Raw | ConvertFrom-Json
    $majorMinor = ($package.version -split '\.')[0..1] -join '.'
    $commits = (git -C $Root rev-list --count HEAD).Trim()
    "$majorMinor.$commits.0"
}

# The shell's web/ folder holds the page, which the package serves to its WebView2.
function Copy-Dist([string] $Dist, [string] $Web) {
    Remove-Item $Web -Recurse -Force -ErrorAction SilentlyContinue
    Copy-Item $Dist $Web -Recurse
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
