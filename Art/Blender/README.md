# De-Forest the Forest — Blender ↔ Cursor workflow

There is **no live Blender↔Cursor plugin sync**. This folder is the handoff point.

## Layout

| Path | Purpose |
|------|---------|
| `deforest_design.blend` | Main Blender project |
| `Export/` | Unity-ready FBX (mesh + `_Outline` child) |
| `Refs/` | Style ref + pack screenshots |

## Outline

Each asset FBX includes a child `*_Outline` mesh (inverted-hull Solidify, flipped normals, black material, backface cull) for the logging-camp cel look. Freestyle is enabled in the .blend for Blender preview renders.

## Pack assets

Evergreen: `Tree_LowPoly_Evergreen(.fbx|_Tall|_Med|_Short|_Dark|_YellowTint)`
Deciduous: `Tree_LowPoly_Deciduous_Orange|Yellow|Ochre`
Props: `Stump_LowPoly`, `Rock_LowPoly`

## FBX Unity defaults

Forward **-Z**, Up **Y**, Apply Scalings **FBX All**, Metric unit scale 1.

## Wind sway (idle breeze)

Runtime (preferred): add `DeforestTheForest.TreesAndLogs.TreeWindSway` on the tree root prefab in Unity (~1.3° slow loop). Outline children follow the parent — do not unparent them.

Blender preview: tree `*_Root` empties have subtle rotation drivers. Press **Space** (play) in the Timeline (frames 1–240) to see idle sway. Not baked into FBX; Unity component is the game source of truth.
