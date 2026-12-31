<div align="center">

<h1>SmartBlocks</h1>

<p>Visual IF, DELAY, and THEN flight automation computer attached to every ModuleCommand part in Kerbal Space Program 1.12.5 with a zero-allocation uGUI editor and 10 Hz centralized evaluation.</p>

<p>
  <img src="https://img.shields.io/badge/KSP-1.12.5-0f172a?style=flat-square" alt="KSP 1.12.5">
  <img src="https://img.shields.io/badge/version-1.0.0-0284c7?style=flat-square" alt="Version 1.0.0">
  <img src="https://img.shields.io/badge/.NET-4.7.2-1e293b?style=flat-square" alt=".NET 4.7.2">
  <img src="https://img.shields.io/badge/ModuleManager-required-334155?style=flat-square" alt="ModuleManager required">
  <img src="https://img.shields.io/badge/license-MIT-15803d?style=flat-square" alt="License MIT">
</p>

<p>
  <a href="#overview">Overview</a> |
  <a href="#conditions-and-actions">Conditions and actions</a> |
  <a href="#editor-and-part-picker">Editor and part picker</a> |
  <a href="#execution-engine-and-persistence">Execution engine</a> |
  <a href="#installation">Installation</a> |
  <a href="#building-from-source">Build</a>
</p>

</div>

## Overview

SmartBlocks attaches `ModuleSmartBlocks` to every `ModuleCommand` part through a single ModuleManager patch. It replaces dedicated trigger-box part mods such as SmartParts without adding extra physical parts to a rocket. Open the program editor from any crew pod or probe core Part Action Window in the VAB, the SPH, or flight to build `IF`, `DELAY`, and `THEN` programs across 12 sensor conditions and 10 vessel actions.

`ModuleSmartBlocks` implements neither `Update` nor `FixedUpdate`, so unprogrammed command pods cost `0.000 ms` per frame. A single flight-scene `SmartBlocksManager` evaluates only active armed programs at `10 Hz` using a per-vessel `VesselTelemetryCache`. Inside the final `0.25 s` of any countdown delay, the scheduler switches to per-physics-frame precision.

| Property | Value |
|---|---|
| Target game | Kerbal Space Program 1.12.5 |
| Runtime framework | .NET Framework 4.7.2 |
| Hard dependency | `ModuleManager` only. Zero Harmony, ClickThroughBlocker, or ToolbarControl requirements |
| Sensor conditions | 12 types supporting `ALL` and `ANY` matching |
| Automated actions | 10 types including direct part actions and 20-channel cross-vessel radio |
| Built-in templates | 5 one-click starter programs |
| Idle flight cost | `0.000 ms` CPU and `0 B` heap allocation |

## Conditions and actions

```mermaid
flowchart LR
    Cond[12 IF Conditions\nALL or ANY match] --> Delay[Optional DELAY\nSeconds or minutes\nPersisted across F5/F9]
    Delay --> Warp[Optional Auto-Stop Warp]
    Warp --> Act[10 THEN Actions\nStage, AG, Throttle, SAS,\nPart Action, Radio, Flow]
    Act --> Mode{Execution mode}
    Mode -->|Once| Done[Program Done]
    Mode -->|AutoReset| Wait[WaitingReset until conditions clear]
    Wait --> Cond
```

### Twelve `IF` condition types

Every condition evaluates live against `VesselTelemetryCache` and supports edge-crossing operators `CrossUp`, `CrossDown`, and `CrossEither`, or level operators `Above` and `Below` where applicable.

