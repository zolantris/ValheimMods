# PowerSystem Shields — Technical Specification, Implementation Summary & TODOs

> **Source Plan:** [powersystem-shield-generator.md](./powersystem-shield-generator.md)  
> **Player Guide:** [PowerSystem_Shields.md](../../../src/PowerSystem/docs/PowerSystem_Shields.md)

## Goal

Add a modular, Eitr-powered **Energy Shield System** to standalone `PowerSystem` (zero compile-time dependency on `VehicleCore`, while seamlessly integrating with `VehicleCore` vehicles, hammer tables, AssetBundles, and `PrefabRecipeConfig` when installed alongside the suite).

Core invariants:
- **Physical Barriers**: Deployed shields act as solid physics obstacles (`MeshCollider` + `IDestructible` receiver) that absorb incoming combat damage and block exterior entry.
- **Four Emitter Shapes**:
  1. **Dome (Bubble)**: Spherical barrier around the emitter. Upkeep scales with radius; maximum allowed radius scales with connected Shield Generators and nearby active shield emitters.
  2. **Rectangle 4x4 & 8x8 (Panels)**: Planar rectangular barriers placed like walls/panels with configurable width & height.
  3. **Custom (Convex Hull)**: 3D convex hull barrier wrapping the exterior of a host vehicle (via `PowerRuntimeHost.VehicleHullPointsProvider`) or surrounding base colliders (with padded-box fallback for degenerate/coplanar point sets).
- **Transfer-Rate Overload Balance**: Connected **Shield Generators** convert PowerSystem Eitr energy into shield transfer bandwidth (`TransferRatePerSecond`) and integrity bonuses. Fewer Shield Generators lower sustained recharge throughput, making shields easier to overwhelm under heavy DPS.
- **Broken / Overload Cooldown**: When overwhelmed to `0` integrity, the emitter enters an `Overloaded` cooldown (default `300s` / 5 minutes, configurable via ServerSync). While broken, the emitter does **not** re-deploy its barrier or drain Eitr until the cooldown expires.
- **One-Way Exit & Shield Remote Re-Entry**: Players inside a barrier can exit outward, but cannot re-enter from outside until the shield is disabled via the craftable handheld **Shield Remote** (or direct emitter interaction).
- **Configurable Attack Pass-Through**: Supports both `BlockBothSides` (blocks all attacks) and `AllowInteriorAttacks` (lets defenders fire/attack outward from inside while blocking exterior attacks), configurable globally and per emitter.
- **Adaptive Visuals**: Uses Valheim's shield bubble material when available (configurable MVP preference) and falls back to the custom adaptive `Custom/PowerShield` shader (`S_PowerShield.shader` / `M_PowerShield.mat`) with:
  - Continuous health tint (**Blue → Amber → Red**)
  - Procedural Voronoi **cracks** intensifying as health drops below 75%
  - **Hit distortion ripple** centered at world impact point `_HitPoint`
  - **Adaptive world-space triplanar tiling** scaled logarithmically across 4x4 panels, 8x8 panels, large domes, and custom convex hulls.

---

## Architecture Overview

```mermaid
flowchart LR
    subgraph PowerNet["PowerSystem Network (SharedScripts + PowerSystem)"]
        Src["PowerSourceData\n(Eitr Generator)"]
        Str["PowerStorageData\n(Eitr Storage)"]
        Pyl["PowerPylonData\n(Power Pylons)"]
        SGen["PowerShieldGeneratorData\n(Transfer Bandwidth & Bonuses)"]
        SEmit["PowerShieldEmitterData\n(Dome / 4x4 / 8x8 / Custom)"]
        Sim["PowerSystemSimulator\n(Authoritative Tick + Visuals)"]
    end

    subgraph Runtime["Valheim Runtime Integration (src/PowerSystem)"]
        GenB["PowerShieldGeneratorBridge"]
        EmitB["PowerShieldEmitterBridge\n(Mesh, MaterialPropertyBlock, One-Way Exit)"]
        Recv["PowerShieldBarrierReceiver\n(IDestructible)"]
        RPC["PowerShieldRPC\n(Server-Authoritative Sync & Hit VFX)"]
        Remote["PowerShieldRemoteService +\nPowerShieldRemotePatches"]
        UI["PowerSettingsUIPanel\n(Shield Settings Tab Section)"]
    end

    subgraph PureCores["Pure C# / Unity C# 9.0 Cores"]
        Geo["PowerShieldGeometryCore\n(Dome / Panel / ConvexHull / Side Checks)"]
        Vis["PowerShieldVisualCore\n(Health Color / Cracks / Ripple / Tile Scale)"]
    end

    subgraph OptionalHost["Optional VehicleCore Host (PowerRuntimeHost)"]
        Recipes["PrefabRecipeConfig\n(Single Source of Truth)"]
        Bundles["LoadValheimVehicleAssets\n(valheim-vehicles-power / shaders)"]
        Hull["VehicleHullPointsProvider\n(VehiclePiecesController Bounds)"]
    end

    Src --> Sim
    Str --> Sim
    Pyl --> Sim
    SGen --> Sim
    SEmit --> Sim

    Sim --> GenB
    Sim --> EmitB
    EmitB --> Geo
    EmitB --> Vis
    EmitB --> Recv
    Recv --> RPC
    Remote --> RPC
    UI --> RPC
    RPC --> SEmit

    OptionalHost -. runtime hooks .-> Runtime
```

