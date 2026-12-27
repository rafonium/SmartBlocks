# SmartBlocks

SmartBlocks adds a visual `IF`, `DELAY`, `THEN` flight automation computer to every `ModuleCommand` part in Kerbal Space Program 1.12.5. It replaces SmartParts without adding extra physical parts and keeps idle CPU and GC cost at zero.

Every crew pod and probe core gains an `Open Program` button in its right-click Part Action Window in both the VAB, the SPH, and flight.

## Three-zone program editor

### Side panel

- Master `ARMED / PAUSED` switch, `Reset All`, and optional `Require ElectricCharge` toggle.
- `+ New Program` and built-in presets for Auto-Stage Empty, Auto Fairing/Vacuum, Descent Parachute, Low EC Trigger, and Booster Split Recovery.
- Per-program status indicator (`Off`, `Armed`, `Delaying` with live countdown, `Done`, `Waiting Reset`), quick enable checkbox, duplicate (`D`), and delete (`x`).

### Zone 1: `IF` conditions

Stack multiple conditions with `ALL (AND)` or `ANY (OR)` logic:

- **Altitude.** `AGL` or `ASL` in m or km with `Cross Up`, `Cross Down`, `Cross Either`, `>`, or `<`.
- **Speed.** `Surface`, `Vertical`, `Horizontal`, or `Orbital` in m/s or km/s.
- **Orbit.** `Apoapsis`, `Periapsis`, `Time to Ap`, or `Time to Pe`.
- **Resource.** Dynamically lists every resource on the craft (Stock, RSS, CryoTanks, Far Future Technologies, Community Resource Pack) scoped to `Active Stage`, `Entire Vessel`, or a picked part. Supports `Empty (<=0.1%)`, `<%`, `>%`, `Draining`, and `Filling` checks.
- **SRB Monitor.** Checks `Active Stage` or a picked booster for `Flameout / Empty`, `Thrust <= Weight (TWR <= 1)`, or `Thrust < % Max`.
- **Atmosphere.** Checks `In Vacuum`, `In Atmosphere`, or dynamic pressure above or below a kPa threshold.
- **Flight Event.** Fires on `On Stage Fired`, `Stage Number ==`, `On AG Triggered`, `On Vessel Split`, `On Part Detached`, or `MET >=`.
- **Situation.** `Prelaunch`, `Flying`, `Sub-Orbital`, `Orbiting`, `Escaping`, `Landed`, `Splashed`, or `Landed or Splashed`.
- **CommNet.** `Connected (KSC)`, `KSC Link Lost`, `Total Loss`, or `Any Signal`.
- **Proximity and Radio Signal.** Monitors radio channels 1 to 20 or a target vessel for `Approach`, `Departure`, `Cross`, or incoming remote radio triggers.
- **Program Done.** Chains one program after another finishes.

### Zone 2: `DELAY`

- Optional simulation-time (`UT`) delay in seconds or minutes (0 for immediate execution) with a live progress bar and countdown in flight.
- Optional `Cancel if IF turns false` toggle (latched by default).

### Zone 3: `THEN` actions

- **Stage.** Fires staging safely on both the active vessel and decoupled loaded vessels.
- **Part Action.** Invokes any KSP action (`Deploy Fairing`, `Extend Solar Panel`, `Activate Engine`, `Decouple`, `Deploy Parachute`) directly on a picked part and its symmetry group without using Action Group slots.
- **Action Group.** Toggles, activates, or deactivates `AG 1` through `AG 10`, `Lights`, `RCS`, `SAS`, `Brakes`, `Gear`, or `Abort`.
- **Set Throttle and SAS Mode.** Sets throttle from 0% to 100% or selects any Stock SAS mode (`SAS Off`, `Stability`, `Prograde`, `Retrograde`, `Normal`, `Anti-Normal`, `Radial In`, `Radial Out`, `Target`, `Anti-Target`, `Maneuver`).
- **Tank Fuel Flow.** Locks, unlocks, or toggles resource flow or crossfeed on picked tanks.
- **Send Radio.** Broadcasts `Signal Only`, `Remote Stage`, `Remote AG`, or `Remote Throttle` on channels 1 to 20.
- **Stop Time Warp, Control Program, and Beep or Message.** Drops time warp to 1x, enables, disables, or resets another program, plays a procedural beep without external audio assets, or posts a HUD screen message.

## 3D part picking

Clicking `Pick Part` on any part-scoped block collapses the window into a compact top banner, locks editor part detaching, highlights matching parts in green, and highlights symmetry counterparts in cyan. Hovering any picked part chip or opening `List` (stage-grouped fallback for parts hidden inside fairings) highlights the corresponding 3D parts on the vessel. One click switches monitoring between a single part and its full symmetry group.

## Performance

- `ModuleSmartBlocks` implements no `Update()` or `FixedUpdate()`. Idle command pods consume 0.000 ms.
- `SmartBlocksUI` disables itself (`enabled = false`) when closed for 0.000 ms `OnGUI` cost.
- Vessel telemetry snapshots run at 10 Hz per vessel, switching to per-physics-frame checks only within 0.25 s of a delay expiring.
- Picked part references resolve once per structural change, and `Active Stage` queries use connected `PartSet` deduplication with zero LINQ and zero per-tick heap allocations.

## Requirements and installation

Required:

- Kerbal Space Program 1.12.5
- ModuleManager

Installation:

1. Download `SmartBlocks.zip` from [GitHub Releases](https://github.com/rafonium/SmartBlocks/releases).
2. Extract `GameData/SmartBlocks/` into `<KSP>/GameData/`.

## Building from source

Compile `src/SmartBlocks.csproj` targeting `.NET Framework 4.7.2` against KSP 1.12.5 managed assemblies with `<Private>false</Private>` on all KSP and Unity references.

## License

MIT License. See [LICENSE](LICENSE).
