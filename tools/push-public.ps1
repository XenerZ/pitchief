<#
.SYNOPSIS
  Pushes master and the feature branches to github.com/XenerZ/pitchief with the author e-mail replaced by GitHub's noreply
  address (the local history keeps the real one). The rewrite is deterministic, so unchanged commits keep their hashes and
  every push is a fast-forward. Needs gh logged in: $env:GH_CONFIG_DIR = 'E:\GRY\gh-cli\config' (the config is kept on E:
  because the agent's AppData is redirected by MSIX). Run only when the user asks for a push.
#>
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$copy = 'E:\GRY\gh-cli\push-copy'
$noreply = '113996372+XenerZ@users.noreply.github.com'
$branches = git -C $root for-each-ref --format='%(refname:short)' refs/heads | Where-Object { $_ -match '^(master|feat/|fix/)' }
if (Test-Path $copy) { Remove-Item $copy -Recurse -Force }
git clone -q --no-local $root $copy
Set-Location $copy
foreach ($b in $branches) { if ($b -ne (git branch --show-current)) { git branch -q $b "origin/$b" } }
$env:FILTER_BRANCH_SQUELCH_WARNING = '1'
git filter-branch -f --env-filter "export GIT_AUTHOR_EMAIL=$noreply GIT_COMMITTER_EMAIL=$noreply" -- --branches
if ($LASTEXITCODE) { throw 'filter-branch failed' }
if (git log $branches --format='%ae%n%ce' | Select-String -SimpleMatch '@gmail.com') { throw 'a private e-mail is still in the history' }
git remote set-url origin https://github.com/XenerZ/pitchief.git   # the clone's origin pointed at the local repo
git push origin $branches
