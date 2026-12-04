# Deforest the Forest - Asset system

One place for everything, simple rules, checked by a tool. The index of what exists is
[ASSET_CATALOG.md](ASSET_CATALOG.md) (generated, never edit by hand).

## Hard rule: every asset is committed with its .meta

Unity references scripts, materials, textures and prefabs by the GUID stored in the `.meta` next to each file and folder.
A missing or regenerated `.meta` breaks scenes and prefabs for everybody ("missing script", pink materials).

- Every file and folder under `Assets/` is committed together with its `.meta`. Never commit an asset without it.
- Never delete a `.meta`. Never regenerate GUIDs (no "delete and re-import", no copying an asset out and back in).
- To move or rename, use `git mv` on the file and its `.meta` together.
- Run `tools/check-asset-metas.ps1` (Windows) or `tools/check-asset-metas.sh` before every push. CI runs the same check on every PR.
- Project settings stay on **Version Control Mode = Visible Meta Files** and **Asset Serialization = Force Text**.
- AI agents must follow this rule exactly like humans (see `AGENTS.md`).

## Step 1 for everyone (including Carlo): install the git hook

One time per clone, from the repository root:

```
powershell -ExecutionPolicy Bypass -File tools/install-git-hooks.ps1     # Windows
bash tools/install-git-hooks.sh                                          # macOS / Linux / Git Bash
```

The pre-commit hook then refuses a commit that adds an asset without its `.meta` (or a `.meta` without its asset, or deletes one
without the other). Run the full check any time with `tools/check-asset-metas.ps1` / `tools/check-asset-metas.sh`.
## Folder map (`Assets/_Project/`)

| Folder | What goes there |
|---|---|
| `Art/Models/<Category>/<AssetName>/` | One folder per 3D asset: model, `Textures/`, `Variants/`, `Source/`, `<AssetName>.asset.json` |
| `Art/Textures/<Group>/` | Shared/tileable textures not owned by one model (ground, bark, cookies) |
| `Materials/` | `Mat_<Name>.mat`. New ones in `Materials/<Category>/` |
| `Prefabs/<Category>/` | `<Name>.prefab`, optional role prefix (`Prop_`, `ChopTree_`, `VM_`, ...) |
| `Resources/<Category>/` | Only things loaded with `Resources.Load` at runtime |
| `Audio/<Category>/` | Sound and music |
| `UI/` | Sprites, fonts, UI Toolkit files |
| `Data/<Category>/` | ScriptableObjects, JSON data |
| `Scripts/<Area>/` | C# (`Scripts/Editor/` for editor tools) |
| `Shaders/` | Shaders and shader graphs |
| `Scenes/` | Scenes |

Model categories: `Buildings`, `Machines`, `Vehicles`, `Tools`, `Characters`, `Items`, `Environment/<Sub>`
(`Environment/Trees`, `Environment/Props`, `Environment/Ground`, `Environment/Shops`). Add a category only when none fits.

Example (Tripo asset):

```
Art/Models/Environment/Trees/<TreeId>/
  <TreeId>.fbx                 main model (name == folder name)
  <TreeId>.asset.json          source info + Tripo task/model ids
  <TreeId>_collider.json       optional collider data
  Textures/<TreeId>_basecolor.png, <TreeId>_normal.png, <TreeId>_metallicSmoothness.png
  Variants/<TreeId>_<Variant>.fbx
  Source/<TreeId>.glb          original Tripo download, raw maps, preview
```

## Naming rules

- Files and folders: PascalCase, letters/digits, optional `_` segments (`Sawmill_Kreissaege`). No spaces, no hyphens.
- Asset folder name == main model name (`StarterHouse/StarterHouse.fbx`).
- Materials: `Mat_<Name>`. Prefabs: `<Name>` or `<Role>_<Name>`. Variants: `<AssetName>_<Variant>.fbx` in `Variants/`.
- Textures inside an asset end with a suffix: `_basecolor`, `_normal`, `_metallicSmoothness`
  (also `_emission`, `_occlusion`, `_opacity`, `_height`, `_mask`; raw Tripo channels `_metallic`, `_roughness`, `_rm`, `_orm`).
- Every file and folder is committed together with its `.meta` (GUIDs). Never commit an asset without it, never regenerate metas.

## Tripo / generated assets

