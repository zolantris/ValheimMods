# Modular Migration Plan: Splitting `ValheimVehicles` / `ValheimRAFT` into Standalone Mods

This plan migrates the current ~155k LOC monolith (`ValheimVehicles` + `SharedScripts` + `ValheimRAFT` wrapper + 66.7 MB AssetBundle) into **modular assemblies** (published as a smaller set of Thunderstore packages — see Section 0) with clean dependency boundaries, optional cross-mod integrations, and zero save-game breakage.

---

## 0. Packaging & Distribution Strategy (v7 Revision — supersedes package counts below)

> [!NOTE]
> Sections 1–6 describe the **code/assembly** split. This section decides what is actually **published on Thunderstore**. Code modularity and package count are deliberately decoupled: many internal assemblies, few user-facing packages.

### 0.1 Principles
1. **Users install one package** (`ValheimRAFT` for lite, `ValheimVehicles` for complete). Thunderstore/r2modman/Thunderstore App resolve `dependencies` automatically, so a deep dependency chain is invisible to the player. The real cost of many packages is *release coordination*, not install friction.
2. **Publish only what has an independent audience or an independent release cadence.** Everything else is bundled inside a package as an extra DLL/AssetBundle until a second consumer exists.
3. **Lockstep versioning.** All ValheimVehicles-family packages ship the same `MAJOR.MINOR.PATCH` from a single `.\mod.ps1 release` run, published in dependency order. Thunderstore dependency strings are exact (`Author-Name-X.Y.Z`), so independent versions create diamond/mismatch problems. Lockstep is also what keeps **betas** feasible (see 0.4).
4. **Keep `ValheimVehicles_*` prefab names and ZDO keys unchanged** (Section 5 still applies).

### 0.2 Proposed Thunderstore Packages (v7)

| Package | Role | Depends on | Contains (bundled DLLs/bundles) |
|---|---|---|---|
| **`zolantris-ValheimRAFT`** | **Lite raft/water-vehicle package** (sails, masts, rudders, anchors, hulls, steering). Matches the "keep it simple" requests: no cannons, power, logistics, rails, or land. | `VehicleCore` only | Raft/sail/mast/rudder/anchor/hull code + `valheim-vehicles-raft` bundle |
| **`zolantris-ValheimVehicles`** | **Metapackage (no code).** "Complete" install = today's full feature set. | `ValheimRAFT`, `VehicleLand`, `Cannons`, `PowerSystem`, `Logistics`, `VehicleRails`, `VehicleTools`, `VehicleUnderwater` | Manifest, icon, README only |
| **`zolantris-VehicleCore`** | Auto-pulled library mod. Not marketed as something to install directly. | `ModUtils` (and `ServerSync`/Jötunn as today) | `ValheimVehicles` core, `DynamicLocations.dll`, `ZdoWatcher.dll`, **`ConvexHullLib.dll`** (bundled for now), core bundles, `LegacyZdoKeyMapper`, legacy prefab catalog |
| **`zolantris-Cannons`** | Standalone feature package (cannons, handheld cannon, targeting, firing hotkeys). Also usable by non-vehicle mods. | `VehicleCore` only if it needs vehicle velocity/ownership; otherwise `ModUtils` + soft-bind to vehicles | Cannon code/prefabs/config + `valheim-vehicles-cannons` bundle |
| **`zolantris-PowerSystem`** | Standalone Eitr/power network. Zero dependency on vehicles. | `ModUtils` | Power code/prefabs + bundle |
| **`zolantris-Logistics`** | Logistics storage/routing. | `VehicleCore`, soft `PowerSystem` | Logistics code/prefabs + bundle |
| **`zolantris-ModUtils`** *(renamed from `Zolantris.Shared`)* | Shared utilities + cross-mod interface contracts (`IPowerService`, `ILogisticsBridge`, ...). Also used by Eldritch / YggdrasilTerrain. | — | `Zolantris.ModUtils.dll` |
| **`zolantris-VehicleLand`** | Land vehicles (treads, wheels). Mix-and-match add-on. | `VehicleCore` (soft `PowerSystem`) | Land code/prefabs + bundle |
| **`zolantris-VehicleRails`** | Rails/trains. Mix-and-match add-on. | `VehicleCore` (soft `PowerSystem`, `Logistics`) | Rail code/prefabs + bundle |
| **`zolantris-VehicleTools`** | Harness, ropes/ladders, fabrication/scrap. Mix-and-match add-on. | `VehicleCore` (soft `Logistics`) | Tools code/prefabs + bundle |
| **`zolantris-VehicleUnderwater`** | Submarines + underwater terrain. | `VehicleCore` (hard) | Underwater code/prefabs/patches |

**Decided:** `ValheimRAFT` stays as the base package users already have, now the lite experience (raft only); `ValheimVehicles` is the everything install; users can also mix and match any add-ons on top of `VehicleCore`. `ValheimRAFTBETA` is deprecated only after `ValheimVehicles-Beta` and v7 are published.

