# UI Theme Guide (Vehicle GUI = source of truth)

All in-game GUIs share the **Garage / vehicle** look: deep forest panels, mint rims, gold primary actions, wood accents, teal section captions.

## Canonical APIs

| Use for | API |
| --- | --- |
| Colors, button color blocks, dressing scene panels | `DeforestTheForest.UI.UiTheme` |
| Runtime builders (rounded panels, rows, tabs, bars, icons, modals) | `DeforestTheForest.UI.Vehicle.GarageUiKit` + `GarageModalShell` |
| Restyle existing HUDCanvas children without a slice rebuild | `UiThemeApplier.ApplyToHudCanvas(canvasTransform)` |

`GarageUiKit` palette fields alias `UiTheme` so vehicle screens and the rest of the game stay in lockstep.

## Rules for new GUIs

1. **Prefer runtime build** with `GarageUiKit` / `GarageModalShell` (same path as catalog, fleet, diesel terminal).
2. **Do not invent new greens/golds** — use `UiTheme` / `GarageUiKit` constants.
3. **Primary CTA** = gold fill + dark label (`NewActionButton` / `UiTheme.StyleButton(..., primary: true)`).
4. **Secondary / close** = dark row fill + light label.
5. **Section headers** = teal uppercase (`UiTheme.StyleCaption` or `GarageUiKit.Teal`).
6. **Modals** = backdrop + striped/bolted panel (`GarageUiKit.Panel(..., stripe: true, bolts: true)` or `UiTheme.DressModalPanel`).
7. **HUD chips** = `UiTheme.DressHudCard` (fill + rim, optional stripe).
8. Keep **German** player-facing strings unless the existing screen is already localized otherwise.
9. **Interact prompts** = compact dark badge + **cyan keychip** (`InteractionPromptUI` / `PromptContainer`, ~220×40, anchored ~y −218 near hotbar). Short uppercase label; optional secondary line. Never dump boarded vehicle help into center HUD — that lives on `VehicleHudOverlay` keybind footer.
10. **Vehicle dash** = dense bottom-right `VehicleHudOverlay` (~312×152): name, mode badge, gold km/h, neon diesel, cargo/work, muted micro-binds. No persistent `ControlsHint` legend.
11. **Top-left cluster** = one `HudStatusCluster` frame: minimap above, compact CashCard strip (`$` / LV / XP / felled) below. Runtime via `UiThemeApplier.ApplyTopLeftCluster`.
12. **Hotbar** = true bottom-center (`PlayerHotbarUI`); always **9 square frames** (empty wells visible); neon emerald selected rim; drag slots to rearrange (`ToolController.SwapUnlockedTools`); keys **1–9**; lifted above bottom debug strip (~y 56). Hide while inventory open or boarded.
13. **Equipped chip** = compact BR `ToolCard` (`AUSRÜSTUNG`) on foot only — hide while boarded (dash owns BR) or inventory/map open.


## Inventory & hotbar

- **Tab** toggles `PlayerInventoryUI` (tools from `ToolController`, resources / placeables from `GameManager` + garage/factory stock).
- Layout (Minecraft-survival structure, GarageUiKit chrome): **one centered inventory sheet**, equal square **9-col grid** (tools + lager together), **compact selection line** (no permanent `GarageDetailView`), bottom **hotbar 1–9** on the same sheet (drag-rearrangeable). No truncated category pills; sheet panels without bolt/screw clutter.
- **Neon emerald** (`UiTheme.InventorySelectionRim` / `InventorySelectionFill`, aliased on `GarageUiKit`) = selected grid cell / active hotbar rim. **Gold** stays garage buy / money CTAs and quantity chips.
- Selection line: DE name + short desc (`InventoryPresentation`), CTA `Ausrüsten` / `Aktiv` / `Platzieren`; hover tooltip on slots.
- **Hotbar** (`PlayerHotbarUI`) mirrors the same slot order; **1–9** / scroll / click / drag-rearrange go through `ToolController`.
- German labels + procedural fallback icons live in `InventoryPresentation` (real umlauts: Hände, Ausrüsten, Säge, …).
- Both self-bootstrap on `GameplayHudController` Start if missing from the scene.

## Scene rebuild note

`VerticalSliceBuilder` stamps inventory/hotbar onto `HUDCanvas` and uses theme colors for new shop/HUD chrome. Existing scenes pick up the look via `UiThemeApplier` + runtime inventory/hotbar components.
