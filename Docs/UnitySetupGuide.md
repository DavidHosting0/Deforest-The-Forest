# Deforest the Forest - Unity Editor Setup Guide

The fastest path to a playable vertical slice is one menu item. The manual reference further down is only needed if you want to understand, customise or rebuild a piece by hand.

## Step 1: Run the builder

1. Open the repository folder in **Unity 6.6 (`6000.6.11f1`)**: Unity Hub -> `Add -> Add project from disk` (the repo root contains `ProjectSettings/` and `Packages/`). Unity 6.6 is the target version; the first import takes a while and generates `.meta` files, `ProjectSettings/ProjectSettings.asset` and `Packages/packages-lock.json`. Commit those afterwards. `Packages/manifest.json` enables the built-in Terrain and Terrain Physics modules (`com.unity.modules.terrain`, `com.unity.modules.terrainphysics`) plus audio, UI, particles, animation and physics. Let the package import finish before entering Play Mode, otherwise Unity deletes the Terrain and TerrainCollider.
2. If you have not used TextMeshPro in this project yet, run `Window -> TextMeshPro -> Import TMP Essential Resources` (the builder aborts with a clear error otherwise).
3. Input: nothing to configure. `Packages/manifest.json` references `com.unity.inputsystem`, and all gameplay input goes through `Scripts/Core/GameInput.cs`, which works with Active Input Handling set to **Input System Package (New)**, **Both** or **Input Manager (Old)**. If Unity asks to enable the new input backend and restart after the package import, accept. The builder only aborts if neither backend is active.
4. Run **`Tools -> Deforest -> Build Vertical Slice`**.
5. Open `Assets/_Project/Scenes/VerticalSlice.unity` (the builder leaves it open) and press **Play**.

Play loop: buy an axe at the Tool Shop (`E`), fell a tree, buck the trunk into logs, buy/use the spud (`2`) to debark, carry logs (`E`) into the yellow sell pad, then walk to an upgrade bench (`E`) and buy an upgrade.

### What the builder creates (only when missing)

