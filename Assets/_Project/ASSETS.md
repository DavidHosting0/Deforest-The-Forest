# Deforest the Forest - Asset system

One place for everything, simple rules, checked by a tool. The index of what exists is
[ASSET_CATALOG.md](ASSET_CATALOG.md) (generated, never edit by hand).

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
- [ ] Every new file and folder has its `.meta`, and it is `git add`ed
- [ ] Prefab/material exist and use the model (no unreferenced files)
- [ ] `Rebuild Asset Catalog` ran, no new Errors, `ASSET_CATALOG.md` committed
- [ ] No Unity noise: `ProjectSettings/*.asset`, `Logs/`, `Library/`, accidental `Mat_LP_Fac*` regenerations

## The catalog tool

- Editor: `Tools/Deforest/Rebuild Asset Catalog` (writes `ASSET_CATALOG.md`), `Tools/Deforest/Validate Asset Rules` (Console report).
- Command line (Unity closed on that folder):

```powershell
& "C:\Program Files\Unity\Hub\Editor\6000.6.11f1\Editor\Unity.exe" -batchmode -nographics -projectPath . `
  -executeMethod DeforestTheForest.EditorTools.AssetCatalogBuilder.RunBatch -assetCatalogValidate -logFile Logs\catalog.log
```

  Exit code 0 = ok, 1 = rule errors, 2 = exception. Flags: `-assetCatalogValidate` (fail on Errors),
  `-assetCatalogStrict` (also fail on Legacy), `-assetCatalogWriteBaseline` (regenerate the meta baseline).
- Severities: **Error** (fails validation: missing/uncommitted `.meta`, file outside the convention, bad name, bad `.asset.json`),
  **Warn** (missing `.asset.json`, unreferenced file, missing main model), **Legacy** (same problems, but in a legacy location; warn-only).

## Legacy locations (not migrated yet)

Kept in place because builder scripts and scenes use these paths; the tool reports them as Legacy:

- `Art/Models/Kenney`, `Art/Models/Quaternius`, `Art/Models/Player`: flat model packs, snake_case names, no per-asset folder
- `Art/Models/Machines/Sawmill`: folder name differs from the main model name (`Sawmill_Kreissaege`)
- `Art/Textures/{Bark,Foliage,Ground,Lighting,Quaternius}`: third-party names such as `Bark012_1K-JPG_Color`
- `Art/Environment`, `Art/Trees`, `Art/FactoryMachines`, `Art/Vehicles`, `Art/UI`: pre-convention art folders
- Flat `Materials/*.mat` and builder-generated `Prefabs/`, `Data/`: written by `VerticalSliceBuilder` / `JungleEnvironmentBuilder`; flat `Mat_*` is tolerated
- Assets listed in `Docs/AssetMetaBaseline.txt`: committed without `.meta` (GUIDs exist only in local Unity projects). Commit them
  from the project whose GUIDs scenes reference, then delete their lines from the baseline.

To migrate a legacy folder: move it with `git mv` (file and `.meta` together), update the builder path constants, rebuild, check
compile, remove it from `LegacyPrefixes` in `AssetCatalogBuilder.cs`.
