<#
.SYNOPSIS
Packages the web app in dist/ as the Xbox app, into build/xbox/. Windows only.

.DESCRIPTION
SideloadOnly: a signed, timestamped .msix with its .cer and the dependency
packages, which Device Portal installs together. It signs with the PFX in
WINDOWS_SIGNING_PFX_BASE64 (password WINDOWS_SIGNING_PFX_PASSWORD) when set, and
the package's Publisher becomes the certificate's subject; else with a
throwaway self-signed certificate for the manifest's Publisher.

StoreUpload: the unsigned .msixupload Partner Center takes; the Store signs it.

The manifest Version is M.m.N.0: M.m from package.json, N the commit count.
#>
param(
    [Parameter(Mandatory)]
    [ValidateSet('SideloadOnly', 'StoreUpload')]
    [string]$Mode
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-StrictMode -Version Latest

$shell = $PSScriptRoot
$repo = (Resolve-Path (Join-Path $shell '../..')).Path
$dist = Join-Path $repo 'dist'
$out = Join-Path $repo 'build\xbox'
$project = Join-Path $shell 'RabbitEars.Xbox.csproj'
$manifest = Join-Path $shell 'Package.appxmanifest'

if (-not (Test-Path (Join-Path $dist 'xbox.html'))) {
    throw "dist/xbox.html is missing: build the web app first (make build)"
}

# The page, served to the WebView2 from the package's web/ folder.
$web = Join-Path $shell 'web'
if (Test-Path $web) { Remove-Item $web -Recurse -Force }
Copy-Item $dist $web -Recurse

# The logo: goldenrod rabbit-ear antennas on a TV, on the app's dark ground.
Add-Type -AssemblyName System.Drawing
function New-Logo([string]$Path, [int]$Width, [int]$Height) {
    $bitmap = [System.Drawing.Bitmap]::new($Width, $Height)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::FromArgb(0x1c, 0x1c, 0x1e))
    $size = [Math]::Min($Width, $Height) * 0.6
    $pen = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(0xf2, 0xb3, 0x3d), [float][Math]::Max(1, $size * 0.07))
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $x = $Width / 2
    $top = ($Height - $size) / 2
    $screen = $top + $size * 0.38
    $g.DrawRectangle($pen, [float]($x - $size / 2), [float]$screen, [float]$size, [float]($size * 0.62))
    $g.DrawLine($pen, [float]$x, [float]$screen, [float]($x - $size * 0.28), [float]$top)
    $g.DrawLine($pen, [float]$x, [float]$screen, [float]($x + $size * 0.28), [float]$top)
    $pen.Dispose()
    $g.Dispose()
    $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
}
$assets = Join-Path $shell 'Assets'
New-Item $assets -ItemType Directory -Force | Out-Null
$logos = @{
    Square44x44Logo   = 44, 44
    Square150x150Logo = 150, 150
    Wide310x150Logo   = 310, 150
    StoreLogo         = 50, 50
    SplashScreen      = 620, 300
}
foreach ($name in $logos.Keys) {
    foreach ($scale in 100, 200) {
        $w, $h = $logos[$name] | ForEach-Object { $_ * $scale / 100 }
        New-Logo (Join-Path $assets "$name.scale-$scale.png") $w $h
    }
}

