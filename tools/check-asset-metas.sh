#!/usr/bin/env bash
# Fails when Unity .meta files are missing, orphaned or ignored. No Unity needed.
#
#   tools/check-asset-metas.sh            check the whole working tree (tracked + untracked, not ignored)
#   tools/check-asset-metas.sh --staged   check only what is staged (used by the pre-commit hook)
#
# Exit codes: 0 = ok, 1 = problems found, 2 = script/usage error.
# Keep in sync with tools/check-asset-metas.ps1 (same rules, same messages).

set -u
set -o pipefail

mode=tree
case "${1:-}" in
  "") ;;
  --staged) mode=staged ;;
  -h|--help) sed -n '2,8p' "$0"; exit 0 ;;
  *) echo "usage: $0 [--staged]" >&2; exit 2 ;;
esac

root=$(git rev-parse --show-toplevel 2>/dev/null) || { echo "check-asset-metas: not inside a git repository" >&2; exit 2; }
cd "$root" || exit 2

[ -d Assets ] || { echo "check-asset-metas: no Assets/ folder in $root" >&2; exit 2; }

problems=0
fail() { printf '  ERROR: %s\n' "$1"; problems=$((problems + 1)); }

# Unity ignores hidden entries (leading '.'), names ending in '~', 'cvs' and '*.tmp': no .meta expected for them or anything below.
unity_ignored() {
  local part
  local IFS=/
  for part in $1; do
    case "$part" in
      .*|*~|cvs|*.tmp) return 0 ;;
    esac
  done
  return 1
}

declare -A present=()   # every path that counts as existing in the checked view
declare -a tocheck=()   # paths whose companions are verified
declare -a removed=()   # staged deletions

if [ "$mode" = staged ]; then
  while IFS= read -r -d '' p; do present["$p"]=1; done < <(git ls-files -z -- Assets)
  while IFS= read -r -d '' p; do tocheck+=("$p"); done < <(git diff --cached --name-only -z --diff-filter=ACMRT -- Assets)
  while IFS= read -r -d '' p; do removed+=("$p"); done < <(git diff --cached --name-only -z --diff-filter=D -- Assets)
else
  while IFS= read -r -d '' p; do
    [ -e "$p" ] || continue
    present["$p"]=1
    tocheck+=("$p")
  done < <(git ls-files -z --cached --others --exclude-standard -- Assets)
fi

declare -A seen=()
for p in "${tocheck[@]+"${tocheck[@]}"}"; do
  unity_ignored "$p" && continue
  if [[ "$p" == *.meta ]]; then
    base="${p%.meta}"
    if [ -z "${present[$base]+x}" ]; then
      # A folder is "present" when any file lives below it.
      have_dir=0
      for q in "${!present[@]}"; do [[ "$q" == "$base"/* ]] && { have_dir=1; break; }; done
      [ "$have_dir" = 1 ] || fail "orphan meta (its asset is missing): $p"
    fi
  else
    [ -n "${present[$p.meta]+x}" ] || fail "missing meta: $p.meta (commit it together with $p)"
  fi
  dir="${p%/*}"
  while [ "$dir" != "Assets" ] && [ "$dir" != "$p" ] && [ -n "$dir" ]; do
    if [ -z "${seen[$dir]+x}" ]; then
      seen["$dir"]=1
      unity_ignored "$dir" || [ -n "${present[$dir.meta]+x}" ] || fail "missing folder meta: $dir.meta"
    fi
    case "$dir" in */*) dir="${dir%/*}" ;; *) break ;; esac
  done
done

# Staged deletions: the .meta must go with its asset, and a deleted .meta must not leave its asset behind.
for p in "${removed[@]+"${removed[@]}"}"; do
  unity_ignored "$p" && continue
  if [[ "$p" == *.meta ]]; then
    base="${p%.meta}"
    [ -z "${present[$base]+x}" ] || fail "meta deleted but asset kept: $p (never delete a .meta, its GUID is referenced)"
  else
    [ -z "${present[$p.meta]+x}" ] || fail "asset deleted but meta kept: $p.meta (delete them together)"
  fi
done

# .meta files must never be ignored by git.
if git check-ignore -q --no-index -- "Assets/__meta_probe__.cs.meta" 2>/dev/null \
   || git check-ignore -q --no-index -- "Assets/__meta_probe__/__folder__.meta" 2>/dev/null; then
  fail ".gitignore ignores .meta files (probe path matched); remove the rule"
fi
while IFS= read -r -d '' p; do
  # A .meta may be ignored only together with an ignored asset (for example *.pdb and *.pdb.meta).
  git check-ignore -q --no-index -- "${p%.meta}" && continue
  fail ".meta ignored by .gitignore: $p"
done < <(git ls-files -z --others --ignored --exclude-standard -- 'Assets/*.meta')

# Project must keep Force Text serialization and Visible Meta Files (committed in ProjectSettings).
if [ "$mode" = tree ]; then
  grep -qE '^  m_SerializationMode: 2\r?$' ProjectSettings/EditorSettings.asset 2>/dev/null \
    || fail "ProjectSettings/EditorSettings.asset must contain m_SerializationMode: 2 (Asset Serialization = Force Text)"
  grep -qE '^  m_Mode: Visible Meta Files\r?$' ProjectSettings/VersionControlSettings.asset 2>/dev/null \
    || fail "ProjectSettings/VersionControlSettings.asset must contain m_Mode: Visible Meta Files (Version Control Mode)"
fi
if [ "$problems" -gt 0 ]; then
  echo "check-asset-metas: FAILED with $problems problem(s)."
  echo "Fix: commit each asset together with its .meta (git add the .meta too). Never delete a .meta and never regenerate GUIDs."
  echo "See Assets/_Project/ASSETS.md."
  exit 1
fi
echo "check-asset-metas: OK ($mode)"
