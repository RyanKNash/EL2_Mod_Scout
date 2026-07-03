# EL2 Unit Probe

A logger-only BepInEx/Harmony probe for Endless Legend 2 that helps modders inspect unit, army, movement, and health-related runtime data.

## Warning

This is a diagnostic mod, not a gameplay mod.

It may produce large logs. Remove the DLL when not actively probing.

## Installation

Copy the compiled DLL to:

```text
BepInEx/plugins
```

## Usage

1. Launch Endless Legend 2.
2. Confirm the top-left overlay says `EL2 Unit Probe Running`.
3. Move units or trigger combat/damage.
4. Inspect:

```text
BepInEx/LogOutput.log
```

## Build

```powershell
dotnet build -c Debug
dotnet build -c Release
```

Debug builds define `EL2UNITPROBE_DEBUG` and may produce more detailed logs. Release builds should be quieter. Runtime debug logging can also be enabled by setting the `EL2UNITPROBE_DEBUG` environment variable to `1`, `true`, `yes`, or `on`.

## What It Logs

EL2 Unit Probe logs movement method calls, army/unit objects, and candidate health/movement fields and properties. It currently targets likely movement methods such as:

- `Amplitude.Mercury.Simulation.DepartmentOfTransportation.MoveArmyTo`
- `Amplitude.Mercury.Simulation.DepartmentOfTransportation.ExecuteMovement`
- `Amplitude.Mercury.Simulation.ArmyGoToAction.ExecuteNextMoveInstruction`

It also scans for likely unit, army, health, damage, wound, and healing methods and patches strong candidates for logging only.

## Safety

EL2 Unit Probe does not intentionally modify game state. Harmony patches are used only to observe method calls and inspect runtime objects.

## Compatibility

Built for BepInEx 5 and .NET Framework 4.7.2.

## Contributing

Other modders are encouraged to add confirmed method names, field mappings, and known movement/health values as they are discovered.

## License

MIT License placeholder. See [LICENSE](LICENSE).
