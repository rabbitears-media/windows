#Requires -Version 7
<#
.SYNOPSIS
Packages the web app in dist/ in the desktop shell, into build/desktop/.

.DESCRIPTION
Builds one MSIX per architecture (x64, arm64) and bundles them, at version
M.m.N.0: M.m from package.json, N the commit count.

SideloadOnly signs the bundle with the PFX in WINDOWS_SIGNING_PFX_BASE64 and
WINDOWS_SIGNING_PFX_PASSWORD when set, else with a throwaway self-signed
certificate, exported beside the bundle as a .cer; the package's Publisher
becomes the certificate's subject. Dependencies/ holds the Windows App Runtime
framework packages a sideloading machine may lack.

StoreUpload writes an unsigned bundle and its .msixupload for Partner Center,
whose product identity must first replace the placeholders in
Package.appxmanifest.
#>
[CmdletBinding()]
param(
    [ValidateSet('SideloadOnly', 'StoreUpload')]
    [string] $Mode = 'SideloadOnly'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-StrictMode -Version Latest

$Root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$Shell = $PSScriptRoot
$Dist = Join-Path $Root 'dist'
$Out = Join-Path $Root 'build/desktop'
$Stage = Join-Path $Shell 'obj/package'
$Manifest = Join-Path $Shell 'Package.appxmanifest'
$Name = 'RabbitEars'
$Architectures = @(
    @{ Arch = 'x64'; Platform = 'x64' },
    @{ Arch = 'arm64'; Platform = 'ARM64' }
)

function Find-SdkTool([string] $Tool) {
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/bin'
    $found = Get-ChildItem $kits -Directory -Filter '10.*' -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Name } -Descending |
        ForEach-Object { Join-Path $_.FullName "x64/$Tool" } |
        Where-Object { Test-Path $_ } |
        Select-Object -First 1
    if (-not $found) { throw "$Tool is missing: install the Windows SDK." }
    $found
}

# The mark on the brand ground: a pair of rabbit-ears antenna rods on their dome.
function New-Logo([string] $Path, [int] $Width, [int] $Height, [double] $Mark, [bool] $Plated) {
    $ground = [System.Drawing.ColorTranslator]::FromHtml('#1c1c1e')
    $gold = [System.Drawing.ColorTranslator]::FromHtml('#f2b33d')
    $bitmap = [System.Drawing.Bitmap]::new($Width, $Height)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.Clear($(if ($Plated) { $ground } else { [System.Drawing.Color]::Transparent }))
        $s = [Math]::Min($Width, $Height) * $Mark
        $cx = $Width / 2
        $cy = $Height / 2
        $bottom = $cy + 0.40 * $s
        $r = 0.24 * $s
        $tipX = 0.30 * $s
        $tipY = $cy - 0.34 * $s
        $tip = 0.075 * $s
        $brush = [System.Drawing.SolidBrush]::new($gold)
        $pen = [System.Drawing.Pen]::new($gold, [float](0.08 * $s))
        $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
        $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        foreach ($side in -1, 1) {
            $x = $cx + $side * $tipX
            $g.DrawLine($pen, [float]$cx, [float]($bottom - 0.5 * $r), [float]$x, [float]$tipY)
            $g.FillEllipse($brush, [float]($x - $tip), [float]($tipY - $tip), [float](2 * $tip), [float](2 * $tip))
        }
        $g.FillPie($brush, [float]($cx - $r), [float]($bottom - $r), [float](2 * $r), [float](2 * $r), [float]180, [float]180)
        $pen.Dispose()
        $brush.Dispose()
        $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $g.Dispose()
        $bitmap.Dispose()
    }
}

function New-Assets([string] $Folder) {
    Add-Type -AssemblyName System.Drawing
    Remove-Item $Folder -Recurse -Force -ErrorAction SilentlyContinue
    New-Item $Folder -ItemType Directory | Out-Null
    foreach ($scale in 100, 200) {
        $k = $scale / 100
        New-Logo "$Folder/Square150x150Logo.scale-$scale.png" (150 * $k) (150 * $k) 0.6 $true
        New-Logo "$Folder/Wide310x150Logo.scale-$scale.png" (310 * $k) (150 * $k) 0.6 $true
        New-Logo "$Folder/Square44x44Logo.scale-$scale.png" (44 * $k) (44 * $k) 0.75 $true
        New-Logo "$Folder/StoreLogo.scale-$scale.png" (50 * $k) (50 * $k) 0.75 $true
        New-Logo "$Folder/SplashScreen.scale-$scale.png" (620 * $k) (300 * $k) 0.6 $false
    }
    foreach ($size in 16, 24, 32, 48, 256) {
        New-Logo "$Folder/Square44x44Logo.targetsize-$size.png" $size $size 0.75 $true
        New-Logo "$Folder/Square44x44Logo.targetsize-${size}_altform-unplated.png" $size $size 0.9 $false
    }
    New-Logo "$Folder/TitleBarIcon.png" 48 48 0.95 $false
}

if (-not (Test-Path (Join-Path $Dist 'desktop.html'))) {
    throw "dist/desktop.html is missing: run 'make build' first."
}

$package = Get-Content (Join-Path $Root 'package.json') -Raw | ConvertFrom-Json
$majorMinor = ($package.version -split '\.')[0..1] -join '.'
$commits = (git -C $Root rev-list --count HEAD).Trim()
$Version = "$majorMinor.$commits.0"

$makeAppx = Find-SdkTool 'makeappx.exe'
$signTool = Find-SdkTool 'signtool.exe'
Write-Host "Packaging $Name $Version ($Mode)"
Write-Host "PowerShell $($PSVersionTable.PSVersion)"
Write-Host "MakeAppx $makeAppx"
Write-Host "SignTool $signTool"

