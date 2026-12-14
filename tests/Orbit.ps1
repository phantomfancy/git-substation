# Pass -Tool to exercise a published executable.
param([string]$Tool)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = Split-Path $PSScriptRoot
if (!$Tool) {
    dotnet build "$root/Cli" --no-restore
    $Tool = "$root/bin/Debug/net10.0/gssn"
    if ($IsWindows) { $Tool += '.exe' }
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
foreach ($path in 'Orbit', 'experiments/OrbitPreview', 'edge/apps/Orbit') {
    New-Item -ItemType Directory -Path "import/$path" -Force | Out-Null
    Set-Content "import/$path/source.txt" $path
}
svn import --non-interactive import "$url/catalog" -m 'Create three independent directories'
$url += '/catalog'
$station = "$lab/first station"
& $Tool list-svn $url
& $Tool new $station --svn $url --branch main Orbit '=' - --branch pilot experiments/OrbitPreview '=' -
$base = git -C $station rev-parse main
$pilot = git -C $station rev-parse pilot
& $Tool edit $station --branch edge edge/apps/Orbit '=' -
Assert-Equal (git -C $station rev-parse main) $base
Assert-Equal (git -C $station rev-parse pilot) $pilot
$edge = git -C $station rev-parse edge
git -C $station commit --allow-empty -m 'Keep Git-only change'
$tip = git -C $station rev-parse main
$mirror = "$lab/mirror.git"
git clone --bare $station $mirror
& $Tool list-git $mirror
$repo = "$lab/restored"
& $Tool new $repo --from-git --git $mirror --svn $url --svn-name work --git-name team --branch desk Orbit svn/central main --branch test-ui experiments/OrbitPreview svn/check pilot --branch dev edge/apps/Orbit svn/stage edge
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

& $Tool edit plain --branch main Orbit svn/main main
Assert-Equal (git -C plain rev-parse svn/main) $base
Assert-Equal (git -C plain rev-parse main) $tip
Assert-Equal @(git -C plain config --get-all svn-remote.svn.fetch).Count 1
& $Tool edit plain --branch main Orbit svn/main main
Assert-Equal @(git -C plain config --get-all svn-remote.svn.fetch).Count 1

git -C $repo switch dev
git -C $repo svn rebase
Set-Content "$repo/round-trip.txt" 'Orbit'
git -C $repo add round-trip.txt
git -C $repo commit -m 'Verify edge round trip'
git -C $repo svn dcommit
Assert-Equal (svn cat "$url/edge/apps/Orbit/round-trip.txt") Orbit
Assert-Equal (svn info --show-item revision $url) 2
Write-Host 'Orbit OK'
