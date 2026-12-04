# Fails when Unity .meta files are missing, orphaned or ignored. No Unity needed.
#
#   tools/check-asset-metas.ps1            check the whole working tree (tracked + untracked, not ignored)
#   tools/check-asset-metas.ps1 -Staged    check only what is staged (used by the pre-commit hook)
#
# Exit codes: 0 = ok, 1 = problems found, 2 = script/usage error.
# Keep in sync with tools/check-asset-metas.sh (same rules, same messages).

param([switch]$Staged)

$ErrorActionPreference = 'Stop'
$mode = if ($Staged) { 'staged' } else { 'tree' }

function Git-Lines {
    param([Parameter(ValueFromRemainingArguments = $true)] $GitArgs)
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $out = & git -c core.quotepath=false @GitArgs 2>$null
        return @($out | Where-Object { $_ -ne $null -and $_ -ne '' })
    } finally { $ErrorActionPreference = $prev }
}

function Git-Ignored {
    param([string[]]$Paths)
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        foreach ($p in $Paths) { & git check-ignore -q --no-index -- $p 2>$null; if ($LASTEXITCODE -eq 0) { return $true } }
        return $false
    } finally { $ErrorActionPreference = $prev }
}

$root = (& git rev-parse --show-toplevel 2>$null)
if ($LASTEXITCODE -ne 0 -or -not $root) { Write-Host 'check-asset-metas: not inside a git repository'; exit 2 }
Set-Location $root
if (-not (Test-Path 'Assets' -PathType Container)) { Write-Host "check-asset-metas: no Assets/ folder in $root"; exit 2 }

$script:problems = 0
function Fail([string]$msg) { Write-Host "  ERROR: $msg"; $script:problems++ }

function Test-UnityIgnored([string]$path) {
    foreach ($part in $path.Split('/')) {
        if ($part.StartsWith('.') -or $part.EndsWith('~') -or $part -eq 'cvs' -or $part.EndsWith('.tmp')) { return $true }
    }
    return $false
}

$present = New-Object 'System.Collections.Generic.HashSet[string]'
$dirsWithFiles = New-Object 'System.Collections.Generic.HashSet[string]'
$tocheck = @()
$removed = @()

function Add-Present([string]$p) {
    [void]$present.Add($p)
    $d = $p
    while ($d.Contains('/')) { $d = $d.Substring(0, $d.LastIndexOf('/')); [void]$dirsWithFiles.Add($d) }
}

if ($Staged) {
    foreach ($p in (Git-Lines ls-files -- Assets)) { Add-Present $p }
    $tocheck = Git-Lines diff --cached --name-only --diff-filter=ACMRT -- Assets
    $removed = Git-Lines diff --cached --name-only --diff-filter=D -- Assets
} else {
    foreach ($p in (Git-Lines ls-files --cached --others --exclude-standard -- Assets)) {
        if (Test-Path -LiteralPath $p) { Add-Present $p; $tocheck += $p }
    }
}

$seen = New-Object 'System.Collections.Generic.HashSet[string]'
foreach ($p in $tocheck) {
    if (Test-UnityIgnored $p) { continue }
    if ($p.EndsWith('.meta')) {
        $base = $p.Substring(0, $p.Length - 5)
        if (-not $present.Contains($base) -and -not $dirsWithFiles.Contains($base)) { Fail "orphan meta (its asset is missing): $p" }
    } elseif (-not $present.Contains("$p.meta")) {
        Fail "missing meta: $p.meta (commit it together with $p)"
    }
    $dir = $p
    while ($dir.Contains('/')) {
        $dir = $dir.Substring(0, $dir.LastIndexOf('/'))
        if ($dir -eq 'Assets') { break }
        if ($seen.Add($dir) -and -not (Test-UnityIgnored $dir) -and -not $present.Contains("$dir.meta")) { Fail "missing folder meta: $dir.meta" }
    }
}

foreach ($p in $removed) {
    if (Test-UnityIgnored $p) { continue }
    if ($p.EndsWith('.meta')) {
        $base = $p.Substring(0, $p.Length - 5)
        if ($present.Contains($base)) { Fail "meta deleted but asset kept: $p (never delete a .meta, its GUID is referenced)" }
    } elseif ($present.Contains("$p.meta")) {
        Fail "asset deleted but meta kept: $p.meta (delete them together)"
    }
}

if (Git-Ignored @('Assets/__meta_probe__.cs.meta', 'Assets/__meta_probe__/__folder__.meta')) {
    Fail '.gitignore ignores .meta files (probe path matched); remove the rule'
}
foreach ($p in (Git-Lines ls-files --others --ignored --exclude-standard -- 'Assets/*.meta')) {
    # A .meta may be ignored only together with an ignored asset (for example *.pdb and *.pdb.meta).
    if (Git-Ignored @($p.Substring(0, $p.Length - 5))) { continue }
    Fail ".meta ignored by .gitignore: $p"
}

# Project must keep Force Text serialization and Visible Meta Files (committed in ProjectSettings).
if (-not $Staged) {
    if (-not ((Test-Path ProjectSettings/EditorSettings.asset) -and (Select-String -Path ProjectSettings/EditorSettings.asset -Pattern '^  m_SerializationMode: 2\s*$' -Quiet))) {
        Fail 'ProjectSettings/EditorSettings.asset must contain m_SerializationMode: 2 (Asset Serialization = Force Text)'
    }
    if (-not ((Test-Path ProjectSettings/VersionControlSettings.asset) -and (Select-String -Path ProjectSettings/VersionControlSettings.asset -Pattern '^  m_Mode: Visible Meta Files\s*$' -Quiet))) {
        Fail 'ProjectSettings/VersionControlSettings.asset must contain m_Mode: Visible Meta Files (Version Control Mode)'
    }
}
if ($script:problems -gt 0) {
    Write-Host "check-asset-metas: FAILED with $($script:problems) problem(s)."
    Write-Host 'Fix: commit each asset together with its .meta (git add the .meta too). Never delete a .meta and never regenerate GUIDs.'
    Write-Host 'See Assets/_Project/ASSETS.md.'
    exit 1
}
Write-Host "check-asset-metas: OK ($mode)"
exit 0