# The certificate comes first: in a sideload package, Publisher must be its subject.
$certificate = $null
if ($Mode -eq 'SideloadOnly') {
    if ($env:WINDOWS_SIGNING_PFX_BASE64) {
        $pfx = Join-Path ([IO.Path]::GetTempPath()) "$Name-signing.pfx"
        [IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String($env:WINDOWS_SIGNING_PFX_BASE64))
        $loaded = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new(
            $pfx, $env:WINDOWS_SIGNING_PFX_PASSWORD)
        $certificate = @{ Subject = $loaded.Subject; Sign = @('/f', $pfx, '/p', $env:WINDOWS_SIGNING_PFX_PASSWORD) }
        $loaded.Dispose()
        Write-Host "Signing with the PFX for $($certificate.Subject)"
    }
    else {
        $created = New-SelfSignedCertificate -Type Custom -Subject 'CN=replace-me' `
            -KeyUsage DigitalSignature -FriendlyName "$Name sideload (throwaway)" `
            -CertStoreLocation 'Cert:\CurrentUser\My' `
            -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
        $certificate = @{ Subject = 'CN=replace-me'; Thumbprint = $created.Thumbprint; Sign = @('/sha1', $created.Thumbprint) }
        Write-Host "Signing with a throwaway self-signed certificate, $($created.Thumbprint)"
    }
}

Remove-Item $Out, $Stage -Recurse -Force -ErrorAction SilentlyContinue
New-Item $Out, $Stage -ItemType Directory | Out-Null

$web = Join-Path $Shell 'web'
Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue
Copy-Item $Dist $web -Recurse
New-Assets (Join-Path $Shell 'Assets')

# The committed manifest keeps its placeholders; the stamped copy lives only for the build.
$original = Get-Content $Manifest -Raw
try {
    [xml]$xml = $original
    $xml.Package.Identity.Version = $Version
    if ($certificate) { $xml.Package.Identity.Publisher = $certificate.Subject }
    $xml.Save($Manifest)

    Push-Location $Shell
    try {
        # global.json, here, picks the SDK.
        Write-Host ".NET SDK $(dotnet --version)"
        $bundleDir = Join-Path $Stage 'bundle'
        New-Item $bundleDir -ItemType Directory | Out-Null
        foreach ($target in $Architectures) {
            $packageDir = Join-Path $Stage $target.Arch
            dotnet build "$Name.csproj" --nologo -c Release -r "win-$($target.Arch)" `
                "-p:Platform=$($target.Platform)" `
                -p:GenerateAppxPackageOnBuild=true `
                -p:UapAppxPackageBuildMode=SideloadOnly `
                -p:AppxBundle=Never `
                -p:AppxPackageSigningEnabled=false `
                -p:AppxSymbolPackageEnabled=false `
                "-p:AppxPackageDir=$($packageDir -replace '\\', '/')/"
            $msix = @(Get-ChildItem $packageDir -Recurse -Filter "${Name}_${Version}_$($target.Arch).msix")
            if ($msix.Count -ne 1) { throw "Expected one $($target.Arch) package in $packageDir, found $($msix.Count)." }
            Copy-Item $msix[0].FullName $bundleDir
        }

        Get-ChildItem bin -Recurse -Filter AppxManifest.xml | Select-Object -First 1 | ForEach-Object {
            Write-Host "Dependencies declared in $($_.FullName):"
            Select-String -Path $_.FullName -Pattern 'PackageDependency|TargetDeviceFamily' | ForEach-Object { Write-Host "  $($_.Line.Trim())" }
        }
    }
    finally {
        Pop-Location
    }
}
finally {
    Set-Content $Manifest $original -NoNewline
}

$bundle = Join-Path $Out "${Name}_$Version.msixbundle"
if ($certificate) {
    Get-ChildItem $bundleDir -Filter *.msix | ForEach-Object {
        & $signTool sign /fd SHA256 @($certificate.Sign) $_.FullName
    }
}
& $makeAppx bundle /o /bv $Version /d $bundleDir /p $bundle

if ($Mode -eq 'SideloadOnly') {
    & $signTool sign /fd SHA256 @($certificate.Sign) $bundle
    if ($certificate.Contains('Thumbprint')) {
        $cer = Get-Item "Cert:\CurrentUser\My\$($certificate.Thumbprint)"
        [IO.File]::WriteAllBytes((Join-Path $Out "$Name.cer"), $cer.Export('Cert'))
    }

    # Framework-dependent: a machine without this Windows App Runtime installs it first.
    [xml]$project = Get-Content (Join-Path $Shell "$Name.csproj") -Raw
    $sdkVersion = $project.SelectSingleNode("//PackageReference[@Include='Microsoft.WindowsAppSDK.Runtime']").GetAttribute('Version')
    $packages = ((dotnet nuget locals global-packages --list) -replace '^global-packages:\s*', '').Trim()
    foreach ($target in $Architectures) {
        $runtime = Join-Path $packages "microsoft.windowsappsdk.runtime/$sdkVersion/tools/MSIX/win10-$($target.Arch)"
        $destination = Join-Path $Out "Dependencies/$($target.Arch)"
        New-Item $destination -ItemType Directory | Out-Null
        Copy-Item (Join-Path $runtime 'Microsoft.WindowsAppRuntime.2.msix') $destination
    }
}
else {
    $upload = Join-Path $Out "${Name}_$Version.msixupload"
    Compress-Archive -Path $bundle -DestinationPath "$upload.zip"
    Move-Item "$upload.zip" $upload
}

Write-Host "Produced in $Out"
Get-ChildItem $Out -Recurse -File | ForEach-Object {
    Write-Host ("  {0,12:N0}  {1}" -f $_.Length, [IO.Path]::GetRelativePath($Out, $_.FullName))
}
