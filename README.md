# ValheimMods

A collection of Valheim mods maintained by zolantris. Many of these mods were
previously maintained by other authors.

Some mods may be maintained only, other mods may be actively worked on

## Mods

Each mod links to its documentation (or source folder) and lists its current status.

The following statuses will be used to label repos.

- LTS: Long-term support. Features will be released to fix bugs and for valheim
  compatibility only.
- Active: Active development. Features will be released on a weekly cadence.
- Deprecated: No longer supported, features will not be released to fix bugs.

### ValheimVehicles Suite (v7 Modular)

| Mod Name | Status | Description |
| --- | --- | --- |
| [ValheimVehiclesFull](src/ValheimVehiclesFull/README.md) | **Active** | Official code-free metapackage that installs ValheimRAFT and all modular vehicle add-ons (Land, Cannons, PowerSystem, Logistics, Rails, Tools, and Underwater). |
| [ValheimRAFT](src/ValheimRAFT/README.md) | **Active** | Lite water-vehicle package: custom sailing ships and rafts using Valheim building pieces, V4 ship hulls, sails, masts, rudders, anchors, and boarding ramps. |
| [VehicleCore](src/VehicleCore/README.md) | **Active** | Shared core framework, V2 vehicle physics and convex hull engine, Vehicle Hammer, Vehicle GUI, Vehicle Station, swivels, mechanisms, and cross-mod extension registries. |
| [VehicleLand](src/VehicleLand/README.md) | **Active** | Tracked land vehicles with auto-fitted treads, wheels, and optional Eitr-powered driving. |
| [Cannons](src/Cannons/README.md) | **Active** | Ship-mounted and base-mounted cannons, handheld cannon, solid and explosive cannonballs, powder barrels, and targeting controller. |
| [PowerSystem](src/PowerSystem/README.md) | **Active** | Standalone Eitr power network with generators, storage, conduits, and pylons (works with or without `VehicleCore`). |
| [Logistics](src/VehicleLogistics/README.md) | **Active** | Automated Eitr logistics storage crates (Supply, Demand, Buffer, Collector) for bases, ships, land vehicles, and trains. |
| [VehicleRails](src/VehicleRails/README.md) | **Active** | Automated Eitr-powered rail networks, stations, relay pylon routes, schedules, interactive rail map overlay, and Rail Platform cars. |
| [VehicleTools](src/VehicleTools/README.md) | **Active** | Utility tools for ValheimVehicles: player safety harness, rope anchors, climbable rope ladders, vehicle dock points, blueprint fabrication, and scrapping. |
| [VehicleUnderwater](src/VehicleUnderwater/README.md) | **Active** | Submarines, ballast depth control, custom water-displacement masks, dry underwater building zones, and underwater camera/shell effects. |

### Standalone Gameplay & Utility Mods

| Mod Name | Status | Description |
| --- | --- | --- |
| [Eldritch](src/Eldritch.Valheim/README.md) | **Active** | Adds eldritch-themed creatures and content to Valheim, including Xenomorph drones with custom attack animations and behaviors. |
| [YggdrasilTerrain](src/YggdrasilTerrain/README.md) | **LTS** | Allows walking, building, and colliding with the Yggdrasil branch in the sky, with teleport commands and collision configuration. |
| [ValheimScalability](src/ValheimScalability/README.md) | **Active** | Client-side performance mod using sector mesh clustering to improve rendering performance in large builds and dense settlements. |
| [DynamicLocations](src/DynamicLocations/README.md) | **Active** | Teleports players to updated spawn points (beds) or logout positions located on moving ships and vehicles (bundled in `VehicleCore` in v7). |
| [ValheimSaveFixes](src/ValheimSaveFixes) | **LTS** | Temporary Valheim 1.0.0 stability fix for saving and creating new worlds with or without Steam Cloud. |
| [BuildingDamageModExtended](src/BuildingDamageModExtended) | **NOT released** | Allows setting building damage multipliers based on entity types and configuring damage caps. |
| [AutoQuickConnect](src/AutoQuickConnect) | **NOT released** | Quick-connect UI mod for automatically joining Valheim servers. |

