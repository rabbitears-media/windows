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
. (Join-Path $PSScriptRoot '../sign.ps1')
. (Join-Path $PSScriptRoot '../package-common.ps1')

$shell = $PSScriptRoot
$repo = (Resolve-Path (Join-Path $shell '../..')).Path
$dist = Join-Path $repo 'dist'
$out = Join-Path $repo 'build\xbox'
$project = Join-Path $shell 'RabbitEars.Xbox.csproj'
$manifest = Join-Path $shell 'Package.appxmanifest'

if (-not (Test-Path (Join-Path $dist 'xbox.html'))) {
    throw "dist/xbox.html is missing: build the web app first (make build)"
}

Copy-Dist $dist (Join-Path $shell 'web')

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

$version = Get-PackageVersion $repo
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

$certificate = $null
if ($Mode -eq 'SideloadOnly') {
    $properties += '/p:GenerateTestArtifacts=true'
    $certificate = Get-SigningCertificate $manifest
    Write-Host "Publisher $($certificate.Publisher)"
}

Use-StampedManifest $manifest $version $certificate {
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    & $msbuild $project /restore /nologo /verbosity:minimal @properties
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
    Invoke-Signing $certificate 'Rabbit Ears Xbox sideload' {
        param($sign)
        & $signTool @sign $package.FullName
    }
    # Device Portal installs the package with this, to trust its signature.
    $path = Join-Path $package.Directory "$($package.BaseName).cer"
    [System.IO.File]::WriteAllBytes($path, $certificate.Cer)
    Write-Host "Wrote $path"
} elseif (-not (Get-ChildItem $out -Recurse -Filter *.msixupload)) {
    throw "No .msixupload in $out"
}
