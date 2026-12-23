# Shared by tagged and nightly releases. Never assume GitHub's asset order.
function Assert-ReleaseAssets {
    param([object]$Release, [string]$Tag, [bool]$Draft, [hashtable]$Hashes)
    if ($Release.tag_name -cne $Tag -or $Release.draft -ne $Draft -or
        $Release.prerelease -ne $Tag.Contains('-preview.') -or $Release.assets.Count -ne 2) {
        throw "Unexpected release metadata or asset count for $Tag (draft=$Draft)"
    }
    foreach ($suffix in 'Setup.exe','Portable.zip') {
        $name = "D2X-$($Tag.Substring(1))-$suffix"
        $found = @($Release.assets | Where-Object { $_.name -ceq $name })
        $asset = $found[0]
        if ($found.Count -ne 1 -or $asset.state -cne 'uploaded' -or
            $asset.size -le 0 -or $asset.size -gt 268435456 -or
            $asset.digest -notmatch '^sha256:[0-9a-f]{64}$') {
            throw "Missing or incomplete asset: $name"
        }
        if ($Hashes -and ($asset.digest -ne "sha256:$($Hashes[$name])" -or
            $asset.size -ne (Get-Item -LiteralPath $name).Length)) {
            throw "Asset differs from local build: $name"
        }
    }
}

function Publish-VerifiedDraft {
    param([string]$Tag, [hashtable]$Hashes)
    if ($Hashes.Count -ne 2) { throw 'Both local asset digests are required' }
    $drafts = @(gh api 'repos/{owner}/{repo}/releases?per_page=100' | ConvertFrom-Json |
        Where-Object { $_.tag_name -ceq $Tag -and $_.draft })
    if ($LASTEXITCODE -or $drafts.Count -ne 1) { throw "Draft not found: $Tag" }
    $draft = $drafts[0]
    Assert-ReleaseAssets -Release $draft -Tag $Tag -Draft $true -Hashes $Hashes
    $latest = if ($draft.prerelease) { 'false' } else { 'true' }
    gh api --method PATCH "repos/{owner}/{repo}/releases/$($draft.id)" -F draft=false -f "make_latest=$latest" --silent
    if ($LASTEXITCODE) { throw 'Publication failed' }
    $published = gh api "repos/{owner}/{repo}/releases/tags/$Tag" | ConvertFrom-Json
    if ($LASTEXITCODE -or $published.id -ne $draft.id) { throw 'Published release ID mismatch' }
    Assert-ReleaseAssets -Release $published -Tag $Tag -Draft $false -Hashes $Hashes
    foreach ($name in $Hashes.Keys) {
        "- $name SHA-256: $($Hashes[$name])" >> $env:GITHUB_STEP_SUMMARY
    }
}