### Shared Libraries & Developer Tools

| Mod Name | Status | Description |
| --- | --- | --- |
| [ModUtils](src/ModUtils/README.md) | **Active** | Shared foundation library, cross-mod interface contracts, and `ZdoWatcher` runtime support powering ValheimVehicles, PowerSystem, and Zolantris mods. |
| [ZdoWatcher](src/ZdoWatcher) | **Active** | ZDO lifecycle tracking and persistent ZDO ID watcher runtime (bundled in `ModUtils`). |
| [ConvexHullLib](src/ConvexHullLib) | **Active** | Convex hull generation library used by ValheimVehicles physics (bundled in `VehicleCore`). |
| [RemoteJsonLib](src/RemoteJsonLib/README.md) | **Active** | Standalone read-only HTTP JSON download library with URL, Content-Type, byte-size, timeout, and JSON validation guards. |
| [SentryUnityWrapper](src/SentryUnityWrapper/README.md) | **LTS** | BepInEx-friendly Sentry Unity wrapper for scoped error and crash reporting. |
| [DirectWorld](src/DirectWorld/README.md) | **Active** | Rapid world startup and server joining without UI interaction for development and quick testing. |
| [MultiPeer](src/MultiPeer/README.md) | **Active** | Development mod for running multiple local Valheim clients against a local dedicated server or LAN host with distinct ZDO session IDs and admin simulation. |
| [NUnity](src/NUnity/README.md) | **Active** | Headless, Harmony-backed `UnityEngine` test harness for running unit tests against real Unity components in `dotnet test`. |

## Contributing

Go [here](docs/CONTRIBUTING.md) for more information.

## Support Open Source

<a href='https://ko-fi.com/zolantris' target='_blank'><img height='35' style='border:0px;height:46px;' src='https://az743702.vo.msecnd.net/cdn/kofi3.png?v=0' border='0' alt='Buy Me a Coffee at ko-fi.com'></a>

## Step Debugging ValheimMods

1. Download doorstop >=4.x.x
2. Place doorstop files into your BepInEx folder under r2modman profile/<name>
   or directly in valheim game directory if you are directly managing valheim (
   NOT RECOMMENDED)
3. Change the doorstop config to these values
    ```ini
    [General]
    enabled=true
    target_assembly=BepInEx\core\BepInEx.Preloader.dll
    redirect_output_log=false
    ignore_disable_switch=false
    [UnityMono]
    dll_search_path_override=
    debug_enabled=true
    debug_address=127.0.0.1:10000
    debug_suspend=false
    [Il2Cpp]
    coreclr_path=
    corlib_dir=
    ```
   _Noting that doorstop_config.ini must be changed within the valheim game
   folder
   instead of the r2modman/thunderstore profile folder._
4. Copy and overwrite the doorstop_4.x.x_libs/BepInEx.Preloader.dll into
   BepInEx/core and replace the current file.
5. For Rider IDE under BepInEx/config/BepInEx.cfg enable dump assemblies. (set
   to true)
6. In Rider connect the debugger via attach to process. Create a custom process
   call it `Valheim` add the IP which is the debug_address e.g. `127.0.0.1` and
   the port `10000`
    - This can be found under `"mono-remote"`
7. add a breakpoint in your mod to pause things.
8. alternative wait for a game error to throw and it will pause and decompile
   that assembly!

## Want Valheim To Run Faster?

Add this to `valheim_Data/boot.config` folder. This should allow script heavy
mods to run garbage collecting every 20ms instead of every 3 ms. Big gains
especially for larger GPUs and multithreaded CPUs which do not need to be forced
to garbage collect.

```ini
gc-max-time-slice=20
```

Want more details on max-time-slice or other flags? Go to the GPT-4 document
below on flags.

Other flags according to chatGPT 4.0. These are nested unity flags. Apparently
no aggregate spot for them.

[Full GPT output of flags](./docs/unity-flags-from-chatgpt-4.md)