| Category | Condition | Modes, scopes, and thresholds |
|---|---|---|
| Common | `Altitude` | `AGL` or `ASL` in `m` or `km` with cross-up, cross-down, cross-either, above, or below triggers. |
| Common | `Resource` | `Active Stage`, `Entire Vessel`, or `Specific Part`. Discovers every `PartResourceLibrary` resource dynamically across Stock, RSS, CryoTanks, Far Future Technologies, and Community Resource Pack, ignores zero-capacity phantom B9 tanks, and checks `Empty` at `<= 1e-5` units, `Below %`, `Above %`, `Draining Below %`, or `Filling Above %`. |
| Common | `SRB Monitor` | `Active Stage` or `Specific Part`. Triggers on `Flameout / Empty`, `Thrust <= Weight`, or `Thrust < %`. |
| Common | `Speed` | `Surface`, `Vertical`, `Horizontal`, or `Orbital` speed in `m/s` or `km/s`. |
| Common | `Orbit` | `Apoapsis`, `Periapsis`, `Time to Ap`, or `Time to Pe`. |
| Common | `Flight Event` | `On Stage Fired`, `Stage Number ==`, `On AG Triggered`, `On Vessel Split`, `On Part Detached`, or `MET >=`. |
| Advanced | `Atmosphere` | `In Vacuum`, `In Atmosphere`, `Dyn Press > kPa`, or `Dyn Press < kPa`. |
| Advanced | `Situation` | `Prelaunch`, `Flying`, `Sub-Orbital`, `Orbiting`, `Escaping`, `Landed`, `Splashed`, or `Landed/Splashed`. |
| Advanced | `CommNet` | `Connected (KSC)`, `KSC Link Lost`, `Total Loss`, or `Any Signal`. |
| Advanced | `Proximity` | Distance to `Target Vessel` or any vessel listening on `Radio Ch 1` through `20` within `2,500 m`. |
| Advanced | `Radio Signal` | Receives a cross-vessel trigger over `Ch 1` through `20` from any loaded vessel within `2,500 m`. |
| Advanced | `Program Done` | Chains execution after another program on the same command part completes. |

### Ten `THEN` action types

| Category | Action | Behavior |
|---|---|---|
| Common | `Stage` | Fires the next stage via KSP's staging stack. |
| Common | `Part Action` | Invokes any `KSPAction` on a picked part (and optionally its symmetry counterparts), auto-prioritizing primary actions such as `Decouple` on decouplers/engine plates and `Toggle Engine` on engines while hiding mode toggles on one-shot actions. |
| Common | `Action Group` | `Toggle`, `Activate`, or `Deactivate` `AG 1` through `AG 10`, `Lights`, `RCS`, `SAS`, `Brakes`, `Gear`, or `Abort`. |
| Common | `Set Throttle` | Sets main throttle to an exact percentage. |
| Common | `SAS Mode` | Switches SAS to `Off`, `Stability`, `Prograde`, `Retrograde`, `Normal`, `Anti-Normal`, `Radial In`, `Radial Out`, `Target`, `Anti-Target`, or `Maneuver`. |
| Common | `Stop Time Warp` | Drops time warp back to `1x` immediately. |
| Advanced | `Tank Fuel Flow` | Applies `Lock Flow`, `Unlock Flow`, `Toggle Flow`, `Disable Crossfeed`, or `Enable Crossfeed` on a picked part. |
| Advanced | `Send Radio` | Broadcasts `Signal Only`, `Remote Stage`, `Remote AG`, or `Remote Throttle` on `Ch 1` through `20` up to `2,500 m`. |
| Advanced | `Control Program` | `Enable`, `Disable`, or `Reset` another program on the same command part. |
| Advanced | `Beep / Message` | Plays a procedural shared audio beep, posts an on-screen message, or both. |

### Five built-in templates

- **Auto-Stage Empty.** Active stage dominant craft resource reaches `Empty`, waits `0.5 s`, and stages.
- **Auto Fairing / Space.** Vessel enters `InVacuum`, waits `1.0 s`, and activates `AG 1`.
- **Descent Chute 2km.** `AGL` crosses downward past `2,000 m` and activates `AG 2`.
- **Low EC to AG3.** `AutoReset` program watching vessel `ElectricCharge` drain below `20%` to activate `AG 3`.
- **Booster Recovery.** Triggers on `OnVesselSplit`, waits `2.0 s`, and commands `SASMode Retrograde`.

