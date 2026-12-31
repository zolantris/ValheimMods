# Vehicle Recall Teleporter — Technical Specification & Implementation Plan

## Goal

Add a craftable, Eitr-charged **Vehicle Recall Tool** (`ValheimVehicles_VehicleRecallTool`) and a buildable **Vehicle Recall Beacon** (`ValheimVehicles_VehicleRecallBeacon`) in `VehicleTools` so players can bind recalls to beacon-equipped vehicles, teleport directly onto them (including while swimming in water), reconfigure tools across discovered non-reset vehicles, recharge tools via the beacon's internal Eitr buffer (manual Refined Eitr or automatic `PowerSystem` transfer with swirling-circle VFX), and remove/revoke all bound recall tools from any vehicle via the Vehicle Config Build Hammer UI (`VehicleUIPanel`).

> **Source Plan**: [add-vehicle-recall-teleporter.md](./add-vehicle-recall-teleporter.md)

---

## Architecture Overview

Following the repository's `VehicleTools` / `Fabrication` and `PowerSystem` module boundaries, all pure domain logic, data codecs, validation rules, discovery persistence, list filtering/sorting, and landing-position math live in pure **C# 9.0** (`SharedScripts/Recall/`, block-scoped namespaces), while Unity/Valheim runtime adapters live in `VehicleTools` and integrate with `VehicleCore` and `PowerSystem` through `ModUtils` service contracts.

```mermaid
flowchart LR
    subgraph Shared["Pure C# 9.0 Core (SharedScripts/Recall/)"]
        Models["RecallModels & Constants"]
        Codec["RecallItemDataCodec"]
        DiscoveryCore["VehicleDiscoveryStoreCore"]
        Validation["RecallValidationCore"]
        ListCore["RecallVehicleListCore"]
        LandingCore["RecallLandingPositionCore"]
        RecipeCore["RecallUpgradeRecipeCore"]
        BeaconCore["RecallBeaconStorageCore"]
        SwirlVfxCore["RecallSwirlVfxCore"]
    end

    subgraph Tools["VehicleTools Runtime (src/VehicleTools/)"]
        Config["RecallConfig (ServerSync)"]
        ItemReg["VehicleRecallItemRegistry"]
        Beacon["VehicleRecallBeaconPrefab & VehicleRecallBeaconComponent"]
        VFX["RecallTransferVfxPool & RecallSwirlVfxComponent"]
        Controller["VehicleRecallController"]
        Channel["VehicleRecallChannelComponent"]
        RPC["VehicleRecallRPC"]
        UI["VehicleRecallUIPanel"]
        Patches["VehicleTools.Patches (RecallWaterUse_Patches, RecallRepairBlock_Patches, RecallUpgradeTier_Patches)"]
    end

    subgraph Core["VehicleCore Integration (src/VehicleCore/)"]
        VehicleUI["VehicleUIPanel (LocalSettings Revocation via IToolsService)"]
        Onboard["VehicleOnboardController (Discovery Hook)"]
        TP["Teleport_Patch.TeleportToVehicle + TeleportTargetTrackingCore"]
    end

    subgraph Power["PowerSystem Integration (via IPowerService / PowerRuntimeHost)"]
        PowerSvc["PowerServiceRegistry.Current (PowerNetworkService)"]
        Hover["PowerHoverComponent & PowerConduitHover (UseItem Hook)"]
        Plate["PowerConduitPlateBridge (Charge Plate Auto-Charge)"]
    end

    Patches --> Channel
    ItemReg --> Codec
    Beacon --> BeaconCore
    Beacon --> RPC
    Beacon --> PowerSvc
    Beacon --> VFX
    VFX --> SwirlVfxCore
    UI --> ListCore
    UI --> DiscoveryCore
    UI --> Controller
    Controller --> RPC
    Channel --> RPC
    RPC --> Validation
    RPC --> PowerSvc
    Hover --> Controller
    Plate --> Controller
    Onboard --> DiscoveryCore
    VehicleUI -->|"IToolsService"| RPC
    Controller --> TP
    TP --> LandingCore
```

### Key Design Decisions

1. **Module Ownership & Acyclic Dependencies**:
   - The feature lives in `src/VehicleTools/` with pure C# 9.0 logic under `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Recall/`, compiled into `VehicleTools.csproj` following the exact pattern used for `SharedScripts/Fabrication/`.
   - Cross-module integration uses existing `ModUtils` contracts so there are zero circular or hard cross-module dependencies:
     - `VehicleCore` -> `VehicleTools`: `IToolsService` (`src/ModUtils/Zolantris.ModUtils.Interfaces/IToolsService.cs`).
     - `VehicleTools` -> `PowerSystem`: `IPowerService` / `PowerServiceRegistry.Current` (`src/ModUtils/Zolantris.ModUtils.Power/IPowerService.cs`).
     - `PowerSystem` -> `VehicleTools`: lightweight hook(s) on `PowerRuntimeHost` (`src/ModUtils/Zolantris.ModUtils.Power/PowerRuntimeHost.cs`).
2. **Server-Authoritative Validation, Charging & Revocation**:
   - The server (`ZNet.instance.IsServer()`) is the sole source of truth for vehicle ZDO `RecallEpoch` verification, Eitr network energy consumption, live/rail vehicle pose resolution, fabrication/scrap lock checks, and recall-binding resets.
   - Clients only send intent RPCs and update local item metadata/UI after server confirmation (or optimistic UI refresh reconciled on response).
3. **Monotonic `RecallEpoch` Revocation Model**:
   - Every vehicle ZDO tracks `ValheimVehicles_RecallEpoch` (`int`, default `1`).
   - Removing all recall tools from a vehicle via the Config Build Hammer atomically increments `ValheimVehicles_RecallEpoch` on the server.
   - That single integer bump invalidates **every** bound tool (whether held, in a chest, dropped, or belonging to an offline player) **and** every player's prior discovery entry for that vehicle until they physically re-board it.
4. **Reuse Existing Infrastructure (No Duplication)**:
   - **Teleport & Arrival Tracking**: Reuse `Teleport_Patch` (`src/VehicleCore/ValheimVehicles.Patches/Teleport_Patch.cs`) and `TeleportTargetTrackingCore` (`src/VehicleCore/ValheimVehicles.Helpers/TeleportTargetTrackingCore.cs`), including `RailServiceRegistry.Current.TryResolveRailVehiclePose`, `ZoneSystem.PokeLocalZone`, waiting for `PiecesController.IsInitialPieceActivationComplete || PiecesController.IsActivationComplete`, kinematic hold during load, and `OnboardController.AddPlayerToLocalShip(player)`.
   - **Searchable / Sortable UI Lists**: Reuse `VehicleGuiListComponent`, `GuiListState`, and `GuiListFilterCore` (`src/VehicleCore/ValheimVehicles.UI/VehicleGuiListComponent.cs`).
   - **Eitr Power Networks**: Reuse `PowerServiceRegistry.Current` (`PowerNetworkService`: `TryFindNearestNetwork`, `GetNetworkEnergySummary`, `ConsumeNetworkEnergy`).
   - **Persistent Vehicle IDs**: Reuse `ZdoWatchController` (`ZdoWatcher`) for persistent vehicle ID lookup (`GetPersistentID` / `GetZdo`).
   - **Fabrication / Scrap Guards**: Reuse `FabricationServiceRegistry.Current.IsVehicleFabricating(persistentId)` (`src/ModUtils/Zolantris.ModUtils.Interfaces/IFabricationService.cs`) to block recalls into vehicles actively being fabricated or scrapped.
