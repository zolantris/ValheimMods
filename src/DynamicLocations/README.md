# DynamicLocations

**DynamicLocations** teleports players to updated spawn points (beds) or logout positions located on moving objects such as ships and vehicles.

> [!NOTE]
> In **ValheimVehicles v7**, `DynamicLocations.dll` is bundled inside [VehicleCore](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/README.md) — you do not need to install it separately.

## Overview

When a player logs out or sets a spawn bed on a moving vehicle that later sails or drives away, `DynamicLocations` tracks the target ZDO and safely relocates the player upon login or respawn.

Other Valheim mods can integrate with `DynamicLocations` through its `DynamicLoginIntegration` API and `ZdoWatcher` runtime (provided by [ModUtils](https://github.com/zolantris/ValheimMods/blob/main/src/ModUtils/README.md)).

## Developer Integration API

1. Subclass `DynamicLoginIntegration` and override its virtual matching/movement hooks.
2. Reference `DynamicLocations` (and `Zolantris.ModUtils` / `ZdoWatcher`).
3. Register your integration via `LoginApiController.AddLoginApiIntegration(...)`.
4. Verify registration in-game using `dynamic-locations mod-integrations`.

See the [VehicleCore integration](https://github.com/zolantris/ValheimMods/tree/main/src/VehicleCore) for a live production example.

### Key `DynamicLoginIntegration` Members

- **Properties:** `LoginPrefabHashCode`, `ShouldFreezePlayer`, `RunBeforePlugins`, `RunAfterPlugins`, `Priority` (defaults to `999`), `MovementTimeoutMs`, `IsComplete`, `Config`.
- **Factory:** `DynamicLoginIntegration.CreateConfig(BaseUnityPlugin plugin, string zdoTargetPrefabName)`.
- **Hooks:**
  - `OnLoginMatchZdoPrefab(ZDO zdo)` — returns `true` when the ZDO matches this integration's target prefab.
  - `OnLoginMoveToZDO(ZDO zdo, Vector3? offset, PlayerSpawnController playerSpawnController)` — coroutine handling custom relocation logic.
  - `API_OnLoginMoveToZDO(...)` — framework wrapper invoked by `LoginApiController` (do not override).

## Configuration

### Main Settings

| Key | Type | Default | Description |
| --- | --- | --- | --- |
| `EnableDynamicSpawnPoint` | `bool` | `true` | Respawn at updated bed positions on moving vehicles. |
| `EnableDynamicLogoutPoint` | `bool` | `true` | Log back in at updated logout positions on moving vehicles. |
| `LocationControlsTimeoutInMs` | `int` | `20000` | Spawn logic timeout (`1000`–`40000` ms) to avoid stalls. |
| `HasCustomSpawnDelay` | `bool` | `false` | Enables a custom spawn delay override. |
| `CustomSpawnDelay` | `float` | `1f` | Custom respawn/login delay in seconds (max `10` s). |
| `RespawnHeightOffset` | `int` | `0` | Vertical bed respawn offset (`-5` to `10`). |
| `DisabledLoginApiIntegrations` | `string` | `""` | Comma-separated plugin GUIDs or names to disable (e.g. `zolantris.ValheimRAFT`). |
| `debug` | `bool` | `false` | Enables extra logging and spawn/logout debug visuals. |

### Debug Settings

| Key | Type | Default | Description |
| --- | --- | --- | --- |
| `DEBUG_ShouldNotRemoveTargetKey` | `bool` | `true` | Retains debug target data on the player while troubleshooting. |
| `DebugDisableFreezePlayerTeleportMechanics` | `bool` | `false` | Disables player freeze during teleportation (use with caution). |
| `DebugDisableDistancePortal` | `bool` | `false` | Disables distance portal mechanics (may break portals). |
| `DebugForceUpdatePositionDelay` | `float` | `0f` | Delay in seconds (`0`–`5`) before forcing position update. |
| `DebugForceUpdatePositionAfterTeleport` | `bool` | `false` | Forces a position update immediately after teleportation. |

## Console Commands

All commands start with `dynamic-locations`:

| Command | Access | Description |
| --- | --- | --- |
| `dynamic-locations list-all-keys` | Everyone | Lists all dynamic location keys in the current world. |
| `dynamic-locations mod-integrations [-v]` | Everyone | Lists registered mod integrations (`-v` / `--verbose` for details). |
| `dynamic-locations move-to <logout|spawn>` | Admin | Moves the player to the tracked logout or spawn point. |
| `dynamic-locations playerClearAll` | Everyone | Clears all saved dynamic login and spawn points for the player. |
| `dynamic-locations playerClearLogout` | Everyone | Clears only the saved dynamic logout point. |

## Links & Support

- [VehicleCore README](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/README.md)
- [ValheimVehiclesFull Complete Suite](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimVehiclesFull/README.md)
- [Join our Discord](https://discord.gg/jeUcpCvB3z)
- [Report an Issue on GitHub](https://github.com/zolantris/ValheimMods/issues) (please attach `Player.log`)
- [Contributing Guide](https://github.com/zolantris/ValheimMods/blob/main/docs/CONTRIBUTING.md)
