# One-time setup for everyone: use the repository's git hooks (blocks commits with missing .meta files).
$ErrorActionPreference = 'Stop'
Set-Location (& git rev-parse --show-toplevel)
& git config core.hooksPath tools/git-hooks
Write-Host 'Git hooks installed (core.hooksPath = tools/git-hooks).'
