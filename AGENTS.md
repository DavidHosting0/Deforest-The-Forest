# Agent rules for Deforest the Forest

Applies to every AI agent (and human) that changes this repository.

## Hard rule: Unity `.meta` files

- Every file and folder under `Assets/` is committed together with its `.meta`. Never commit an asset without its `.meta`.
- Never delete a `.meta`. Never regenerate GUIDs (no delete-and-reimport, no recreating a script or asset to "fix" a reference).
- Move or rename with `git mv` on the file and its `.meta` together.
- If a `.meta` for an existing file is missing, take the committed one from git history or another branch, or the GUID that scenes/prefabs
  already reference. Do not let Unity invent a new one.
- Before every push run `tools/check-asset-metas.sh` (bash) or `tools/check-asset-metas.ps1` (PowerShell). It must pass. CI runs it on every PR.
- Install the pre-commit hook once per clone: `bash tools/install-git-hooks.sh` or `powershell -ExecutionPolicy Bypass -File tools/install-git-hooks.ps1`.
- Keep ProjectSettings on Version Control Mode = Visible Meta Files and Asset Serialization = Force Text.

## Where assets go

Read `Assets/_Project/ASSETS.md` (folder map, naming, Tripo ids, checklist). The generated index is `Assets/_Project/ASSET_CATALOG.md`.

## Do not commit Unity noise

`Library/`, `Logs/`, unintended `ProjectSettings/*.asset` changes, `Packages/packages-lock.json` churn and regenerated `Mat_LP_Fac*` materials stay out of commits.