# Pass -Tool to exercise a specific build.
param([string]$Tool)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = Split-Path $PSScriptRoot
if (!$Tool) {
    dotnet build "$root/Cli" --no-restore
    $Tool = dotnet msbuild "$root/Cli" -getProperty:RunCommand
}
$Tool = (Resolve-Path -LiteralPath $Tool).Path
$lab = Join-Path ([IO.Path]::GetTempPath()) "Orbit-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $lab | Out-Null
Write-Host "Lab $lab"
Set-Location $lab
$env:GIT_CONFIG_GLOBAL = "$lab/lab.gitconfig"
$env:GIT_CONFIG_NOSYSTEM = '1'
$env:GIT_TERMINAL_PROMPT = '0'
$env:HOME = $lab
git config --global user.name "Lab Tester"
git config --global user.email tester@example.invalid
git config --global core.autocrlf false

function Assert-Equal($value, $expected) {
    if ($value -cne $expected) { throw "Expected [$expected], got [$value]" }
}
function Assert-Branches($repo) {
    Assert-Equal (git -C $repo branch --show-current) desk
    Assert-Equal (git -C $repo rev-parse desk) $tip
    Assert-Equal (git -C $repo rev-parse svn/central) $base
    Assert-Equal (git -C $repo rev-parse test-ui) $pilot
    Assert-Equal (git -C $repo rev-parse dev) $edge
    Assert-Equal (git -C $repo config branch.dev.merge) refs/heads/edge
    Assert-Equal @(git -C $repo config --get-all svn-remote.work.fetch).Count 3
}

svnadmin create depot
$url = ([Uri](Resolve-Path depot).Path).AbsoluteUri
foreach ($path in 'trunk', 'branches/pilot', 'branches/edge', 'tags/v1', 'docs', 'trunk/src', 'branches/pilot/src') {
    New-Item -ItemType Directory -Path "import/$path" -Force | Out-Null
    Set-Content "import/$path/source.txt" $path
}
Set-Content 'import/branches/README.txt' 'Not a branch'
svn import --non-interactive import "$url/catalog" -m 'Create the Orbit project'
Assert-Equal ((& $Tool list-svn $url) -join ',') 'catalog/trunk,catalog/branches/edge,catalog/branches/pilot'
$url += '/catalog'
$station = "$lab/first station"
$branches = @(& $Tool list-svn $url)
Assert-Equal ($branches -join ',') 'trunk,branches/edge,branches/pilot'
Assert-Equal ((& $Tool list-svn "$url/branches") -join ',') 'edge,pilot'
Assert-Equal (& $Tool list-svn "$url/trunk") '.'
Assert-Equal (& $Tool list-svn "$url/branches/pilot") '.'
Assert-Equal (& $Tool list-svn "$url/docs") '.'
& $Tool new $station --svn $url --branch main $branches[0] '=' - --branch pilot $branches[2] '=' -
$base = git -C $station rev-parse main
$pilot = git -C $station rev-parse pilot
& $Tool edit $station --branch edge $branches[1] '=' -
Assert-Equal (git -C $station rev-parse main) $base
Assert-Equal (git -C $station rev-parse pilot) $pilot
$edge = git -C $station rev-parse edge
git -C $station commit --allow-empty -m 'Keep Git-only change'
$tip = git -C $station rev-parse main
$mirror = "$lab/mirror.git"
git clone --bare $station $mirror
& $Tool list-git $mirror
$repo = "$lab/restored"
& $Tool new $repo --from-git --git $mirror --svn $url --svn-name work --git-name team --branch desk trunk svn/central main --branch test-ui branches/pilot svn/check pilot --branch dev branches/edge svn/stage edge
Assert-Branches $repo
& $Tool show $repo
foreach ($format in 'ps1', 'bat', 'sh') {
    if (!$IsWindows -and $format -eq 'bat') { continue }
    $file = "$lab/setup.$format"
    $dest = "$lab/copy $format"
    & $Tool rebuild $repo --to $dest --portable --export $file | Out-Null
    switch ($format) {
        'ps1' { pwsh -NoProfile -File $file }
        'bat' { & $file }
        'sh' {
            $bash = if ($IsWindows) { Join-Path (Split-Path (Get-Command git).Source) 'bash.exe' } else { 'bash' }
            & $bash $file
        }
    }
    Assert-Branches $dest
}
git clone $mirror plain
& $Tool edit plain --svn $url --from-history
Assert-Equal (git -C plain rev-parse svn/main) $base
Assert-Equal (git -C plain rev-parse main) $tip
& $Tool edit plain --branch main - - -
Assert-Equal (git -C plain rev-parse main) $tip
Assert-Equal @(git -C plain config --local --list | Where-Object { $_ -match '^svn-remote\.svn\.fetch=|^branch\.main\.remote=' }).Count 0