5. **Standalone-Capable Beacon & Automatic `PowerSystem` Discovery**:
   - `VehicleToolsPlugin.Awake()` registers `PrefabNames.VehicleRecallBeacon` with `PowerServiceRegistry.RegisterClusterParticipant(...)` (`PowerClusterRole.PassiveConsumer`, following `PowerParticipantBootstrap.cs`) so `PowerSystem` discovers beacons automatically with zero circular references.
   - Because the beacon maintains its own internal Eitr energy storage, the Recall system works **standalone** (fed manually with Refined Eitr `$item_eitr`) **and** automatically pulls energy from `PowerSystem` (emitting `PowerTransferVisualPool` arcs) whenever `PowerSystem` is installed.

---

## Core Design

### 1. Item Prefab, Custom Data & Durability-Bar Charge Display

- **Canonical Prefab Name**: `ValheimVehicles_VehicleRecallTool` (uses the required `ValheimVehicles_` prefix; never `VV_`).
- **Prefab Constant**: Add `PrefabNames.VehicleRecallTool` in `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Core/PrefabNames.cs`.
- **Registration**: Registered in `VehicleTools` via `VehicleRecallItemRegistry` (called from `ToolsPrefabs.Register()`), using Jötunn `CustomItem` with:
  - `m_itemType = ItemDrop.ItemData.ItemType.Tool`
  - `m_useDurability = true`
  - `m_maxQuality = RecallConfig.MaxToolQuality` (default `6`, configurable)
  - `RepairStation = ""` (no vanilla repair station)
- **Crafting & Upgrade Progression** (Black Forge by default, station configurable):
  - **Levels 1–3 (Mistlands Tier — Base Craft & Upgrades 2–3)**: Require **Refined Eitr (`Eitr`) + Black Core (`BlackCore`)** (plus optional base frame material, configurable) at the Black Forge.
  - **Levels 4–6 (Ashlands Tier — Upgrades 4–6)**: Require **Flametal (`FlametalNew`) + Refined Eitr (`Eitr`)** at the Black Forge, unlocking portal-restricted item (ore/metal) bypass at Level 4 (`OreBypassRequiredQuality = 4`).
- **Tiered Upgrade Recipe Handling (`RecallUpgradeRecipeCore` + `RecallUpgradeTier_Patches.cs`)**:
  - Vanilla Valheim's `Piece.Requirement.m_amountPerLevel` uses a single fixed ingredient list across all quality levels, so it cannot natively swap from Mistlands (`Eitr` + `BlackCore`) on Levels 1–3 to Ashlands (`FlametalNew` + `Eitr`) on Levels 4–6 on the same prefab.
  - Resolve requirements by `targetQuality` in pure C# (`RecallUpgradeRecipeCore`) and apply them via a dedicated Harmony patch file `src/VehicleTools/VehicleTools.Patches/RecallUpgradeTier_Patches.cs` (namespace `VehicleTools.Patches`) across `InventoryGui.SetupRequirementList`, `Player.HaveRequirements`, `Player.ConsumeResources`, and `InventoryGui.DoCrafting`, while preserving `ValheimVehicles_RecallCharge` across upgrades.
- **`ItemDrop.ItemData.m_customData` Keys** (all `ValheimVehicles_` prefixed, managed exclusively by `RecallItemDataCodec`):

| Key | Type (Serialized String) | Purpose |
|---|---|---|
| `ValheimVehicles_RecallVehicleId` | `int` | Persistent vehicle ID from `ZdoWatchController` (`0` = unbound) |
| `ValheimVehicles_RecallEpoch` | `int` | Vehicle's `ValheimVehicles_RecallEpoch` captured at bind time |
| `ValheimVehicles_RecallVehicleName` | `string` | Cached vehicle display name for tooltip/HUD |
| `ValheimVehicles_RecallVehicleVariant` | `string` | Cached vehicle variant (`Water`, `Land`, `Air`, `Rail`) |
| `ValheimVehicles_RecallCharge` | `float` | Authoritative stored Eitr charge (`0` to `EffectiveMaxChargeCapacity(quality)`) |

- **Vehicle ZDO Key**:
  - Add `public const string VehicleRecallEpoch = "ValheimVehicles_RecallEpoch";` to `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Shared.Constants/VehicleZdoVars.cs`.
- **Durability Bar Charge Mirroring**:
  - Map `m_durability` proportionally to `RecallCharge / EffectiveMaxChargeCapacity(quality) * m_shared.m_maxDurability`.
  - Clamp displayed durability to `>= 0.01f` when equipped so players can still equip and select an empty tool in order to charge or reconfigure it.
- **Free-Repair Bypass Prevention & Upgrade Charge Preservation**:
  - Add a dedicated Harmony patch class in `src/VehicleTools/VehicleTools.Patches/RecallRepairBlock_Patches.cs` (namespace `VehicleTools.Patches`):
    - `[HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.CanRepair))]` postfix returning `false` whenever the item prefab is `ValheimVehicles_VehicleRecallTool`, ensuring workbenches/forges cannot restore charge without Eitr power.
    - **Upgrade Charge Preservation**: In vanilla Valheim, `InventoryGui.DoCrafting` resets `item.m_durability = item.GetMaxDurability()` when upgrading an item. Hook the upgrade path so `ValheimVehicles_RecallCharge` in `m_customData` is preserved across upgrades and `m_durability` is re-mapped against the newly increased `EffectiveMaxChargeCapacity(newQuality)` — preventing upgrades from granting a free Eitr refill.

---

### 2. Vehicle Recall Beacon (Binding, Internal Power Storage & Power Transfer VFX)

Adds a buildable **Vehicle Recall Beacon** (`ValheimVehicles_VehicleRecallBeacon`) that acts as the physical binding anchor, Priority 1 landing pad, internal Eitr power tank, and tool charger.

- **Prefab & Placement**:
  - Canonical prefab name: `ValheimVehicles_VehicleRecallBeacon` (`PrefabNames.VehicleRecallBeacon`, strictly `ValheimVehicles_` prefix).
  - Registered in `VehicleTools` via `VehicleRecallBeaconPrefab.cs` (called from `ToolsPrefabs.Register()`), buildable through the Vehicle Build Hammer.
  - Mountable on any vehicle (parented via `VehicleZdoVars.MBParentId`) to serve as the vehicle's **binding point** and **Priority 1 arrival landing pad**; can also be placed at a stationary base as a tool recharging station.
  - Configurable `RequireBeaconOnVehicleToBind` (`bool`, default `true`) and `RequireBeaconOnVehicleToRecall` (`bool`, default `true`): when enabled, binding requires an active beacon on the vehicle and recalls fail cleanly with `RecallFailureReason.NoBeaconOnVehicle` if the beacon was destroyed or removed.
- **Explicit Binding Invariant (Critical)**:
  - Recall Beacons (both **standalone** and **vehicle-mounted**) must **only** be discovered or bound to a player's Recall Tool when that player explicitly interacts with the beacon (e.g., pressing `[E]` or using the Recall Tool on it).
  - Never auto-discover or auto-bind beacons based on proximity, loaded zone presence, or opening `VehicleRecallUIPanel`. Active standalone beacon scans may only refresh live world positions/distances for beacons already recorded on the player's tool.
