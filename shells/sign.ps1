<#
.SYNOPSIS
Signs a sideload package; both shells' package.ps1 dot-source it.

.DESCRIPTION
A sideload package's Publisher must be its signing certificate's subject: the
PFX's in WINDOWS_SIGNING_PFX_BASE64 (password WINDOWS_SIGNING_PFX_PASSWORD)
when set, else the committed manifest's, which a throwaway self-signed
certificate takes.
#>

# The certificate's Publisher, and, from the PFX, its thumbprint and .cer; without the PFX those
# two come from the throwaway certificate Invoke-Signing makes.
function Get-SigningCertificate([string] $Manifest) {
    if (-not $env:WINDOWS_SIGNING_PFX_BASE64) {
        return @{
            Pfx        = $null
            Publisher  = ([xml](Get-Content $Manifest -Raw)).Package.Identity.Publisher
            Thumbprint = $null
            Cer        = $null
        }
    }
    $pfx = [Convert]::FromBase64String($env:WINDOWS_SIGNING_PFX_BASE64)
    $loaded = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new(
        $pfx, [string]$env:WINDOWS_SIGNING_PFX_PASSWORD, 'EphemeralKeySet')
    $certificate = @{
        Pfx        = $pfx
        Publisher  = $loaded.Subject
        Thumbprint = $loaded.Thumbprint
        Cer        = $loaded.Export('Cert')
    }
    $loaded.Dispose()
    $certificate
}

# Runs $Steps with signtool's sign arguments, all but the file, while the certificate is in the
# user's store. signtool signs from the store, which holds the certificate and its key only while
# it signs unless the user keeps them there; given the PFX file instead, signtool would leave a
# copy of the key behind on every call.
function Invoke-Signing($Certificate, [string] $FriendlyName, [scriptblock] $Steps) {
    $added = $null
    try {
        if ($Certificate.Pfx) {
            Write-Host 'Signing with the PFX in WINDOWS_SIGNING_PFX_BASE64'
            if (-not (Test-Path "Cert:\CurrentUser\My\$($Certificate.Thumbprint)")) {
                $added = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new(
                    $Certificate.Pfx, [string]$env:WINDOWS_SIGNING_PFX_PASSWORD, 'PersistKeySet, UserKeySet')
                $store = [System.Security.Cryptography.X509Certificates.X509Store]::new('My', 'CurrentUser')
                $store.Open('ReadWrite')
                $store.Add($added)
                $store.Close()
            }
        }
        else {
            $added = New-SelfSignedCertificate -Type Custom -Subject $Certificate.Publisher `
                -KeyUsage DigitalSignature -FriendlyName $FriendlyName `
                -CertStoreLocation 'Cert:\CurrentUser\My' `
                -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
            Write-Host "Signing with a throwaway self-signed certificate, $($added.Thumbprint)"
            $Certificate.Thumbprint = $added.Thumbprint
            $Certificate.Cer = $added.Export('Cert')
        }
        # The RFC 3161 timestamp keeps the signatures valid after the certificate expires.
        $sign = @('sign', '/v', '/fd', 'SHA256', '/tr', 'http://timestamp.digicert.com', '/td', 'SHA256', '/sha1', $Certificate.Thumbprint)
        & $Steps $sign
    }
    finally {
        if ($added) { Remove-Item "Cert:\CurrentUser\My\$($added.Thumbprint)" -DeleteKey -Verbose }
    }
}