& $Tool edit plain --branch main trunk svn/main main
Assert-Equal (git -C plain rev-parse svn/main) $base
Assert-Equal (git -C plain rev-parse main) $tip
Assert-Equal @(git -C plain config --get-all svn-remote.svn.fetch).Count 1
& $Tool edit plain --branch main trunk svn/main main
Assert-Equal @(git -C plain config --get-all svn-remote.svn.fetch).Count 1

git -C $repo switch dev
git -C $repo svn rebase
Set-Content "$repo/round-trip.txt" 'Orbit'
git -C $repo add round-trip.txt
git -C $repo commit -m 'Verify edge round trip'
git -C $repo svn dcommit
Assert-Equal (svn cat "$url/branches/edge/round-trip.txt") Orbit
Assert-Equal (svn info --show-item revision $url) 2

# Branches created by copying a project instead of using a branches directory.
$custom = "$url/other"
svn import --non-interactive import/trunk "$custom/Orbit" -m 'Create the main line'
svn mkdir "$custom/docs" -m 'Add unrelated documentation'
svn copy "$custom/Orbit" "$custom/Orbit-dev" -m 'Create a sibling branch'
svn copy --parents "$custom/Orbit-dev" "$custom/labs/next" -m 'Branch from dev'
svn copy "$custom/Orbit/src" "$custom/Orbit/tools" -m 'Copy a component'
svn copy --parents "$custom/Orbit" "$custom/tags/v1" -m 'Tag a release'
svn copy "$custom/Orbit" "$custom/obsolete" -m 'Create a temporary branch'
svn delete "$custom/obsolete" -m 'Remove the temporary branch'
$found = @(& $Tool list-svn "$custom/")
Assert-Equal ($found -join ',') 'Orbit,Orbit-dev,labs/next'
& $Tool new "$lab/custom" --svn $custom --branch next $found[2] '=' -
Assert-Equal (git -C "$lab/custom" config svn-remote.svn.fetch) 'labs/next:refs/remotes/svn/next'

# Query the source itself. Its own log does not contain copies made elsewhere.
$group = "$url/branch"
$project = "$group/Orbit"
svn import --non-interactive import/trunk $project -m 'Start Orbit'
svn copy --parents $project "$group/team/Orbit" -m 'Make a nested branch'
svn copy "$group/team/Orbit" "$group/Preview" -m 'Rename a copy of the branch'
svn copy --parents $project "$group/old/Orbit" -m 'Make a retired branch'
svn delete "$group/old" -m 'Remove the retired branch'
svn mkdir "$group/Other" -m 'Unrelated project'
svn copy "$group/Other" "$group/OtherCopy" -m 'Unrelated copy'
$related = @(& $Tool list-svn $project)
Assert-Equal ($related -join ',') '.,../team/Orbit,../Preview'
Assert-Equal ((& $Tool list-svn "$group/team/Orbit" --show-revision) -join ',') "r11`t../../Orbit,r12`t.,r13`t../../Preview"
& $Tool new "$lab/related" --svn $project --branch main $related[0] '=' - --branch team $related[1] '=' -
Assert-Equal ((git -C "$lab/related" config --get-all svn-remote.svn.fetch) -join ',') 'Orbit:refs/remotes/svn/main,team/Orbit:refs/remotes/svn/team'
Assert-Equal (git -C "$lab/related" show team:source.txt) 'trunk'
& $Tool new "$lab/single" --svn $project --branch main '.' '=' -
$original = git -C "$lab/single" config svn-remote.svn.url
& $Tool edit "$lab/single" --branch team $related[1] '=' -
Assert-Equal (git -C "$lab/single" config svn-remote.svn.url) $original
Assert-Equal (git -C "$lab/single" config svn-remote.svn-branches.fetch) 'team/Orbit:refs/remotes/svn/team'
Assert-Equal (git -C "$lab/single" show team:source.txt) 'trunk'
Write-Host 'Orbit OK'
