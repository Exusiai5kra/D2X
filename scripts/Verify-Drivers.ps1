[CmdletBinding()]
param(
    [string]$Directory = (Join-Path $PSScriptRoot '..\work'),
    [string]$Filter = (Join-Path $PSScriptRoot '..\assets\drivers\hidusbf.sys'),
    [switch]$FilterOnly
)
$ErrorActionPreference = 'Stop'
# Pin the exact signed x64 NoPatch image, not any similarly named file in the archive.
if ((Get-Item -LiteralPath $Filter).Length -ne 40672 -or
    (Get-FileHash -LiteralPath $Filter -Algorithm SHA256).Hash -ne '2F82CDEB36BDAA42EA1933A9B11F3B8E1BDB28E6D3E3DA7E65B4631B3375412D') {
    throw 'hidusbf.sys: unexpected SHA-256 or size'
}
$signature = Get-AuthenticodeSignature -FilePath $Filter
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notlike 'CN=Microsoft Windows Hardware Compatibility Publisher,*') {
    throw 'hidusbf.sys: invalid Microsoft signature'
}
Write-Host 'Verified SHA-256 and Microsoft signature: hidusbf.sys'
if ($FilterOnly) { return }
# Match the runtime checks in installer/SetupHost.cs and src/D2X.Core/OobeState.cs.
$expected = @{
    'ViGEmBus_1.22.0_x64_x86_arm64.exe' = '89220A7865076B342892F98865F3499FB7C4CFD673159E89D352C360FD014C6A'
    'HidHide_1.5.230_x64.exe' = 'F4BBBCB82E6258641B887C74BC81C4C5F66E4AA811808DFC304347687B7605F6'
}
foreach ($file in $expected.Keys) {
    $path = Join-Path $Directory $file
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $expected[$file]) {
        throw "Driver SHA-256 mismatch: $file"
    }
    if ((Get-AuthenticodeSignature -LiteralPath $path).Status -ne 'Valid') {
        throw "Invalid driver signature: $file"
    }
    Write-Host "Verified SHA-256 and signature: $file"
}
