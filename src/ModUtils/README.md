# ModUtils

<img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ModUtils/Thunderstore/icon.png" width="128" alt="ModUtils"/>

**ModUtils** (`Zolantris.ModUtils.dll`) is the shared foundation library, cross-mod interface contract assembly, and `ZdoWatcher` runtime support package powering **ValheimVehicles v7**, **PowerSystem**, and related Zolantris Valheim mods.

> [!NOTE]
> Players normally receive `ModUtils` automatically when installing [PowerSystem](https://github.com/zolantris/ValheimMods/blob/main/src/PowerSystem/README.md), [VehicleCore](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/README.md), [ValheimRAFT](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/README.md), or [ValheimVehiclesFull](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimVehiclesFull/README.md).

## Provided Systems

- **Cross-Mod Service Contracts:** Engine-agnostic interfaces and registries (`IPowerService` with free-energy fallback, `ILogisticsBridge`, `IRailService`, `IWaterZoneService`, `IRaftService`) so sibling mods communicate safely without circular dependencies.
- **AssetBundle & Module Registry:** `AssetBundleRegistry` and `IPrefabModule` ordering for modular multi-bundle loading.
- **ZdoWatcher Runtime:** Shared ZDO observation utilities bundled with `ModUtils`.
- **Localization Helper:** `LocalizationHelper` for safe localization lookup, language-change tracking, and reload callbacks.
- **Config & Migration Utilities:** `BepInExBaseConfig`, `ServerSyncConfigSyncUtil`, and `LegacyConfigMigrator` for seamless upgrades from older config layouts.
- **Shared Runtime Utilities:** `LoggerProvider`, `GameCacheValue`, `MermaidDiagramBuilder`, and shared Unity math/collider/Eitr beam helpers.

## Versioning & ABI Stability

`ModUtils` uses **Tier-1 independent SemVer (`1.x.y`)** with its `<AssemblyVersion>` pinned to **`1.0.0.0`** so patch and minor updates remain strictly binary-compatible with dependent mods without forcing cascading re-releases.

## Dependencies

- `denikson-BepInExPack_Valheim`

**Packaging Note:** Do not mix the Nexus Mods All-in-One zip with individual Thunderstore or Hexium modular packages in the same profile. Keep server and client packages on the same versions.

## Links & Support

- [ValheimVehiclesFull Complete Suite](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimVehiclesFull/README.md)
- [Join our Discord](https://discord.gg/jeUcpCvB3z)
- [Report an Issue on GitHub](https://github.com/zolantris/ValheimMods/issues) (please attach `Player.log`)
- [Contributing Guide](https://github.com/zolantris/ValheimMods/blob/main/docs/CONTRIBUTING.md)
- [Attribution](https://github.com/zolantris/ValheimMods/blob/main/docs/Attribution.md)
- [Support on Ko-fi](https://ko-fi.com/zolantris)
