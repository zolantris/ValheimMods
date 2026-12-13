# ValheimVehicles Logistics Storage Crates — Implementation Plan

## Goal

Add a performant, multiplayer-safe **Logistics Storage Crate** system (**Supply**, **Demand**, and **Buffer** prefabs) that works across **all vehicles** (boats, land vehicles, airships, and **Rail Platforms**) as well as stationary bases/stations. Players can configure per-crate item rules via an in-game uGUI (with item search, a 1-slot item detector, and JSON-backed local/server-synced presets) and see lightweight visual feedback as items transfer between nearby crates.

---

## Architecture Overview

Following the repository's established `RailSystem` and `PowerSystem` architecture, all pure simulation, planning, serialization, and preset logic will live in `SharedScripts` (offline-testable at 95–100% line coverage), while Unity/Valheim adapters live in `ValheimVehicles`.

```mermaid
flowchart LR
    subgraph SharedScripts["Pure C# Core (SharedScripts/Logistics/)"]
        Models["Models & Config\n(LogisticsCrateConfig, Rules, Presets)"]
        Planner["LogisticsTransferPlanner\n(Slot/Stack-Safe Balancing & Anti-Ping-Pong)"]
        PresetStore["LogisticsPresetRepository\n(JSON CRUD, Forking, Versioning)"]
        Spatial["LogisticsSpatialGrid\n(Fast O(1) Cell Neighbor Lookup)"]
    end

    subgraph Runtime["ValheimVehicles Runtime (Integrations / UI / RPC / Prefabs)"]
        Prefabs["LogisticsPrefabs\n(Supply / Demand / Buffer + Container)"]
        CrateComp["LogisticsCrateComponent\n+ LogisticsCrateConfigSync (ZDO)"]
        Manager["LogisticsManager\n(Staggered Update Tick, Ownership Safe)"]
        RPC["LogisticsRPC\n(Transfer Exec, Preset Sync, VFX Broadcast)"]
        UI["LogisticsUIPanel\n(Search, 1-Slot Detector, Preset CRUD)"]
        VFX["LogisticsTransferVisualPool\n(Pooled Arc Orbs / Debug Labels)"]
    end

    Prefabs --> CrateComp
    CrateComp --> Models
    CrateComp --> Manager
    Manager --> Spatial
    Manager --> Planner
    Manager --> RPC
    RPC --> VFX
    UI --> PresetStore
    UI --> CrateComp
    UI --> RPC
```

---

## Core Design

### 1. Crate Roles & Transfer Matrix

Three buildable prefabs, each wrapping a native Valheim `Container` component:

| Prefab | Role | Default Visual Tint (Placeholder) | Behavior |
|---|---|---|---|
| `ValheimVehicles_LogisticsCrate_Supply` | **Supply (Export)** | Warm Amber / Orange strip | Offers configured items (optionally keeping a reserve floor) to nearby **Demand** and **Buffer** crates. |
| `ValheimVehicles_LogisticsCrate_Demand` | **Demand (Import)** | Cyan / Blue strip | Pulls configured items from nearby **Supply** and **Buffer** crates up to its configured target quantity. |
| `ValheimVehicles_LogisticsCrate_Buffer` | **Buffer (Transit / Vehicle)** | Emerald / Green strip | Hybrid role designed for vehicles & staging hubs: pulls from **Supply** crates up to its target quantity, and delivers to **Demand** crates when in range. |

**Transfer Directionality, Strict DAG & Infinite Loop Prevention:**
- **Strictly Allowed Edges (Acyclic Role Graph)**:
  1. `Supply → Demand` (direct)
  2. `Supply → Buffer` (loading a vehicle / staging hub)
  3. `Buffer → Demand` (unloading a vehicle / staging hub)
