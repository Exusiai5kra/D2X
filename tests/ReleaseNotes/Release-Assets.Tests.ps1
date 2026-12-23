# Offline fixtures only. Never call GitHub or delete real previews.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../../scripts/Release-Assets.ps1"
$cleanup = "$PSScriptRoot/../../scripts/Keep-LatestPreview.ps1"
function Expect-Rejection([scriptblock]$Test, [string]$Message) {
    try { & $Test } catch {
        if ($_.Exception.Message -notlike $Message) { throw }
        return
    }
    throw "Unexpected success: $Message"
}
$mock = @{ downloads=0 }
function gh {
    $global:LASTEXITCODE = 0
    $cmd = $args -join ' '
    if ($cmd -like 'api --paginate*') { return '[[' + $mock.publicJson + ',{"draft":false,"prerelease":true,"tag_name":"v1.2.1-preview.1"}]]' }
    if ($cmd -like 'api *per_page*') { return '[' + $mock.draftJson + ']' }
    if ($cmd -like 'api --method PATCH *') {
        if ($cmd -notlike "*make_latest=$($mock.latest) *") { throw 'Wrong Latest policy' }
        $mock.published = $true
        return
    }
    if ($cmd -like 'api */tags/*') { return $mock.publicJson }
    if ($cmd -like 'release download *') {
        $mock.downloads++
        Copy-Item -LiteralPath $args[4] -Destination $args[6]
        if ($mock.corrupt -and $args[4] -like '*.zip') { Add-Content $args[6] 'bad' }
        return
    }
    if ($cmd -eq 'release delete v1.2.1-preview.1 --yes') { $mock.deleted = $true; return }
    throw "Unexpected gh command: $cmd"
}
$temp = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
$oldTemp = $env:RUNNER_TEMP
$oldSummary = $env:GITHUB_STEP_SUMMARY
New-Item -ItemType Directory $temp | Out-Null
Push-Location $temp
try {
    $env:RUNNER_TEMP = $temp
    $env:GITHUB_STEP_SUMMARY = Join-Path $temp 'summary.txt'
    foreach ($version in '1.2.0','1.2.1-preview.2') {
        $tag = "v$version"
        $preview = $version.Contains('-preview.')
        $mock.latest = if ($preview) { 'false' } else { 'true' }
        $setup = "D2X-$version-Setup.exe"
        $portable = "D2X-$version-Portable.zip"
        $hashes = @{}
        $assets = foreach ($name in $portable,$setup) {
            Set-Content $name $name
            $hashes[$name] = (Get-FileHash $name).Hash
            @{ name=$name; size=(Get-Item $name).Length; digest="sha256:$($hashes[$name].ToLower())"; state='uploaded' }
        }
        $fixture = @{ id=123; tag_name=$tag; draft=$true; prerelease=$preview; assets=$assets }
        $mock.draftJson = $fixture | ConvertTo-Json -Depth 4 -Compress
        $fixture.draft = $false
        $mock.publicJson = $fixture | ConvertTo-Json -Depth 4 -Compress
        $mock.published = $false
        Publish-VerifiedDraft -Tag $tag -Hashes $hashes
        if (!$mock.published) { throw 'Not published' }
        foreach ($name in $hashes.Keys) {
            if (!(Select-String -LiteralPath $env:GITHUB_STEP_SUMMARY -SimpleMatch "$name SHA-256: $($hashes[$name])")) { throw 'Missing summary' }
        }
        $good = $mock.draftJson
        foreach ($bad in @(
            { $r.assets = @($r.assets[1]) },
            { $r.assets[0].name = $setup },
            { $r.assets[1].size = 0 },
            { $r.assets[0].size = 268435457 },
            { $r.assets[1].state = 'starter' },
            { $r.assets[0].digest = $r.assets[1].digest }
        )) {
            $r = $good | ConvertFrom-Json
            & $bad
            $mock.draftJson = $r | ConvertTo-Json -Depth 4 -Compress
            $mock.published = $false
            Expect-Rejection { Publish-VerifiedDraft -Tag $tag -Hashes $hashes } '*asset*'
            if ($mock.published) { throw 'Invalid draft was published' }
        }
        $mock.draftJson = $good
        $public = $mock.publicJson
        $mock.publicJson = $public.Replace($setup,'incorrect.exe')
        Expect-Rejection { Publish-VerifiedDraft -Tag $tag -Hashes $hashes } '*asset*'
        $mock.publicJson = $public
        Write-Output "PASS $tag draft/public validation, summaries and Latest policy"
    }
    $mock.deleted = $false
    $mock.corrupt = $true
    Expect-Rejection { & $cleanup -Tag $tag -Setup $setup -Portable $portable } 'Failed to verify download*'
    if ($mock.deleted) { throw 'Retired previews before validating downloads' }
    $mock.corrupt = $false
    $mock.downloads = 0
    & $cleanup -Tag $tag -Setup $setup -Portable $portable
    if (!$mock.deleted -or $mock.downloads -ne 2) { throw 'Expected two downloads then cleanup' }
    Write-Output 'PASS preview cleanup requires both verified downloads'
} finally {
    Pop-Location
    $env:RUNNER_TEMP = $oldTemp
    $env:GITHUB_STEP_SUMMARY = $oldSummary
    Remove-Item -LiteralPath $temp -Recurse -Force
}