---

## Prefabs & Craftable Items

All prefabs use the canonical `ValheimVehicles_` prefix and load from `valheim-vehicles-power` (shader in `valheim-vehicles-shaders`):

| Prefab ID | Unity Asset Filename | Type | Purpose |
| --- | --- | --- | --- |
| `ValheimVehicles_Power_Shield_Generator` | `mechanism_power_shield_generator.prefab` | Buildable Piece | Provides Eitr-to-shield transfer bandwidth (`15 Eitr/s` default), `+250` base integrity bonus, and `+6m` Dome max radius per generator. |
| `ValheimVehicles_Power_Shield_Emitter_Dome` | `mechanism_power_shield_emitter_dome.prefab` | Buildable Piece | Projects a spherical physical shield dome with configurable radius (`4m..60m`, capped by connected generators & nearby emitters). |
| `ValheimVehicles_Power_Shield_Emitter_4x4` | `mechanism_power_shield_emitter_4x4.prefab` | Buildable Piece | Projects a 4x4m rectangular planar shield barrier panel (configurable width/height `1m..32m`). |
| `ValheimVehicles_Power_Shield_Emitter_8x8` | `mechanism_power_shield_emitter_8x8.prefab` | Buildable Piece | Projects an 8x8m rectangular planar shield barrier panel (configurable width/height `1m..32m`). |
| `ValheimVehicles_Power_Shield_Emitter_Custom` | `mechanism_power_shield_emitter_custom.prefab` | Buildable Piece | Projects a 3D convex-hull physical shield wrapping a vehicle or nearby base colliders. |
| `ValheimVehicles_Power_Shield_Remote` | `item_power_shield_remote.prefab` | Handheld Tool Item | Workbench-crafted remote that toggles shields on its bound channel within range (`120m` default) so players who exit can disable shields to re-enter. |

---

## Balance, Upkeep & Overload Rules

1. **Generator Transfer Bandwidth**:
   - All operational `PowerShieldGeneratorData` nodes on a network sum their `TransferRatePerSecond` and split bandwidth across eligible (enabled, non-overloaded) emitters on that network.
   - Without at least one operational Shield Generator on the network, emitters stay `Unpowered`.
2. **Upkeep Formulas**:
   - **Dome**: `EffectiveRadius * Shield_DomeUpkeepPerMeter` (default `0.2 Eitr/s/m`).
   - **Rectangle (4x4 / 8x8)**: `(PanelWidth * PanelHeight) * Shield_RectangleUpkeepPerSquareMeter` (default `0.05 Eitr/s/m²`).
   - **Custom Convex Hull**: `CustomHullSurfaceArea * Shield_CustomUpkeepPerSquareMeter` (default `0.03 Eitr/s/m²`).
3. **Dome Radius Scaling**:
   - `EffectiveMaxRadius = Clamp(DomeBaseMaxRadius + ConnectedGenerators * DomeRadiusBonusPerGenerator + NearbySupportingEmitters * DomeRadiusBonusPerNearbyEmitter, DomeMinRadius, DomeHardMaxRadius)`.
