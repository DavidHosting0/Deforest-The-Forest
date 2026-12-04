# Deforest the Forest

A 3D first-person incremental/tycoon jungle logging game built in Unity (continuous linear/exponential progression, no prestige).

## Quick Start

1. **Everyone (including Carlo):** install the git hook once per clone: `powershell -ExecutionPolicy Bypass -File tools/install-git-hooks.ps1` (or `bash tools/install-git-hooks.sh`). It blocks commits whose assets lack their `.meta` files; see [Asset system](Assets/_Project/ASSETS.md).
2. Open the repository folder as a project in **Unity 6.6 (`6000.6.11f1`)** via Unity Hub (`Add -> Add project from disk`). Import TMP Essential Resources (input needs no setup). Third-party art is listed in `Docs/ThirdPartyAssets.md`.
3. Run **`Tools -> Deforest -> Build Vertical Slice`** to generate the layers, data assets, prefabs and a fully wired `VerticalSlice` scene.
4. Press Play.

## Core Gameplay Loop

1. **Fell** standing jungle trees with your axe (with hit sway, camera punch, and physics toppling).
2. **Buck** fallen trunks into physical logs.
3. **Debark** raw logs with your debarking spud/drawknife for a high value multiplier and optional bark scraps.
4. **Carry & Sell** logs at the Sell Zone for continuous cash scaling.
5. **Upgrade & Automate** tool power, swing speed, debark efficiency, log value, and mid/late-game logging machines.

## Repository Layout

- `Assets/_Project/Scripts/` — Modular C# codebase organized by namespace:
  - `Core/` (`DeforestTheForest.Core`) — Decoupled interfaces, hit payloads, stat snapshot, currency formatting
  - `Player/` (`DeforestTheForest.Player`) — First-person controller, raycast interaction, log carry/drop, held tool rig
  - `Tools/` (`DeforestTheForest.Tools`) — `ToolDefinition` ScriptableObject & `ToolController`
  - `TreesAndLogs/` (`DeforestTheForest.TreesAndLogs`) — `TreeDefinition`, `ChopableTree`, `LogPiece`, `BarkScrap`
  - `EconomyAndUpgrades/` (`DeforestTheForest.EconomyAndUpgrades`) — `UpgradeDefinition`, `EconomyManager`, `UpgradeManager`, `SellZone`
  - `Machines/` (`DeforestTheForest.Machines`) — `MachineDefinition`, `IMachine`, `MachineBase`, `AutoDebarkerMachine`
  - `UI/` (`DeforestTheForest.UI`) — HUD prompts/bars, toggleable Upgrade Menu, floating world-space sale feedback
  - `Audio/` (`DeforestTheForest.Audio`) — `AudioCueDefinition`, `AudioEventChannel`, pooled `AudioEventListener`
  - `Editor/` (`DeforestTheForest.EditorTools`) — `VerticalSliceBuilder`, the `Tools/Deforest/Build Vertical Slice` menu item
- `Docs/` — Architecture and Editor setup documentation.

## Documentation

- [System Architecture](Docs/Architecture.md) — Folder layout, namespace dependency graph, ScriptableObjects, events/interfaces, and UI design.
- [Agent rules](AGENTS.md) — Hard rule: every asset is committed with its `.meta`.
- [Asset system](Assets/_Project/ASSETS.md) — Where assets go, naming rules, Tripo ids, pre-commit checklist; the generated index is `Assets/_Project/ASSET_CATALOG.md` (`Tools -> Deforest -> Rebuild Asset Catalog`).
- [Unity Editor Setup Guide](Docs/UnitySetupGuide.md) — Builder menu item first, then the manual reference for Layers, ScriptableObjects, Prefabs, Inspector wiring, and controls.
