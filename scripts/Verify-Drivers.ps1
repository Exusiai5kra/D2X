[CmdletBinding()]
param([string]$Directory = (Join-Path $PSScriptRoot '..\work'))
$ErrorActionPreference = 'Stop'
# Match the independent, runtime checks in installer/SetupHost.cs.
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