- Final import file (`.fbx`) sits in the asset folder; the original download (`.glb`), raw maps and preview go in the asset
  folder or `Source/`.
- Keep a small `<AssetName>.asset.json` next to the model:

```json
{
  "assetName": "StarterHouse",
  "source": "tripo",
  "tripo": { "taskId": "<task id>", "modelId": "<model id>", "prompt": "short prompt" },
  "author": "name or agent",
  "created": "2026-12-04",
  "license": "own / CC0 / ...",
  "notes": ""
}
```

`source` is one of `tripo`, `blender`, `kenney`, `quaternius`, `handmade`. For `tripo` the two ids are required.

## Add a new asset, step by step

1. Pick the category, create `Art/Models/<Category>/<AssetName>/` (PascalCase).
2. Put `<AssetName>.fbx` there; textures in `Textures/` with the suffixes above; extra shapes in `Variants/`; originals in `Source/`.
3. Write `<AssetName>.asset.json` (Tripo ids!).
4. Open Unity so it creates the `.meta` files. Create the material (`Materials/<Category>/Mat_<AssetName>.mat`) and prefab
   (`Prefabs/<Category>/<AssetName>.prefab`).
5. Run `Tools/Deforest/Rebuild Asset Catalog`, fix warnings, commit the updated `ASSET_CATALOG.md`.

## Checklist before commit

- [ ] Asset is in its own `Art/Models/<Category>/<AssetName>/` folder, names are PascalCase, textures have suffixes
- [ ] `<AssetName>.asset.json` exists with Tripo task/model ids
- [ ] Git hook installed (step 1). Every new file and folder has its `.meta`, and it is `git add`ed; `tools/check-asset-metas` passes
- [ ] Prefab/material exist and use the model (no unreferenced files)
- [ ] `Rebuild Asset Catalog` ran, no new Errors, `ASSET_CATALOG.md` committed
- [ ] No Unity noise: unintended `ProjectSettings/*.asset` changes, `Logs/`, `Library/`, accidental `Mat_LP_Fac*` regenerations

## The catalog tool

- Editor: `Tools/Deforest/Rebuild Asset Catalog` (writes `ASSET_CATALOG.md`), `Tools/Deforest/Validate Asset Rules` (Console report).
- Command line (Unity closed on that folder):

```powershell
& "C:\Program Files\Unity\Hub\Editor\6000.6.11f1\Editor\Unity.exe" -batchmode -nographics -projectPath . `
  -executeMethod DeforestTheForest.EditorTools.AssetCatalogBuilder.RunBatch -assetCatalogValidate -logFile Logs\catalog.log
```

  Exit code 0 = ok, 1 = rule errors, 2 = exception. Flags: `-assetCatalogValidate` (fail on Errors),
  `-assetCatalogStrict` (also fail on Legacy), `-assetCatalogWriteBaseline` (legacy escape hatch; the baseline must stay empty, do not use it).
- Severities: **Error** (fails validation: missing/uncommitted `.meta`, file outside the convention, bad name, bad `.asset.json`),
  **Warn** (missing `.asset.json`, unreferenced file, missing main model), **Legacy** (same problems, but in a legacy location; warn-only).

## Legacy locations (not migrated yet)

Kept in place because builder scripts and scenes use these paths; the tool reports them as Legacy:

- `Art/Models/Kenney`, `Art/Models/Quaternius`, `Art/Models/Player`: flat model packs, snake_case names, no per-asset folder
- `Art/Models/Machines/Sawmill`: folder name differs from the main model name (`Sawmill_Kreissaege`)
- `Art/Textures/{Bark,Foliage,Ground,Lighting,Quaternius}`: third-party names such as `Bark012_1K-JPG_Color`
- `Art/Environment`, `Art/Trees`, `Art/FactoryMachines`, `Art/Vehicles`, `Art/UI`: pre-convention art folders
- Flat `Materials/*.mat` and builder-generated `Prefabs/`, `Data/`: written by `VerticalSliceBuilder` / `JungleEnvironmentBuilder`; flat `Mat_*` is tolerated
- `Docs/AssetMetaBaseline.txt` is empty: every `.meta` is committed with its real GUID. Never add lines to it; commit the `.meta` instead.

To migrate a legacy folder: move it with `git mv` (file and `.meta` together), update the builder path constants, rebuild, check
compile, remove it from `LegacyPrefixes` in `AssetCatalogBuilder.cs`.
