# Environment Tree Assets (`Deforest the Forest`)

Low-poly flat-shaded tree assets generated from reference illustrations using Tripo Studio (`smart_mesh`, `Nexus-v2.0-20260801`, triangle output, `face_limit: 6000`, `texture_quality: "standard"`, `pbr: false`), plus locally recolored seasonal foliage variants and vertex-derived hitbox specs.

- **Total Tripo tasks used:** 18 (9 `image_to_model` + 9 `export_model` FBX zip; 0 retries)
- **Tripo credits:** Not reported by the Tripo MCP tool responses
- **Unity `.meta` files:** Intentionally omitted (to be imported in Unity on PC)

## Directory Convention

Each `<TreeId>` lives at `Assets/_Project/Art/Models/Environment/Trees/<TreeId>/`:

```text
<TreeId>/
  <TreeId>.fbx
  <TreeId>.glb
  <TreeId>_collider.json
  Textures/
    <TreeId>_basecolor.png
  Variants/
    <TreeId>_basecolor_summer_green.png
    <TreeId>_basecolor_autumn_orange.png
    <TreeId>_basecolor_autumn_red_gold.png
    <TreeId>_basecolor_deep_dark_green.png
```

## Tree Inventory & Tripo Provenance

| Tree ID | Rec. Height (m) | Triangles | Vertices | Tripo `image_to_model` Task ID | Tripo Model ID | Tripo `export_model` Task ID | Tripo Export ID |
| --- | ---: | ---: | ---: | --- | --- | --- | --- |
| `oak_branching` | 9 | 6,022 | 8,415 | `01a240dc-7362-747e-8547-e50e1aa96343` | `01a240dd-0213-7d55-9e1d-21c051690b91` | `01a240dd-f6a2-7bb7-b8d9-eda3146bf9fc` | `01a240de-0064-713b-8819-52f613653a73` |
| `ball_round` | 7 | 6,185 | 7,424 | `01a240de-bdcf-70c9-aa83-abe4f6e00865` | `01a240df-81c3-76ce-9d63-dcba4207f02e` | `01a240df-e053-71cc-9d4f-8530fec8be4f` | `01a240df-f2c1-7678-bfea-5b67db1a92fe` |
| `layered_cloud` | 10 | 6,176 | 7,477 | `01a240de-c0c4-7613-88f3-bdae09f26c61` | `01a240df-7789-740b-b525-eef0ef11b252` | `01a240df-e3e4-77eb-91c9-dbd533e9e1a3` | `01a240df-fbd1-7109-a15c-54ad6b3dc04b` |
| `chunky_pointed` | 8 | 6,713 | 9,166 | `01a240de-c6b1-740c-8b75-f8e47e9095ad` | `01a240df-7b5b-78c9-a278-0cdc773232ea` | `01a240df-e54f-77cf-8262-df1c84da82bf` | `01a240df-f8e8-77e7-a1f8-4e940e4a3de6` |
| `broad_round` | 8 | 5,983 | 7,392 | `01a240df-d0a8-749f-b8b7-ae5eb17345ed` | `01a240e0-742b-7993-8b41-ac31f75fc6fa` | `01a240e0-d435-799d-8b7c-018d417cebc5` | `01a240e0-ebb6-70bc-abf3-e9cc9f410c2d` |
| `sequoia_tall` | 28 | 5,363 | 7,083 | `01a240df-d466-7494-82d1-cf9cbd04ed96` | `01a240e0-5111-7796-82eb-2c4a95a034c9` | `01a240e0-d684-7d1d-877c-32e58331a521` | `01a240e0-e3f9-78a3-8da6-6d1303c28333` |
| `bushy_dense` | 7 | 6,843 | 6,924 | `01a240df-d7e1-735a-8a72-731cd242f48f` | `01a240e1-34ad-7077-82fe-e2ad9099e21c` | `01a240e1-7fcb-7308-9a82-646514eadf50` | `01a240e1-8d0d-74ef-8c07-62acbd19d16e` |
| `windswept_lean` | 8 | 5,990 | 4,204 | `01a240e0-cc7c-7ca6-814f-f83d8406da24` | `01a240e1-5c85-7a82-b558-579b30dc3ee6` | `01a240e1-812e-738d-99c4-3fa067c1b851` | `01a240e1-9404-7a87-91c3-8b650de83772` |
| `oval_tall` | 11 | 6,000 | 4,228 | `01a240e0-cf5d-71bb-8834-64018cc8b1fd` | `01a240e1-5a36-7991-b905-88725339d575` | `01a240e1-8272-75db-bae2-30ee3be5fe7e` | `01a240e1-9371-7a71-a56c-3e25dcd7b460` |

## Variant Naming

All base color textures are `2048x2048` PNGs. Variants are generated locally (zero Tripo credits) by hue-masking green foliage (`H` in `[50 deg, 175 deg]` with smooth feathering `[50 deg, 62 deg]`, `S > 0.10`) while preserving brown trunk/branch pixels untouched:

- `summer_green`: `<TreeId>_basecolor_summer_green.png` — original Tripo base color palette
- `autumn_orange`: `<TreeId>_basecolor_autumn_orange.png` — warm bright orange autumn canopy
- `autumn_red_gold`: `<TreeId>_basecolor_autumn_red_gold.png` — crimson-to-gold gradient preserving facet lightness variation
- `deep_dark_green`: `<TreeId>_basecolor_deep_dark_green.png` — deep rich evergreen / dense forest green

## Mesh & Collider Spec (`<TreeId>_collider.json`)

- **Orientation & Pivot:** Y-up, bottom of mesh at `y = 0.0` (matching both `.fbx` and `.glb`).
- **GLB format:** Decompressed (`EXT_meshopt_compression` removed) and dequantized (`KHR_mesh_quantization` removed) via `@gltf-transform` for direct engine/tool compatibility.
- **Native Scale:** Each model is ~`0.9995` native units tall; multiply by `scale_to_ingame_m` (approx. `recommended_ingame_height_m`) in Unity prefab setup to match real-world metres.
- **Collider fields (in model units):**
  - `trunk_radius`: area/slice-averaged radius of the lowest 25% of trunk geometry
  - `trunk_height`: height from `y = 0` up to where the foliage canopy begins
  - `trunk_center_offset_xz`: mean `[x, z]` center of the trunk relative to the model origin
  - `trunk_base_xz` / `trunk_top_xz`: `[x, z]` axis centers at base and canopy junction (captures trunk tilt, especially for `windswept_lean`)
  - `trunk_segments`: 3 capsule segments (`start`, `end`, `center`, `radius`, `height`) tracing the trunk axis
  - `canopy_bounds`: `center`, `size`, `min`, `max`, and bounding `sphere_radius`
  - `total_bounds`: full mesh `center`, `size`, `min`, `max`
  - `recommended_ingame_height_m`, `model_units_height`, `scale_to_ingame_m`, `triangle_count`, `vertex_count`
