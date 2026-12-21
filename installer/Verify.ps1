# Offline verification: no real install, driver changes, user profiles or controller I/O.
[CmdletBinding(DefaultParameterSetName='Installer')]
param(
    [Parameter(Mandatory,ParameterSetName='Installer')][string]$Setup,
    [Parameter(Mandatory,ParameterSetName='App')][string]$AppDir,
    [string]$Dotnet = 'dotnet',
    [string[]]$MsbuildArgs = @(),
    [switch]$Full,
    [switch]$KeepWorkDir
)
$ErrorActionPreference = 'Stop'
$version = ([xml](Get-Content "$PSScriptRoot\..\winui\D2X.csproj" -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText
function Run([string]$Exe,[string]$Arguments,[int]$Seconds) {
    $p = Start-Process -FilePath $Exe -WorkingDirectory (Split-Path $Exe) -ArgumentList $Arguments -PassThru
    if (!$p.WaitForExit($Seconds * 1000)) { throw "Timeout: $Exe $Arguments (pid $($p.Id))" }
    if ($p.ExitCode -ne 0) { throw "Exit $($p.ExitCode): $Exe $Arguments" }
}
$owned = [Collections.Generic.List[string]]::new()
try {
if ($Setup) {
    if ((Split-Path $Setup -Leaf) -cne "D2X-$version-Setup.exe") { throw "Wrong installer for $version" }
    $tmp = Join-Path $PSScriptRoot ("..\work\verify-" + [guid]::NewGuid().ToString('N'))
    $stage = [IO.Path]::GetFullPath((New-Item -ItemType Directory -Path $tmp -Force).FullName)
    $owned.Add($stage)
    $copy = (Copy-Item -LiteralPath $Setup -Destination $stage -PassThru).FullName
    Run $copy '/S /VERIFY' 180
    $AppDir = Join-Path $stage 'D2X-check'
    $link = (New-Object -ComObject WScript.Shell).CreateShortcut("$AppDir\D2X.lnk")
    if ($link.TargetPath -ne "$AppDir\D2X.exe") { throw 'Incorrect shortcut target' }
}
$AppDir = (Resolve-Path $AppDir).Path
$exe = Join-Path $AppDir 'D2X.exe'
$uiExe = Join-Path $AppDir 'D2X.UI.exe'
foreach ($bin in @($exe, $uiExe)) {
    $info = (Get-Item $bin).VersionInfo
    if ($info.ProductName -cne 'D2X' -or $info.ProductVersion.Split('+')[0] -cne $version) { throw "App identity mismatch: $bin ($($info.ProductName) / $($info.ProductVersion))" }
}
if (Test-Path "$AppDir\Data") { throw 'Verify a fresh isolated build only' }
foreach ($name in 'D2X.exe','D2X.dll','D2X.UI.exe','D2X.UI.dll','D2X.Core.dll','App.xbf','Dashboard.xbf','InputPreview.xbf','D2X.UI.pri','controller.ico','controller.png','HIDMaestro.Core.dll') {
    if (!(Test-Path -LiteralPath "$AppDir\$name" -PathType Leaf)) { throw "Missing $name" }
}
& "$PSScriptRoot\..\scripts\Verify-Drivers.ps1" -Filter "$AppDir\drivers\hidusbf.sys" -FilterOnly
function HasChecks([string]$Dll) {
    $metadata = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($Dll))
    return $metadata.Contains('<Smoke>') -or $metadata.Contains('<VerifyGallery>') -or $metadata.Contains('ProbeDisplay')
}
if ((HasChecks "$AppDir\D2X.dll") -or (HasChecks "$AppDir\D2X.UI.dll") -or (Get-ChildItem -LiteralPath $AppDir -File | Where-Object Name -Match '^(D2X.*Tests|testhost|Microsoft\.VisualStudio\.TestPlatform.*)\.dll$')) {
    throw 'Test code or test framework shipped in release'
}
# Never use a user's installation or overwrite the package being verified.
$payload = $AppDir
$tmp = Join-Path $PSScriptRoot ("..\work\checks-" + [guid]::NewGuid().ToString('N'))
$AppDir = (New-Item -ItemType Directory -Path $tmp).FullName
$owned.Add($AppDir)
Copy-Item "$payload\*" -Destination $AppDir -Recurse
New-Item -ItemType File -Path "$AppDir\portable.flag" | Out-Null
$exe = Join-Path $AppDir 'D2X.exe'
$uiExe = Join-Path $AppDir 'D2X.UI.exe'
# Verify both production entry points reject obsolete test switches (and UI rejects daemon-only child switches) before starting live services.
foreach ($switch in @('--test', '--smoke', '--gallery-check', '--authorized-task', '--register-admin-task', '--remove-admin-task')) {
    $p = Start-Process $exe -WorkingDirectory $AppDir -ArgumentList $switch -PassThru
    if (!$p.WaitForExit(30000) -or $p.ExitCode -ne 87) { throw "Release test-mode guard failed on $exe $switch (exit $($p.ExitCode))" }
}
foreach ($switch in @('--test', '--smoke', '--gallery-check', '--gamebar-monitor', '--filter-guard')) {
    $p = Start-Process $uiExe -WorkingDirectory $AppDir -ArgumentList $switch -PassThru
    if (!$p.WaitForExit(30000) -or $p.ExitCode -ne 87) { throw "Release test-mode guard failed on $uiExe $switch (exit $($p.ExitCode))" }
}
Write-Host "Release verified: $payload"
# Replace only the UI assembly. Use the release host, XBF, PRI, Core and dependencies.
$checks = (New-Item -ItemType Directory -Path "$AppDir-check-build").FullName
$owned.Add($checks)
& $Dotnet publish "$PSScriptRoot\..\winui\D2X.csproj" -c Checks --no-restore -o $checks -v:q @MsbuildArgs
if ($LASTEXITCODE -ne 0 -or !(HasChecks "$checks\D2X.UI.dll")) { throw 'Checks build failed' }
$xbf = @(Get-ChildItem -LiteralPath $AppDir -File -Filter '*.xbf' | ForEach-Object Name)
$checkXbf = @(Get-ChildItem -LiteralPath $checks -File -Filter '*.xbf' | ForEach-Object Name)
if (!$checkXbf.Count -or (Compare-Object $xbf $checkXbf)) { throw 'Checks build and release disagree on XBF files' }
foreach ($name in ($xbf + @('D2X.UI.pri','D2X.UI.exe','D2X.UI.deps.json','D2X.UI.runtimeconfig.json'))) {
    if ((Get-FileHash -LiteralPath "$checks\$name").Hash -ne (Get-FileHash -LiteralPath "$AppDir\$name").Hash) {
        throw "Checks build and release disagree on $name"
    }
}
Copy-Item "$checks\D2X.UI.dll" -Destination $AppDir -Force
function Test-App([string]$Name,[string]$Arguments,[string]$Report,[string]$Last,[string]$TargetExe=$uiExe) {
    $path = Join-Path $AppDir "$Report-results.txt"
    if (Test-Path $path) { throw "Unexpected stale report at $path" }
    try {
        Run $TargetExe $Arguments 600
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
} finally {
    if (!$KeepWorkDir) {
        foreach ($dir in $owned) {
            if (Test-Path -LiteralPath $dir) {
                Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction Continue
            }
        }
    }
}