**Not published as separate packages in v7 (bundled/folded in):** `ConvexHullLib` (inside `VehicleCore`), `DynamicLocations` / `ZdoWatcher` (inside `VehicleCore`).

> [!IMPORTANT]
> **Open decisions (need your call):**
> 1. **Cannons → `VehicleCore` dependency:** cannons are currently coupled to swivels/mechanisms (`MechanismSwitch`, `TargetControlsInteractive`, `SwivelUIPanelComponentIntegration`, `VehiclePiecesController` refs). Decide whether swivel/mechanism code lives in `VehicleCore` (Cannons depends on it) or moves into `Cannons`.
> 2. **`ModUtils` rename:** `Zolantris.Shared` → `Zolantris.ModUtils` changes the assembly name; do the rename as its own phase (Phase 0.6) with a type-forwarding stub or a coordinated rebuild of Eldritch/YggdrasilTerrain so no mod hits `TypeLoadException`.

### 0.3 `ConvexHullLib`
- Create `ConvexHullLib` as its **own assembly + `.csproj` + `tests/ConvexHullLib.Tests/`** now (clean API: `ConvexHullAPI`, `ConvexHullCalculator`, `ConvexHullJob*`, `ConvexHullResultData`, serialization). It may reference `Zolantris.ModUtils` but **must not** reference `ValheimVehicles`, Valheim, or BepInEx types.
- Keep `ConvexHullComponent` and `ConvexHullBoundaryConstraint` (vehicle/Valheim-specific) in `VehicleCore`; only generic geometry moves to the lib.
- **Ship inside `VehicleCore`'s zip** until a second Thunderstore package needs it. Promoting to its own package later is then only a manifest change (assembly name and namespace do not change).

### 0.4 Betas & Release Workflow
- **Betas are monolith-only:** publish a single `ValheimVehicles-Beta` package (all DLLs and bundles in one zip, built from the same sources) and **never** publish `-Beta` versions of library/add-on packages. Thunderstore versions must be plain `MAJOR.MINOR.PATCH` (no `-beta` suffix) and there is no pre-release flag, so beta versions live only on the beta listing. Deprecate `ValheimRAFTBETA` **after** `ValheimVehicles-Beta` is published.
- `.\mod.ps1 release` iterates a **package manifest list** (see Section 6) and: builds all → stamps one version → rewrites each `manifest.json` dependency string to that exact version → publishes in dependency order (`ModUtils` → `VehicleCore`/`PowerSystem` → `Cannons`/`Logistics`/`Underwater` → `ValheimRAFT`).
- Keep the logic in `scripts/` with tests under `scripts/tests/` (per `.agents/rules/github-workflows.md`); the workflow YAML stays thin.
- **Stable releases are lockstep:** every stable package ships the same version on every update, even if its own code didn't change.

### 0.5 "Keep ValheimRAFT all-in-one?" — Recommendation
Do **not** maintain two codebases. Keep one modular source tree with two **packaging outputs**:
- **Stable (modular):** the Thunderstore set in 0.2.
- **All-in-one flavor (optional, for betas / manual installs):** a build target that zips every DLL and bundle together with no inter-package dependencies except `ModUtils`-style shared libs. Do not publish both flavors to the same listing, so users never get duplicate plugins.

### 0.6 Existing v6 Users & Lite vs Complete
Users asked for a simple raft-only install, so v7 uses **`ValheimRAFT` = lite** and a code-free **`ValheimVehicles` metapackage = complete** (supersedes the earlier "no metapackage" idea; a manifest-only package is cheap and has no versioning/DLL risk).
- Players who want everything install `ValheimVehicles`; players who want a raft install `ValheimRAFT`; players who want to mix install `ValheimRAFT` + any add-ons (`VehicleLand`, `Cannons`, `PowerSystem`, ...).
- **Risk:** v6 users auto-updating `ValheimRAFT` to a lite v7 silently lose cannons/power/logistics/rails/land. Mitigations: major version bump (v7) with a prominent changelog on the Thunderstore page, Section 5 preservation stubs (pieces and ZDO state are kept and hover text names the package to install), and a one-time in-game warning when stubs are detected pointing to `ValheimVehicles`. The warning is delivered through the VehicleGUI **Mod Info > Mod Messages** tab (`ModMessageCatalog`), auto-opened on first hammer equip and remembered per client in `ClientState.json` (not a server-synced BepInEx config); register new warnings there with a stable message ID.
- `ValheimRAFT` and a separate "WaterVehicles" package would be the same thing, so do **not** publish both; the raft package is the water-vehicle package.
- **Third-party dependents:** keep the BepInEx GUID `zolantris.ValheimRAFT` on the water plugin, and keep public types that other mods reference loadable (type forwarders from the old assembly if they moved into `VehicleCore`), so mods that list `zolantris-ValheimRAFT` as a dependency keep working and only pull in `ValheimRAFT` + `VehicleCore`.

### 0.7 `VehicleUnderwater`
Depends on `VehicleCore` for vehicle-aware features (submarines, water zones) and also hosts underwater terrain features. Terrain-only users still pull `VehicleCore`; revisit splitting terrain into its own package only if that becomes a complaint.