## Editor and part picker

SmartBlocks uses a pure-vector Unity uGUI editor aligned with the VectorHUD Stepped Matte Tactical Aerospace design system. The window has a `760 x 486 px` fixed outer frame with `0.85x`, `1.00x`, and `1.15x` scale presets, `1 px` seams, `3 px` overlay scrollbars, direct-keyboard `TMP_InputField` numerics, and `SmartBlocksFormatter` writing into fixed `char[]` buffers via `SetCharArray`. When closed, the window disables its Canvas and `MonoBehaviour`. It synchronizes with `F2` UI hiding, locks VAB or SPH camera and typing controls while hovered or focused, and locks only `MAP_UI` outside the editor so hovering the panel in Map View never spins `PlanetariumCamera`.

- **Three-zone layout.** Left `192 px` program list with live status badges and master arm or EC toggles, top toolbar with template insertion and program controls, and main workspace stacked into `IF`, `DELAY`, and `THEN` cards.
- **In-world 3D part picker.** `SmartBlocksPartPicker` hides the editor into a `500 x 32 px` banner and raycasts parts directly in the VAB, SPH, or Flight. Part-targeting blocks enter 3D pick mode automatically when no target is assigned, while `PICK` and `LIST` buttons stay accessible. Valid hover targets highlight green `#22C55E`, symmetry counterparts highlight cyan `#38BDF8`, and filtered-out parts highlight red `#EF4444`. Hovering a bound part card highlights the physical part on the vessel in real time.

## Execution engine and persistence

`SmartBlocksManager` subscribes to `onStageActivate`, `onVesselWasModified`, `onVesselLoaded`, `onVesselWillDestroy`, `onVesselCreate`, `onPartCouple`, `onPartDeCouple`, and `onPartDie`. It rebuilds vessel part lookup dictionaries only on structural changes and polls armed modules at `10 Hz`. During the final `0.25 s` before a `DelayEndUT` expires, polling escalates to every physics tick.

- **Quicksave-safe countdowns and ID tracking.** Programs serialize under `SMARTBLOCKS_DATA` inside each `ModuleSmartBlocks` ConfigNode. Each entry stores `DelayStartUT`, `DelayEndUT`, `ProgramState`, `CompletionCounter`, and `PART_REF` persistent part IDs with symmetry lists. `ModuleSmartBlocks` implements `IShipConstructIDChanges`, listens to `onPartPersistentIdChanged` and editor ship events, and records VAB Undo backups so part targets survive orbital ID collisions, craft merges, symmetry edits, `Alt+Click` clones, `Ctrl+Z` undo, and `F5`/`F9` reloads.
- **ElectricCharge guard.** Optional `RequireElectricCharge`, enabled by default, pauses program evaluation if the vessel has zero ElectricCharge.
- **PAW and action groups.** Every command part displays live zero-allocation status as `Empty`, `Paused`, `N Delaying`, `N Armed`, `All Done`, or `Idle`, an `Open Program` button, and the action groups `Arm / Pause SmartBlocks` and `Reset All Programs`. Cloning or symmetry-copying a command part in the editor deep-copies all programs via `OnCopy`.

## Installation

1. Install `ModuleManager`.
2. Download the latest release archive from [GitHub Releases](https://github.com/rafonium/SmartBlocks/releases).
3. Extract `SmartBlocks` into `GameData/`.

```text
GameData/
└── SmartBlocks/
    ├── Patches/
    │   └── SmartBlocks.cfg
    ├── Plugins/
    │   └── SmartBlocks.dll
    └── SmartBlocks.version
```

## Building from source

Targets `.NET Framework 4.7.2` against KSP 1.12.5 core and Unity extras assemblies with zero third-party DLL dependencies.

From the `ksp-mod-dev` workspace root:

```powershell
.\ksp-dev.cmd build SmartBlocks -Configuration Release
```

## License

Released under the [MIT License](LICENSE). Copyright 2026 rafonium.