| Output | Location |
| --- | --- |
| Layers `Player`, `Tree`, `Log`, `Interactable`, `SellZone` (first free user layers, by name) | `ProjectSettings/TagManager.asset` |
| Audio event channel, 2 tree definitions (Jungle Cedar, Mahogany), Starter Axe, Debarking Spud, 4 upgrades | `Assets/_Project/Data/` |
| Placeholder and jungle materials (created with the render pipeline's default lit shader, GPU instancing on) and the procedural rainforest skybox | `Assets/_Project/Materials/` |
| `Log`, `BarkScrap`, `ChopTree_JungleCedar`, `ChopTree_Mahogany`, tool view-models, `UpgradeRowUI`, `WorldSpaceFeedbackText` | `Assets/_Project/Prefabs/` |
| Normalized (1 m tall, pivot at the base) wrapper prefabs of the Kenney models: `ChopVisual_*` (interactive trees), `BgTree_*` (terrain tree prototypes, trunk capsule collider), `Prop_*` (undergrowth) | `Assets/_Project/Prefabs/Environment/` |
| `JungleTerrainData` (1.4 km noise hills, 4 splat layers, several thousand background tree instances) and the four `TerrainLayer` assets | `Assets/_Project/Data/Terrain/` |
| `VerticalSlice` scene: `JungleTerrain`, dappled sun, fog/ambient/skybox settings, `GameManagers`, `SellZone`, `CampShop` (Tool Shop), upgrade benches (axe / spud / timber), `Garage` (unlocks after 12 log stems on the sell pad), `Player` (camera, tool rig, all controllers, `PlayerSpawnGuard`), `HUDCanvas` (main menu, HUD, station upgrade panel, shared tool/garage shop panel), `ForestZones` (progress-unlocked choppable stands), `EventSystem`, 8 camp trees, about 3,600 static `Undergrowth` objects near camp | `Assets/_Project/Scenes/` |

All serialized references are assigned automatically, and the scene is added to Build Settings.

### Re-running and resetting

- The builder does not duplicate layers, data assets or prefabs. It always refreshes the environment prefabs (`ChopVisual_*`, `BgTree_*`, `Prop_*`, `Stump_stump_round`), the `ChopTree_*` prefabs and `JungleTerrainData`, so a second run picks up tree, stump and terrain fixes. The console reports how many items were newly created.
- A `VerticalSlice` scene without a `JungleBuild_v8` object is deleted and rebuilt automatically. Run `Tools -> Deforest -> Build Vertical Slice` once after pulling; do not delete assets by hand first. Later runs leave that scene in place. Play opens on a title card inside the canopy; Play flies the camera into the player's eyes, then the HUD fades in. Humid fog sits in the canopy. The top bar tracks trees cleared toward 100,000, and a terrain tree becomes a real tree you can fell once you walk up to it. Further choppable stands unlock as trees are felled. Garage vehicles spawn with distinct silhouettes; board with `[E]`, drive with WASD, haul logs (Transport) or auto-fell while boarded (Tree-Fell).
- Tools, logs, upgrades and other data assets are left as they are if they already exist. To regenerate one of those, delete that asset and run the menu item again. Deleting a prefab or data asset the scene already references requires deleting the scene too.
- Asset and scene creation is not covered by `Ctrl+Z`. To revert, delete `Assets/_Project/{Data,Materials,Prefabs,Scenes}` and remove the five layers.

## What the builder cannot do (manual steps)

- **TMP Essential Resources** import (above).
- **Layer slots:** if all user layers 8-31 are already taken, the builder warns and falls back to `Default` for that layer. Free a slot in `Project Settings -> Tags and Layers` and delete the generated prefabs and scene to rebuild.
- **Art and audio:** environment art is the CC0 Kenney Nature Kit plus ambientCG ground textures (see `Docs/ThirdPartyAssets.md`); tools, logs and the sell pad are still primitives. Audio cues are empty (all audio slots are null-safe). Create `AudioCueDefinition` assets (`Create -> Deforest The Forest -> Audio -> Audio Cue`) and assign them to the data assets when clips exist.
- **Tags:** only the built-in `Player` and `MainCamera` tags are used; nothing to add.

---

# Manual reference

Use this section to rebuild or extend pieces by hand. Field names match the `[SerializeField]` names in `Assets/_Project/Scripts/`.

## Layers

User layers start at index 8; the builder assigns the next free slot by name, so indices may differ per project. Scripts reference layers only through the `LayerMask` fields below.

| Layer Name | Used By |
| --- | --- |
| `Player` | Player root and CharacterController |
| `Tree` | Tree root and `TrunkPivot` |
| `Log` | `LogPiece` and `BarkScrap` prefabs |
| `Interactable` | Machines, terminals, future world buttons |
| `SellZone` | `SellZone` trigger volume |

`PlayerInteractionController.interactionLayerMask` = `Default | Tree | Log | Interactable`; `ToolController.toolHitMask` = `Default | Tree | Log`. Exclude `Player` and `SellZone` from both. Keep the Player camera on the built-in `MainCamera` tag.

## Create ScriptableObject Assets (`Assets/_Project/Data/`)

Right-click in the Project window -> **Create -> Deforest The Forest -> ...**

### 1. Audio Event Channel
- Path: `Assets/_Project/Data/Audio/AudioEventChannel.asset`
- Menu: `Deforest The Forest/Audio/Audio Event Channel`
- *(Optional)* Create `AudioCueDefinition` assets (`Deforest The Forest/Audio/Audio Cue`) when SFX clips are ready; all audio slots are null-safe.

### 2. Tree Definition (`TreeDef_JungleCedar`)
- Path: `Assets/_Project/Data/Trees/TreeDef_JungleCedar.asset`
- Menu: `Deforest The Forest/Trees/Tree Definition`
- Serialized field values for vertical slice:
  - `treeId`: `"jungle_cedar"` | `displayName`: `"Jungle Cedar"` | `requiredToolTier`: `1`
  - `maxHealth`: `60` | `buckingHealthPerCut`: `20` | `logSegmentCount`: `3` | `logLength`: `2.2`
  - `debarkWorkRequired`: `30` | `baseLogValue`: `15` | `debarkedValueMultiplier`: `1.8` | `barkScrapValue`: `4`
  - `toppleForce`: `8` | `toppleTorque`: `18`
  - `barkMaterial`: brown bark material | `debarkedWoodMaterial`: smooth pale wood material
  - `logPiecePrefab`: assign `Log.prefab` after building the Log prefab

### 3. Tool Definitions (`Assets/_Project/Data/Tools/`)
- Menu: `Deforest The Forest/Tools/Tool Definition`
- **`ToolDef_StarterAxe`**:
  - `toolId`: `"starter_axe"`, `displayName`: `"Starter Axe"`, `category`: `Axe`, `toolTier`: `1`
  - `basePower`: `15`, `baseSwingCooldown`: `0.6`, `hitDelaySeconds`: `0.14`, `hitRange`: `3.2`, `hitSphereRadius`: `0.15`, `staminaCost`: `6`
  - `cameraImpulseStrength`: `0.08`, `viewModelPrefab`: `VM_StarterAxe.prefab`
- **`ToolDef_DebarkingSpud`**:
  - `toolId`: `"debarking_spud"`, `displayName`: `"Debarking Spud"`, `category`: `Debarker`, `toolTier`: `1`
  - `basePower`: `10`, `baseSwingCooldown`: `0.45`, `hitDelaySeconds`: `0.10`, `hitRange`: `3.0`, `hitSphereRadius`: `0.18`, `staminaCost`: `3`
  - `cameraImpulseStrength`: `0.04`, `viewModelPrefab`: `VM_DebarkingSpud.prefab`

### 4. Starter Upgrade Definitions (`Assets/_Project/Data/Upgrades/`)
- Menu: `Deforest The Forest/Economy/Upgrade Definition` (`maxLevel = 0` for continuous non-prestige scaling):

| Asset | `displayName` | `statType` | `effectPerLevel` | `isAdditiveBonus` | `baseCost` | `costGrowthFactor` |
| --- | --- | --- | --- | --- | --- | --- |
| `UpgradeDef_ChopDamage` | Sharper Axe Edge | `ChopDamage` | `0.25` | `false` | `25` | `1.35` |
| `UpgradeDef_DebarkSpeed` | Honed Spud Blade | `DebarkSpeed` | `0.25` | `false` | `35` | `1.35` |
| `UpgradeDef_SwingSpeed` | Lumberjack Rhythm | `SwingSpeed` | `0.15` | `false` | `40` | `1.40` |
| `UpgradeDef_LogValue` | Timber Market Ties | `LogValueMultiplier` | `0.20` | `false` | `60` | `1.45` |

---

## Build Prefabs (`Assets/_Project/Prefabs/`)

### A. `Log.prefab`
1. Create root `Log` on Layer `Log` with a child Cylinder mesh scaled `(0.45, 1.0, 0.45)`.
2. Add `Rigidbody` (`Mass = 12`, `Collision Detection = Continuous`) and `CapsuleCollider`.
3. Add `LogPiece` and assign:
   - `treeDefinition`: `TreeDef_JungleCedar`
   - `logRigidbody`: root `Rigidbody`
   - `logColliders`: log's `CapsuleCollider` (or leave empty to auto-collect children)
   - `logRenderer`: Cylinder's `MeshRenderer`
   - `barkMaterialIndex`: `0`
   - `carryWeight`: `1.0`
   - `audioChannel`: `AudioEventChannel`
4. Save prefab and assign it to `TreeDef_JungleCedar.logPiecePrefab`.

### B. `Tree_JungleCedar.prefab`
1. Create root `Tree_JungleCedar` on Layer `Tree` (no `Rigidbody` on root).
2. Add child `Stump` at `(0, 0.35, 0)`.
3. Add child `TrunkPivot` at `(0, 0.7, 0)` on Layer `Tree`:
   - Add `Rigidbody` (`Mass = 80`, `Is Kinematic = true`).
   - Add `CapsuleCollider` (or convex `MeshCollider` — avoid non-convex `MeshCollider` because the trunk becomes dynamic when felled).
   - Add trunk & canopy visual meshes under `TrunkPivot`.
   - *(Optional)* Add child empty Transforms `CutPoint_0`, `CutPoint_1`, `CutPoint_2` along the trunk for exact buck spawn positions.
4. Add `ChopableTree` on root `Tree_JungleCedar` and assign:
   - `treeDefinition`: `TreeDef_JungleCedar`
   - `trunkPivot`: `TrunkPivot`
   - `trunkRigidbody`: `TrunkPivot`'s `Rigidbody`
   - `stumpObject`: `Stump`
   - `buckCutPoints`: `[CutPoint_0, CutPoint_1, CutPoint_2]` (optional)
   - `buckReadyIndicator`: optional highlight child on `TrunkPivot`
   - `audioChannel`: `AudioEventChannel`

### C. Tool View-Models (`VM_StarterAxe.prefab`, `VM_DebarkingSpud.prefab`)
- Build simple tool shapes oriented forward/up. **Delete all Colliders** on view-model prefabs so they never block raycasts or collide with logs. Assign them to each `ToolDefinition.viewModelPrefab`.

### D. `Player.prefab`
Build this hierarchy (root Layer = `Player`):

```text
Player                           (CharacterController, FirstPersonController,
│                                 PlayerInteractionController, PlayerCarryController, ToolController)
└── CameraPivot                  (Local Pos: 0, 1.65, 0)
    └── CameraShakeTarget        (Local Pos: 0, 0, 0)
        ├── Main Camera          (Tag: MainCamera, Near Clip: 0.05)
        ├── HoldAnchor           (Local Pos: 0, -0.2, 1.5)
        └── ToolRig              (FirstPersonToolRig, Local Pos: 0.32, -0.28, 0.55)
            └── ToolSocket       (Local Pos: 0, 0, 0)
```

Wire component fields:
- **`CharacterController`**: `Height = 1.8`, `Center = (0, 0.9, 0)`, `Radius = 0.4`.
- **`FirstPersonController`**: `cameraPivot = CameraPivot`, `cameraShakeTarget = CameraShakeTarget`.
- **`FirstPersonToolRig`** (on `ToolRig`): `toolSocket = ToolSocket`, `playerController = Player`, `useProceduralSwingFallback = true`.
- **`PlayerCarryController`**: `holdAnchor = HoldAnchor`, `cameraTransform = Main Camera`, `toolRig = ToolRig`, `audioChannel = AudioEventChannel`.
- **`PlayerInteractionController`**: `cameraTransform = Main Camera`, `playerController = Player`, `carryController = Player`, `interactRange = 3.5`, `interactionLayerMask` = `Default | Tree | Log | Interactable` (exclude `Player` and `SellZone`).
- **`ToolController`**: `unlockedTools = [ToolDef_StarterAxe, ToolDef_DebarkingSpud]`, `cameraTransform = Main Camera`, `toolHitMask` = `Default | Tree | Log` (exclude `Player` and `SellZone`), `toolRig = ToolRig`, `playerController = Player`, `carryController = Player`, `audioChannel = AudioEventChannel`.

### E. `SellZone.prefab`
1. Create root `SellZone` on Layer `SellZone` with `BoxCollider` (`Size = (4, 2.5, 4)`, **`Is Trigger = true`**).
2. Add a flat visual depot pad mesh child and an empty child `FeedbackSpawnPoint` at `(0, 1.5, 0)`.
3. Add `SellZone` component: `sellHeldItems = false`, `audioChannel = AudioEventChannel`, `feedbackSpawnPoint = FeedbackSpawnPoint`.

### F. UI Prefabs (`UpgradeRowUI`, `WorldSpaceFeedbackText`, `HUDCanvas`)
1. **`UpgradeRowUI.prefab`**: Horizontal panel with `titleText`, `descriptionText`, `levelText`, `costText` (`TMP_Text`), `iconImage` (`Image`), and `buyButton` (`Button`) wired to `UpgradeRowUI`.
2. **`WorldSpaceFeedbackText.prefab`**: World-space Canvas (scale `0.01`) with a `TMP_Text` child wired to `WorldSpaceFeedbackText.labelText`.
3. **`HUDCanvas.prefab`**: Screen Space Overlay Canvas (`1920x1080` reference resolution) holding:
   - **`GameplayHudController`**: wire `moneyText`, `activeToolNameText`, `activeToolIcon`, `crosshairImage`, `promptContainer`, `interactPromptText`, `toolActionPromptText`, `debarkProgressContainer`, `debarkProgressFill` (`Image Type = Filled`), `debarkProgressText`, `staminaFillImage` (`Image Type = Filled`), `saleToastText`.
   - **`UpgradeMenuUI`** (place on `HUDCanvas` root, NOT on the hidden panel): wire `menuRoot` (`UpgradeMenuPanel`), `rowsContainer` (inside a `VerticalLayoutGroup`), `rowPrefab` (`UpgradeRowUI.prefab`), `balanceText`, `titleText`, `closeButton`, `allowHotkeyToggle = false`. Opened from world `UpgradeStation` benches via `upgradeUiBehaviour`.

---

## Scene Wiring (`Scenes/VerticalSlice.unity`)

1. Create a Terrain (`Default` layer) and a Directional Light. The builder does this in `JungleEnvironmentBuilder` (`Scripts/Editor/`): noise heightmap, flat clearing around the spawn and sell zone at roughly (3, -6), `Fog` exponential squared, trilight ambient, procedural skybox and a dapple light cookie (`Art/Textures/Lighting/Cookie_ForestDapple.png`).
2. Create empty GameObject **`GameManagers`** with:
   - `EconomyManager` (`startingMoney = 0`, `audioChannel = AudioEventChannel`)
   - `UpgradeManager` (`economyManager`, `availableUpgrades` list with the 4 starter upgrades, `audioChannel`)
   - `AudioEventListener` (`audioChannel`, `initialPoolSize = 12`)
   - `SalePopupSpawner` (`economyManager`, `feedbackPrefab = WorldSpaceFeedbackText.prefab`)
3. Place `Player`, `SellZone`, `HUDCanvas`, an `EventSystem` with the `UiInputModuleBootstrap` component (adds the matching UI input module at runtime), and several `ChopTree_JungleCedar` instances in the scene. `Player` needs `PlayerSpawnGuard`, which drops the player onto the terrain at start and respawns it if it falls out of the world.
4. Connect scene manager references:
   - Assign `UpgradeManager` on `Player`'s `FirstPersonController`, `PlayerCarryController`, and `ToolController`.
   - Assign `EconomyManager` and `UpgradeManager` on `SellZone`.
   - Assign `EconomyManager`, `UpgradeManager`, and `Player` components on `GameplayHudController` and `UpgradeMenuUI`.

## Controls Summary (Default Vertical Slice)

| Input | Action |
| --- | --- |
| `W A S D` + `Shift` + `Space` | Move, Sprint (uses Stamina), Jump |
| `1` / `2` or `Mouse Wheel` | Switch tools (`[1]` Starter Axe, `[2]` Debarking Spud) |
| `Left Click` (hold or tap) | Chop/Buck tree (Axe) or Debark log (Debarking Spud) |
| `E` | Pick up log / Drop carried log / Open Tool Shop / Open upgrade bench / Open Garage / Cart attach |
| `Right Click` | Toss carried log forward |
| `F` | Unload cart cargo to hands |
| `Esc` | Close open shop / upgrade panel |
| `F5` / `F6` / `F7` (Editor or Development builds only) | DEV cheats: +$10k cash / +SellZone stems + `raw_log` / spawn log near player |
| `` ` `` then `#money` / `#logs` / `#spawnlog` / `#help` | DEV cheat console (same build guard); also `Tools/Deforest/Dev Cheats` |
| `F8` (Editor or Development builds only) | DEV vehicle cheat toggle: while ON the Garage buys any vehicle for free and ignores garage tier, player level, stem count (Stämme-Zähler) and cash; the legacy Garage terminal also opens without the log-stem unlock. OFF = normal rules |
| `F9` / `F10` | DEV: spawn the selected vehicle ~7 m in front of the player (no cost, no unlock check, registered in the fleet) / select the next catalog vehicle (current pick shown in the bottom hint bar) |
| `#vehicles [on/off]` / `#spawnveh [id or n]` / `#vehicleids` | Console equivalents of F8 / F9 (`#spawnveh log_truck` or 1-based catalog index) / list catalog ids; also `Tools/Deforest/Dev Cheats` menu items |


## Troubleshooting: player cannot walk

All gameplay input is read through `DeforestTheForest.Core.GameInput`. If the player still does not move, open the Console: `[Deforest]` warnings or an `InvalidOperationException` point at the input backend (`Project Settings -> Player -> Other Settings -> Active Input Handling`). Confirm `Packages/manifest.json` imported `com.unity.inputsystem` without errors.

## Art licensing

Every committed third-party asset and its license is listed in `Docs/ThirdPartyAssets.md`.