### 0.8 Dependency Rules (Invariants)
1. **Add-ons never depend on `ValheimRAFT` or on the `ValheimVehicles` metapackage** (not in Thunderstore `dependencies`, `[BepInDependency]`, or `<ProjectReference>`). `ValheimRAFT` is just one peer add-on (the water vehicle); depending on it would drag in everything it pulls and break lite installs.
2. **Allowed hard dependencies only point down:** add-on → `VehicleCore` (or `ModUtils`/`PowerSystem` where listed in 0.2). No add-on → add-on hard dependencies; cross-add-on features (e.g. Rails ↔ Logistics, anything ↔ PowerSystem) use soft-dep interface bridges in `ModUtils` with graceful fallback.
3. **Only the `ValheimVehicles` metapackage may list add-ons**, and it contains no code.
4. **Enforcement (scripted, not by convention):** a `scripts/` validator (with tests under `scripts/tests/`) run in `.\mod.ps1 test` and the release workflow fails when any `manifest.json` or `.csproj` violates rules 1–3.

### 0.9 `ValheimRAFT.Unity` & `SharedScripts` Layout (per-module folders)

**Today:** [ValheimVehicles.csproj](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.csproj) compiles `SharedScripts\**\*.cs` as one blob. ~103 files sit loose in the `SharedScripts` root, mixing cannons, swivels/mechanisms, land, power, convex hull and generic utils. Only `RailSystem`, `Logistics`, `PowerSystem*`, `Fabrication` and `VehicleGui` are already in their own folders. The only `.asmdef` in the Unity project is `Zolantris.Shared` (under `Assets/Plugins`).

**Plan:** keep **one Unity project** (scenes and simulations still need every module together), but organize the scripts **by owning package** and make each package's `.csproj` include only its own folder:

```text
Assets/ValheimVehicles/SharedScripts/
  ModUtils/        -> Zolantris.ModUtils (generic math/collider/physics/extension utils)
  ConvexHullLib/   -> ConvexHullLib (no Valheim/BepInEx types)
  Core/            -> VehicleCore (BasePieces*, Swivel*/Mechanism*, VehicleGui, panels, snapshots)
  Water/           -> ValheimRAFT (AnchorMechanismController, sail/rudder logic)
  Land/            -> VehicleLand (VehicleLandMovement*, MovingTreadComponent, VehicleWheel*, LandVehiclePowerModel)
  Cannons/         -> Cannons (CannonController, CannonBall, Ammo, Target*, PowderBarrel, ICannonConfig)
  PowerSystem/     -> PowerSystem (merge the 4 existing PowerSystem* folders)
  Logistics/  RailSystem/  Fabrication/ (+ Tools)  -> their packages
```

