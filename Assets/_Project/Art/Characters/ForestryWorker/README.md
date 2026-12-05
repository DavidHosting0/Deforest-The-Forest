# Forestry Worker — Main Playable Character

Tripo-generated stylized forestry worker for **Deforest the Forest**.

## Assets

| Path | Purpose |
|------|---------|
| `ForestryWorker.fbx` | Unity-ready FBX (embedded textures, Mixamo-oriented export) |
| `ForestryWorker_RigNative.fbx` | Native Tripo Unity biped rig FBX |
| `Animations/FW_*.fbx` | 24 separate Humanoid clips (skeleton-only) |
| `Textures/` | Reference + preview stills |

## Runtime note (important)

`VerticalSlice.unity` historically baked a PrefabInstance of legacy `character-medium.fbx` as `PlayerBody`.
`PlayerAvatarBuilder` only runs from **Tools → Deforest → Build Vertical Slice** (or **Player/Swap Scene Player To ForestryWorker**).

On Play, `PlayerSpawnGuard` → `PlayerAvatarRuntime.Ensure` destroys that legacy body and instantiates this ForestryWorker, then zeros head/helmet/neck bones so FPV is never inside a hood/helmet.

## Animator wiring (after Unity reimport)

1. Open project once so FBX reimports (Humanoid + Create From This Model on mesh; **Copy From Other Avatar** on clips → use `ForestryWorker` avatar).
2. Create Animator Controller at  
   `Assets/_Project/Art/Characters/ForestryWorker/ForestryWorker.controller`  
   (or let **Tools → Deforest** player setup rebuild via `PlayerAvatarBuilder`).
3. Recommended states / params (loop where marked):

| State | Clip | Loop | Param / notes |
|-------|------|------|---------------|
| Idle | `FW_Idle` | yes | default |
| Walk | `FW_Walk` | yes | `Moving` |
| Run | `FW_Run` | yes | `Moving` + `Sprinting` |
| Sprint | `FW_Sprint` | yes | optional faster sprint layer |
| WalkBack | `FW_WalkBack` | yes | blend / `MoveY < 0` |
| TurnLeft / TurnRight | `FW_TurnLeft` / `FW_TurnRight` | no | turn-in-place |
| Jump | `FW_Jump` | no | `Jump` trigger |
| Land | `FW_Land` | no | after jump |
| PickUp | `FW_PickUp` | no | interact |
| CarryLog | `FW_CarryLog` | yes | while carrying |
| PlaceLog | `FW_PlaceLog` | no | release carry |
| Axe | `FW_Axe` | yes/cycle | chop |
| Chainsaw | `FW_Chainsaw` | yes | sawing |
| OperateMachinery | `FW_OperateMachinery` | yes | factory |
| OpenDoor / CloseDoor | `FW_OpenDoor` / `FW_CloseDoor` | no | doors |
| Crouch | `FW_Crouch` | hold/loop | crouch |
| Kneel | `FW_Kneel` | hold | kneel |
| Sit | `FW_Sit` | hold | sit |
| Wave | `FW_Wave` | no | emote |
| Celebrate | `FW_Celebrate` | no | emote |
| LiftHeavy | `FW_LiftHeavy` | no | alternate pick/carry |

4. Hook points in code:
   - `PlayerAvatarBuilder.Attach` prefers this folder over legacy Kenney adventurer.
   - `PlayerAvatar` drives `Moving` / `Sprinting` and poses the right arm for the first-person tool rig.
   - Bone aliases try Unity Humanoid names (`RightUpperArm` / `RightLowerArm` / `RightHand`) then legacy Kenney names.

## Unity note

Do **not** open Unity from the cloud agent. After desktop sync: open project once for reimport, then Play VerticalSlice.

## Tripo provenance (abbrev.)

- Reference: `media/forestry-worker-reference.png`
- Primary game mesh: Smart Mesh Nexus-v2 → texture extreme → Unity biped rig
- HD detailed path kept as quality source for texture/segment stages