- **Strictly Forbidden**: `Buffer → Buffer` (never allowed), `Demand → *`, `* → Supply`, and self-transfers (`A → A`).
- **Same-Vehicle Guard**: Crates mounted on the same vehicle (`VehicleZdoVars.MBParentId` matches and is non-zero) do not transfer to each other unless explicitly allowed via a crate toggle (prevents redundant intra-vehicle shuffling while still supporting vehicle-to-station and vehicle-to-vehicle transfers).
- **Infinite Loop Prevention & Flagging (`LogisticsLoopDetector`)**:
  - **Simultaneous Pull+Push (Pass-Through) Guard**: If a `Buffer` crate sees both an eligible `Supply` and an eligible `Demand` for the **same `(ItemPrefabName, ChannelId)`** in range at the same time (e.g., overlapping Supply and Demand crates at the same station), the planner blocks that item's transfer on that crate and flags a **Loop / Pass-Through Conflict** instead of letting the Buffer silently churn items between them.
  - **Cycle / Churn Detection**: A lightweight per-crate ring buffer tracks recent `(ItemPrefabName, Direction, Timestamp)` transfer events. If the same item triggers repeated pull/push alternation or churn exceeding a configurable threshold within a sliding window, the system **automatically flags the crate/rule with `LoopDetected`**, pauses that item rule, logs a clear diagnostic warning, and surfaces a visible **Loop Warning indicator** in both the crate's Hover text and `LogisticsUIPanel` (with a button to clear/resume once the player fixes the channel or layout).
- **Channel / Network Tag**: Each crate has an optional `ChannelId` (default `"default"`, matching `RailStationData.NetworkId`) so players can isolate separate supply chains in crowded bases without complicating default usage.

---

### 2. Zero-Loss, Slot- & Stack-Safe Balancing (`LogisticsTransferPlanner`)

Before mutating any Valheim `Inventory`, the pure C# planner evaluates exact container capacity:
- **Exact Slot Accounting**: Reads container `Width * Height`, current occupied slots, partial stacks of matching items (matching `PrefabName`, `Quality`, `Variant`, and `CustomData` compatibility), and `MaxStackSize`.
- **Safe Capacity Calculation**:
  - `freePartialSpace = sum(maxStackSize - slot.Stack)` for compatible partial stacks.
  - `freeEmptySlotSpace = emptySlotCount * maxStackSize`.
  - `maxReceivable = freePartialSpace + freeEmptySlotSpace`.
- **Proportional / Balanced Distribution**:
  - When multiple receivers (`Demand` / `Buffer`) in range request the same item from a `Supply` crate that has fewer items than total demand, the planner distributes proportionally by remaining deficit (using largest-remainder / round-robin tie-breaking) so no single crate starves others.
- **Transactional Execution**:
  - Never mutates a `Container` if `container.IsInUse()` is `true` (skips until the player closes the chest to prevent Valheim's container overwrite/duplication bug).
  - Preserves full `ItemDrop.ItemData` metadata (quality, durability, variant, crafter, custom data) when cloning/splitting stacks.
  - Adds to destination first, checks actual added count, and removes *only* the confirmed added count from the source.

---

### 3. Performance, Unloaded Zones & Server-Authoritative ZDO Architecture

The **server** (Dedicated Server or LAN Host, `ZNet.instance.IsServer()`) is the **sole source of truth** for all logistics planning and transfer execution. Non-host clients **never** run logistics ticks or claim container ownership to perform transfers; clients only send RPC requests to update crate configs, manage presets, or trigger a manual sync request.

#### A. ZDO-First Registry & Unloaded Vehicle Position Resolution
- **ZDO Tracking (`LogisticsZdoRegistry`)**:
  - Instead of relying solely on instantiated `Container` `MonoBehaviour`s (which only exist when a player is within ~2–3 loaded zones), the server tracks all Logistics Crate ZDOs via `ZdoWatchController` (`ZdoWatcher`) / `ZDOMan` on world load, placement, and destruction.
  - Each crate's `LogisticsCrateConfig` (role, channel, rules, overrides) is stored on its ZDO, so the server can evaluate every crate in the world even when **no player is nearby**.
- **Unloaded Vehicle Crate Pose Resolution**:
  - Stationary crate world position = `crateZdo.GetPosition()`.
  - Vehicle-mounted crate (`VehicleZdoVars.MBParentId != 0`): when a vehicle (such as an automated Rail Platform) travels into an unloaded zone, the server resolves the crate's live world position from its parent vehicle's ZDO (`parentZdo.GetPosition() + parentZdo.GetRotation() * localOffset` via `VehicleZdoVars.MBPosition`), which `RailNetworkController.Server_UpdateUnloadedCarZdoPositions` keeps continuously updated.
  - Result: When Player A at Station 2 dispatches Vehicle 1 (with a Buffer crate demanding 50 Wood) to an unloaded Station 1, the server sees Vehicle 1's Buffer crate arrive in range of Station 1's Supply crate and transfers the 50 Wood at the ZDO level—so Vehicle 1 returns to Station 2 carrying the 50 Wood.

#### B. Handling Loaded vs. Unloaded Containers (Dedicated Server & Multiplayer Safety)
Valheim stores a `Container`'s inventory as a Base64-encoded `ZPackage` under `ZDOVars.s_items`. Importantly, on a **Dedicated Server**, `ZDOMan` does not instantiate `Container` `MonoBehaviour`s—so a Dedicated Server must **never permanently steal ZDO ownership** from a nearby peer (otherwise that peer's `E` → `RPC_RequestOpen` would go unhandled).

