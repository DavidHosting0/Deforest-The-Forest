# Wind sway preview

## Unity
1. Import a tree FBX from `Art/Blender/Export/` (keep outline child).
2. Add component **Tree Wind Sway** (`TreeWindSway`) to the root.
3. Enter Play Mode — idle ~1.3° breeze. Tweaks: Max Angle Degrees, Speed.

## Blender
Open `deforest_design.blend`, play the Timeline (1–240). Tree roots use rotation drivers for a subtle preview. Game sway is the Unity component (not FBX-baked).
