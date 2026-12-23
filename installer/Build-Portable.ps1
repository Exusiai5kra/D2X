# Snapshot the common Release payload before NSIS and offline driver installers are added.
param(
    [Parameter(Mandatory)][string]$Payload,
    [Parameter(Mandatory)][string]$Version
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = "D2X-$Version-Portable"
$stage = Split-Path $Payload -Parent
$zip = Join-Path $stage "$root.zip"
$files = @(Get-ChildItem -LiteralPath $Payload -Recurse -File -Force)
foreach ($file in $files) {
    if ($file.Name -in 'portable.flag','Uninstall.exe','NSIS-COPYING.txt','ViGEmBus.exe','HidHide.exe','SetupHost.exe' -or
        $file.Name -match '(testhost|xunit|nunit|\.tests?|TestPlatform|\.checks|coverlet).*\.dll$') {
        throw "Unexpected portable file: $($file.Name)"
    }
}
# Use forward slashes even when building with Windows PowerShell 5.1.
$archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
try {
    foreach ($file in $files) {
        $relative = $file.FullName.Substring($Payload.Length + 1).Replace('\','/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $archive, $file.FullName, "$root/$relative", [IO.Compression.CompressionLevel]::Optimal)
    }
    [void]$archive.CreateEntry("$root/portable.flag")
} finally { $archive.Dispose() }

# Run guards on the extracted ZIP, never on the installer payload or a Checks build.
$verify = Join-Path $stage 'portable-check'
[IO.Compression.ZipFile]::ExtractToDirectory($zip, $verify)
$dir = Join-Path $verify $root
if (@(Get-ChildItem -LiteralPath $verify -Force).Count -ne 1 -or
    @(Get-ChildItem -LiteralPath $dir -Recurse -File -Force).Count -ne ($files.Count + 1) -or
    (Test-Path -LiteralPath "$dir\Data") -or (Get-Item -LiteralPath "$dir\portable.flag").Length -ne 0) {
    throw 'Invalid portable directory layout'
}
foreach ($file in $files) {
    $copy = Join-Path $dir $file.FullName.Substring($Payload.Length + 1)
    if ((Get-FileHash -LiteralPath $copy).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
        throw "Portable payload mismatch: $copy"
    }
}
& "$PSScriptRoot\..\scripts\Verify-Drivers.ps1" -Filter "$dir\drivers\hidusbf.sys" -FilterOnly
foreach ($dll in 'D2X.dll','D2X.UI.dll') {
    if ([Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes("$dir\$dll")) -match '<Smoke>|<VerifyGallery>|ProbeDisplay') {
        throw "Test code found in $dll"
    }
}
foreach ($exe in 'D2X.exe','D2X.UI.exe') {
    if ((Get-Item -LiteralPath "$dir\$exe").VersionInfo.ProductVersion.Split('+')[0] -cne $Version) {
        throw "Incorrect portable version: $exe"
    }
    $p = Start-Process "$dir\$exe" -WorkingDirectory $dir -ArgumentList '--smoke' -PassThru
    if (!$p.WaitForExit(30000) -or $p.ExitCode -ne 87) { throw "Portable guard failed: $exe ($($p.ExitCode))" }
    Write-Host "Portable $exe --smoke exit 87"
}
Write-Host "Verified portable archive: $($files.Count) payload files plus portable.flag"
