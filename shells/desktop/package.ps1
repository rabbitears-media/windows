#Requires -Version 7
<#
.SYNOPSIS
Packages the web app in dist/ in the desktop shell, into build/desktop/.

.DESCRIPTION
Builds one MSIX per architecture (x64, arm64) and bundles them, at version
M.m.N.0: M.m from package.json, N the commit count.

SideloadOnly signs the bundle, with a timestamp, with the PFX in
WINDOWS_SIGNING_PFX_BASE64 and WINDOWS_SIGNING_PFX_PASSWORD when set, and the
package's Publisher becomes the certificate's subject; else with a throwaway
self-signed certificate for the manifest's Publisher. Either certificate is
exported beside the bundle as RabbitEars.cer. Dependencies/ holds the Windows
App Runtime framework packages a sideloading machine may lack.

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
. (Join-Path $PSScriptRoot '../sign.ps1')
. (Join-Path $PSScriptRoot '../package-common.ps1')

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

function New-Assets([string] $Folder) {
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

$Version = Get-PackageVersion $Root

$makeAppx = Find-SdkTool 'makeappx.exe'
$signTool = Find-SdkTool 'signtool.exe'
Write-Host "Packaging $Name $Version ($Mode)"
Write-Host "PowerShell $($PSVersionTable.PSVersion)"
Write-Host "MakeAppx $makeAppx"
Write-Host "SignTool $signTool"

$certificate = $null
if ($Mode -eq 'SideloadOnly') {
    $certificate = Get-SigningCertificate $Manifest
    Write-Host "Publisher $($certificate.Publisher)"
}

Remove-Item $Out, $Stage -Recurse -Force -ErrorAction SilentlyContinue
New-Item $Out, $Stage -ItemType Directory | Out-Null

Copy-Dist $Dist (Join-Path $Shell 'web')
New-Assets (Join-Path $Shell 'Assets')

$bundleDir = Join-Path $Stage 'bundle'
New-Item $bundleDir -ItemType Directory | Out-Null
Use-StampedManifest $Manifest $Version $certificate {
    Push-Location $Shell
    try {
        # global.json, here, picks the SDK.
        Write-Host ".NET SDK $(dotnet --version)"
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

$bundle = Join-Path $Out "${Name}_$Version.msixbundle"
if ($Mode -eq 'SideloadOnly') {
    Invoke-Signing $certificate "$Name sideload (throwaway)" {
        param($sign)
        Get-ChildItem $bundleDir -Filter *.msix | ForEach-Object { & $signTool @sign $_.FullName }
        & $makeAppx bundle /o /bv $Version /d $bundleDir /p $bundle
        & $signTool @sign $bundle
    }
    [IO.File]::WriteAllBytes((Join-Path $Out "$Name.cer"), $certificate.Cer)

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
    & $makeAppx bundle /o /bv $Version /d $bundleDir /p $bundle
    $upload = Join-Path $Out "${Name}_$Version.msixupload"
    Compress-Archive -Path $bundle -DestinationPath "$upload.zip"
    Move-Item "$upload.zip" $upload
}

Write-Host "Produced in $Out"
Get-ChildItem $Out -Recurse -File | ForEach-Object {
    Write-Host ("  {0,12:N0}  {1}" -f $_.Length, [IO.Path]::GetRelativePath($Out, $_.FullName))
}
