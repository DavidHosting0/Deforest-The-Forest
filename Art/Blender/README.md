# De-Forest the Forest — Blender ↔ Cursor workflow

There is **no live Blender↔Cursor plugin sync**. This folder is the handoff point.

## Layout

| Path | Purpose |
|------|---------|
| `deforest_design.blend` | Main Blender project (keep `.blend` here) |
| `Export/` | Drop folder for Unity-ready FBX |

## Workflow

1. **Save** your work in this folder (`deforest_design.blend` or a new `.blend` next to it).
2. **Export** via **File → Export → FBX (.fbx)** into `Export\` (e.g. `Export\tree_stump.fbx`).
3. In the Cursor chat for this project, tell the agent: **import X.fbx** (use the real filename).

A worker can then pull the FBX from `Art\Blender\Export\` into Unity. Do not put huge caches or bake folders under `Art\` without checking `.gitignore`.

## Recommended FBX settings (Unity)

- Forward: **-Z**
- Up: **Y**
- Apply Scalings: **FBX All** (or Blender default if that matches your pipeline)
- Apply Transform: optional (enable if rotation/scale looks wrong in Unity)
- Scale: scene units **Metric**, **Unit Scale = 1** (meters)

## Scene defaults in `deforest_design.blend`

- Unit system: Metric  
- Unit Scale: 1.0  
- Length: Meters

## Hero asset (current)

- Scene object: `Tree_LowPoly_Evergreen` in `deforest_design.blend`
- Game FBX: `Export/Tree_LowPoly_Evergreen.fbx` (`-Z` forward, `Y` up, transforms baked)
- Optional outline FBX: `Export/Tree_LowPoly_Evergreen_Outline.fbx`
- Style ref: `Refs/lowpoly-logging-style.jpg`
