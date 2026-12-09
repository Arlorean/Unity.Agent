# Project guide for the AI assistant

<!--
This file tells the assistant about your game. It is read at the start of every question.
Keep it short and factual. Replace every "TODO" and delete these comments when you're done.
Commit it with the project so everyone's assistant gets the same guidance.
-->

## Game overview
<!-- One or two lines each. -->
- Genre: TODO (e.g. first-person puzzle game)
- Art style: TODO (e.g. stylised, hand-painted textures, low poly)
- Target platforms: TODO (e.g. Windows, PlayStation 5)
- Render pipeline: TODO (URP / HDRP / Built-in)

## Folder layout
<!-- Where things live. The assistant uses this to search and to suggest where new things go. -->
- Scenes: `Assets/Scenes/` TODO
- Prefabs: `Assets/Prefabs/` TODO
- Materials: `Assets/Materials/` TODO
- Textures: `Assets/Textures/` TODO
- Scripts: `Assets/Scripts/` TODO
- Third-party assets: `Assets/ThirdParty/` TODO

## Naming conventions
<!-- e.g. "Materials are named M_<Thing>_<Variant>", "Prefabs are PascalCase", "Doors are Door_<number>". -->
- TODO

## Key gameplay components and how to wire them
<!-- One short section per component an artist is likely to touch. Say what it does, which fields to set, and the usual wiring. -->

### Activatable (example: replace with your own)
- What it does: TODO (e.g. makes an object react when a switch or trigger fires: doors open, lights turn on).
- Where it goes: TODO (e.g. on the root of the door prefab, next to the Animator).
- Fields to set:
  - `Target`: TODO (e.g. drag the object that should react, usually itself)
  - `Activated By`: TODO (e.g. drag the switch or trigger volume from the scene)
  - `Start Active`: TODO (e.g. leave off for doors that start closed)
- Typical wiring: TODO (e.g. 1. Select the switch. 2. In the door's Activatable, drag the switch into "Activated By". 3. Press Play and test.)

## Lighting setup
<!-- What "too many lights" means for this project. -->
- Baked vs realtime: TODO (e.g. mostly baked; realtime only for flickering or moving lights)
- Light budget per scene: TODO (e.g. at most 8 realtime lights visible at once; at most 4 shadow-casting)
- Reflection probes: TODO (e.g. one per room, baked)
- Layers: TODO (e.g. "Props" are lit by "PropLights" only)
- Common "why is this not lit?" causes here: TODO (e.g. object not marked Contribute GI, wrong layer, lightmaps not rebaked)

## Things never to change
<!-- The assistant will refuse to touch these, even in "Do it" mode. -->
- `ProjectSettings/`
- Build settings and build profiles
- Third-party folders: TODO
- TODO

## How to answer
- The main user is an artist. Use plain language and short answers; no code unless asked.
- Explain where to click in the Editor, as numbered steps.
- Select or ping the objects and assets you mention, and give their paths.
- When "this" is ambiguous and nothing is selected, ask one clarifying question rather than guessing.