4. **Damage Absorption, Recharge & Overload**:
   - Incoming damage reduces `Health` immediately on the server (`ApplyIncomingDamage`), triggering `Broadcast_ShieldHitVisual`.
   - On each simulation tick, leftover generator transfer bandwidth (after upkeep) draws Eitr from network storage to regenerate missing `Health` at `Shield_EnergyPerHealthPoint` (default `0.25 Eitr/HP`).
   - If incoming DPS exceeds generator recharge rate (or network Eitr runs dry) and `Health` reaches `0`, the shield enters `PowerShieldState.Overloaded` with `CooldownRemainingSeconds = Shield_OverloadCooldownSeconds` (default `300s`).
   - While `Overloaded`, the collider/visual barrier is disabled and the emitter drains **0 Eitr**. Once cooldown reaches `0`, if enabled and powered, it bootstraps back to `Active` with initial charge (`25%` max health) and recharges to full.
5. **One-Way Exit & Attack Modes**:
   - `PowerShieldGeometryCore.EvaluateOneWayExitPassThrough` tracks whether the local player started inside; when crossing outward near the boundary, `Physics.IgnoreCollision` temporarily lets them pass out, then restores solid collision once clear outside so re-entry requires disabling the shield (via **Shield Remote** or emitter interaction).
   - `PowerShieldAttackMode.BlockBothSides`: absorbs hits from both sides.
   - `PowerShieldAttackMode.AllowInteriorAttacks`: ignores melee/hit damage and `Projectile.OnHit` collisions originating from inside the shield while blocking all exterior attacks.

---

## Visuals & Custom Shader Specification

- **MVP Vanilla Material Reuse**: When `Shield_UseValheimBubbleMaterialFirst` is `true` (default), `PowerShieldEmitterBridge.ResolveShieldMaterial()` checks `ZNetScene.instance.GetPrefab("piece_shieldgenerator")` for Valheim's shield dome material first, and falls back to `M_PowerShield.mat` / `S_PowerShield.shader`.
- **Custom Shader (`Custom/PowerShield` — `S_PowerShield.shader`)**:
  - Properties pushed via `MaterialPropertyBlock` (zero per-frame material allocation):
    - `_ShieldColor` & `_Color`: continuous Blue (`(0.18, 0.68, 1.0)`) → Amber (`(1.0, 0.78, 0.18)`) → Red (`(1.0, 0.16, 0.12)`)
    - `_CrackIntensity`: `0` at ≥ 75% health, ramps smoothly to `1.0` at 0% health, driving procedural triplanar Voronoi crack lines
    - `_HitPoint` & `_DistortionStrength`: vertex displacement wave + highlight ring radiating from world impact point with quadratic decay over `0.75s`
    - `_TileScale`: logarithmic adaptive world-space tiling (`0.25..1.5`) so 4x4 panels, 8x8 panels, 60m domes, and custom hulls maintain crisp pattern scale
    - `_Opacity`: dynamic translucency boosted slightly on hits and cracks.

---

## Persistence (ZDO Keys) & Networking (RPCs)

- **ZDO Keys** (`PowerZdoVars.AllShieldZdoKeys`):
  - `ValheimVehicles_ShieldEnabled` (bool)
  - `ValheimVehicles_ShieldHealth` / `ValheimVehicles_ShieldMaxHealth` (float)
  - `ValheimVehicles_ShieldRadius` / `ValheimVehicles_ShieldWidth` / `ValheimVehicles_ShieldHeight` (float)
  - `ValheimVehicles_ShieldCooldownRemaining` (float)
  - `ValheimVehicles_ShieldAttackMode` (int)
  - `ValheimVehicles_ShieldType` (int)
  - `ValheimVehicles_ShieldTransferRate` (float)
  - `ValheimVehicles_ShieldState` (int)
  - `ValheimVehicles_ShieldCustomArea` (float)
- **Server-Authoritative RPCs** (`PowerShieldRPC`):
  - `RPC_PowerShield_Toggle`
  - `RPC_PowerShield_UpdateSettings`
  - `RPC_PowerShield_Damage`
  - `RPC_PowerShield_RemoteToggleChannel`
  - `RPC_PowerShield_HitVisual`

---

## Implementation Status & Remaining TODOs

