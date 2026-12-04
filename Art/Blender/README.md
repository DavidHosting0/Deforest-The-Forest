# De-Forest the Forest — Blender ↔ Cursor workflow

There is **no live Blender↔Cursor plugin sync**. This folder is the handoff point.

## Layout

| Path | Purpose |
|------|---------|
| `deforest_design.blend` | Tree / prop Blender project |
| `deforest_ground_lowpoly.blend` | Clearing ground mesh |
| `deforest_shops_lowpoly.blend` | Camp shop sheds pack |
| `deforest_vehicles_lowpoly.blend` | Garage fleet (driveable) pack |
| `deforest_factory_machines_lowpoly.blend` | Industry factory machines pack |
| `build_factory_machines.py` | Rebuild Kreissäge / Holzspalter / Häcksler / Entrinder FBX |
| `Export/` | Unity-ready FBX |
| `Refs/` | Style refs + pack screenshots |

## Outline (trees)

Tree pack FBX historically included `*_Outline` children; Unity now strips broken outlines at import/prefab time. Shop meshes ship **without** outlines (flat URP mats).

## Pack assets

Evergreen: `Tree_LowPoly_Evergreen(.fbx|_Tall|_Med|_Short|_Dark|_YellowTint)`
Deciduous: `Tree_LowPoly_Deciduous_Orange|Yellow|Ochre`
Props: `Stump_LowPoly`, `Rock_LowPoly`
Ground: `Ground_LowPoly_Clearing`
Shops: `Shop_Tool_LowPoly`, `Shop_Camp_LowPoly`, `Shop_Industry_LowPoly`, `Shop_Garage_LowPoly` (+ `Gar_Gate` child), `Shop_SellBooth_LowPoly`
Vehicles: `Vehicle_*_LowPoly` (7 garage driveables) → also mirrored under `Assets/_Project/Art/Vehicles/`
Factory machines: `Machine_Kreissaege_Station_LowPoly`, `Machine_Holzspalter_LowPoly`, `Machine_Haecksler_LowPoly`, `Machine_Entrinder_LowPoly`
Conveyors: `Conveyor_Straight_LowPoly`, `Conveyor_Curve90_LowPoly`
→ `Assets/_Project/Art/FactoryMachines/` (shop: existing FactoryShopUI only — machines + belts)

## Garage vehicles

| FBX | Catalog id | Tier notes |
|-----|------------|------------|
| `Vehicle_Pickup_Truck_LowPoly` | `pickup_truck` | Early — open ROPS, seat + dash + wheel |
| `Vehicle_Chainsaw_Skidder_LowPoly` | `chainsaw_skidder` | Early-mid — open cage + saw boom |
| `Vehicle_Flatbed_Hauler_LowPoly` | `flatbed_hauler` | Mid — enclosed cab + FPS cockpit |
| `Vehicle_Forest_Harvester_LowPoly` | `forest_harvester` | Mid — enclosed cab + boom head |
| `Vehicle_Heavy_Logging_Truck_LowPoly` | `heavy_logging_truck` | High — enclosed cab + bunks |
| `Vehicle_Feller_Buncher_LowPoly` | `feller_buncher` | High — enclosed cab + claw |
| `Vehicle_Mega_Saw_Crawler_LowPoly` | `mega_saw_crawler` | End — enclosed bridge + dual saws |

Each FBX includes `Seat` + `CargoAnchor` empties. `VehicleVisualFactory` promotes them onto the `VehicleAgent` root so drive camera parents at the driver seat. Hand Cart stays camp-shop / primitive (not garage).

## Shop identity

| FBX | Game wiring |
|-----|-------------|
| `Shop_Tool_LowPoly` | Root = `CampShop` + `CampShop` script (Tool Shop UI) |
| `Shop_Camp_LowPoly` | Root = `UpgradeShop` + `UpgradeStation` (all upgrades) |
| `Shop_Industry_LowPoly` | Root = `IndustryTerminal` + `FactoryShopTerminal` |
| `Shop_Garage_LowPoly` | Root = `Garage` + gate as `LockedVisual` |
| `Shop_SellBooth_LowPoly` | **Not spawned** — empty yellow/red stall removed from VerticalSlice |

No unused Camp landmark; no Prim Axe/Spud/Timber upgrade benches; no unused SellBooth stall.

Wooden sheds, striped roofs, warm interior glow panels, crates/props. Log sell uses the Prim timber **SellZone** wagon (`TIMBER SELL WAGON — DROP LOGS`) at `ShopSellWagonXz`, not the empty SellBooth mesh.

## FBX Unity defaults

Forward **-Z**, Up **Y**, Apply Scalings **FBX All**, Metric unit scale 1.

## Wind sway (idle breeze)

Runtime (preferred): add `DeforestTheForest.TreesAndLogs.TreeWindSway` on the tree root prefab in Unity (~1.3° slow loop). Outline children follow the parent — do not unparent them.

Blender preview: tree `*_Root` empties have subtle rotation drivers. Press **Space** (play) in the Timeline (frames 1–240) to see idle sway. Not baked into FBX; Unity component is the game source of truth.
