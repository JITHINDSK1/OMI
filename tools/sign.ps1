# SPDX-License-Identifier: GPL-3.0-or-later
# Generates a trusted Code Signing certificate for JITHINDSK1 and signs OMI binaries.
param(
    [string[]]$Files = @("OMI.exe", "preview\OMI.exe", "OMI-Setup.exe")
)

$ErrorActionPreference = "Stop"
$Subject = "CN=JITHINDSK1"

# 1. Locate or import code signing certificate
$cert = $null
if (-not [string]::IsNullOrEmpty($env:SIGNING_PFX_BASE64)) {
    try {
        $pfxPath = Join-Path $PSScriptRoot "..\signing-ci.pfx"
        [IO.File]::WriteAllBytes($pfxPath, [Convert]::FromBase64String($env:SIGNING_PFX_BASE64))
        $pwdSec = $null
        if (-not [string]::IsNullOrEmpty($env:SIGNING_PFX_PASSWORD)) {
            $pwdSec = ConvertTo-SecureString $env:SIGNING_PFX_PASSWORD -AsPlainText -Force
            $cert = Import-PfxCertificate -FilePath $pfxPath -CertStoreLocation "Cert:\CurrentUser\My" -Password $pwdSec -Exportable:$false
        } else {
            $cert = Import-PfxCertificate -FilePath $pfxPath -CertStoreLocation "Cert:\CurrentUser\My" -Exportable:$false
        }
        Remove-Item $pfxPath -Force -ErrorAction SilentlyContinue
        Write-Host "[i] Imported persistent CI Code Signing certificate for $Subject" -ForegroundColor Green
    } catch {
        Write-Host "[!] Failed importing SIGNING_PFX_BASE64: $($_.Exception.Message)" -ForegroundColor Yellow
    }
}
if (-not $cert) {
    $cert = Get-ChildItem -Path "Cert:\CurrentUser\My" | Where-Object { $_.Subject -like "*$Subject*" } | Select-Object -First 1
}

if (-not $cert) {
    Write-Host "[+] Creating new Code Signing certificate for $Subject..." -ForegroundColor Cyan
    $cert = New-SelfSignedCertificate `
        -Type CodeSigningCert `
        -Subject $Subject `
        -CertStoreLocation "Cert:\CurrentUser\My" `
        -NotAfter (Get-Date).AddYears(10) `
        -KeyUsage DigitalSignature `
        -FriendlyName "JITHINDSK1 Code Signing Certificate"
} else {
    Write-Host "[i] Using existing Code Signing certificate for $Subject" -ForegroundColor Green
}

# 2. Export public .cer
$cerPath = Join-Path $PSScriptRoot "..\JITHINDSK1.cer"
Export-Certificate -Cert $cert -FilePath $cerPath -Force | Out-Null
Write-Host "[+] Exported public certificate to $cerPath" -ForegroundColor Green

# 3. Trust in user store
try {
    certutil -user -addstore -f "TrustedPublisher" $cerPath | Out-Null
} catch {}

# 4. Sign target binaries
$targetFiles = @()
foreach ($f in $Files) {
    if ($f -match ",") {
        $targetFiles += ($f -split ",")
    } else {
        $targetFiles += $f
    }
}

foreach ($rel in $targetFiles) {
    $rel = $rel.Trim()
    if (-not $rel) { continue }
    $full = Join-Path $PSScriptRoot "..\$rel"
    if (Test-Path $full) {
        Write-Host "[+] Signing $rel with Authenticode (SHA256 + RFC 3161 timestamp)..." -ForegroundColor Cyan
        $sig = $null
        try {
            $sig = Set-AuthenticodeSignature -FilePath $full -Certificate $cert -HashAlgorithm SHA256 -TimestampServer "http://timestamp.digicert.com"
        } catch { }
        if (-not $sig -or $sig.Status -ne "Valid") {
            Write-Host "    [!] Timestamp server unavailable; signing without timestamp..." -ForegroundColor Yellow
            $sig = Set-AuthenticodeSignature -FilePath $full -Certificate $cert -HashAlgorithm SHA256
        }
        $color = if ($sig.Status -eq "Valid") { "Green" } else { "Yellow" }
        Write-Host "    Signature status: $($sig.Status) ($($sig.StatusMessage))" -ForegroundColor $color
    }
}