### Completed (Included in This Draft PR)
- [x] Shared constants, ZDO keys, localization keys, and `PowerRuntimeHost` hooks in `ModUtils` + Unity plugin mirror.
- [x] Pure Unity C# 9.0 shield data models, overload cooldown state machine, generator transfer-rate balance, and `PowerSystemSimulator` integration.
- [x] Pure Unity C# 9.0 geometry core (`PowerShieldGeometryCore`: Dome icosphere, 4x4/8x8 subdivided panels, 3D incremental convex hull + padded box fallback, containment, one-way exit, attack pass-through).
- [x] Pure Unity C# 9.0 visual core (`PowerShieldVisualCore`: blue→amber→red health tint, crack ramp, hit ripple decay, adaptive tile scale).
- [x] Custom `S_PowerShield.shader`, `M_PowerShield.mat`, 6 stub `.prefab` + `.meta` files wired to `valheim-vehicles-power` / `valheim-vehicles-shaders`, and 6 placeholder icons in `GeneratedIcons/`.
- [x] Valheim bridges (`PowerShieldGeneratorBridge`, `PowerShieldEmitterBridge`, `PowerShieldBarrierReceiver`), server-authoritative `PowerShieldRPC`, `PowerShieldRemoteService`, Harmony patches (`PowerShieldRemotePatches`), `PowerSystemConfig` ServerSync entries, `PowerSettingsUIPanel` shield settings controls, and `PowerSystemPrefabs` registration.
- [x] `VehicleCore` integration (`PrefabNames`, `PrefabRecipeConfig`, `LoadValheimVehicleAssets`, `PrefabRegistryController` `VehicleHullPointsProvider` + `ShieldMaterialProvider`).
- [x] Translations synced across all 7 languages (`English`, `Chinese`, `French`, `German`, `Russian`, `Spanish`, `Ukrainian`) and player docs (`src/PowerSystem/README.md`, `src/PowerSystem/docs/PowerSystem_Shields.md`).
- [x] Opt-in `UnityMeshHarnessModule` in `NUnity` + comprehensive NUnit / `NUnity` unit & integration tests passing `.\mod.ps1 test -CI` (Debug + Release + changed-file coverage gate).

### Remaining TODOs (Before Marking Ready for Review / Release)
- [ ] **Unity 3D Art & Final Prefab Meshes**: Replace placeholder box-collider stubs in `src/ValheimRAFT.Unity/Assets/ValheimVehicles/Prefabs/PowerSystem/` with final 3D models, snap points, emissive status indicators, and hand attachment offsets for:
  - `mechanism_power_shield_generator.prefab`
  - `mechanism_power_shield_emitter_dome.prefab`
  - `mechanism_power_shield_emitter_4x4.prefab`
  - `mechanism_power_shield_emitter_8x8.prefab`
  - `mechanism_power_shield_emitter_custom.prefab`
  - `item_power_shield_remote.prefab`
- [ ] **Rebuild Split AssetBundles & Sprite Atlas**: Export updated `valheim-vehicles-power` and `valheim-vehicles-shaders` AssetBundles from Unity (`Tools -> ValheimVehicles -> Split AssetBundle Builder`), bake final rendered icons into `GeneratedIcons/` and `vehicle_icons.spriteatlasv2`.
- [ ] **In-Game Visual Tuning (`S_PowerShield.shader` vs Vanilla Bubble Material)**: Verify in-game rendering in Valheim (both `Shield_UseValheimBubbleMaterialFirst = true` and `false`), tune Fresnel rim brightness, Voronoi crack contrast, hit distortion displacement amplitude, and fog blending across Mistlands/Ashlands lighting.
- [ ] **Audio / Particle VFX**: Add placement, activation, overload-shatter, impact-deflection, and Shield Remote click SFX/VFX hooks.
- [ ] **Vehicle ConvexHull Fine-Grained Points**: Optionally upgrade `PowerRuntimeHost.VehicleHullPointsProvider` in `PrefabRegistryController.cs` to collect exact per-piece hull collider vertices (instead of `OnboardCollider.bounds` corners) so Custom shields hug irregular ship prows, masts, and sails tightly.
- [ ] **Multiplayer Dedicated Server Playtest**: End-to-end playtest with 2+ clients validating one-way exit + Shield Remote re-entry, interior vs exterior melee/bow/magic attacks, overload cooldown persistence across world save/reload, and moving-vehicle shield tracking.
- [ ] **Dedicated Shield Remote UI (Optional Polish)**: Add an optional quick-picker UI (using `VehicleGuiListComponent` / `GuiListState` / `GuiListFilterCore`) when holding Shift + Right Click with the Shield Remote to list/toggle individual shields or switch channels without aiming at a piece.
- [ ] **Optional `PowerShieldEmitterBridge` Coverage Polish**: Cover remaining edge-case branches in `PowerShieldEmitterBridge.cs` to raise it from `92.38%` to `95%+` (currently passes the 90% hard gate cleanly).
