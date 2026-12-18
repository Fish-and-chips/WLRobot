#requires -Version 7.0
param([Parameter(Mandatory)][ValidateLength(1,650)][string]$Notes)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$owner = 'Fish-and-chips'
$api = 'https://api.github.com'
$source = "$api/repos/$owner/WLRobot"
$public = "${source}-releases"
if ((git remote get-url origin) -ne "https://github.com/$owner/WLRobot.git") { throw 'Unexpected source remote.' }
if ((git remote get-url --push origin) -ne "https://github.com/$owner/WLRobot.git") { throw 'Unexpected push remote.' }
if (git status --porcelain) { throw 'Commit your changes before publishing.' }
$head = git rev-parse HEAD
if ($LASTEXITCODE -ne 0) {throw 'Missing local commit.'}
$env:GIT_TERMINAL_PROMPT = '0'
$env:GCM_INTERACTIVE = 'Never'
try {
    $login = ("protocol=https" + [char]10 + "host=github.com" + [char]10 + "username=$owner" + [char]10 + [char]10) | git credential fill
    $entry = $login | Where-Object { $_.StartsWith('password=') } | Select-Object -First 1
    if (!$entry) { throw 'Please sign in to Git Credential Manager.' }
    $headers = @{Authorization=('Bearer '+$entry.Substring(9)); Accept='application/vnd.github+json';'User-Agent'='WLRobot-Publish'}
    function Get-ReleaseMetadata([string]$Url) {
        Invoke-RestMethod $Url -Headers $headers -TimeoutSec 25 -MaximumRedirection 0
    }
    $sourceRepo = Get-ReleaseMetadata $source
    $downloadRepo = Get-ReleaseMetadata $public
    if ($sourceRepo.private -ne $false -or $downloadRepo.private -ne $false -or
        $sourceRepo.full_name -ne "$owner/WLRobot" -or $downloadRepo.full_name -ne "$owner/WLRobot-releases") {
        throw 'Repository identity or visibility mismatch.'
    }
    if ((Get-ReleaseMetadata "$source/commits/main").sha -ne $head) {throw 'Push this commit to the source repository main branch first.'}
    Push-Location
    try { & "$PSScriptRoot/build.ps1" } finally { Pop-Location }
    $app = Get-Item -LiteralPath './WLRobot.exe'
    $ver = [version]$app.VersionInfo.FileVersion
    if ($ver.Revision -ne 0 -or $app.VersionInfo.ProductName -ne 'WLRobot') { throw 'Invalid binary metadata.' }
    $tag = 'v' + $ver.ToString(3)
    $previous = Get-ReleaseMetadata "$public/releases?per_page=100"
    foreach($r in $previous){
        if($r.tag_name -eq $tag -or (!$r.draft -and !$r.prerelease -and ([version]$r.tag_name.TrimStart('v')) -ge $ver)){
            throw "Release $tag already exists or is not newer."
        }
    }
    $sha = (Get-FileHash -LiteralPath $app.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    $tagCommit = git tag --list $tag
    if (!$tagCommit) {git tag $tag $head}
    if ($LASTEXITCODE -ne 0 -or (git rev-list -1 $tag) -ne $head) {throw 'Source tag conflict.'}
    git push origin "refs/tags/$tag"
    if ($LASTEXITCODE -ne 0) {throw 'Source tag push failed.'}
    $description = $Notes.Trim()+[Environment]::NewLine+[Environment]::NewLine+"SHA256: $sha ($($app.Length) bytes)"
    $body = @{tag_name=$tag;name="WLRobot $tag";body=$description;draft=$true;prerelease=$false} | ConvertTo-Json -Compress
    $draft = Invoke-RestMethod "$public/releases" -Method Post -Headers $headers -ContentType 'application/json; charset=utf-8' -Body $body -TimeoutSec 30 -MaximumRedirection 0
    if (!$draft.draft -or !$draft.id) {throw 'Expected a GitHub release draft.'}
    $upload = "https://uploads.github.com/repos/$owner/WLRobot-releases/releases/$($draft.id)/assets?name=WLRobot.exe"
    $asset = Invoke-RestMethod $upload -Method Post -Headers $headers -ContentType 'application/octet-stream' -InFile $app.FullName -TimeoutSec 80 -MaximumRedirection 0
    if ($asset.digest -ne "sha256:$sha" -or $asset.size -ne $app.Length -or $asset.state -ne 'uploaded') {throw 'Asset verification failed. Draft retained.'}
    $check = Get-ReleaseMetadata "$public/releases/$($draft.id)"
    if (!$check.draft -or $check.assets.Count -ne 1 -or $check.assets[0].id -ne $asset.id) {throw 'Unexpected draft contents.'}
    $release = Invoke-RestMethod "$public/releases/$($draft.id)" -Method Patch -Headers $headers -ContentType 'application/json' -Body '{"draft":false,"make_latest":"true"}' -TimeoutSec 30 -MaximumRedirection 0
    $release.html_url
    $release.assets[0].browser_download_url
    $sha
} finally {
    $login = $entry = $headers = $null
}