- **Enforcement is free:** each package `.csproj` compiles only its folder, so a Cannons file that references a Land type fails to build. This enforces the Section 0.8 invariants on the code side. Sibling folders may only reference `Core` / `ModUtils` (never each other); cross-add-on calls go through the interface bridges in `ModUtils`.
- **`.asmdef` per folder in Unity is optional.** It would mirror the csproj graph for editor-time enforcement, but see the risk below. Start with folders only. The `Zolantris.Shared` asmdef under `Plugins` is the precedent for library folders (`ModUtils`, `ConvexHullLib`).
- **Shared-by-both files** (e.g. swivel/mechanism code used by Cannons) go in `Core` (open decision #1). Never copy files between module folders.
- **Prefab/bundle safety:** moving a script with its `.meta` keeps the GUID, so prefabs stay linked. Move files in the Unity Editor (or `git mv` both the `.cs` and `.meta`). **Do not change assemblies for components serialized in bundles.** Bundle-serialized components can record their assembly name, so adding an `.asmdef` or moving the 3 production-prefab components (`AnchorMechanismController`, `MovingTreadComponent`, `VehicleUISectionItem`) to another assembly can break them in-game. That is why Section 0.5 recommends attaching them via `AddComponent<T>()` first. Verify with an in-game load before enabling asmdefs.
- **Sequencing:** re-folder in Phase 0 while `ValheimVehicles.csproj` still globs everything (no behavior change, `.\mod.ps1 test` green). Each extraction phase then narrows its new csproj to one folder.
- **Tests, NUnity and Unity scenes:** `tests/` already use `<ProjectReference>`, so they follow the new csprojs. Unity test scenes keep compiling every folder together and must still call the same production code (no scene-only copies).

---

## 1. Target Module Topology & Dependency Graph

> Note: the diagram below shows **assembly-level** boundaries. Thunderstore packaging is defined in Section 0.

```mermaid
flowchart TD
    SH["Zolantris.Shared + ZdoWatcher\n(Shared Foundation Package)"]
    DL["DynamicLocations\n(Bundled in vehicle-core or standalone)"]
    PS["power-system (Optional Standalone)\nzolantris.PowerSystem"]
    CORE["vehicle-core (Base Dependency)\nzolantris.VehicleCore"]
    RAFT["raft (ValheimRAFT)\nzolantris.ValheimRAFT"]
    LAND["land\nzolantris.VehicleLand"]
    RAILS["rails\nzolantris.VehicleRails"]
    LOGI["logistic-storage\nzolantris.VehicleLogistics"]
    TOOLS["vehicle-tools\nzolantris.VehicleTools"]
    SUB["underwater\nzolantris.VehicleUnderwater"]

    DL --> SH
    PS --> SH
    CORE --> SH
    CORE --> DL

    RAFT --> CORE
    LAND --> CORE
    RAILS --> CORE
    LOGI --> CORE
    TOOLS --> CORE
    SUB --> CORE

    CORE -. "soft dep (free-energy fallback)" .-> PS
    LAND -. "soft dep (free-energy fallback)" .-> PS
    RAILS -. "soft dep (free-energy fallback)" .-> PS
    LOGI -. "soft dep (free-energy fallback)" .-> PS
    RAILS -. "soft dep (cargo loading)" .-> LOGI
    TOOLS -. "soft dep (scrap/fab containers)" .-> LOGI
```

*(Solid arrows = hard BepInEx/Thunderstore dependency; dashed arrows = optional soft dependency via interface bridges in `Zolantris.Shared.dll` with graceful fallback.)*

### Shared Foundation Dependencies (`Zolantris.Shared.dll`, `ZdoWatcher.dll`, `DynamicLocations.dll`)
Today, [ValheimRAFT's Thunderstore manifest](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT/Thunderstore/manifest.json) bundles `Zolantris.Shared.dll`, `ZdoWatcher.dll`, `DynamicLocations.dll`, `ServerSync.dll`, and `Newtonsoft.Json.dll` inside one zip. Once split into separate Thunderstore mods, **do not duplicate shared DLLs across zips** (duplicate `ZdoWatcher.dll` plugins trigger BepInEx skip warnings, and mismatched `Zolantris.Shared.dll` versions cause Mono `MissingMethodException`/`TypeLoadException`).

- **`Zolantris.Shared.dll` + `ZdoWatcher.dll`** *(required by both standalone `power-system` — via `PowerSystemClusterManager.cs` — and `vehicle-core`)*:
  - Ship as a single shared Thunderstore dependency package (e.g., `zolantris-ZdoWatcher` bundling `Zolantris.Shared.dll`, or two separate packages `zolantris-Shared` + `zolantris-ZdoWatcher` if other mods like `Eldritch`/`YggdrasilTerrain` also depend on them).
  - `Zolantris.Shared.dll` hosts the cross-mod interface contracts (`IPowerService`, `PowerServiceRegistry`, `ILogisticsBridge`, `LegacyConfigMigrator`) so mods talk cleanly without circular references. Keep its public API strictly backwards-compatible across minor updates.
- **`DynamicLocations.dll`** *(only needed by `vehicle-core`, not by standalone `power-system`)*:
  - Either keep bundled inside `vehicle-core` (simplest) or publish as its own standalone Thunderstore dependency if you want other mods to use it independently.
- **All 6 vehicle satellite mods** (`raft`, `land`, `rails`, `logistic-storage`, `vehicle-tools`, `submarines`) only need to declare `vehicle-core` in their Thunderstore `dependencies` and inherit `Zolantris.Shared`, `ZdoWatcher`, and `DynamicLocations` transitively.

### Module Ownership Matrix

| Mod / Assembly | BepInEx GUID (Suggested) | Owns |
|---|---|---|
| **`power-system`** | `zolantris.PowerSystem` | Standalone game-wide Eitr/power network (`SharedScripts/PowerSystem*`, `Integrations.PowerSystem`, generators, pylons, conduits, storage, `PowerNetworkController`). **Zero dependency on `vehicle-core`.** |
| **`vehicle-core`** | `zolantris.VehicleCore` | `VehicleManager`, `VehiclePiecesController`, `VehicleMovementController`, `VehicleOnboardController`, `VehicleZSyncTransform`, `VehicleHammerTable` API, `VehicleStation`, `VehicleSnapshots`, `LegacyZdoKeyMapper`, extensible `PrefabRegistryController`, shared AssetBundle (shaders, common materials, UI, sounds), core extension seams. |
| **`vehicle-tools`** | `zolantris.VehicleTools` | Harness (`HarnessCore`, `HarnessMechanismComponent`), Ropes & Ladders (`RopeAnchorComponent`, `RopeLadderComponent`), Blueprint/Fabrication & Scrap tools (`VehicleFabricationController`, `VehicleScrapController`). |
| **`rails`** | `zolantris.VehicleRails` | `SharedScripts/RailSystem`, `Integrations/RailSystem`, `RailPrefabs`, `RailConfig`, `RailZdoVars`, `RailUIPanel`, `RailMovementProvider`, train/track/station prefabs. |
| **`logistic-storage`** | `zolantris.VehicleLogistics` | `SharedScripts/Logistics`, `Integrations/Logistics`, `LogisticsPrefabs`, `LogisticsConfig`, `LogisticsZdoVars`, `Logistics_Patches`. |
| **`underwater`** | `zolantris.VehicleUnderwater` | `WaterZoneController`, `CustomMeshPrefabs` (water masks/cutouts), underwater camera/rendering/building patches (`WaterVolume_*`, `GameCamera_WaterPatches`, `Character_WaterPatches`, `Fireplace_WaterPatches`), `SubmarineBallastProvider`. |
| **`land`** | `zolantris.VehicleLand` | `VehicleLandMovementController`, `MovingTreadComponent`, land vehicle prefabs, tread/wheel prefabs, `LandMovementProvider`, land Eitr charging bridge. |
| **`raft` (`ValheimRAFT`)** | `zolantris.ValheimRAFT` | Sailing/raft movement (`RaftMovementProvider`), sails, masts, rudders, steering wheels, anchors, boarding ramps, ship hulls (`ShipHullPrefabRegistry`, `SailPrefabs`, `ShipRudderPrefabs`), legacy `MoveableBase*` migration. |

> [!IMPORTANT]
> **Existing `ValheimRAFT` Thunderstore Users:** Because existing players have `zolantris.ValheimRAFT` installed and expect all current features, when you ship the split on Thunderstore you should either:
> 1. Make `ValheimRAFT` v7.0 list `vehicle-core` as its dependency and publish a **"ValheimVehicles Complete"** metapackage that pulls all 8 mods, **or**
> 2. Clearly communicate the v7.0 modular split in release notes and keep `ValheimVehicles_*` prefab names & ZDO keys identical so worlds upgrade cleanly once the user installs the modules they use.
>
> **Superseded by Section 0.6:** `ValheimRAFT` v7 is the lite raft package (depends on `VehicleCore` only); the full feature set ships as the code-free `ValheimVehicles` metapackage.

---

## 2. Phase 0: Carve Internal Seams First (Same DLL, Zero Breaking Changes)

Do **not** create new `.csproj` files yet. Refactor inside `ValheimVehicles` while keeping `.\mod.ps1 test` green at every commit.

### 0.1 Optional `PowerSystem` Contract & Free-Energy Fallback
- Define lightweight, engine-agnostic interfaces in `src/Shared` (e.g., `Zolantris.Shared.Power`):
  - `IPowerService` (query network power, consume/supply energy, register/unregister consumer/producer, `bool IsPowerSystemActive`)
  - `IPowerConsumerAdapter` / `PowerServiceRegistry` (static locator defaulting to `FreeEnergyPowerService`, where `IsPowerSystemActive == false`, `TryConsumeEnergy(...)` returns `true`, and HUD displays `"Free Power"` or hides Eitr bars).
- Migrate all 4 consumers to call `PowerServiceRegistry.Current` instead of concrete `PowerSystem` classes:
  - Core swivels/mechanisms (39 refs)
  - Land Eitr charging in [VehicleManager.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Controllers/VehicleManager.cs) & [VehicleMovementController.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Controllers/VehicleMovementController.cs)
  - `RailNetworkController.cs` (117 refs)
  - `LogisticsManager.cs` (18 refs) and invert `PowerSystemClusterManager.cs`'s 19 refs to Logistics into an `IPowerClusterParticipant` callback.
- **Unit tests:** Add NUnit tests verifying free-energy fallback behavior when no `IPowerService` is registered, and real consumption when a mock/real `IPowerService` is registered.

### 0.2 Movement Provider Seam (`IVehicleMovementProvider`)
- Break up [VehicleMovementController.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Controllers/VehicleMovementController.cs) (5,610 LOC) by extracting domain-specific physics and controls behind `IVehicleMovementProvider`:
  - `VehicleVariant` / string `MovementModeId` registration via `VehicleMovementRegistry.Register(id, factory)`.
  - Methods: `FixedUpdatePhysics(ctx)`, `UpdateControls(ctx)`, `UpdateHud(ctx)`, `CanMove(ctx)`, `OnVariantChanged(ctx)`.
- Extract 4 concrete providers (still inside `ValheimVehicles` during Phase 0):
  1. `RaftMovementProvider` (buoyancy, sails, wind, rudder)
  2. `LandMovementProvider` (treads, wheels, slope/grounding, optional power check)
  3. `SubmarineBallastProvider` (ballast, target depth, underwater buoyancy/flight)
  4. `RailMovementProvider` (rail bypass / track-locked handoff)

### 0.3 Piece Lifecycle & Vehicle Feature Hooks (`IVehiclePieceModule`)
- Decouple [VehiclePiecesController.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Controllers/VehiclePiecesController.cs) (5,384 LOC) from hard-coded piece collections (`m_sailPieces`, `m_mastPieces`, `m_rudderPieces`, `m_anchorPieces`, `m_dockAnchor`, `m_ladders`, `m_boardingRamps`, etc.):
  - Introduce `IVehiclePieceModule` (attached per vehicle instance via `VehicleModuleRegistry`):
    - `OnPieceAdded(Piece, ZNetView)`
    - `OnPieceRemoved(Piece, ZNetView)`
    - `OnVehicleBoundsRecalculated(Bounds)`
    - `OnVehicleDestroyed()`
  - Move sail/mast/rudder/anchor tracking into `RaftPieceModule`, dock-rope/ladder tracking into `ToolsPieceModule`, water-mask/convex-hull water tracking into `UnderwaterPieceModule`, etc.
- Decouple [VehiclePrefabs.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Prefabs/ValheimVehicles.Prefabs.Registry/VehiclePrefabs.cs) so `CreateBaseVehiclePrefab(variantId)` lives in `vehicle-core`, and `land`, `raft`, and `rails` each compose on top of it instead of `RegisterLandVehiclePrefab()` calling `CreateWaterVehiclePrefab()`.

### 0.4 Extensible `PrefabRegistryController`, Multi-Bundle Loader & Shared Patches
- Refactor [PrefabRegistryController.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Prefabs/PrefabRegistryController.cs) to support module registration:
  - `PrefabRegistryController.RegisterModule(IPrefabModule module)` (each module supplies its own `AssetBundle`, `ConfigFile`, and `RegisterPrefabs()` callback).
  - Keep `VehicleHammerTable` registration API in `vehicle-core` so any module can add pieces to the shared hammer table.
- Refactor `LoadValheimVehiclesAssets.cs` to load a named core bundle (`valheim-vehicles-core`) plus per-module bundles (`valheim-vehicles-rails`, `valheim-vehicles-land`, etc.) via `AssetBundleRegistry`.
- Split multi-domain Harmony patches ([Player_Patch.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Patches/Player_Patch.cs), `WearNTear_Patch.cs`, `ZNetScene_Patch.cs`, `Character_Patch.cs`) by exposing lightweight static hook events in `vehicle-core` or moving domain-specific patches into their own Harmony classes.

### 0.5 Unity Prefab & Config/Translation Prep
- **Unity `SharedScripts` serialization (only 3 production prefabs):**
  - `anchor_full_chain.prefab` (`AnchorMechanismController`)
  - `tank_treads.prefab` (`MovingTreadComponent`)
  - `edit_config_toggle_panel.prefab` (`VehicleUISectionItem`)
  - Either attach these 3 components in C# (`AddComponent<T>()`) during prefab registration (recommended—avoids `.asmdef` fragility) or create matching `.asmdef` files in `ValheimRAFT.Unity`.
- **Config migration helper:** Create a reusable `LegacyConfigMigrator` in `src/Shared` that copies existing keys from `BepInEx/config/zolantris.ValheimRAFT.cfg` into each new mod's `<ModGuid>.cfg` on first boot (so users keep their settings without manual edits).
- **Per-module translations:** Update `ModTranslations` and `scripts/translations/sync-translations.py` to support per-module `Assets/Translations/<Lang>/<mod>.json` files merged into Jötunn's `LocalizationManager`.

---

## 3. Phased Mod Extraction Order (Phases 1 → 6)

Extract one mod at a time, starting with the cleanest boundaries. After each phase: build, run `.\mod.ps1 test` (90%+ changed-file coverage), and smoke-test in-game both **with** and **without** the extracted mod installed.

### Phase 1 — Extract `power-system` (`zolantris.PowerSystem`)
- **Move:** `SharedScripts/PowerSystem*`, `Integrations.PowerSystem*`, `PowerSystemConfig`, power prefabs/assets.
- **Wire:** `PowerSystemPlugin` registers `PowerNetworkService` into `PowerServiceRegistry` on `Awake()`.
- **Verify:** Run Valheim with `power-system` **removed** → swivels, land vehicles, rails, and logistics still operate using `FreeEnergyPowerService`. Run with `power-system` **installed** → real Eitr generation/storage/consumption activates.

### Phase 2 — Extract `rails` (`zolantris.VehicleRails`)
- **Move:** `SharedScripts/RailSystem`, `Integrations/RailSystem`, `RailPrefabs`, `RailConfig`, `RailZdoVars`, `RailMovementProvider`, `RailUIPanel`, rail Unity assets into `valheim-vehicles-rails` bundle.
- **Wire:** Register `RailMovementProvider`, rail prefabs, and `VehicleStationMapTabView` rail tab via `vehicle-core` extension hooks. Soft-bind to `IPowerService` and `ILogisticsBridge`.
- **Tests:** Create `tests/VehicleRails.Tests/` referencing `VehicleRails.csproj`.

### Phase 3 — Extract `logistic-storage` (`zolantris.VehicleLogistics`)
- **Move:** `SharedScripts/Logistics`, `Integrations/Logistics`, `LogisticsPrefabs`, `LogisticsConfig`, `LogisticsZdoVars`, `Logistics_Patches`, logistics Unity assets into `valheim-vehicles-logistics` bundle.
- **Wire:** Expose `ILogisticsBridge` in `src/Shared` (so `rails` and `vehicle-tools` interact with logistics containers optionally without a hard DLL reference).
- **Tests:** Create `tests/VehicleLogistics.Tests/`.

### Phase 4 — Extract `vehicle-tools` (`zolantris.VehicleTools`)
- **Move:** Harness (`HarnessCore`, `HarnessMechanismComponent`, `HarnessFallDamagePatch`), Ropes & Ladders (`RopeAnchorComponent`, `RopeLadderComponent`), Blueprint/Fabrication/Scrap (`SharedScripts/Fabrication`, `VehicleFabricationController`, `VehicleScrapController`), tool prefabs/assets into `valheim-vehicles-tools` bundle.
- **Wire:** Register `ToolsPieceModule` with `vehicle-core` for dock anchors and ladders; register tool prefabs into `vehicle-core`'s `VehicleHammerTable`.
- **Tests:** Create `tests/VehicleTools.Tests/`.

### Phase 5 — Extract `vehicle-underwater` (`zolantris.VehicleUnderwater`)
- **Move:** `WaterZoneController`, `CustomMeshPrefabs` (water masks), `WaterVolume_*`, `GameCamera_WaterPatches`, `Character_WaterPatches`, `Fireplace_WaterPatches`, `SubmarineBallastProvider`, `WaterConfig`, underwater prefabs/shaders.
- **Wire:** Expose `IWaterZoneService` in `vehicle-core` (default no-op implementation when `vehicle-underwater` isn't installed) so `VehicleOnboardController`, `ConvexHullComponent`, and `VehicleHammerInputListener` query underwater state cleanly.
- **Tests:** Create `tests/VehicleUnderwater.Tests/`.

### Phase 6 — Extract `land` (`zolantris.VehicleLand`) & Pivot `ValheimRAFT` (`zolantris.ValheimRAFT`) + `vehicle-core` (`zolantris.VehicleCore`)
- **Promote `ValheimVehicles` → `vehicle-core` (`zolantris.VehicleCore`):** Make `ValheimVehiclesPlugin` a full `[BepInPlugin]` owning core setup, `VehicleHammerTable`, `VehicleStation`, `VehicleSnapshots`, and the core AssetBundle (`valheim-vehicles-core`).
- **Extract `land` (`zolantris.VehicleLand`):** Move `VehicleLandMovementController`, `MovingTreadComponent`, `LandMovementProvider`, land prefabs, tread/wheel assets, and `LandConfig`.
- **Pivot `ValheimRAFT` (`zolantris.ValheimRAFT`):** Move `RaftMovementProvider`, `RaftPieceModule`, `ShipHullPrefabRegistry`, `SailPrefabs`, `ShipRudderPrefabs`, `SteeringWheelComponent`, `AnchorMechanismController`, boarding ramps, and raft-specific configs into `src/ValheimRAFT`, declaring `[BepInDependency("zolantris.VehicleCore")]`.
- **Tests:** `tests/VehicleCore.Tests/`, `tests/VehicleLand.Tests/`, `tests/ValheimRAFT.Tests/`.

---

## 4. Unity AssetBundle Split Strategy

To prevent duplicating shared textures, shaders, and materials across 8 bundles (which would balloon total download size):

1. **`valheim-vehicles-core` + `valheim-vehicles-shaders`** (shipped with `vehicle-core`):
   - Shared shaders, shared wood/iron/rope/canvas materials & textures, common GUI prefabs, shared sounds, vehicle station & hammer assets.
2. **Per-module bundles** (`valheim-vehicles-power`, `-rails`, `-logistics`, `-tools`, `-underwater`, `-land`, `-raft`):
   - Contain **only** prefabs, meshes, and unique textures/materials for that module.
   - Because Unity's Scriptable Build Pipeline (`FastAssetBundleBuilder.cs`) deduplicates dependencies across bundles built in the same build pass, building all bundles together ensures module bundles reference shared materials/shaders in `valheim-vehicles-core` without duplicating bytes.
3. **Runtime loading order:** `vehicle-core` loads `valheim-vehicles-shaders` and `valheim-vehicles-core` in `Awake()` before any dependent mod loads its own bundle (guaranteed by `[BepInDependency("zolantris.VehicleCore")]`).

---

## 5. Prefab Identity, Jötunn `SourceMod` Risks, & v6 → v7 Preservation Stubs

### Why Moving Registration Across Plugins Can Break Matching
Even though Valheim's `ZNetScene.m_namedPrefabs` hashes `prefab.name.GetStableHashCode()`, moving prefab registration from `ValheimRAFT` to a new plugin has several real failure modes we must guard against:
1. **Jötunn `BepInExUtils.GetSourceModMetadata()`:** Jötunn tags every `CustomPrefab`, `CustomPiece`, `CustomItem`, and `CustomRPC` with `SourceMod` by resolving the calling assembly's `[BepInPlugin]`. (This is why registering from `ValheimVehicles` while `[BepInPlugin]` was commented out failed to match cleanly.)
2. **Jötunn `CustomRPC` & Localization Scoping:** `NetworkManager.AddRPC` scopes RPC names using `SourceMod.GUID`, and `PrefabRegistryController` scopes snapshots/config keys by `_modGuid`.
3. **Prefab Renames & Missing Split Modules:** Any prefab renamed for its new package (e.g., `ValheimVehicles_PowerPylon` → `PowerSystem_Pylon`) gets a new hash, and any v6 player who upgrades `ValheimRAFT` without installing a newly split module (`power-system`, `rails`, `land`, `logistic-storage`, `vehicle-tools`, `submarines`) will have missing hashes in `ZNetScene`.

> [!WARNING]
> **Mandatory Pre-Phase 1 Live Probe:** Before extracting the first real module, run a quick in-game verification on an existing v6 save by moving **one** prefab into a minimal `[BepInPlugin("zolantris.MigrationProbe", ...)]` DLL (testing both identical-name and renamed-hash cases). Confirm in-engine that existing ZDOs spawn, sync, and migrate cleanly before scaling out to all 8 mods.

### Two-Layer Migration & Stub Architecture (Lives in `vehicle-core`, NOT `ValheimRAFT`)

Keeping the migration/stub catalog in `vehicle-core` (not `ValheimRAFT`) means `ValheimRAFT` / WaterVehicle is **never** forced into a player's modset just to preserve legacy pointers.

`vehicle-core` maintains a lightweight **Legacy Prefab Catalog** of all v6 prefabs that moved out of `ValheimRAFT`:
```csharp
public readonly record struct LegacyPrefabEntry(
  string LegacyPrefabName,
  string TargetPrefabName,      // same as LegacyPrefabName if not renamed
  string TargetModGuid,         // e.g. "zolantris.PowerSystem"
  string TargetPackageName      // e.g. "zolantris-PowerSystem"
);
```

At `ZNetScene.Awake` (postfix, **after** all installed mods have registered their real prefabs with Jötunn):

1. **Case A — Target Module IS Installed (`ZNetScene` has `TargetPrefabName`):**
   - If `LegacyPrefabName != TargetPrefabName` (or if any legacy hash differs from the registered target hash), register `PrefabRegistryController.AddPrefabAlias(LegacyPrefabName, TargetPrefabName)`.
   - Extend [ZDO_Patch.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Patches/ZDO_Patch.cs) + a one-pass sweep on `ZDOMan.Load` (with an empty-map fast-path and `zdo.IsOwner()` guard) to rewrite `zdo.SetPrefab(newHash)` so worlds permanently auto-migrate to the new pointer on load.
   - **No stub is registered.**

2. **Case B — Target Module is NOT Installed (`ZNetScene` has neither `LegacyPrefabName` nor `TargetPrefabName`):**
   - Register a **non-destructive Preservation Stub Prefab** under `LegacyPrefabName` (registered with `ZNetScene`, **not** added to any Hammer/PieceTable):
     - **`ZNetView` (`m_persistent = true`):** Keeps the ZDO alive and preserves all existing ZDO keys, position, rotation, inventory, and `MBParentId` untouched in the world `.db`.
     - **`LegacyMovedPrefabStubComponent`:** Indestructible (no `WearNTear` decay/damage, non-colliding or minimal placeholder visual), safely attaches to a parent vehicle if `MBParentId != 0` without affecting physics/hull bounds, and displays hover text: `"[Missing Mod: <TargetPackageName>] Piece preserved — install to restore"`.
     - **Throttled Warning:** Logs a single clear warning per missing module per session (and optional admin/local chat notice) listing how many saved pieces were preserved and which Thunderstore mod to install.
   - **Zero-loss recovery:** As soon as the player installs the missing mod and reloads, the real prefab claims the hash (or auto-migrates via Case A), the stub is skipped, and every piece restores with full ZDO state intact.

> [!TIP]
> For standalone `power-system` installations **without** `vehicle-core`, `power-system` itself can also register its own `LegacyPrefabName → TargetPrefabName` aliases so a player who removes `ValheimRAFT` entirely and keeps only `power-system` still gets automatic ZDO migration.

---

## 6. Build, Test, & Save-Safety Checklist

- **Save Compatibility:**
  - Keep all existing `ValheimVehicles_*` prefab names and `*ZdoVars` keys **100% identical**.
  - Keep `LegacyZdoKeyMapper` in `vehicle-core` (with an API for modules to register legacy key aliases if needed).
- **Testing & Coverage Gate (`tests/test-coverage.json`):**
  - Every new `.csproj` gets a corresponding `tests/<ModName>.Tests/` project inheriting `tests/Directory.Build.props`.
  - Keep pure logic in plain C# classes so every phase maintains the **90% minimum / 95%+ target** changed-file coverage gate via `.\mod.ps1 test -CoverageDetails`.
- **`mod.ps1` & Thunderstore Packaging:**
  - Extend `.\mod.ps1` build/package/release targets to iterate over the module manifest list (each mod having its own `Thunderstore/manifest.json` + shared `build/valheimvehicles_common.props`).
- **Verification Matrix per Phase:**
  - `.\mod.ps1 test` passes with zero failures.
  - Dedicated server + client boot with **all 8 mods** installed (existing save loads cleanly, zero missing prefabs/ZDO errors).
  - Boot with **only `vehicle-core` + `ValheimRAFT`** (no `power-system`, `rails`, `land`, `logistics`, `tools`, `underwater`) — zero `NullReferenceException`s, free-energy fallback active.
