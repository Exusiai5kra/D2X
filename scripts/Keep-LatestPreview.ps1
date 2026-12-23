# Both release workflows keep versioned tags for existing update clients.
param(
    [Parameter(Mandatory)][string]$Tag,
    [Parameter(Mandatory)][string]$Setup,
    [Parameter(Mandatory)][string]$Portable
)
$ErrorActionPreference = 'Stop'

. "$PSScriptRoot/Release-Assets.ps1"

function Get-PreviewVersion([string]$Name) {
    if ($Name -cmatch '^v(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)-preview\.([1-9]\d*)$') {
        $version = [version]"$($Matches[1]).$($Matches[2]).$($Matches[3]).$($Matches[4])"
        if ($version.Major -le 65535 -and $version.Minor -le 65535 -and
            $version.Build -le 65535 -and $version.Revision -le 65534) {
            return $version
        }
    }
}

if (!(Get-PreviewVersion $Tag)) { throw "Invalid preview tag $Tag" }
$pages = gh api --paginate --slurp 'repos/{owner}/{repo}/releases?per_page=100'
if ($LASTEXITCODE -ne 0) { throw 'Could not list releases' }
$previews = @(foreach ($page in ($pages | ConvertFrom-Json)) {
    foreach ($release in $page) {
        if ($release.draft -ne $false -or $release.prerelease -ne $true) { continue }
        $version = Get-PreviewVersion $release.tag_name
        if ($version) {
            [pscustomobject]@{ Version = $version; Tag = $release.tag_name; Release = $release }
        }
    }
})
if ($previews.Tag -cnotcontains $Tag) { throw "Published preview $Tag is missing" }

# A concurrent build can finish first. Verify the highest version before retiring anything.
$keep = $previews | Sort-Object Version -Descending | Select-Object -First 1
$hashes = $null
if ($keep.Tag -ceq $Tag) {
    $hashes = @{
        $setup = (Get-FileHash -LiteralPath $Setup -Algorithm SHA256).Hash
        $portable = (Get-FileHash -LiteralPath $Portable -Algorithm SHA256).Hash
    }
}
Assert-ReleaseAssets -Release $keep.Release -Tag $keep.Tag -Draft $false -Hashes $hashes
foreach ($asset in $keep.Release.assets) {
    $download = Join-Path $env:RUNNER_TEMP ([guid]::NewGuid().ToString())
    try {
        gh release download $keep.Tag --pattern $asset.name --output $download
        if ($LASTEXITCODE -ne 0 -or (Get-Item -LiteralPath $download).Length -ne $asset.size -or
            $asset.digest -ne "sha256:$((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash)") {
            throw "Failed to verify download for $($asset.name)"
        }
    } finally {
        if (Test-Path -LiteralPath $download) { Remove-Item -LiteralPath $download }
    }
    Write-Output "Verified $($asset.name) ($($asset.digest))"
}
foreach ($old in $previews) {
    if ($old.Version.Major -eq 0 -or $old.Version -ge $keep.Version) { continue }
    # Delete only the published release and its assets. Preserve its source tag.
    gh release delete $old.Tag --yes
    if ($LASTEXITCODE -ne 0) { throw "Could not remove $($old.Tag)" }
}
