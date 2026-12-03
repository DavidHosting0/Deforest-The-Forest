# De-Forest the Forest — Blender ↔ Cursor workflow

There is **no live Blender↔Cursor plugin sync**. This folder is the handoff point.

## Layout

| Path | Purpose |
|------|---------|
| `deforest_design.blend` | Main Blender project (keep `.blend` here) |
| `Export/` | Drop folder for Unity-ready FBX |
| `Refs/` | Style refs + pack screenshots |

## Workflow

1. **Save** your work in this folder (`deforest_design.blend` or a new `.blend` next to it).
2. **Export** via **File → Export → FBX (.fbx)** into `Export\` (e.g. `Export\tree_stump.fbx`).
3. In the Cursor chat for this project, tell the agent: **import X.fbx** (use the real filename).

## Hero / pack assets (current)

Evergreen:
- `Export/Tree_LowPoly_Evergreen.fbx` (hero)
- `Export/Tree_LowPoly_Evergreen_Tall.fbx`
- `Export/Tree_LowPoly_Evergreen_Med.fbx`
- `Export/Tree_LowPoly_Evergreen_Short.fbx`
- `Export/Tree_LowPoly_Evergreen_Dark.fbx`
- `Export/Tree_LowPoly_Evergreen_YellowTint.fbx`

Deciduous autumn:
- `Export/Tree_LowPoly_Deciduous_Orange.fbx`
- `Export/Tree_LowPoly_Deciduous_Yellow.fbx`
- `Export/Tree_LowPoly_Deciduous_Ochre.fbx`

Props:
- `Export/Stump_LowPoly.fbx`
- `Export/Rock_LowPoly.fbx`

Optional outline (hero only): `Export/Tree_LowPoly_Evergreen_Outline.fbx`

Style ref: `Refs/lowpoly-logging-style.jpg`

## Recommended FBX settings (Unity)

- Forward: **-Z**
- Up: **Y**
- Apply Scalings: **FBX All**
- Scale: Metric, Unit Scale = 1
