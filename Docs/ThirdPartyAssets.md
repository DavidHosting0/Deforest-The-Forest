# Third-Party Assets

Everything under `Assets/_Project/Art/` that was not made in this repository is CC0 / public domain. Nothing else is bundled. Total size of `Assets/_Project/Art/` is about 17 MB.

## Models: Kenney Nature Kit 2.1

- Source: https://kenney.nl/assets/nature-kit
- Author: Kenney (www.kenney.nl)
- License: Creative Commons Zero (CC0 1.0), http://creativecommons.org/publicdomain/zero/1.0/ (the pack's own `License.txt` is kept in `Assets/_Project/Art/Models/Kenney/`)
- Credit is not required; it is given here anyway.

Used files (FBX, flat-colour materials; the builder replaces the materials with project materials):

| File | Used for |
| --- | --- |
| `tree_default.fbx`, `tree_oak.fbx` | Kept in the project; the playable forest now uses the Quaternius trees below |
| `tree_tall.fbx`, `tree_fat.fbx`, `tree_palmTall.fbx`, `tree_palmDetailedTall.fbx` | Kept as spare Kenney variants |
| `tree_thin.fbx`, `tree_detailed.fbx` | Imported, currently unused spare variants |
| `plant_bush.fbx`, `plant_bushDetailed.fbx`, `plant_bushLarge.fbx`, `plant_flatTall.fbx`, `plant_flatShort.fbx` | Undergrowth (bushes, fern-like plants) |
| `grass_large.fbx`, `grass_leafsLarge.fbx` | Undergrowth (grass) |
| `mushroom_redGroup.fbx`, `mushroom_tanGroup.fbx` | Undergrowth decoration |
| `rock_largeA.fbx`, `rock_largeB.fbx`, `rock_tallA.fbx` | Rocks (solid) |
| `log_large.fbx`, `stump_oldTall.fbx`, `stump_round.fbx` | Fallen logs and stumps (solid) |

## Font: Rajdhani Bold

- Source: https://github.com/google/fonts/tree/main/ofl/rajdhani (Google Fonts)
- Author: Indian Type Foundry
- License: SIL Open Font License 1.1. OFL.txt is kept in Assets/_Project/Art/Fonts/Rajdhani/.
- Used for the interaction prompt (key tile, label, action line). Rajdhani-Bold SDF.asset is the TextMeshPro font asset generated from it by InteractionPromptFont (editor script, run by the scene builder).

## Trees: Quaternius Stylized Nature MegaKit (standard)

- Source: https://quaternius.com/packs/stylizednaturemegakit.html (the free standard zip, also mirrored on OpenGameArt)
- Author: Quaternius
- License: Creative Commons Zero (CC0 1.0). `License_Standard.txt` is kept in `Assets/_Project/Art/Models/Quaternius/`.
- Photogrammetry scans were not used: the free rainforest-scale scans are millions of triangles each and would not run as a forest of 100,000 trees.
- Used files: `CommonTree_1`–`CommonTree_5`, `TwistedTree_1`–`TwistedTree_3`, plus their bark and leaf textures. Leaf masks are packed into an alpha channel when the scene is built.

## Ground textures: ambientCG (archive / unused by TerrainLayers)

- Source: https://ambientcg.com
- Author: ambientCG (Lennart Demes and contributors)
- License: Creative Commons CC0 1.0 Universal, https://docs.ambientcg.com/license/
- Files: 1K-JPG `Color` and `NormalGL` maps remain in `Assets/_Project/Art/Textures/Ground/` for reference. Active TerrainLayer diffuse/normals are the procedural `LP_*` / `LP_*_N` maps (see Generated). Bark012 (trunk albedo and normal) is in `Assets/_Project/Art/Textures/Bark/`. Foliage005 (understory billboard, color plus opacity) is in `Assets/_Project/Art/Textures/Foliage/`.

| Asset | URL | Notes |
| --- | --- | --- |
| Ground037 | https://ambientcg.com/a/Ground037 | Archived; was Phase-1 forest-floor source |
| Moss002 | https://ambientcg.com/a/Moss002 | Archived; was Phase-1 moss source |
| Ground071 | https://ambientcg.com/a/Ground071 | Archived; was Phase-1 mud source |
| Rock030 | https://ambientcg.com/a/Rock030 | Archived; was Phase-1 rock source |
| Bark012 | https://ambientcg.com/a/Bark012 | Tree trunks (still used) |
| Foliage005 | https://ambientcg.com/a/Foliage005 | Forest-floor plants (still used) |

## Player: Kenney Animated Characters Protagonists

- Source: https://kenney.nl/assets/animated-characters-protagonists (mirror used for the zip: OpenGameArt, same CC0 pack)
- Author: Kenney (www.kenney.nl)
- License: Creative Commons Zero (CC0 1.0). `License.txt` is kept in `Assets/_Project/Art/Models/Player/`.
- Used files: `character-medium.fbx`, `idle.fbx`, `walk.fbx`, `run.fbx`, skin `adventurer.png`.

## Generated in this repository

| File | Notes |
| --- | --- |
| `Assets/_Project/Art/Textures/Lighting/Cookie_ForestDapple.png` | Light cookie producing dappled sunlight. Procedurally generated (periodic noise) by the project authors; no third-party content. |
| `Assets/_Project/Art/Textures/Ground/LP_*.png` + `LP_*_N.png` | Kenney-like Voronoi facet TerrainLayer albedo + soft normals. Baked by `tools/generate_lp_ground_textures.py` (no photoreal AmbientCG structure). Bound via `WorldBiomeTerrainBuilder.EnsureTerrainLayers`. |