The server therefore uses a unified **Two-Path Atomic Executor**:
1. **Unloaded / Server-Owned ZDO (`owner == 0` or `owner == serverPeerId`)**:
   - Checks `zdo.GetBool(ZDOVars.s_inUse)` — skips if in use.
   - If a live `Container` exists locally (LAN Host in range), mutates via the live `Container` + `Container.Save()` so local UI stays immediately consistent.
   - If no live `Container` exists (Dedicated Server or unloaded zone), decodes `ZDOVars.s_items` via `Inventory.Load(ZPackage)`, applies the transfer, re-encodes via `Inventory.Save(ZPackage)`, writes `zdo.Set(ZDOVars.s_items, base64)` (bumping `DataRevision`), and leaves ZDO ownership released (`0`) for unloaded zones so any client loading the zone later receives the updated inventory cleanly.
2. **Loaded ZDO Owned by a Remote Peer (`owner != 0 && owner != serverPeerId`)** (e.g., Player B is standing next to Station 1's Supply crate while Player A at Station 2 sent Vehicle 1):
   - Server checks `inUse == false` and computes the exact transfer plan from the ZDOs.
   - Server orchestrates a **2-Step Atomic Commit** via `LogisticsRPC`:
     1. **Step 1 (Reserve & Remove from Source)**: If source is peer-owned, server sends `RPC_Logistics_TryTakeItems(transferId, zdoId, expectedRevision, itemSpec, count)` to the owning peer. That peer verifies live `!container.IsInUse()`, removes up to `count` from its live `Container`, calls `container.Save()`, and ACKs the exact removed items back to the server. (If source is unloaded/server-owned, server performs this step locally on the ZDO.)
     2. **Step 2 (Deposit into Destination + Rollback Guard)**: Server deposits the exact confirmed items into the destination (directly into ZDO if unloaded/server-owned, or via `RPC_Logistics_TryAddItems` to the destination's owning peer). If the destination rejects any remainder (e.g., a player opened the chest during the ~20ms round-trip), the server immediately refunds the remainder to the source—guaranteeing **zero item loss, zero duplication, and zero broken chest interactions**.
3. **Open-Chest (`IsInUse`) Pause Behavior (Expected UX)**:
   - While any player has a Supply, Demand, or Buffer crate open in Valheim's `InventoryGui`, `ZDOVars.s_inUse` / `Container.IsInUse()` is `true`, so logistics transfers to/from that specific crate are **intentionally paused** until the player closes the chest.
   - As a result, a player watching an open chest will not see items appear or disappear live—pending transfers resume on the next logistics tick immediately after the chest is closed, and the updated contents are visible upon reopening.
   - *Design rationale*: Prevents Valheim's `InventoryGui` drag-and-drop desyncs, silent overwrites on `Container.Save()`, and item duplication races. (If live open-chest updates are ever added in a future phase, they must guard against `InventoryGui.instance.m_dragItem != null` and mutate the owner's live `Container.GetInventory()` or trigger a client-side `Container.Load()` + `InventoryGui` refresh RPC.)

#### C. Vehicle Sync Modes, Proximity Dwell & Stack-Rate Throttling
- **Dual Vehicle Sync Modes (Proximity + Docked Callbacks)**:
  - Any Supply, Demand, or Buffer crate mounted on a vehicle (`MBParentId != 0`) defaults to **Proximity Sync** (`RequireDockedAtStation = false`), so boats, land vehicles, airships, and rail platforms all work automatically near bases/stations (and gracefully fall back if a rail station isn't used).
  - Enabling **`RequireDockedAtStation = true`** on a crate (e.g., on a Rail Platform Buffer crate) restricts syncing strictly to when its parent vehicle is docked via vehicle/rail callbacks (`OnVehicleDocked` / `OnVehicleUndocked`, wired to `RailCarState.Status == RailCarStatus.Docked` and vehicle docking hooks), enabling clean docked-state visual indicators and animations.
- **Proximity Dwell / Stability Timer (`ProximityDwellSeconds`, default `5.0s`)**:
  - In proximity mode, a vehicle-mounted crate must remain within the transfer radius of a matching partner crate for `ProximityDwellSeconds` (default `5.0s`, configurable globally and per crate; `0` = instant) before transfers begin. Leaving range resets the dwell timer.
  - When explicitly docked at a station, `SkipDwellWhenDocked` (default `true`, configurable) allows transfers to begin immediately upon docking.
- **Legit Stack-Based Transfer Rate (`StacksPerTransferInterval`, default `1 stack / 5s` per chest)**:
  - Each crate transfers at a configurable rate defaulting to **1 stack every 5 seconds** (`DefaultTransferIntervalSeconds = 5.0f`, `DefaultStacksPerTransfer = 1`, both overridable per crate).
  - Respects each item's native `MaxStackSize` (e.g., 1 stack = up to 50 Wood, 30 Iron, or 1 non-stackable item), keeping transfers balanced, immersive for visual animations, and ultra-lightweight on server CPU/network.
- **Performance Budgets & Zero Per-Frame Scans**:
  - **Spatial Indexing**: Crates are indexed in `LogisticsSpatialGrid` (cell size = max transfer radius). Stationary crates never re-index; vehicle-mounted crates re-index only when displaced > 2m.
  - **Staggered Update Tick**: `LogisticsManager` runs in `Update()` (never `FixedUpdate`) with a round-robin cursor capped by `MaxCratesPerTick` (e.g., 16) and `MaxTransfersPerTick` (e.g., 32) and pre-allocated scratch lists (zero per-tick GC).

---

### 4. Configuration & Persistence

Settings follow a clean **3-tier inheritance chain**:
`Per-Chest ZDO Override` → `Per-Chest-Type Default (Supply / Demand / Buffer)` → `Global Default (LogisticsConfig)`.
Any unset per-chest override automatically tracks live changes to the global config; setting an override persists on that specific chest's ZDO across saves and multiplayer sessions.

#### Global & Per-Chest-Type Defaults (`ValheimVehicles.BepInExConfig/LogisticsConfig.cs`)
Mirrors `RailConfig.cs` (`BepInExBaseConfig<LogisticsConfig>`), server-synced via Jotunn `IsAdminOnly` where appropriate:
- **System & Performance**:
  - `EnableLogisticsSystem` (bool, default `true`)
  - `MaxCratesPerTick` (int, default `16`) / `MaxTransfersPerTick` (int, default `32`)
  - `LoopChurnThreshold` (int, default `4`) / `LoopChurnWindowSeconds` (float, default `30f`)
- **Transfer Rate, Dwell & Sync Mode Defaults**:
  - `DefaultTransferIntervalSeconds` (float, default `5.0f`, range `0.5–120`)
  - `DefaultStacksPerTransfer` (int, default `1`, range `1–24`)
  - `DefaultProximityDwellSeconds` (float, default `5.0f`, range `0–60`)
  - `SkipDwellWhenDocked` (bool, default `true`)
  - `DefaultRequireDockedAtStation` (bool, default `false` — proximity sync ON by default for all vehicle crates)
  - `DefaultTransferRadius` (float, default `12f`, range `2–50`)
  - `MaxAllowedTransferRadius` (float, default `50f` — server cap on per-chest radius overrides)
- **Per-Chest-Type Defaults (Supply / Demand / Buffer)**:
  - `SupplyDefaultRadius` / `DemandDefaultRadius` / `BufferDefaultRadius` (float, `<= 0` inherits `DefaultTransferRadius`)
  - `BufferDefaultRequireDockedAtStation` (bool, default `false` — can be flipped globally if a server wants all Buffer chests docked-only by default)
  - `SupplyContainerSize` / `DemandContainerSize` / `BufferContainerSize` (`Width x Height`, default `6 x 4` each, configurable)
- **Visuals & Permissions**:
  - `EnableTransferVisuals` (bool, default `true`), `MaxConcurrentTransferVisuals` (int, default `24`), `EnableTransferDebugLabels` (bool, default `false`)
  - `AllowNonAdminServerPresetEdits` (bool, default `true`)

#### Per-Chest ZDO Config & Sync (`LogisticsCrateConfigSync`)
Extends `PrefabConfigSync<LogisticsCrateConfig, ILogisticsCrateConfig>` (same pattern as `SwivelConfigSync` & `VehicleConfigSyncComponent`), persisted directly on each placed chest's `ZDO` and synced via `PrefabConfigRPC`:
- `Role` (`Supply` | `Demand` | `Buffer`)
- `Enabled` (bool, default `true`)
- `ChannelId` (string, default `"default"`)
- `RequireDockedAtStation` (nullable bool — `null` inherits global/type default; `true` = only sync when docked at a station; `false` = allow proximity sync)
- `TransferRadiusOverride` (nullable float — `<= 0` inherits default, clamped to `MaxAllowedTransferRadius`)
- `ProximityDwellOverride` (nullable float — `< 0` inherits default `5.0s`; `0` = instant)
- `TransferIntervalOverride` (nullable float — `<= 0` inherits default `5.0s`)
- `StacksPerTransferOverride` (nullable int — `<= 0` inherits default `1` stack/interval)
- `AllowSameVehicleTransfer` (bool, default `false`)
- `PresetId` (string, empty = unset / custom) & `IsPresetForked` (bool)
- `ItemRules` (list of `{ ItemPrefabName, TargetQuantity, MinReserve, Priority, MatchExactQuality, Quality }`)

---

### 5. Preset System (Local JSON + Server-Synced World JSON)

- **Data Model (`LogisticsPreset`)**:
  - `Id` (GUID / slug), `Name`, `Description`, `Scope` (`Local` | `ServerSynced`), `Version` (int), `Author`, `UpdatedUtc`, `RecommendedRole` (optional), `Rules` (`List<LogisticsItemRule>`).
- **JSON Storage**:
  - **Local Presets**: `<BepInEx>/config/ValheimVehicles/LogisticsPresets/*.json` — immediately available across all worlds, easy to hand-edit, share, and unit-test.
  - **Server-Synced Presets**: Stored server-side per world (same pattern as `RailNetworkController`'s world JSON file) and broadcast to connecting/active clients via `LogisticsRPC` (`RPC_Logistics_SyncPresets`, `RPC_Logistics_UpsertPreset`, `RPC_Logistics_DeletePreset`).
- **Preset Lifecycle & Forking**:
  1. New crate starts with `PresetId = ""` (**Unset**).
  2. Applying a preset copies its rules onto the crate, sets `PresetId = preset.Id`, `IsPresetForked = false`.
  3. Modifying/adding/removing any item rule marks `IsPresetForked = true` (forked state shown clearly in GUI).
  4. Clicking **"Save to Preset"** updates the preset (and syncs to server if `ServerSynced`), resetting `IsPresetForked = false`; clicking **"Save as New Preset"** creates a new preset from the forked rules.
  5. Deleting a preset leaves existing crates intact with their current rules (cleared to `PresetId = ""` / custom) so no crate breaks.

---

### 6. In-Game uGUI (`LogisticsUIPanel`)

Built on Jötunn's `GUIManager.CustomGUIFront` following `RailUIPanel.cs` conventions (mouse + controller/D-pad friendly, `GUIManager.BlockInput(true)`, `ESC` / `JoyButtonB` to close):

- **Crate Interaction**:
  - `E` (normal interact) → opens native Valheim `Container` inventory.
  - `Shift + E` (alt interact, shown in hover text via `Hoverable`) → opens `LogisticsUIPanel` for that crate.
- **Panel Tabs / Sections**:
  1. **Rules Tab**:
     - Role badge, Enable toggle, Channel ID input, and active Preset badge (`None` / `PresetName` / `PresetName (Modified)`).
     - **Item Selector**:
       - **Search Box**: live filter over cached `ObjectDB.instance.m_items` (shows item icon, localized name, prefab ID, max stack size).
       - **1-Slot Item Detector**: dedicated drop/click slot (backed by a lightweight 1-slot detection workflow — click with held item or pick from player inventory; reads `m_dropPrefab.name` + `m_quality` without consuming the item), sets target quantity, and clicks **Add Rule**.
     - **Active Rules List**: scrollable rows with item icon, name, quantity input (`-` / `+` / numeric field), optional reserve/priority, and remove button.
  2. **Presets Tab (CRUD)**:
     - Filter by `All` / `Local` / `World (Synced)`.
     - **Create**, **Apply to Crate**, **Update (from current crate)**, **Duplicate**, **Toggle Server Sync**, and **Delete** (with confirmation).
  3. **Settings Tab (Per-Chest Config)**:
     - **Transfer Radius**: slider/input in meters (clamped by `MaxAllowedTransferRadius`), showing whether it's inheriting the global/type default or overridden, plus an optional **"Show Radius Ring"** preview toggle.
     - **Sync Mode (Docked / Station Only)**: 3-state selector (`Inherit Default` / `Proximity Sync` / `Only When Docked at Station`) controlling `RequireDockedAtStation` for vehicle-mounted chests.
     - **Proximity Dwell Time**: per-chest override in seconds (default `5.0s`).
     - **Transfer Rate**: per-chest overrides for **Stacks per Transfer** (default `1`) and **Transfer Interval** (default `5.0s`).
     - **Channel ID & Same-Vehicle Toggle**: channel filter string + `AllowSameVehicleTransfer` toggle.
     - **Loop Status & Reset**: displays any active `LoopDetected` warning with a **Clear / Resume** button, plus a **"Reset All to Global Defaults"** button.

---

### 7. Visual Transfer System (`LogisticsTransferVisualPool`)

- **Pooled Lightweight VFX**:
  - Pre-allocated pool (capped by `MaxConcurrentTransferVisuals`) of small glowing item-icon billboards / colored orbs that arc along a parabolic curve from Source crate → Destination crate over `~0.6s`.
  - Color-coded by transfer type (Supply→Demand, Supply→Buffer, Buffer→Demand).
  - Optional floating debug text (`+20 Iron`) when `EnableTransferDebugLabels` is enabled.
- **Network Throttling**:
  - Batches transfer visual events per tick and only sends/renders within visual range (~60m) of the local player.
  - Completely bypassable via `EnableTransferVisuals = false` with zero overhead.

---

### 8. Prefab Stubs (`LogisticsPrefabs.cs`)

Follows `RailPrefabs.cs` (`RegisterPrefab<LogisticsPrefabs>`):
- Clones/builds placeholder roots with base-game `piece_chest_wood` material/mesh styling (or color-coded placeholder crate geometry with role-tinted trim strips and status indicator cube) until AssetBundle meshes are swapped in later.
- Attaches native `Container` (`m_width`, `m_height`, `m_name`), `ZNetView` (persistent), `Piece`, `WearNTear`, `LogisticsCrateComponent`, and `LogisticsCrateConfigSync`.
- Registers into Vehicle Hammer build table (`PrefabRegistryController.AddPiece`) and `ModTranslations.Shared.cs` localization keys.

---

## Phased Implementation Breakdown

| Phase | Scope | Key Files |
|---|---|---|
| **Phase 1: Pure C# Core + Tests** | Models, `LogisticsTransferPlanner`, `LogisticsSpatialGrid`, `LogisticsPresetRepository` (JSON CRUD + forking), comprehensive NUnit tests (95–100% coverage). | `SharedScripts/Logistics/*.cs`, `tests/ValheimVehicles.Tests/Logistics/*.cs` |
| **Phase 2: Config, Sync, RPC & Prefabs** | `LogisticsConfig`, `LogisticsCrateConfigSync`, `LogisticsRPC`, `LogisticsPrefabs` (3 stubbed prefabs + `Container`), translations. | `ValheimVehicles.BepInExConfig/LogisticsConfig.cs`, `ValheimVehicles.Prefabs/Registry/LogisticsPrefabs.cs`, `ValheimVehicles.RPC/LogisticsRPC.cs` |
| **Phase 3: Runtime Manager & Container Bridge** | `LogisticsCrateComponent`, `LogisticsContainerAdapter`, `LogisticsManager` (staggered tick, vehicle speed/parent checks, multiplayer ownership & `IsInUse()` guard). | `ValheimVehicles.Integrations/Logistics/*.cs` |
| **Phase 4: uGUI & Item Detector** | `LogisticsUIPanel` (Rules, Search, 1-slot Item Detector, Preset CRUD, Per-Crate Settings) following `RailUIPanel.cs`. | `ValheimVehicles.UI/LogisticsUIPanel.cs` |
| **Phase 5: Visuals & Polish** | `LogisticsTransferVisualPool` (pooled arc VFX + debug labels), Rail Station dwell integration hook, end-to-end verification & coverage check (`.\mod.ps1 test -CoverageDetails`). | `ValheimVehicles.Integrations/Logistics/LogisticsTransferVisualPool.cs` |

---

## Open Questions & Potential Gaps to Confirm

1. ~~**Unloaded Zones for Automated Rail Cars**~~ — **Resolved**: Server-authoritative ZDO-level logistics sync is in scope for v1 (see Section 3: ZDO-first registry, parent-vehicle pose resolution for unloaded vehicles, direct `ZDOVars.s_items` mutation for unloaded zones, and 2-step atomic commit via `LogisticsRPC` when a remote peer owns a loaded container).
2. **Supply Crate Quantity Semantics**: When a player configures e.g. `Wood: 100` on a **Supply** crate, should `100` mean **"keep at least 100 as reserve, export any excess"**, or **"export up to 100 (or export all if 0)"**?
3. **Item Quality / Upgrades / Non-Stackables**: Should item rules match **any quality** of a prefab by default (preserving exact quality/durability/customData on transfer), with an optional "Exact Quality" toggle for gear?
4. **Rail Station Dwell Integration**: When a Rail Car docks at a Rail Station, should we optionally allow the car to **wait until logistics transfers finish** (up to a configurable max dwell timeout) before auto-departing?
5. **Preset Edit Permissions**: For server-synced presets, should any connected player be able to create/edit/delete them by default (with a server config flag to restrict to admins), or admin-only by default?

---

## Verification Plan

- **Automated Offline Tests**: Run `.\mod.ps1 test -CoverageDetails` and verify:
  - 0 failures across all test projects.
  - 95–100% line coverage on all new `SharedScripts/Logistics/*.cs` files (covering slot/stack limits, zero-loss rollback, balanced multi-receiver distribution, anti-ping-pong, spatial grid, preset JSON CRUD/forking, and edge cases like 0-capacity chests, `NaN`/negative config overrides, and corrupted JSON).
- **In-Game Verification Checklist** (once implemented):
  - Place Supply, Demand, and Buffer crates on land and on a Rail Platform / ship; verify `E` opens storage and `Shift+E` opens Logistics GUI.
  - Test item search + 1-slot detector; verify no item loss when destination chest is full or partially full.
  - Test preset create/apply/fork/update/delete and server-sync across host + client.
  - Verify `IsInUse()` safety (opening a chest mid-transfer causes zero duplication or loss) and VFX toggle/pooling.