- **ZDO Keys** (added to `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Shared.Constants/VehicleZdoVars.cs`):
  - `public const string RecallBeaconEnergy = "ValheimVehicles_RecallBeaconEnergy";` (`float`, current stored internal energy)
  - `public const string RecallBeaconEnergyCapacity = "ValheimVehicles_RecallBeaconEnergyCapacity";` (`float`, configured capacity)
- **Player Interactions (`VehicleRecallBeaconComponent` implementing `Hoverable`, `Interactable`)**:
  - **Hover Text** (localized via `ToolsTranslations`): Displays internal energy (`Energy: X / Y`), power source status (`Eitr Network Connected` vs `Manual Eitr Mode`), and interaction hints.
  - **`[E]` (Interact)**: Binds the player's equipped/inventory Recall Tool to the beacon's parent vehicle (recording `VehiclePersistentId`, `RecallEpoch`, and beacon `LocalOffset`, and recording vehicle discovery) and triggers tool recharge if the beacon holds energy.
  - **`[Shift + E]` (Alt-Interact) or `UseItem` with Refined Eitr (`$item_eitr`)**: Feeds Refined Eitr from the player's inventory into the beacon's internal power storage via server-authoritative `RPC_RecallBeacon_AddEitr` (same anti-desync commit/ack pattern as `PowerHoverComponent.TryAddFuel`), converting `1 Refined Eitr` → `BeaconEnergyPerEitrItem` (default `50f`, configurable).
  - **`UseItem` with `ValheimVehicles_VehicleRecallTool`**: Binds to this beacon's vehicle and immediately recharges the tool.
  - **`[Hold E]`**: Opens `VehicleRecallUIPanel` for full discovered-vehicle and charge management.
