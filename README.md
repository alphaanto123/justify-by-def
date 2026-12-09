# FFXIV Dalamud plugins

Two plugins for Final Fantasy XIV, built on [Dalamud](https://github.com/goatcorp/Dalamud) (API 15, .NET 10). Both share one modern design and one layout editor.

| Plugin | What it does |
|---|---|
| [Simplify](Simplify) | A modular UI toolkit: build your own interface from custom components. |
| [Immersify](Immersify) | Hold a key to walk instead of run, plus an optional action camera. |

## Simplify

**Custom HUD components**
- Hotbars: classic (12×1 to 1×12) or combined with HP/MP, limit break and EXP, with press flash and proc highlight
- Vitals as bars or ring, with shield, damage trail and low-HP warning
- Experience bar with level and rested bonus
- Target, focus target and target-of-target, cast bar, party list and enemy list
- Status effects, main menu bar, quest list and chat with channel tabs and colours

**Replaced and enhanced windows**
- Character with gear, item level and attributes, armoury chest with upgrade hints, inventory, saddlebag, currencies and key items, all searchable
- Journal with rewards, plus quest accept and complete windows
- Collections: mounts, minions, emotes, facewear, orchestrion, fashion accessories, curiosities
- Logs: achievements, recipes, gathering, fish guide, sightseeing, aether currents, blue magic
- Social and more: friends, free company, linkshells, blacklist, timers, actions
- Yes/no and number dialogs in the same style
- Each window can stay original, be replaced, or be hidden

**Map, minimap and compass**
- Zoomable world map with colour themes, frames and place-name styles
- Minimap (round or square) and a compass bar with quest and target markers
- Hover preview cards for quests, markers and status effects
- Height arrows for targets above or below you
- Route display to a marked target: uses [vnavmesh](https://github.com/awgil/ffxiv_navmesh) if installed, otherwise an approximate path across the map. It only shows the way and never moves your character.

**Design and layout**
- One shared layout editor: move, resize, grid, snapping, lock and docking of components
- Saved layouts and presets
- Colours, gradients, sizes and fonts, set globally or per component
- Smooth animations for every interaction
- Full gamepad navigation in all windows
- Custom hotkeys
- German and English

**Commands:** `/simplify` (settings), `/simplify layout`, `/simplify map`, `/simplify minimap`, `/simplify compass`, `/simplify journal`, `/simplify hudlayout`, `/simplify on|off`

## Immersify

- Hold a key to walk (default Shift), or invert it so the key switches between walking and running, also during autorun
- Double-tap the key to sprint
- Never interferes while typing in chat, and optionally not when Ctrl or Alt is held
- Action camera: the camera follows the mouse, with an adjustable crosshair and interaction icons on NPCs and objects. Toggle it with Caps Lock. Hold Alt to free the mouse. It pauses automatically in dialogs, cutscenes and menus.
- FPS limiter per situation: dialogs, cutscenes, combat, crafting, duties, GPose, housing and more
- Any key or mouse side button can be assigned
- German and English

**Commands:** `/immersify` (settings), `/immersify on|off|toggle`, `/immersify cam`, `/immersify fps on|off`, `/immersify layout`

## Building

Requires the .NET 10 SDK and a Dalamud dev environment (XIVLauncher with Dalamud installed).

```
dotnet build Simplify -c Release
dotnet build Immersify -c Release
```

The shared design code lives in `Shared/SharedUi` and is compiled into both plugins.

## License

MIT, see [LICENSE](LICENSE).
