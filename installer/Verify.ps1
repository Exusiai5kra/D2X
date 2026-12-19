# Offline verification: no real install, driver changes, user profiles or controller I/O.
[CmdletBinding(DefaultParameterSetName='Installer')]
param(
    [Parameter(Mandatory,ParameterSetName='Installer')][string]$Setup,
    [Parameter(Mandatory,ParameterSetName='App')][string]$AppDir,
    [switch]$Full
)
$ErrorActionPreference = 'Stop'
$version = ([xml](Get-Content "$PSScriptRoot\..\winui\D2X.csproj" -Raw)).Project.PropertyGroup.Version
function Run([string]$Exe,[string]$Arguments,[int]$Seconds) {
    $p = Start-Process -FilePath $Exe -WorkingDirectory (Split-Path $Exe) -ArgumentList $Arguments -PassThru
    if (!$p.WaitForExit($Seconds * 1000)) { throw "Timeout: $Exe $Arguments (pid $($p.Id))" }
    if ($p.ExitCode -ne 0) { throw "Exit $($p.ExitCode): $Exe $Arguments" }
}
if ($Setup) {
    if ((Split-Path $Setup -Leaf) -cne "D2X-$version-Setup.exe") { throw "Wrong installer for $version" }
    $tmp = Join-Path $PSScriptRoot ("..\work\verify-" + [guid]::NewGuid().ToString('N'))
    $stage = [IO.Path]::GetFullPath((New-Item -ItemType Directory -Path $tmp -Force).FullName)
    $copy = (Copy-Item -LiteralPath $Setup -Destination $stage -PassThru).FullName
    Run $copy '/S /VERIFY' 180
    $AppDir = Join-Path $stage 'D2X-check'
    $link = (New-Object -ComObject WScript.Shell).CreateShortcut("$AppDir\D2X.lnk")
    if ($link.TargetPath -ne "$AppDir\D2X.exe") { throw 'Incorrect shortcut target' }
}
$AppDir = (Resolve-Path $AppDir).Path
$exe = Join-Path $AppDir 'D2X.exe'
$info = (Get-Item $exe).VersionInfo
if ($info.ProductName -cne 'D2X' -or $info.ProductVersion.Split('+')[0] -cne $version) { throw 'App identity mismatch' }
if (Test-Path "$AppDir\Data") { throw 'Verify a fresh isolated build only' }
New-Item -ItemType File -Path "$AppDir\portable.flag" -Force | Out-Null
function Test-App([string]$Name,[string]$Arguments,[string]$Report,[string]$Last) {
    $path = Join-Path $AppDir "$Report-results.txt"
    if (Test-Path $path) { throw "Unexpected stale report at $path" }
    try {
        Run $exe $Arguments 600
        $lines = Get-Content -LiteralPath $path -Encoding UTF8
        if (!$lines -or $lines[-1] -cne "PASS $Last" -or ($lines -match '^FAIL')) { throw "Incomplete $Name" }
        Write-Host "$Name passed: $(@($lines -match '^PASS ').Count)"
        if ($Name -ne $Report) { Rename-Item $path "$Name-results.txt" }
    } catch {
        Get-Content $path -Tail 10 -ErrorAction SilentlyContinue
        Get-Content "$AppDir\$Report-error.txt" -ErrorAction SilentlyContinue
        throw
    }
}
Test-App test '--test' test 'invalid map rejected'
Test-App startup '--smoke --startup-target --orb-motion' smoke 'quick add change 11'
if ($Full) {
    Test-App gallery '--gallery --gallery-check' gallery 'isolated gallery complete'
    Test-App orbit '--smoke --orbit-check --orb-motion' smoke 'orbit complete'
    Test-App ui '--smoke --orb-motion' smoke 'smoke complete'
}
Write-Host "Verified D2X $version in $AppDir"
