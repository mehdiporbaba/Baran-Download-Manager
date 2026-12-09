param(
    [Parameter(Mandatory=$true)][string]$Installer,
    [Parameter(Mandatory=$true)][ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')][string]$Version,
    [Parameter(Mandatory=$true)][ValidatePattern('^[a-fA-F0-9]{40}$')][string]$CertificateThumbprint
)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSHOME 'Modules\Microsoft.PowerShell.Security\Microsoft.PowerShell.Security.psd1') -ErrorAction Stop
Add-Type -AssemblyName System.Security
$certificate = Get-Item -LiteralPath "Cert:\CurrentUser\My\$CertificateThumbprint"
if (-not $certificate.HasPrivateKey -or $certificate.NotAfter -le (Get-Date)) { throw 'A current publisher certificate and its private key are required' }
if (-not ($certificate.EnhancedKeyUsageList | Where-Object { $_.ObjectId.Value -eq '1.3.6.1.5.5.7.3.3' })) { throw 'The certificate must permit code signing' }
$file = Get-Item -LiteralPath $Installer
if ($file.Name -cne "Baran-Download-Manager-Native-Setup-$Version-x64.exe" -or $file.Length -le 0 -or $file.Length -gt 512MB) { throw 'Unexpected installer name or size' }
$signature = Get-AuthenticodeSignature -LiteralPath $file.FullName
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne $certificate.Thumbprint) { throw 'Sign the installer with the same trusted publisher before signing its manifest' }
$metadata = [ordered]@{
    format = 'baran-update'
    schema = 1
    version = $Version
    fileName = $file.Name
    sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    size = $file.Length
}
$content = [Text.UTF8Encoding]::new($false).GetBytes(($metadata | ConvertTo-Json -Compress))
$cms = [Security.Cryptography.Pkcs.SignedCms]::new([Security.Cryptography.Pkcs.ContentInfo]::new($content), $false)
$signer = [Security.Cryptography.Pkcs.CmsSigner]::new($certificate)
$signer.DigestAlgorithm = [Security.Cryptography.Oid]::new('2.16.840.1.101.3.4.2.1')
$signer.IncludeOption = [Security.Cryptography.X509Certificates.X509IncludeOption]::EndCertOnly
$cms.ComputeSignature($signer, $true)
$cms.CheckSignature($false)
$output = Join-Path $file.DirectoryName "Baran-Update-Manifest-v$Version.p7s"
[IO.File]::WriteAllBytes($output, $cms.Encode())
Write-Output $output