- **Dual Power-Charging Architecture (`RecallBeaconStorageCore`)**:
  1. **Manual Eitr Fueling (Always Available)**: Works even when `PowerSystem` is not installed. Players feed Refined Eitr (`$item_eitr`) to fill the beacon's internal buffer (`0..BeaconMaxEnergyCapacity`, default `300f`).
  2. **Automatic `PowerSystem` Transfer (When `PowerSystem` Is Installed)**:
     - The beacon registers as a `PowerClusterRole.PassiveConsumer` participant in `PowerServiceRegistry`.
     - A server-side staggered tick inspects beacons below `BeaconMaxEnergyCapacity` and automatically pulls energy from vehicle onboard storages (`PowerServiceRegistry.Current.ConsumeVehicleOnboardStorageEnergy`) and/or the nearest power network (`TryFindNearestNetwork` + `ConsumeNetworkEnergy`) at up to `BeaconAutoChargeRatePerSecond` (default `25f` Eitr/sec).
     - Emits a `PowerTransferVisualEvent` arc from the supplying power storage/node to the beacon when `PowerTransferVisualPool` is active.
  3. **Beacon → Player Recall Tool Charging (Proximity + On-Interact)**:
     - When a player carrying an uncharged `ValheimVehicles_VehicleRecallTool` is within `BeaconToolChargeRadius` (default `5f` meters, configurable) of a beacon with internal energy `> 0` (or interacts with it), the beacon automatically transfers power to the tool at `BeaconToolTransferRatePerSecond` (default `50f` energy/sec) via server-authoritative `RPC_RecallBeacon_TransferToTool` (atomic deduction from beacon ZDO + credit to tool's `ValheimVehicles_RecallCharge`).
- **Power Transfer VFX (`RecallTransferVfxPool`, `RecallSwirlVfxComponent`, `RecallSwirlVfxCore`)**:
  - Zero-GC-per-frame pooled visuals, broadcast to nearby peers (`<= 60m`) via `RPC_RecallBeacon_BroadcastVfx`:
    1. **Player Provides Eitr → Beacon (`PlayerToBeacon`)**: Animated Eitr energy beam/arc from player (`playerPos + Vector3.up * 1.1f`) into the beacon crystal (`beaconTopPos`) plus a crystal pulse burst. Reuses `PowerRuntimeHost.BeamMaterialProvider` / `EitrTransferBeamController` preset when available, with a lightweight pooled `LineRenderer` fallback when `PowerSystem` is absent.
    2. **Beacon Sends Power → Player Tool (`BeaconToPlayer`)**:
       - Energy arc from beacon crystal to player (`beaconTopPos → playerPos + Vector3.up * 1.1f`).
       - **Animated Swirling Circle Around the Player (`RecallSwirlVfxComponent` + pure C# `RecallSwirlVfxCore`)**:
         - Pre-allocated `Vector3[]` vertex buffers driving pooled `LineRenderer` orbital ring(s) around the player (`radius ≈ 1.05m`), rotating with smooth angular velocity and vertical helical wave/lift from feet toward chest as energy fills.
         - Follows `player.transform.position` smoothly in `Update()` with zero per-frame allocations.
         - Smooth alpha fade-in on transfer start and completion flash/fade-out when the tool reaches full charge or the player exits range.

---

### 3. Vehicle Discovery & Reconfiguration

Supports the requirement: *"The tool can be reconfigured to match any discovered vehicles provided they are not reset."*

- **Discovery Triggers**:
  - Interacting with a vehicle's `ValheimVehicles_VehicleRecallBeacon` (primary bind flow).
  - Local player boards a vehicle via `VehicleOnboardController.AddPlayerToLocalShip(Player)`.
  - Local player pilots/controls a vehicle.
  - Local player opens `VehicleUIPanel` targeting a vehicle.
- **Persistence**:
  - Stored per-character, scoped per-world inside `Player.m_customData["ValheimVehicles_DiscoveredVehicles"]` (keyed by world UID so discoveries never bleed across worlds).
  - Managed via pure C# `VehicleDiscoveryStoreCore`.
  - Each record stores:
    - `VehiclePersistentId` (`int`)
    - `DiscoveredEpoch` (`int` — vehicle ZDO's `ValheimVehicles_RecallEpoch` at discovery time)
    - `LastKnownName` (`string`)
    - `VehicleVariant` (`string`)
    - `LastDiscoveredUtcTicks` (`long`)
- **Reconfiguration Eligibility Check**:
  - Opening `VehicleRecallUIPanel` sends `RPC_Recall_QueryDiscoveredStatus` with the player's discovered `VehiclePersistentId` list.
  - The server inspects live ZDOs via `ZdoWatchController` / `ZDOMan` and replies with per-vehicle status: `Exists`, `HasActiveBeacon`, `CurrentEpoch`, `LiveName`, `LiveVariant`, `WorldPosition`, `IsLockedByFabricationOrScrap`.
  - Client classification (`RecallValidationCore`):
    - `Exists && CurrentEpoch == DiscoveredEpoch && (!RequireBeaconOnVehicleToBind || HasActiveBeacon)` → **Eligible** (player may bind/rebind the tool to this vehicle).
    - `Exists && CurrentEpoch == DiscoveredEpoch && RequireBeaconOnVehicleToBind && !HasActiveBeacon` → **No Beacon** (binding disabled; row displays *"No Beacon — Place a Recall Beacon on this vehicle"*).
    - `Exists && CurrentEpoch != DiscoveredEpoch` → **Reset** (binding disabled; row displays *"Reset — Re-board vehicle to rediscover"*; any tool still bound to the old epoch is rejected on recall).
    - `!Exists` → **Destroyed / Missing** (binding disabled; player may prune the stale entry).

---

### 4. Water-Safe Usage

Supports the requirement: *"Can be used in the water."*

- **Vanilla Limitation**: When `Character.IsSwimming()` is `true`, Valheim's `Humanoid.UpdateEquipment()` calls `HideHandItems()` and blocks equipping or swinging hand tools.
- **Solution (`src/VehicleTools/VehicleTools.Patches/RecallWaterUse_Patches.cs`)**:
  - Harmony prefix on `Humanoid.UseItem(Inventory, ItemDrop.ItemData, bool)`:
    - When `item` is `ValheimVehicles_VehicleRecallTool` and the player is swimming (or when instant-hotbar-use is enabled):
      - Normal hotbar press: starts the recall channel directly without needing hand-equip (avoids fighting `HideHandItems()`).
      - Alt / Shift + hotbar press (or configurable secondary hotkey): opens `VehicleRecallUIPanel` even while swimming.
- **On-Land Controls**:
  - Equipping holds the tool in hand.
  - Primary Attack (`LMB`): starts recall channel (or opens `VehicleRecallUIPanel` if currently unbound).
  - Secondary Attack (`RMB`) or configurable hotkey: opens `VehicleRecallUIPanel`.
- **Channeling & Cancel Rules (`VehicleRecallChannelComponent`)**:
  - Tolerates gentle wave bobbing and treading water drift while swimming:
    - Horizontal drift tolerance: `2.5m` while swimming (`1.0m` on land), configurable via `RecallConfig`.
  - Cancels cleanly with **zero Eitr charge spent** on:
    - Incoming damage (`Character.Damage` check when `CancelChannelOnDamage` is enabled).
    - Player death.
    - Explicit cancel, dodge, or block input.
    - Exceeding horizontal drift tolerance.
    - Server rejecting recall validation (e.g., `BindingReset`, vehicle fabricating/scrapping, or insufficient charge).

---

### 5. Removing All Tools via the Config Build Hammer

Supports the requirement: *"All tools can be removed from any vehicle via the config build hammer."*

- **Entry Point**:
  - Equip the Vehicle Build Hammer (`PrefabNames.VehicleHammer`, `"ValheimVehicles_vehicle_hammer"`) and open `VehicleUIPanel` → **Local Settings** tab, targeting the onboard or looked-at vehicle.
- **UI Section (via `IToolsService`)**:
  - When `ToolsServiceRegistry.IsToolsModuleActive` is `true`, `VehicleUIPanel.RenderLocalSettings()` renders a **"Recall Teleporter Security"** section provided by `VehicleTools`:
    - Displays current `Binding Revision: #<RecallEpoch>`.
    - Two-step confirmation flow (matching `StationBuilder_ConfirmScrap`):
      1. **"Remove All Recall Tools"**
      2. **"Confirm Remove All Tools"** / **"Cancel"**
- **Server-Authoritative Reset Flow**:
  1. Client sends `RPC_Recall_ResetVehicleBindings(vehicleZdoId, vehiclePersistentId)`.
  2. Server checks permissions (default: any player who can edit vehicle config; optionally restricted via `RecallConfig.ResetToolsRequireAdminOrCreator`).
  3. Server claims/updates the vehicle ZDO, atomically increments `ValheimVehicles_RecallEpoch` (`current + 1`), and broadcasts `RPC_Recall_VehicleEpochChanged(vehiclePersistentId, newEpoch)` to connected clients.
  4. Clients immediately update their toast (`"Saved"` / `"All recall tools removed from <VehicleName>."`) and refresh `VehicleUIPanel` and any open `VehicleRecallUIPanel`.
  5. Any player attempting to recall with a tool holding `< newEpoch` receives an immediate server rejection (`BindingReset`) without spending charge.

---

### 6. Eitr Power System Charging & Balance

Supports the requirement: *"Requires eitr power system to charge the tool."*

#### Charging Paths
1. **Vehicle Recall Beacon (Primary, Standalone or `PowerSystem`-Backed)**:
   - Place a `ValheimVehicles_VehicleRecallBeacon` on a vehicle or base (see §2). Feed it Refined Eitr (`$item_eitr`) manually, **or** let it auto-pull power from `PowerSystem` when installed; the beacon charges tools automatically on proximity or interact and plays the swirling-circle VFX around the player.
2. **Direct `UseItem` on Eitr Power Pieces** (when `PowerSystem` is installed):
   - Using the Recall Tool directly on:
     - `PowerStorageBridge` (`PowerPrefabNames.Mechanism_Power_Storage_Eitr` / `ValheimVehicles_Power_Storage_Eitr`)
     - `PowerSourceBridge` (`PowerPrefabNames.Mechanism_Power_Source_Eitr` / `ValheimVehicles_Power_Source_Eitr`)
     - `PowerConduitPlateBridge` (`PowerPrefabNames.Mechanism_Power_Conduit_Charge_Plate` / `ValheimVehicles_Power_Conduit_Charge_Plate`)
   - Wired via `PowerHoverComponent.UseItem` and `PowerConduitHover.UseItem` delegating through a lightweight hook on `PowerRuntimeHost` so `PowerSystem` retains zero compile-time dependency on `VehicleTools`.
3. **Standing on an Eitr Charge Plate (`PowerConduitMode.Charge`)**:
   - Optional automatic trickle-charging of uncharged Recall Tools in the local player's inventory while standing on an active Charge Plate (`RecallConfig.AllowChargePlateAutoCharge`, default `true`).
4. **Configurator UI Quick-Charge Button**:
   - Inside `VehicleRecallUIPanel`, a **"Charge from Nearby Eitr Network"** button enabled whenever `PowerServiceRegistry.Current.TryFindNearestNetwork(playerPos, ChargeRangeMeters, out networkId)` finds a network with available Eitr energy.

#### Server Charge Transaction & Missing-PowerSystem Behavior
- Direct power-network paths (`2`–`4`) validate player proximity (`<= ChargeRangeMeters`), verify `PowerServiceRegistry.Current.IsPowerSystemActive`, consume Eitr energy atomically via `ConsumeNetworkEnergy` (with refund/rollback if the response cannot be dispatched or validation fails), and return the exact granted charge amount.
- **When `PowerSystem` is not installed**: Players charge tools via the **Vehicle Recall Beacon** fueled manually with **Refined Eitr (`$item_eitr`)** — there is no dead-end even with `AllowFreeChargeWhenPowerSystemMissing = false`. Direct network charging still reports a clear error toast (*"Error: Requires the Eitr Power System to charge — or use a Recall Beacon fueled with Eitr."*) unless server admins explicitly enable `AllowFreeChargeWhenPowerSystemMissing = true`.

#### Upgrade Tiers, Distance Limits, Power Storage & Portal-Item Bypass
All formulas live in pure C# (`RecallValidationCore`) and are evaluated authoritatively on both client (UI preview) and server (enforcement):

- **Max Recall Distance** (`OutOfRange` rejected when exceeded):
  - `EffectiveMaxDistance(quality) = BaseMaxRecallDistanceMeters + (quality - 1) * UpgradeDistanceBonusPerLevel`
  - Setting `BaseMaxRecallDistanceMeters <= 0` disables the range cap.
  - Defaults: `BaseMaxRecallDistanceMeters = 1000f`, `UpgradeDistanceBonusPerLevel = 500f` (**+500 units per upgrade**: Mistlands Lv1 `1,000m`, Lv2 `1,500m`, Lv3 `2,000m` → Ashlands Lv4 `2,500m`, Lv5 `3,000m`, Lv6 `3,500m`).
- **Stored Power Scaling ("Power Saved")**:
  - Upgrading increases stored Eitr capacity in the tool:
    `EffectiveMaxChargeCapacity(quality) = BaseMaxChargeCapacity + (quality - 1) * UpgradeChargeCapacityBonusPerLevel`
  - Defaults: `BaseMaxChargeCapacity = 100f`, `UpgradeChargeCapacityBonusPerLevel = 50f` (Lv1 `100`, Lv2 `150`, Lv3 `200`, Lv4 `250`, Lv5 `300`, Lv6 `350` Eitr stored).
  - Optional efficiency discount per upgrade: `UpgradeEnergyDiscountPerLevel` (default `0f`, configurable e.g. `0.05`–`0.15`, clamped to `MaxUpgradeEnergyDiscount` so recall cost always stays above a positive minimum).
- **Distance-Scaled Eitr Power Cost**:
  - Distant recalls consume more Eitr power (configurable):
    - `rawCost = BaseEnergyCostPerRecall + (distanceMeters / 1000f) * DistanceEnergyCostPer1000m`
    - `effectiveCost = rawCost * (1f - Clamp((quality - 1) * UpgradeEnergyDiscountPerLevel, 0f, MaxUpgradeEnergyDiscount))`
  - Defaults: `BaseEnergyCostPerRecall = 25f`, `DistanceEnergyCostPer1000m = 50f` (e.g., `500m` = `50` Eitr, `1,000m` = `75` Eitr, `2,000m` = `125` Eitr — creating natural synergy with upgrading both range and stored power).
- **Portal-Restricted Items (Ore/Metals)**:
  - **Prevented by default**: `RespectVanillaPortalRestrictions = true` honors `Player.IsTeleportable()` and Valheim world modifiers.
  - **Admin global override**: Set `RespectVanillaPortalRestrictions = false` to allow all tiers to teleport with portal-restricted items.
  - **Upgrade-tier bypass**: When `AllowUpgradeToBypassPortalRestrictions = true` (default), upgrading the tool to `OreBypassRequiredQuality` (default `4` — first Ashlands **Flametal + Refined Eitr** upgrade, Levels 4–6) allows teleporting with portal-restricted items, matching Ashlands Stone Portal progression.

#### Balance & Configuration (`src/VehicleTools/VehicleTools.Config/RecallConfig.cs`)
Bound in `VehicleToolsPlugin.Awake()` via `RecallConfig.BindConfig(Config, ModConfigSync)` with ServerSync `IsAdminOnly`:

| Config Key | Type | Default | Description |
|---|---|---|---|
| `EnableVehicleRecallTool` | `bool` | `true` | Master toggle for crafting/using the tool |
| `MaxToolQuality` | `int` | `6` | Maximum upgrade tier (Levels 1–3 Mistlands, Levels 4–6 Ashlands) |
| `BaseMaxChargeCapacity` | `float` | `100f` | Base maximum Eitr charge stored at Quality 1 |
| `UpgradeChargeCapacityBonusPerLevel` | `float` | `50f` | Additional stored Eitr capacity gained per upgrade level |
| `BaseEnergyCostPerRecall` | `float` | `25f` | Flat base charge spent per recall |
| `DistanceEnergyCostPer1000m` | `float` | `50f` | Additional Eitr charge cost per 1,000m of recall distance |
| `UpgradeEnergyDiscountPerLevel` | `float` | `0f` | Optional fractional cost reduction per upgrade level (clamped to `MaxUpgradeEnergyDiscount`) |
| `BaseMaxRecallDistanceMeters` | `float` | `1000f` | Base max recall range at Quality 1 (`<= 0` = unlimited) |
| `UpgradeDistanceBonusPerLevel` | `float` | `500f` | Additional max recall range (units/meters) gained per upgrade level |
| `EitrToChargeRatio` | `float` | `1f` | Conversion ratio from network Eitr energy to tool charge |
| `ChargeRangeMeters` | `float` | `8f` | Maximum distance to an Eitr network/node for charging |
| `AllowChargePlateAutoCharge` | `bool` | `true` | Auto trickle-charge uncharged tools while standing on a Charge Plate |
| `AllowFreeChargeWhenPowerSystemMissing` | `bool` | `false` | Allow free recharge when `PowerSystem` is not installed |
| `RecallChannelDurationSeconds` | `float` | `3f` | Channel duration before teleport executes |
| `RecallCooldownSeconds` | `float` | `1f` | Per-player cooldown between recalls |
| `CancelChannelOnDamage` | `bool` | `true` | Abort channel (no charge spent) when player takes damage |
| `MaxChannelDriftLandMeters` | `float` | `1.0f` | Allowed horizontal drift while channeling on land |
| `MaxChannelDriftWaterMeters` | `float` | `2.5f` | Allowed horizontal drift while channeling in water |
| `RespectVanillaPortalRestrictions` | `bool` | `true` | Blocks portal-restricted items (`Player.IsTeleportable()` & world modifiers) by default |
| `AllowUpgradeToBypassPortalRestrictions` | `bool` | `true` | Allows upgraded tools to bypass portal-restricted item checks |
| `OreBypassRequiredQuality` | `int` | `4` | Minimum tool quality required to bypass portal restrictions (Quality 4 = first Flametal + Refined Eitr upgrade) |
| `ResetToolsRequireAdminOrCreator` | `bool` | `false` | Restrict "Remove All Recall Tools" to vehicle creator or server admins |
| `RequireBeaconOnVehicleToBind` | `bool` | `true` | Requires an active `ValheimVehicles_VehicleRecallBeacon` on a vehicle to bind a tool |
| `RequireBeaconOnVehicleToRecall` | `bool` | `true` | Rejects recalls (`NoBeaconOnVehicle`) if the bound vehicle no longer has an active beacon |
| `BeaconMaxEnergyCapacity` | `float` | `300f` | Internal Eitr energy storage capacity of each Recall Beacon |
| `BeaconEnergyPerEitrItem` | `float` | `50f` | Internal energy gained per manually fed Refined Eitr (`$item_eitr`) |
| `BeaconAutoChargeRatePerSecond` | `float` | `25f` | Max energy/sec pulled automatically from `PowerSystem` when installed |
| `BeaconToolTransferRatePerSecond` | `float` | `50f` | Energy/sec transferred from a Recall Beacon to a player's Recall Tool |
| `BeaconToolChargeRadius` | `float` | `5f` | Proximity radius (meters) within which a beacon charges carried tools |
| `BeaconPowerLinkRange` | `float` | `16f` | Max range (meters) for beacon auto-discovery of nearby `PowerSystem` networks |
| `EnableBeaconTransferVfx` | `bool` | `true` | Enables pooled beams and animated swirling-circle VFX around the player |

- **Crafting & Upgrade Recipe Config**:
  - **Levels 1–3 (Mistlands Tier)**: **Refined Eitr (`Eitr`) + Black Core (`BlackCore`)** scaling per level, configurable so servers can tune progression.
  - **Levels 4–6 (Ashlands Tier)**: **Flametal (`FlametalNew`) + Refined Eitr (`Eitr`)** scaling per level, configurable via `RecallConfig` / recipe config.

---

### 7. Safe Vehicle Teleportation, Moving Vehicles & Unloaded Zones

- **Server Pre-Teleport Validation (`RPC_Recall_RequestTeleport`)**:
  - Vehicle ZDO exists and is valid.
  - **Beacon check**: when `RequireBeaconOnVehicleToRecall` is `true`, vehicle must have an active `ValheimVehicles_VehicleRecallBeacon` ZDO; otherwise rejects with `RecallFailureReason.NoBeaconOnVehicle`.
  - Vehicle is not currently fabricating or scrapping (`FabricationServiceRegistry.Current.IsVehicleFabricating(persistentId)`).
  - Tool quality (`item.m_quality`) is sent and validated against server bounds (`1..MaxToolQuality`).
  - Tool's `RecallEpoch` matches vehicle ZDO's `ValheimVehicles_RecallEpoch`.
  - **Range check**: `distanceMeters <= EffectiveMaxDistance(quality)` (when `BaseMaxRecallDistanceMeters > 0`); otherwise rejects with `RecallFailureReason.OutOfRange` displaying current vs. max distance and an upgrade hint.
  - **Distance-scaled charge check**: tool has sufficient `RecallCharge` for `ComputeRecallEnergyCost(distanceMeters, quality)`.
  - **Cooldown check**: per-player recall cooldown has elapsed.
  - **Portal-restriction check**: blocked if `RespectVanillaPortalRestrictions && !player.IsTeleportable()` **unless** `AllowUpgradeToBypassPortalRestrictions && quality >= OreBypassRequiredQuality`.
  - **Charge deduction happens only after channel completes and server approves.**
- **Authoritative Vehicle Pose Resolution Priority**:
  1. Loaded `VehicleManager` transform (`transform.position`, `transform.rotation`).
  2. Rail vehicle pose via `RailServiceRegistry.Current.TryResolveRailVehiclePose(...)`.
  3. Vehicle ZDO `GetPosition()` / `GetRotation()`.
- **Arrival Safety (Reusing `Teleport_Patch` + `TeleportTargetTrackingCore`)**:
  - Unparents player from any current vehicle and detaches from seats/ladders/harnesses (`AttachStop`).
  - Invokes new `Teleport_Patch.TeleportToVehicle(...)` helper reusing:
    - `Player.UpdateTeleport` live target tracking (`GetTeleportTargetPos`).
    - `TrackVehiclePortalArrival` (`m_body.isKinematic = true`, `ZoneSystem.PokeLocalZone`, wait until `PiecesController.IsInitialPieceActivationComplete || PiecesController.IsActivationComplete`).
  - Once pieces activate, `RecallLandingPositionCore` computes a safe deck landing position in priority order:
    1. **Vehicle Recall Beacon local offset** (lands cleanly on/beside the placed beacon pad).
    2. Steering wheel / helm deck offset if present.
    3. Downward raycast from above vehicle bounds onto vehicle deck pieces.
    4. Safe fallback above vehicle root so the player never spawns inside hull colliders or falls out of an airship.
  - Calls `OnboardController.AddPlayerToLocalShip(player)` on arrival so camera collision exclusion, zoom overrides, and vehicle parenting apply immediately.

---

### 8. In-Game uGUI (`VehicleRecallUIPanel`)

Follows `.agents/rules/ui-panels.md`:

- **Reusable List Controls**:
  - `VehicleGuiListComponent.CreateListControls`, `CreateHorizontalRow`, `AddActionSpacer`.
  - `GuiListState` reset via `state.Reset(sortAscending: true)` on open and close.
  - `GuiListFilterCore` for search filtering and sorting (via pure C# `RecallVehicleListCore`).
- **Sorting & Search**:
  - Default sort: `Sort: Distance` (`ASC` — closest first) with deterministic tie-breaking (`Name`, then `PersistentId`).
  - Toggleable sort field (`Distance` / `Name`) with explicit `↑` / `↓` direction button.
  - Search input filters by vehicle name and variant (`Water`, `Land`, `Air`, `Rail`).
- **Header Summary**:
  - Displays the tool's **Quality / Upgrade Level**, **Stored Charge (`X / EffectiveMaxCharge`)**, **Max Recall Range (`X m` or `Unlimited`)**, and **Ore Bypass Status** (`Locked (Lv 1–3) — Upgrade to Lv 4 with Flametal + Eitr` vs `Unlocked (Lv 4+)`).
- **Row Layout & Status Indicators**:
  - Each discovered vehicle row shows live **Distance** and **Estimated Eitr Cost** (e.g., `420m · 46 Eitr`).
  - `[SELECTED]` indicator on the currently bound vehicle.
  - Right-aligned primary action (`Bind` / `Bound`, disabled for `Reset` or `Destroyed` rows).
  - Status badges for `Out of Range` (still displays distance so players know to move closer or upgrade), `Reset — Re-board vehicle to rediscover`, and `Destroyed / Missing` (with optional prune button).
- **Charge Section & Toast Feedback**:
  - Shows current charge (`X / EffectiveMaxCharge`) and **"Charge from Nearby Eitr Network"** button when in range of a powered network.
  - Bottom status/toast bar:
    - Errors: `"Error: <clear reason>"` in error accent color (red).
    - Saves/actions: `"Saved"` in success accent color (green), appending verbose field dumps only under `#if DEBUG`.
- **Input & Localization**:
  - Respects `PanelInputBlockPolicy` and closes cleanly on `ESC` / `JoyButtonB`.
  - All user-facing strings localized via `ToolsTranslations` (`src/VehicleTools/Assets/Translations/English/vehicletools.json`) and, if any shared label is added in `VehicleCore`, `ModTranslations` (`src/ValheimRAFT/Assets/Translations/English/valheimraft.json`). **Update English JSON files only** (sync other languages separately via `.\mod.ps1 translations --fix` when requested).

---

## Phased Implementation Breakdown

### Phase 1: Pure C# 9.0 Core & Shared Constants
- Create `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Recall/` (strict C# 9.0, **block-scoped namespaces** `namespace ... { ... }`):
  - `RecallModels.cs`: `RecallBindingState`, `DiscoveredVehicleRecord`, `RecallVehicleStatus`, `RecallChargeResult`, `RecallTeleportResult`.
  - `RecallItemDataCodec.cs`: Read/write/validate `m_customData` dictionary keys, durability-bar ratio mapping (`>= 0.01f` equipped floor).
  - `VehicleDiscoveryStoreCore.cs`: Per-world JSON serialization/deserialization, upsert on board, epoch mismatch detection, pruning.
  - `RecallValidationCore.cs`: Eligibility checks (unbound, epoch match, charge sufficiency, fabrication/scrap lock, drift tolerance, portal restriction, cooldown) plus pure scaling helpers:
    - `ComputeEffectiveMaxDistance(int quality, float baseMax, float bonusPerLevel)`
    - `ComputeEffectiveMaxChargeCapacity(int quality, float baseCapacity, float bonusPerLevel)`
    - `ComputeRecallEnergyCost(float distanceMeters, int quality, float baseCost, float costPer1000m, float discountPerLevel, float maxDiscount)`
    - `CanBypassPortalRestrictions(bool respectVanilla, bool allowUpgradeBypass, int requiredQuality, int itemQuality)`
  - `RecallVehicleListCore.cs`: Search filter, `Sort: Distance` (`ASC` default) & `Sort: Name`, deterministic tie-breaking (`Name`, `PersistentId`).
  - `RecallLandingPositionCore.cs`: Beacon pad offset (Priority 1) → helm offset → downward deck raycast → safe above-root fallback.
  - `RecallUpgradeRecipeCore.cs`: Pure two-tier requirement resolver mapping `targetQuality` **1–3** → `Eitr + BlackCore` (Mistlands) and **4–6** → `FlametalNew + Eitr` (Ashlands), with configurable amounts.
  - `RecallBeaconStorageCore.cs`: Internal energy storage math, manual Refined Eitr conversion, `PowerSystem` auto-pull step, and tool transfer step with capacity/overflow/NaN guards.
  - `RecallSwirlVfxCore.cs`: Zero-allocation orbital ring vertex generator (`Vector3[]`), angular rotation, helical vertical wave, fade-in/fade-out alpha envelope, and degenerate-parameter guards.
- Add `PrefabNames.VehicleRecallTool` and `PrefabNames.VehicleRecallBeacon` in `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Core/PrefabNames.cs`.
- Add `VehicleZdoVars.VehicleRecallEpoch`, `VehicleZdoVars.RecallBeaconEnergy`, and `VehicleZdoVars.RecallBeaconEnergyCapacity` in `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Shared.Constants/VehicleZdoVars.cs`.
- Include `SharedScripts\Recall\**\*.cs` in `src/VehicleTools/VehicleTools.csproj`.

### Phase 2: Config, Item & Beacon Prefabs, and Free-Repair Block
- Create `src/VehicleTools/VehicleTools.Config/RecallConfig.cs` and bind in `VehicleToolsPlugin.Awake()` with `ModConfigSync`.
- Add Recall Tool and Recall Beacon prefab/icon assets to `valheim-vehicles-tools` bundle plus `src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/vehicle_recall_tool.png` and `src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/vehicle_recall_beacon.png` (both under 500 KB).
- Create `src/VehicleTools/VehicleTools.Prefabs/VehicleRecallItemRegistry.cs` and `src/VehicleTools/VehicleTools.Prefabs/VehicleRecallBeaconPrefab.cs`, registering both from `ToolsPrefabs.Register()` (`m_maxQuality = RecallConfig.MaxToolQuality`, default `6`).
- Register `PrefabNames.VehicleRecallBeacon` via `PowerServiceRegistry.RegisterClusterParticipant(...)` (`PowerClusterRole.PassiveConsumer`, `BeaconPowerLinkRange`) in `VehicleToolsPlugin.Awake()`.
- Create dedicated patch `src/VehicleTools/VehicleTools.Patches/RecallUpgradeTier_Patches.cs` backed by `RecallUpgradeRecipeCore` to apply the two-tier Mistlands (**Lv 1–3**: `Eitr` + `BlackCore`) / Ashlands (**Lv 4–6**: `FlametalNew` + `Eitr`) upgrade requirements across `InventoryGui.SetupRequirementList`, `Player.HaveRequirements`, `Player.ConsumeResources`, and `InventoryGui.DoCrafting`.
- Create dedicated patch `src/VehicleTools/VehicleTools.Patches/RecallRepairBlock_Patches.cs` (`InventoryGui.CanRepair` postfix + upgrade charge preservation so upgrading does **not** grant a free durability/Eitr refill).

### Phase 3: Discovery Store & Server-Authoritative RPCs
- Create `src/VehicleTools/VehicleTools.Services/VehicleDiscoveryService.cs` wrapping `VehicleDiscoveryStoreCore` and `Player.m_customData`.
- Add discovery notification hook on `VehicleOnboardController.AddPlayerToLocalShip(Player)` (via `IToolsService`).
- Create `src/VehicleTools/VehicleTools.RPC/VehicleRecallRPC.cs` implementing:
  - `RPC_Recall_QueryDiscoveredStatus` (includes `HasActiveBeacon`)
  - `RPC_Recall_ResetVehicleBindings`
  - `RPC_Recall_VehicleEpochChanged`
  - `RPC_Recall_RequestCharge`
  - `RPC_Recall_RequestTeleport`
  - `RPC_RecallBeacon_AddEitr` (manual Refined Eitr fuel commit/ack)
  - `RPC_RecallBeacon_TransferToTool` (atomic beacon → tool energy transfer)
  - `RPC_RecallBeacon_BroadcastVfx` (nearby `<= 60m` peer VFX fan-out)

### Phase 4: Recall Beacon, PowerSystem Charging & Transfer VFX
- Create `src/VehicleTools/VehicleTools.Components/VehicleRecallBeaconComponent.cs` (internal storage, manual Eitr fueling, automatic `PowerSystem` top-up, proximity/interact tool charging, localized hover text).
- Create `src/VehicleTools/VehicleTools.Components/RecallTransferVfxPool.cs` and `src/VehicleTools/VehicleTools.Components/RecallSwirlVfxComponent.cs` (zero-GC pooled beams for `PlayerToBeacon` and `BeaconToPlayer`, plus the animated swirling circle around the player driven by `RecallSwirlVfxCore`).
- Add lightweight recall-tool charge hook on `PowerRuntimeHost` (`src/ModUtils/Zolantris.ModUtils.Power/PowerRuntimeHost.cs`).
- Wire `PowerHoverComponent.UseItem` and `PowerConduitHover.UseItem` in `src/PowerSystem/` to invoke the hook when used with `ValheimVehicles_VehicleRecallTool`.
- Wire `PowerConduitPlateBridge` Charge Plate auto-charge polling (when `RecallConfig.AllowChargePlateAutoCharge` is `true`).
- Implement `VehicleRecallController` charge orchestration backed by `PowerServiceRegistry.Current.ConsumeNetworkEnergy` with refund safety.

### Phase 5: Water-Safe Usage, Channeling & Arrival Tracking
- Create dedicated patch `src/VehicleTools/VehicleTools.Patches/RecallWaterUse_Patches.cs` (`Humanoid.UseItem` prefix for swimming & hotbar use).
- Create `src/VehicleTools/VehicleTools.Components/VehicleRecallChannelComponent.cs` handling channel timer, drift check (land vs water tolerance), damage/input cancel, VFX/SFX feedback, and charge-on-completion.
- Add `Teleport_Patch.TeleportToVehicle(...)` in `src/VehicleCore/ValheimVehicles.Patches/Teleport_Patch.cs` reusing `TeleportTargetTrackingCore` and `TrackVehiclePortalArrival`, applying `RecallLandingPositionCore` after piece activation.

### Phase 6: UI & Localization
- Create `src/VehicleTools/VehicleTools.UI/VehicleRecallUIPanel.cs` using `VehicleGuiListComponent`, `GuiListState`, `GuiListFilterCore`, and `RecallVehicleListCore`.
- Extend `IToolsService` and `VehicleUIPanel.RenderLocalSettings()` (`src/VehicleCore/ValheimVehicles.UI/VehicleUIPanel.cs`) to show the **"Recall Teleporter Security"** section with two-step **"Remove All Recall Tools"** confirmation when `ToolsServiceRegistry.IsToolsModuleActive`.
- Add all localization strings to `src/VehicleTools/VehicleTools.Integrations/ToolsTranslations.cs` and `src/VehicleTools/Assets/Translations/English/vehicletools.json` (and `src/ValheimRAFT/Assets/Translations/English/valheimraft.json` only if any shared `VehicleCore` label is added).

### Phase 7: Automated Testing & Mod Documentation
- Implement unit and `NUnity` tests (see Testing & Verification Plan below).
- Add item documentation and dedicated feature guide (see Documentation & Localization Checklist below).

---

## Testing & Verification Plan

All tests live under `tests/VehicleTools.Tests/Recall/` and `tests/ValheimVehicles.Tests/`:

- `RecallItemDataCodecTests.cs`: Round-trip `m_customData` read/write, unbound defaults, malformed/NaN/negative values, durability-bar ratio math against `EffectiveMaxChargeCapacity(quality)` including `>= 0.01f` equipped floor, and upgrade charge preservation (no free refill when upgrading).
- `VehicleDiscoveryStoreCoreTests.cs`: Per-world isolation, upsert on re-board, epoch update on rediscovery, pruning destroyed entries, corrupt JSON recovery.
- `RecallUpgradeRecipeCoreTests.cs`: Tier requirement resolution for **Lv 1–3** (`Eitr` + `BlackCore`), **Lv 4–6** (`FlametalNew` + `Eitr`), invalid/out-of-range quality bounds, and custom config overrides.
- `RecallValidationCoreTests.cs`: All rejection/acceptance paths (`BindingReset`, `OutOfRange`, insufficient charge, fabrication/scrap lock, cooldown, land vs water drift tolerances), 6-level `+500m` range scaling (`1000m`–`3500m`, `<= 0` = unlimited), 6-level stored power capacity scaling (`100`–`350`), distance-based Eitr cost calculation (base + distance scaling + optional upgrade discount + NaN/negative/extreme distance edge cases), and portal-restricted item blocking (default block, global config override `RespectVanillaPortalRestrictions = false`, and `OreBypassRequiredQuality = 4` — blocked on Lv 1–3, allowed on Lv 4–6).
- `RecallVehicleListCoreTests.cs`: Search trimming/filtering by name & variant, default `Sort: Distance` (`ASC`), `Sort: Name`, `DESC` toggle, deterministic tie-breaking (`Name`, `PersistentId`).
- `RecallBeaconStorageCoreTests.cs`: Manual Refined Eitr conversion, capacity clamping, `PowerSystem` auto-pull step, tool transfer step, NaN/negative/overflow guards.
- `RecallSwirlVfxCoreTests.cs`: Orbital ring geometry, rotation progression, helical vertical wave, fade-in/fade-out alpha, degenerate vertex-count/radius guards, zero-allocation buffer fill.
- `VehicleRecallBeaconComponentTests.cs` (`NUnity`): Real `MonoBehaviour` lifecycle, `[E]` bind & charge, `[Shift+E]` / `UseItem` Eitr fueling, proximity tool charging trigger, missing-`PowerSystem` standalone mode, localized hover text.
- `RecallLandingPositionCoreTests.cs`: Recall Beacon pad as Priority 1 landing spot, helm offset fallback, downward deck raycast selection, safe above-root fallback when hull/deck missing or degenerate.
- `VehicleRecallChannelComponentTests.cs` (`NUnity`): Real `MonoBehaviour` lifecycle, channel completion, water vs land drift cancel, damage cancel, zero charge spent on cancel.
- `RecallWaterUsePatchTests.cs`: Swimming `UseItem` interception (normal vs alt/shift), non-recall items untouched, on-land behavior unchanged.
- `VehicleRecallRpcTests.cs`: Epoch bump invalidation, permission checks, `NoBeaconOnVehicle` rejection, tool quality bounds validation, `OutOfRange` rejection, distance-scaled charge deduction, portal-restriction enforcement/bypass, atomic beacon→tool transfer, Eitr commit ack, VFX broadcast range filtering, atomic Eitr charge consumption + rollback, `PowerSystem` missing fallback flag, teleport rejection while fabricating/scrapping.
- `TeleportToVehicleTests.cs`: Moving/rail pose resolution priority, zone-load arrival tracking, safe landing application, `AddPlayerToLocalShip` invocation.

**Mandatory CI Gate**:
```powershell
.\mod.ps1 test -CI
```
- Confirm **zero failures** across both `Debug` and `Release`.
- Confirm **≥ 95% line coverage** (100% target on pure C# cores, hard 90% minimum) on every changed `.cs` file.
- Confirm `UnityCSharp9CompatibilityTests` passes for all files under `SharedScripts/Recall/`.
- Do **not** add `[ExcludeFromCodeCoverage]` to bypass logic, orchestration, or `MonoBehaviour` testing — extend `NUnity` if a Unity API is missing.

---

## Documentation & Localization Checklist

Per `.agents/rules/mod-documentation.md`:
- Add **both** entries to the mod `README.md` (`## Items` / `## Prefabs` HTML tables) with Name, canonical `<code>` ID, clear description, and GitHub `main` raw icon URLs:
  - `ValheimVehicles_VehicleRecallTool`: `https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/vehicle_recall_tool.png`
  - `ValheimVehicles_VehicleRecallBeacon`: `https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/vehicle_recall_beacon.png`
- Verify both `.png` files exist locally at the exact case-sensitive paths and are each **under 500 KB** (`MarkdownDocumentParser.MaxEmbeddedImageBytes`).
- Create a dedicated feature guide under `src/VehicleTools/docs/` (or `src/ValheimRAFT/docs/`) covering *Overview*, *Item & Recipe*, *Setup / How to Use*, *Controls & UI*, *Config Options*, and *Multiplayer / Known Limitations*, linked from the main `README.md` with a full GitHub `main` URL.
- Ensure all README/guide markdown remains compatible with `MarkdownDocumentParser` (simple `<td>`/`<th>` cells, no nested `<div>`/`<details>`/`<ul>` inside tables).
- Update **only English** translation JSON files (`src/VehicleTools/Assets/Translations/English/vehicletools.json`); run `.\mod.ps1 translations --fix` only when requested.

---

## Resolved Decisions & Open Questions

### Resolved Decisions
- **Portal-Restricted Items**: Blocked by default (`RespectVanillaPortalRestrictions = true`), globally overridable by config, and bypassable via upgrading the tool to Ashlands tier (`OreBypassRequiredQuality = 4`, requiring **Flametal + Refined Eitr**).
- **Crafting & Upgrade Progression**: 6-level tool (`MaxToolQuality = 6`) on one prefab via `RecallUpgradeRecipeCore` + `RecallUpgradeTier_Patches.cs`:
  - **Levels 1–3 (Mistlands Tier)**: **Refined Eitr (`Eitr`) + Black Core (`BlackCore`)**.
  - **Levels 4–6 (Ashlands Tier)**: **Flametal (`FlametalNew`) + Refined Eitr (`Eitr`)**, unlocking ore/metal portal bypass at Level 4 (`OreBypassRequiredQuality = 4`).
- **Distance Limit & Upgrade Economy**: Enforced default max recall distance (`1000m`), **+500 units per upgrade** (`1,000m`–`3,500m`), increased stored Eitr capacity per upgrade (`100 + 50/level`, `100`–`350`), and configurable distance-scaled Eitr recall cost (`25` base + `50 / 1,000m`).
- **Teleporter Beacon & Power Transfer VFX**: Buildable `ValheimVehicles_VehicleRecallBeacon` serves as the vehicle binding point and Priority 1 landing pad, stores internal Eitr energy (standalone manual Refined Eitr **or** automatic `PowerSystem` top-up via `PowerClusterRole.PassiveConsumer`), recharges tools on proximity/interact, and plays pooled transfer beams plus an animated swirling circle around the player (`RecallSwirlVfxComponent` + `RecallSwirlVfxCore`).

### Open Questions for Alignment
1. **Revocation Permissions**: Should **"Remove All Recall Tools"** in the Config Build Hammer UI be available to any player with vehicle access by default, or restricted to the vehicle creator / server admins?