$semver = (Get-Content (Join-Path $repo 'package.json') -Raw | ConvertFrom-Json).version
$major, $minor = $semver.Split('.')[0..1]
$commits = (git -C $repo rev-list --count HEAD).Trim()
$version = "$major.$minor.$commits.0"
Write-Host "Version $version ($Mode)"

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
Write-Host '--- vswhere'
& $vswhere -all -products * -format text | Out-Host
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Workload.Universal Microsoft.Component.MSBuild -property installationPath
if (-not $vs) { throw 'No Visual Studio with the Universal Windows Platform workload' }
$vsVersion = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Workload.Universal -property catalog_productDisplayVersion
Write-Host "Visual Studio $vsVersion at $vs"
$msbuild = Join-Path $vs 'MSBuild\Current\Bin\MSBuild.exe'
Write-Host 'UWP SDKs:' ((Get-ChildItem (Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\Platforms\UAP') -Name) -join ', ')

$properties = @(
    '/p:Configuration=Release'
    '/p:Platform=x64'
    "/p:UapAppxPackageBuildMode=$Mode"
    '/p:AppxBundle=Never'
    "/p:AppxPackageDir=$out\"
    '/p:GenerateAppxPackageOnBuild=true'
    # signtool signs the sideload package below; the Store signs uploads itself.
    '/p:AppxPackageSigningEnabled=false'
)

# A sideload package's Publisher must be its signing certificate's subject: the PFX's, else the
# committed manifest's, which the throwaway certificate takes.
$publisher = $null
if ($Mode -eq 'SideloadOnly') {
    $properties += '/p:GenerateTestArtifacts=true'
    if ($env:WINDOWS_SIGNING_PFX_BASE64) {
        $pfxBytes = [Convert]::FromBase64String($env:WINDOWS_SIGNING_PFX_BASE64)
        $loaded = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new(
            $pfxBytes, [string]$env:WINDOWS_SIGNING_PFX_PASSWORD, 'EphemeralKeySet')
        $publisher = $loaded.Subject
        $thumbprint = $loaded.Thumbprint
        $cer = $loaded.Export('Cert')
        $loaded.Dispose()
    } else {
        $publisher = ([xml](Get-Content $manifest -Raw)).Package.Identity.Publisher
    }
    Write-Host "Publisher $publisher"
}

# Stamped for this build only, so the committed manifest stays as written.
$original = Get-Content $manifest -Raw
try {
    [xml]$xml = $original
    $xml.Package.Identity.Version = $version
    if ($publisher) { $xml.Package.Identity.Publisher = $publisher }
    $xml.Save($manifest)
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    & $msbuild $project /restore /nologo /verbosity:minimal @properties
} finally {
    Set-Content $manifest $original -NoNewline
}

Write-Host "--- $out"
Get-ChildItem $out -Recurse -File | ForEach-Object {
    '{0,12:N0}  {1}' -f $_.Length, $_.FullName.Substring($out.Length + 1)
} | Out-Host

if ($Mode -eq 'SideloadOnly') {
    $package = Get-ChildItem $out -Recurse -Filter 'RabbitEars.Xbox_*.msix' | Select-Object -First 1
    if (-not $package) { throw "No package in $out" }
    $dependencies = Get-ChildItem $out -Recurse -Include *.appx, *.msix | Where-Object FullName -ne $package.FullName
    if (-not $dependencies) { throw "No dependency packages beside $($package.Name)" }

    $signTool = Get-ChildItem (Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin\10.*\x64\signtool.exe') |
        Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1 -ExpandProperty FullName
    if (-not $signTool) { throw 'signtool.exe is missing: install the Windows SDK' }
    # signtool signs from the user's store, which holds the certificate and its key only while it
    # signs unless the user keeps them there; given the PFX file instead, signtool would leave a
    # copy of the key behind on every call.
    $added = $null
    try {
        if ($env:WINDOWS_SIGNING_PFX_BASE64) {
            Write-Host 'Signing with the PFX in WINDOWS_SIGNING_PFX_BASE64'
            if (-not (Test-Path "Cert:\CurrentUser\My\$thumbprint")) {
                $added = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new(
                    $pfxBytes, [string]$env:WINDOWS_SIGNING_PFX_PASSWORD, 'PersistKeySet, UserKeySet')
                $store = [System.Security.Cryptography.X509Certificates.X509Store]::new('My', 'CurrentUser')
                $store.Open('ReadWrite')
                $store.Add($added)
                $store.Close()
            }
        } else {
            $added = New-SelfSignedCertificate -Type Custom -Subject $publisher -KeyUsage DigitalSignature `
                -FriendlyName 'Rabbit Ears Xbox sideload' -CertStoreLocation Cert:\CurrentUser\My `
                -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
            Write-Host "Signing with a throwaway self-signed certificate, $($added.Thumbprint)"
            $thumbprint = $added.Thumbprint
            $cer = $added.Export('Cert')
        }
        # The RFC 3161 timestamp keeps the signature valid after the certificate expires.
        & $signTool sign /v /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 /sha1 $thumbprint $package.FullName
    } finally {
        if ($added) { Remove-Item "Cert:\CurrentUser\My\$($added.Thumbprint)" -DeleteKey -Verbose }
    }
    # Device Portal installs the package with this, to trust its signature.
    $path = Join-Path $package.Directory "$($package.BaseName).cer"
    [System.IO.File]::WriteAllBytes($path, $cer)
    Write-Host "Wrote $path"
} elseif (-not (Get-ChildItem $out -Recurse -Filter *.msixupload)) {
    throw "No .msixupload in $out"
}
