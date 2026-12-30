# Vehicle Station Surtling Core Fallback Power — Technical Specification & Implementation Plan

## Goal

Enable **Vehicle Stations** (`ValheimVehicles_VehicleStation`) to **build (fabricate)** and **disassemble (scrap)** vehicles in vanilla Valheim **without requiring `PowerSystem`**, by charging stations with **Surtling Cores** (`SurtlingCore`). When `PowerSystem` **is** installed and a connected Eitr power network has sufficient energy, the station uses network Eitr automatically; otherwise it falls back seamlessly to its internal **Surtling Core Charge** buffer.

Core invariants:
- **Vanilla-First Power Without `PowerSystem`**: Players without `PowerSystem` charge a Vehicle Station with `SurtlingCore` items (via hotbar item-use on the station or Station UI buttons) to store **Station Core Charge**, which powers both **vehicle fabrication** and **vehicle disassembly (scrapping)**.
- **Seamless `PowerSystem` Priority**: When `PowerSystem` is installed and the station has a connected Eitr network with enough energy, network Eitr is reserved and consumed first (fixing the current gap where fabrication checked Eitr availability without actually consuming it, and fixing standalone station network lookup when `VehicleRails` is not installed).
- **Off-Grid / Backup Synergy**: Even with `PowerSystem` installed, an off-grid station (or a station whose Eitr network is depleted) can still be charged with Surtling Cores as a local backup power source.
- **Zero-Loss Multiplayer Safety**: Station charge is persisted on the station's ZDO (`ValheimVehicles_Fab_StationCoreCharge`), synchronized via `FabricationRPC`, atomically refunded if a build/scrap aborts before starting, and unspent whole Surtling Cores are refunded if the station is dismantled.
- **No Unintended Free Fabrication**: Replaces the current `FreeEnergyPowerService` `PositiveInfinity` bypass during fabrication with explicit Surtling Core charging (while retaining a ServerSync admin config toggle `RequirePowerWithoutPowerSystem` for servers that want free fabrication).

> **Source Plan**: [vehicle-station-fallback-power.md](./vehicle-station-fallback-power.md)
> **Related Spec**: [vehicle-station-docking-spec.md](./vehicle-station-docking-spec.md) (updates `ValheimVehicles_VehicleStation` default recipe from Mistlands Eitr to Plains-tier `Copper x3 + BlackMetal x6 + SurtlingCore x1`, making stations craftable and usable without `PowerSystem`).

---

## Architecture Overview

Vehicle Station placement, interaction (`OnSwitchUseItem`, hover text), and standalone UI (`VehicleStationUIPanel`) live in **`VehicleCore`**, while fabrication, scrapping, `FabricationRPC`, and `VehicleStationBuilderTabView` live in **`VehicleTools`**. Pure C# 9.0 cost/charge/resolution rules live in **`SharedScripts/Fabrication/`** (block-scoped namespaces), and cross-mod communication uses **`ModUtils`** (`IFabricationService` and `IPowerService`) with zero hard DLL coupling.

```mermaid
flowchart LR
    subgraph Shared["Pure C# 9.0 Core (SharedScripts/Fabrication/)"]
        Models["FabricationModels\n(StationPowerSource, StationPowerStatus,\nFabricationPowerConfig, ScrapCost)"]
        PowerCore["StationPowerCore\n(Cost Calc, Source Resolution,\nCore Charge Math, Refund Math)"]
        CostCalc["FabricationCostCalculator\n(Build & Scrap Cost Helpers)"]
        ZdoVars["FabricationZdoVars\n(StationCoreCharge)"]
    end

    subgraph ModUtils["Cross-Mod Bridges (src/ModUtils/)"]
        IFab["IFabricationService\n(Charge Status, UseItem Hook, Hover Line)"]
        IPwr["IPowerService\n(TryReserveNetworkEnergy,\nRefundReservation, TryFindNearestNetwork)"]
    end

    subgraph Core["VehicleCore Runtime (src/VehicleCore/)"]
        Station["VehicleStationComponent\n(OnSwitchUseItem, Hover Text,\nCore Refund on Destroy)"]
        CoreUI["VehicleStationUIPanel\n(Overview Power & Charge Status)"]
    end

    subgraph Tools["VehicleTools Runtime (src/VehicleTools/)"]
        Config["FabricationConfig\n(Surtling Core & Scrap Power Configs)"]
        RPC["FabricationRPC\n(RequestChargeStation,\nRefundRejectedCore, State Broadcast)"]
        FabCtrl["VehicleFabricationController\n(Build Power Reserve/Consume,\nZDO Charge Hydration & Persistence)"]
        ScrapCtrl["VehicleScrapController\n(Scrap Power Validation & Consume)"]
        TabUI["VehicleStationBuilderTabView\n(Charge Bar, +1 Core / Fill Buttons,\nBuild & Scrap Cost Indicators)"]
        FabSvc["FabricationService\n(Implements IFabricationService)"]
    end

    Station -->|"UseItem / Hover"| IFab
    CoreUI -->|"Overview Status"| IFab
    IFab --> FabSvc
    FabSvc --> FabCtrl
    TabUI --> RPC
    RPC --> FabCtrl
    RPC --> ScrapCtrl
    FabCtrl --> PowerCore
    FabCtrl --> CostCalc
    FabCtrl --> ZdoVars
    FabCtrl -.->|"Priority 1: Network Eitr"| IPwr
    ScrapCtrl --> PowerCore
    ScrapCtrl -.->|"Priority 1: Network Eitr"| IPwr
    Config --> PowerCore
```

### Key Design Decisions

1. **Unified Energy Units (Eitr-Equivalent Station Charge)**:
   - Rather than inventing two incompatible currency math systems, a station's internal Surtling Core charge buffer is measured in the **same energy units** as `RequiredPowerEitr`.
   - Default values (all `ServerSync`-enforced in `FabricationConfig`):
     - `ChargePerSurtlingCore = 100f` (1 Surtling Core adds `100` Station Charge).
     - `MaxStationCharge = 500f` (holds up to `5` cores' worth of charge).
     - `BaseEitrCost = 25f`, `EitrPerPiece = 1.5f`, `EitrPerComplexPiece = 5f` (existing defaults):
       - Small raft (~30 pieces, 2 complex): `80` energy → **1 Surtling Core** (with `20` charge remaining).
       - Medium ship (~100 pieces, 6 complex): `205` energy → **3 Surtling Cores** (with `95` charge remaining).
       - Large ship (~250 pieces, 12 complex): `460` energy → **5 Surtling Cores** (fits within `500` cap).
   - **Flat "1 Core Per Vehicle" Server Admin Preset**: Server owners who want a strict 1-core-per-vehicle rule can simply configure `BaseEitrCost = 100`, `EitrPerPiece = 0`, `EitrPerComplexPiece = 0`, `ChargePerSurtlingCore = 100` — zero duplicate code paths required.
2. **Disassembly (Scrap) Power Cost**:
   - The source plan specifies: *"Cores would charge a vehicle station and allow it to build vehicles and disassemble them."*
   - Compute scrap energy via `StationPowerCore.ComputeScrapPowerCost(pieceCount, complexPieceCount, powerConfig)`:
     - `rawBuildCost = BaseEitrCost + pieceCount * EitrPerPiece + complexPieceCount * EitrPerComplexPiece`
     - `scrapCost = ceil(max(MinScrapPowerCost, rawBuildCost * ScrapPowerMultiplier))`
     - Default `ScrapPowerMultiplier = 0.5f`, `MinScrapPowerCost = 15f`, `RequirePowerForScrap = true`.
     - If `RequirePowerForScrap = false` (or `ScrapPowerMultiplier <= 0` and `MinScrapPowerCost <= 0`), scrapping costs `0` energy.
3. **Deterministic Power Source Priority (No Surprise Mixed Drains)**:
   - When starting a **Build** or **Scrap** requiring `requiredEnergy > 0`:
     1. **Free Power Bypass** (only if `!PowerServiceRegistry.IsPowerSystemActive && !RequirePowerWithoutPowerSystem`): succeeds with `StationPowerSource.FreePower`.
     2. **Priority 1 — `PowerSystem` Eitr Network** (only if `PowerServiceRegistry.IsPowerSystemActive` and connected network(s) have `availableNetworkEitr >= requiredEnergy`): atomically reserves and consumes `requiredEnergy` via `IPowerService.TryReserveNetworkEnergy(...)`.
     3. **Priority 2 — Station Surtling Core Charge** (if `EnableSurtlingCorePower` and `stationCoreCharge >= requiredEnergy`): deducts `requiredEnergy` from `ValheimVehicles_Fab_StationCoreCharge` on the station ZDO.
   - **Coal Fallback Removed**: Coal is **not** supported as a power source for Vehicle Stations. Existing `CoalPerEitrUnit` / `AllowCoalFallback` paths are retired from station power resolution so `PowerSystem` Eitr and Surtling Cores are the sole supported energy sources.
   - **Why pure-priority instead of split-draining?** If a player's Eitr network is temporarily 5 units short, silently burning their stored Surtling Core charge would be surprising. Pure priority guarantees the UI can accurately preview the exact source (`Using: Eitr Network` vs `Using: Station Core Charge`) before the player clicks Build or Scrap.
4. **Fix Existing `PowerSystem` Gaps While Integrating**:
   - **Actual Eitr Consumption**: Currently `VehicleFabricationController.Server_StartFabrication` / `Server_StartFabricationZdo` checks `availableEitr >= RequiredPowerEitr` but never calls `IPowerService.TryReserveNetworkEnergy` / `TryConsumeNetworkEnergy`. This spec wires real reservation + automatic `RefundReservation` on any downstream failure (missing resources, failed ZDO write, or state machine rejection).
   - **Standalone Station Network Discovery (Without `VehicleRails`)**: Currently `GetStationAvailableEitrZdo` queries only `RailServiceRegistry.Current.GetStationConnectedPowerNetworkIds(stationId)`, which returns empty when `VehicleRails` is not installed. Fall back to `PowerServiceRegistry.Current.TryFindNearestNetwork(stationPos, powerService.PylonConnectionRange, out var nearestNetId)` so `VehicleCore` + `VehicleTools` + `PowerSystem` works without `VehicleRails`.
5. **Tactile Vanilla Charging + UI Convenience**:
   - **In-World Hotbar Use**: Using a `SurtlingCore` (`1–8` hotbar) on the Vehicle Station charges `+1` core directly (classic Valheim Smelter/Kiln interaction), rejecting if already full so no core is ever wasted.
   - **Station UI Buttons**: `Charge (+1 Core)` and `Charge (Fill)` buttons in the Builder tab (and Overview when `VehicleTools` is active) pull `SurtlingCore` from nearby containers / player inventory.
   - **No Wasted Cores on Overfill**: Charging is blocked when `currentCharge >= MaxStationCharge` (or when `MaxStationCharge - currentCharge < MinChargeHeadroom`, configurable; default allows topping off whenever `currentCharge < MaxStationCharge`, clamping to `MaxStationCharge` and warning if partial). To avoid wasting a core for 2 missing charge, `Charge (Fill)` only consumes as many **whole** cores as fit without wasting more than half a core (or strictly `floor((max - current) / chargePerCore)` when `current > 0` and at least 1 full core fits, with `+1 Core` allowed whenever `current < max`).
   - **Dismantle Refund (Zero-Dupe Invariant)**: When a Vehicle Station is destroyed/deconstructed (`WearNTear.m_onDestroyed`), drop `floor(StationCoreCharge / ChargePerSurtlingCore)` `SurtlingCore` items at the station position (configurable via `RefundUnspentCoresOnDestroy`, default `true`).
     - **`PowerSystem` Safety**: `PowerSystem` **never** writes into or "charges" `ValheimVehicles_Fab_StationCoreCharge`. Network Eitr and Station Core Charge are strictly separate pools (Priority 1 draws directly from `PowerNetworkEitr`; Priority 2 draws from player-inserted `StationCoreCharge`). Therefore, dismantling a station connected to a `PowerSystem` network can **never** duplicate or convert free/network Eitr into refunded Surtling Cores.
     - *(Note: Generating Surtling Cores or Refined Eitr from `PowerSystem` Eitr is handled separately by the dedicated Object Synthesizer spec: [powersystem-object-synthesizer-spec.md](../powersystem/powersystem-object-synthesizer-spec.md).)*

---

## Core Design

### 1. Pure C# 9.0 Models & Power Solver (`SharedScripts/Fabrication/`)

All new files under `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Fabrication/` must strictly use **C# 9.0** and **block-scoped namespaces** (`namespace ValheimVehicles.SharedScripts.Fabrication { ... }`).

#### A. New Models in `FabricationModels.cs`

```csharp
namespace ValheimVehicles.SharedScripts.Fabrication
{
  public enum StationPowerSource
  {
    None = 0,
    FreePower = 1,
    PowerNetworkEitr = 2,
    StationCoreCharge = 3
  }

  public enum StationChargeRejectionReason
  {
    None = 0,
    Disabled = 1,
    InvalidItem = 2,
    StationFull = 3,
    InvalidAmount = 4,
    StationBusy = 5
  }

  public struct StationPowerEvaluation
  {
    public bool HasSufficientPower;
    public StationPowerSource SelectedSource;
    public float RequiredEnergy;
    public float AvailableNetworkEitr;
    public float AvailableStationCharge;
    public float MaxStationCharge;
    public int CoresNeededToMeetRequirement;
  }

  public struct StationChargeResult
  {
    public bool Accepted;
    public StationChargeRejectionReason RejectionReason;
    public int CoresConsumed;
    public float ChargeAdded;
    public float NewStationCharge;
    public float MaxStationCharge;
  }
}
```

Extend existing models:
- `FabricationPowerConfig`:
  - Existing: `BaseEitrCost`, `EitrPerPiece`, `EitrPerComplexPiece`. (Retire `CoalPerEitrUnit` and `AllowCoalFallback` from station power evaluation.)
  - New:
    - `bool EnableSurtlingCorePower` (default `true`)
    - `bool RequirePowerWithoutPowerSystem` (default `true`)
    - `float ChargePerSurtlingCore` (default `100f`)
    - `float MaxStationCharge` (default `500f`)
    - `bool RequirePowerForScrap` (default `true`)
    - `float ScrapPowerMultiplier` (default `0.5f`)
    - `float MinScrapPowerCost` (default `15f`)
    - `string ChargeItemPrefabName` (default `"SurtlingCore"`)
- `ScrapManifest`:
  - Add `float RequiredPowerEitr` (computed scrap energy cost for the vehicle).
- `StationFabricationSnapshot`:
  - Add:
    - `float StationCoreCharge`
    - `float MaxStationCoreCharge`
    - `float AvailableNetworkEitr`
    - `bool IsPowerSystemActive`
    - `bool IsSurtlingCorePowerEnabled`
    - `bool RequirePowerWithoutPowerSystem`
    - `float ChargePerSurtlingCore`

#### B. Pure Solver: `StationPowerCore.cs`

Located at `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Fabrication/StationPowerCore.cs`:

- `float SanitizeNonNegative(float value)`: guards `NaN`, `Infinity`, and `< 0f` → `0f`.
- `float ComputeBuildPowerCost(int pieceCount, int complexPieceCount, FabricationPowerConfig config)`:
  - Matches existing `FabricationCostCalculator` formula (`ceil(BaseEitrCost + pieceCount * EitrPerPiece + complexPieceCount * EitrPerComplexPiece)`), returning `0f` if `pieceCount <= 0`.
- `float ComputeScrapPowerCost(int pieceCount, int complexPieceCount, FabricationPowerConfig config)`:
  - Returns `0f` if `!config.RequirePowerForScrap` or `pieceCount <= 0`.
  - Computes `raw = ComputeBuildPowerCost(pieceCount, complexPieceCount, config)`.
  - Returns `(float)Math.Ceiling(Math.Max(SanitizeNonNegative(config.MinScrapPowerCost), raw * SanitizeNonNegative(config.ScrapPowerMultiplier)))`.
- `StationPowerEvaluation EvaluatePower(float requiredEnergy, bool isPowerSystemActive, float availableNetworkEitr, float currentStationCharge, FabricationPowerConfig config)`:
  - Resolves priority strictly:
    1. `requiredEnergy <= 0f` → `HasSufficientPower = true`, `SelectedSource = FreePower`.
    2. `!isPowerSystemActive && !config.RequirePowerWithoutPowerSystem` → `HasSufficientPower = true`, `SelectedSource = FreePower`.
    3. `isPowerSystemActive && availableNetworkEitr >= requiredEnergy` → `HasSufficientPower = true`, `SelectedSource = PowerNetworkEitr`.
    4. `config.EnableSurtlingCorePower && currentStationCharge >= requiredEnergy` → `HasSufficientPower = true`, `SelectedSource = StationCoreCharge`.
    5. Otherwise → `HasSufficientPower = false`, `SelectedSource = None`, and computes `CoresNeededToMeetRequirement = ceil((requiredEnergy - currentStationCharge) / ChargePerSurtlingCore)` (when `EnableSurtlingCorePower` is true and `ChargePerSurtlingCore > 0`).
- `StationChargeResult TryAddCores(float currentCharge, int requestedCores, FabricationPowerConfig config, bool isStationBusy = false)`:
  - Rejects with `Disabled` if `!config.EnableSurtlingCorePower` or `ChargePerSurtlingCore <= 0f` or `MaxStationCharge <= 0f`.
  - Rejects with `StationBusy` if `isStationBusy` (optional guard — or allow charging even while idle/pinned; allowing charging anytime except invalid state is even friendlier, while still safe on the server). Let's allow charging in `Idle` and `Pinned` (and reject only if `requestedCores <= 0` → `InvalidAmount`, or `currentCharge >= MaxStationCharge - 0.001f` → `StationFull`).
  - Clamps `coresToConsume`:
    - For `requestedCores == 1`: consumes `1` core whenever `currentCharge < MaxStationCharge - 0.001f`, clamping `NewStationCharge = min(MaxStationCharge, currentCharge + ChargePerSurtlingCore)`.
    - For `requestedCores > 1` (e.g., `Fill`): computes `maxUsefulCores = (int)Math.Ceiling((MaxStationCharge - currentCharge) / ChargePerSurtlingCore)` (or `floor` via `ComputeCoresToFill(currentCharge, maxCharge, chargePerCore)` so Fill never wastes a core for tiny partial headroom unless `floor == 0`, in which case 1 core tops it off).
- `bool TryDeductStationCharge(float currentCharge, float requiredEnergy, out float newCharge)`:
  - Pure all-or-nothing deduction with `NaN`/infinity/negative guards.
- `int ComputeRefundableWholeCores(float currentCharge, float chargePerCore)`:
  - Returns `(int)Math.Floor(SanitizeNonNegative(currentCharge) / chargePerCore)` (or `0` if `chargePerCore <= 0f`).
- `bool IsMatchingChargeItem(string itemPrefabName, FabricationPowerConfig config)`:
  - Case-insensitive comparison against `config.ChargeItemPrefabName` (default `"SurtlingCore"`), also stripping `(Clone)` suffix if present.

Update `FabricationCostCalculator.HasSufficientPower(...)`:
- Keep existing overload for backward compatibility (delegating to `StationPowerCore.EvaluatePower` with `currentStationCharge = 0f`), and add an overload accepting `StationPowerEvaluation` / `currentStationCharge` and `isPowerSystemActive`.

---

### 2. ZDO Persistence & Cross-Mod Interface (`ModUtils` + `VehicleCore` + `VehicleTools`)

#### A. Canonical ZDO Key (`FabricationZdoVars.cs`)
Add to `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Shared.Constants/FabricationZdoVars.cs`:
```csharp
public const string StationCoreCharge = "ValheimVehicles_Fab_StationCoreCharge";
```
- Uses canonical `ValheimVehicles_` prefix (never `VV_`).
- Stored as `float` on the Vehicle Station's `ZDO`.
- Hydrated in `VehicleFabricationController.EnsureStationHydratedFromZdo(stationId)` and saved immediately whenever cores are added, power is consumed, or power is refunded.

#### B. `IFabricationService` Extension (`ModUtils`)
Update both:
- `src/ModUtils/Zolantris.ModUtils.Interfaces/IFabricationService.cs`
- `src/ValheimRAFT.Unity/Assets/Plugins/Zolantris.ModUtils/Zolantris.ModUtils.Interfaces/IFabricationService.cs`

Add methods (with clean defaults in `NoOpFabricationService`):
```csharp
bool IsSurtlingCorePowerEnabled { get; }
void GetStationChargeStatus(string stationId, out float currentCharge, out float maxCharge);
bool TryUseChargeItemOnStation(string stationId, Humanoid user, ItemDrop.ItemData item);
string GetStationPowerHoverLine(string stationId);
void OnVehicleStationDestroyed(string stationId, Vector3 worldPosition, bool isServer);
```
- `NoOpFabricationService` returns `false`, `0f`/`0f`, `false`, `string.Empty`, and no-op respectively.
- `VehicleStationComponent.OnSwitchUseItem(Humanoid user, ItemDrop.ItemData item)` delegates directly to `FabricationServiceRegistry.Current.TryUseChargeItemOnStation(_stationId, user, item)`.
- `VehicleStationComponent.GetSwitchHoverText()` appends `FabricationServiceRegistry.Current.GetStationPowerHoverLine(_stationId)` when non-empty.
- `VehicleStationComponent.HandleStationDestroyed()` calls `FabricationServiceRegistry.Current.OnVehicleStationDestroyed(_stationId, transform.position, ZNet.instance != null && ZNet.instance.IsServer())` to drop refundable unspent Surtling Cores on the server.

---

### 3. Server-Authoritative Charging, Build & Scrap Power Execution

#### A. Charging Flows (`FabricationRPC` + `VehicleFabricationController`)

Two explicit, cheat-safe RPC paths in `src/VehicleTools/VehicleTools.RPC/FabricationRPC.cs`:

1. **`RPC_Fabrication_RequestChargeFromContainers(stationId, requestedCores)`** (UI `Charge (+1 Core)` / `Charge (Fill)`):
   - Server validates `StationPowerCore.TryAddCores(...)` against authoritative ZDO charge.
   - Server scans nearby containers (loaded `Container`s or container ZDOs on dedicated server) and atomically consumes `SurtlingCore` items up to the accepted core count.
   - If the player is local host (P2P/singleplayer), also scans `Player.m_localPlayer` inventory first before nearby containers.
   - Updates `ValheimVehicles_Fab_StationCoreCharge` on station ZDO and broadcasts updated `StationFabricationSnapshot` to `ZRoutedRpc.Everybody`.
2. **`RPC_Fabrication_RequestChargeFromPlayerItem(stationId, requestedCores)`** (Hotbar `UseItem` on station or remote client UI button when containers have none):
   - Follows Valheim's standard `Smelter.RPC_AddOre` / `Fireplace.RPC_AddFuel` pattern:
     - Client verifies `StationPowerCore.TryAddCores(...)` locally against latest snapshot and `IsMatchingChargeItem(item)` before removing `1` `SurtlingCore` from `user.GetInventory()`.
     - Sends `RPC_Fabrication_RequestChargeFromPlayerItem(stationId, 1)` to server.
     - Server validates against authoritative ZDO charge (rate-limited, clamped to `MaxStationCharge`).
     - If accepted: persists new `StationCoreCharge` to station ZDO and broadcasts updated snapshot.
     - If rejected (e.g., another player filled the station on the same tick): server sends **`RPC_Fabrication_RefundChargeItem(itemPrefabName, count)`** back to `sender` so the player's `SurtlingCore` is returned to their inventory (or dropped at their feet if inventory is full) — **zero lost items**.

#### B. Network Eitr Resolution & Atomic Consumption (`VehicleFabricationController`)

Introduce a unified internal helper `StationPowerReservation` + `TryAcquireStationPower(stationId, requiredEnergy, out StationPowerReservation reservation, out string error)` used by **both** `VehicleFabricationController` (Build) and `VehicleScrapController` (Scrap):

1. **Resolve Network IDs** (`GetStationPowerNetworkIds(stationId)`):
   - First check `RailServiceRegistry.Current.GetStationConnectedPowerNetworkIds(stationId)`.
   - If empty AND `PowerServiceRegistry.IsPowerSystemActive` AND `TryGetStationPose(stationId, out var stationPos, out _)`:
     - Call `PowerServiceRegistry.Current.TryFindNearestNetwork(stationPos, PowerServiceRegistry.Current.PylonConnectionRange, out var nearestNetId)` and include `nearestNetId` if non-empty.
2. **Evaluate via `StationPowerCore.EvaluatePower(...)`**.
3. **Reserve/Deduct Atomically**:
   - `FreePower`: no-op reservation.
   - `PowerNetworkEitr`: iterate connected network IDs (starting with the one having the highest available energy; or reserving across connected networks) via `PowerServiceRegistry.Current.TryReserveNetworkEnergy(netId, amount, out var netReservation)`. If total reserved `< requiredEnergy`, refund all partial reservations and fail cleanly.
   - `StationCoreCharge`: deduct from station ZDO via `StationPowerCore.TryDeductStationCharge(...)` and persist immediately; record deducted amount in `StationPowerReservation` so `Refund()` restores it to ZDO if any subsequent step fails.
4. **Guarantee Rollback**:
   - Wrap the post-power steps (resource consumption, scrap slot check, scrap backup save, `StateMachine.TryBeginFabrication` / `TryBeginScrap`) so any failure calls `reservation.Refund()` and broadcasts the error status.

#### C. Scrap / Disassembly Power Integration (`VehicleScrapController`)

- In `BuildScrapManifest(station, vehicle)` and `Server_StartScrapZdo`:
  - Count `pieceCount` and `complexPieceCount` (using `FabricationPieceSorter.ClassifyTier` or checking `SwivelComponentBridge` / `RopeAnchorComponent` / `MastComponent`).
  - Populate `manifest.RequiredPowerEitr = StationPowerCore.ComputeScrapPowerCost(pieceCount, complexPieceCount, FabricationConfig.GetPowerConfig())`.
- In `Server_StartScrap` and `Server_StartScrapZdo`:
  - After validating `manifest.CanSafelyScrap` (slot check) and saving the pre-scrap backup, call `VehicleFabricationController.TryAcquireStationPower(stationId, manifest.RequiredPowerEitr, ...)`.
  - If insufficient power/charge, abort cleanly with localized status message (e.g., `"Insufficient station power or Surtling Core charge to disassemble vehicle."`) and broadcast state.
  - If `StateMachine.TryBeginScrap(...)` rejects, refund the power reservation immediately.

---

### 4. UI & UX Design

#### A. Vehicle Station Hover Text (`VehicleStationComponent.GetSwitchHoverText`)
- When `VehicleTools` is installed and `EnableSurtlingCorePower` is enabled:
  - If `PowerSystem` is active and connected:
    - `Power: Eitr Network ({0:0} Eitr) | Core Charge: {1:0}/{2:0}`
  - If `PowerSystem` is not active (or no nearby network):
    - `Core Charge: {0:0} / {1:0}`
  - If `currentCharge < maxCharge`:
    - `[<color=yellow><b>1-8</b></color>] Use Surtling Core to Charge`

#### B. Vehicle Station Builder Tab (`VehicleStationBuilderTabView.cs`)
Add a compact **Station Power & Charge** section at the top of the **Build** and **Scrap** sub-tabs:
- **Status Line**:
  - When `PowerSystem` active & connected: `Power: Eitr Network ({0:0} Eitr) | Core Charge: {1:0}/{2:0}`
  - When `PowerSystem` inactive or off-grid: `Station Core Charge: {0:0} / {1:0} (1 Surtling Core = +{2:0})`
- **Action Buttons Row** (visible whenever `EnableSurtlingCorePower` is true):
  - Shows available Surtling Cores count from player inventory + nearby containers: `Available Surtling Cores: {0}` (with item icon).
  - **`Charge (+1 Core)`** button (interactable when `availableCores >= 1 && currentCharge < maxCharge`).
  - **`Charge (Fill)`** button (interactable when `availableCores >= 1 && coresToFill >= 1`).
- **Build Sub-Tab Cost Indicator**:
  - Displays required energy and resolved source:
    - e.g., `Required Energy: 80 — Ready (Station Core Charge: 100 / 500)` (green)
    - e.g., `Required Energy: 80 — Ready (Eitr Network: 240 Eitr)` (cyan/green)
    - e.g., `Required Energy: 205 — Need 105 more charge (Add 2 Surtling Cores)` (red/amber)
  - Disables `Build Vehicle` when `!powerEval.HasSufficientPower`, showing `"Build Disabled (Insufficient Station Charge)"` or `"Build Disabled (Insufficient Power)"`.
- **Scrap Sub-Tab Cost Indicator**:
  - Each vehicle row displays its disassembly energy cost (`Disassemble Energy: {0:0}`) alongside the container slot status.
  - Disables `Scrap` / `Confirm Scrap` if `!powerEval.HasSufficientPower`, showing `"Need {0} more Surtling Core(s) or Eitr Network power"`.

#### C. Standalone Station Overview (`VehicleStationUIPanel.cs`)
- Replace the hardcoded `"Power: Free Power (PowerSystem not installed)"` line when `FabricationServiceRegistry.IsFabricationActive && FabricationServiceRegistry.Current.IsSurtlingCorePowerEnabled`:
  - Show `"Power: Surtling Core Charge ({0:0} / {1:0}) — PowerSystem not installed"` (or `"Power Network: None nearby | Core Charge: {0:0} / {1:0}"` when `PowerSystem` IS installed but off-grid).

---

## Configuration Schema (`FabricationConfig.cs`)

All new entries live under `[Vehicle Fabrication]` in `src/VehicleTools/VehicleTools.Config/FabricationConfig.cs` (which is already bound via `FabricationConfig.BindConfig(...)` in `VehicleToolsPlugin`):

| Key | Type | Default | Sync | Description |
|---|---|---|---|---|
| `EnableSurtlingCorePower` | `bool` | `true` | ServerSync | Allow charging Vehicle Stations with Surtling Cores to power fabrication and disassembly without `PowerSystem` (or as off-grid backup). |
| `RequirePowerWithoutPowerSystem` | `bool` | `true` | ServerSync | When `PowerSystem` is not installed, require Station Core Charge for building/disassembling vehicles. Set `false` for free power without `PowerSystem`. |
| `ChargePerSurtlingCore` | `float` | `100f` | ServerSync | Amount of Station Charge added by each Surtling Core (`AcceptableValueRange: 10f..1000f`). |
| `MaxStationCharge` | `float` | `500f` | ServerSync | Maximum Station Charge stored in a Vehicle Station (`AcceptableValueRange: 50f..5000f`). |
| `ChargeItemPrefabName` | `string` | `"SurtlingCore"` | ServerSync | Item prefab name accepted to charge a Vehicle Station (default vanilla `SurtlingCore`). |
| `RequirePowerForScrap` | `bool` | `true` | ServerSync | Require Station Charge or Eitr Network power to disassemble (scrap) a vehicle. |
| `ScrapPowerMultiplier` | `float` | `0.5f` | ServerSync | Fraction of a vehicle's build energy cost required to disassemble it (`AcceptableValueRange: 0f..2f`). |
| `MinScrapPowerCost` | `float` | `15f` | ServerSync | Minimum energy cost to disassemble a vehicle when `RequirePowerForScrap` is enabled (`AcceptableValueRange: 0f..500f`). |
| `RefundUnspentCoresOnDestroy` | `bool` | `true` | ServerSync | Drop unspent whole Surtling Cores (`floor(charge / ChargePerSurtlingCore)`) when a Vehicle Station is destroyed/dismantled. |

---

## Phased Implementation Breakdown

### Phase 1: Pure C# 9.0 Power & Charge Core (`SharedScripts/Fabrication/`)
- Add `FabricationZdoVars.StationCoreCharge = "ValheimVehicles_Fab_StationCoreCharge"` in `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Shared.Constants/FabricationZdoVars.cs`.
- Extend `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Fabrication/FabricationModels.cs` with `StationPowerSource`, `StationChargeRejectionReason`, `StationPowerEvaluation`, `StationChargeResult`, and new fields on `FabricationPowerConfig`, `ScrapManifest`, and `StationFabricationSnapshot`.
- Create `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Fabrication/StationPowerCore.cs` (strict C# 9.0, block-scoped namespace) with build/scrap cost computation, priority source resolution, core charging math, deduction, and dismantle refund math.
- Update `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Fabrication/FabricationCostCalculator.cs` to delegate power checks cleanly to `StationPowerCore` while keeping existing public method signatures intact.

### Phase 2: Config & Cross-Mod Service Bridge (`ModUtils`, `VehicleCore`, `VehicleTools`)
- Add the new ServerSync config entries to `src/VehicleTools/VehicleTools.Config/FabricationConfig.cs` and wire them in `FabricationConfig.GetPowerConfig()`.
- Extend `IFabricationService` and `NoOpFabricationService` in both `src/ModUtils/Zolantris.ModUtils.Interfaces/IFabricationService.cs` and `src/ValheimRAFT.Unity/Assets/Plugins/Zolantris.ModUtils/Zolantris.ModUtils.Interfaces/IFabricationService.cs`.
- Implement the new `IFabricationService` methods in `src/VehicleTools/VehicleTools.Services/FabricationService.cs`.
- Update `src/VehicleCore/ValheimVehicles.Components/VehicleStationComponent.cs`:
  - Wire `OnSwitchUseItem` → `FabricationServiceRegistry.Current.TryUseChargeItemOnStation(...)`.
  - Append `FabricationServiceRegistry.Current.GetStationPowerHoverLine(_stationId)` in `GetSwitchHoverText()`.
  - Call `FabricationServiceRegistry.Current.OnVehicleStationDestroyed(...)` in `HandleStationDestroyed()`.
- Update `src/VehicleCore/ValheimVehicles.UI/VehicleStationUIPanel.cs` Overview power summary to display Station Core Charge when `VehicleTools` is active.

### Phase 3: Server-Authoritative Charging, Real Eitr Consumption & Scrap Power (`VehicleTools`)
- Add `RPC_Fabrication_RequestChargeFromContainers`, `RPC_Fabrication_RequestChargeFromPlayerItem`, and `RPC_Fabrication_RefundChargeItem` to `src/VehicleTools/VehicleTools.RPC/FabricationRPC.cs`.
- Update `src/VehicleTools/VehicleTools.Controllers/VehicleFabricationController.cs`:
  - Hydrate & persist `ValheimVehicles_Fab_StationCoreCharge` on station ZDO.
  - Populate charge & power fields on `StationFabricationSnapshot` during `Server_BroadcastStationState`.
  - Implement `GetStationPowerNetworkIds` with `PowerServiceRegistry.Current.TryFindNearestNetwork(...)` fallback when `VehicleRails` is absent.
  - Implement `TryAcquireStationPower` + `StationPowerReservation` (real `IPowerService.TryReserveNetworkEnergy` / `RefundReservation` and atomic ZDO charge deduction + rollback).
  - Implement `Server_ChargeStationFromContainers`, `Server_ChargeStationFromPlayerItem`, and `Server_OnStationDestroyed` (whole-core refund drop).
- Update `src/VehicleTools/VehicleTools.Controllers/VehicleScrapController.cs`:
  - Compute `manifest.RequiredPowerEitr` in `BuildScrapManifest` and `Server_StartScrapZdo`.
  - Validate and reserve/consume power via `VehicleFabricationController.TryAcquireStationPower` before starting scrap, with full refund on abort/rejection.
- Update `src/VehicleTools/VehicleTools.Controllers/VehicleFabricationZdoCore.cs` to remove Coal from `ComputeTotalResourceCosts` (no Coal fallback for vehicle fabrication or disassembly).

### Phase 4: Station Builder UI & Localization
- Update `src/VehicleTools/VehicleTools.UI/VehicleStationBuilderTabView.cs`:
  - Add Station Power & Charge bar + `Charge (+1 Core)` and `Charge (Fill)` buttons on Build and Scrap sub-tabs.
  - Update Build power readout and button disabled messages to reflect Eitr Network vs Station Core Charge.
  - Add per-vehicle disassembly energy readout and power gating on the Scrap sub-tab.
- Add all user-facing strings to `ModTranslations` / `ToolsTranslations` and **English-only** translation JSON files:
  - `src/ValheimRAFT/Assets/Translations/English/valheimraft.json` (for `VehicleStationUIPanel` / `VehicleStationComponent` keys).
  - `src/VehicleTools/Assets/Translations/English/vehicletools.json` (for `VehicleStationBuilderTabView` / charge status / error keys).
  - Do **not** manually edit non-English JSON files (sync separately via `.\mod.ps1 translations --fix` when requested).

### Phase 5: Automated Tests & Documentation
- Add comprehensive NUnit & `NUnity` tests (see Testing & Verification Plan below).
- Update mod documentation (see Documentation Checklist below).

---

## Testing & Verification Plan

All tests live under `tests/VehicleTools.Tests/` and `tests/ValheimVehicles.Tests/`:

- **`tests/VehicleTools.Tests/StationPowerCoreTests.cs`** (Pure C# 9.0, 100% line coverage target):
  - `ComputeBuildPowerCost` and `ComputeScrapPowerCost` (zero pieces, complex pieces, `RequirePowerForScrap = false`, `MinScrapPowerCost` floor, `NaN`/negative config values).
  - `EvaluatePower` priority matrix:
    - `PowerSystem` active + enough Eitr → `PowerNetworkEitr` (even when Station Core Charge is also full).
    - `PowerSystem` active + insufficient Eitr + enough Core Charge → `StationCoreCharge`.
    - `PowerSystem` inactive + `RequirePowerWithoutPowerSystem = true` + enough Core Charge → `StationCoreCharge`.
    - `PowerSystem` inactive + `RequirePowerWithoutPowerSystem = true` + insufficient Core Charge → `None` with accurate `CoresNeededToMeetRequirement`.
    - `PowerSystem` inactive + `RequirePowerWithoutPowerSystem = false` → `FreePower`.
    - Confirm Coal is never accepted or selected as a power source.
  - `TryAddCores`: single core, fill multiple cores, clamp at `MaxStationCharge`, reject `StationFull`, reject `Disabled`, reject `InvalidAmount`.
  - `TryDeductStationCharge`: exact boundary (`charge == cost`), insufficient charge (unchanged), `NaN`/infinity guards.
  - `ComputeRefundableWholeCores`: `0`, `99.9` → `0`, `100` → `1`, `250` → `2`, invalid `chargePerCore <= 0` → `0`.
  - `IsMatchingChargeItem`: `"SurtlingCore"`, `"surtlingcore"`, `"SurtlingCore(Clone)"`, custom configured item, mismatched items (`"Wood"`, empty/null).
- **`tests/VehicleTools.Tests/FabricationConfigTests.cs`** (Update):
  - Verify defaults and `AcceptableValueRange` bounds for all new `FabricationConfig` entries and `GetPowerConfig()` mapping.
- **`tests/VehicleTools.Tests/FabricationZdoVarsTests.cs`** (Update):
  - Verify `FabricationZdoVars.StationCoreCharge` uses canonical `ValheimVehicles_` prefix.
- **`tests/VehicleTools.Tests/VehicleFabricationPowerIntegrationTests.cs`** (`NUnity` + `NSubstitute`):
  - Verify `TryAcquireStationPower` actually calls `IPowerService.TryReserveNetworkEnergy` when `PowerSystem` is active, and calls `RefundReservation` if resource consumption or state transition fails.
  - Verify standalone network discovery calls `IPowerService.TryFindNearestNetwork` when `RailServiceRegistry` returns no rail-linked network IDs.
  - Verify ZDO charge hydration, persistence, deduction, and rollback on failure.
  - Verify scrap power gating and refund on scrap rejection.
- **`tests/ValheimVehicles.Tests/VehicleStationPowerInteractionTests.cs`** (`NUnity` + `NSubstitute`):
  - Verify `VehicleStationComponent.OnSwitchUseItem` delegates to `IFabricationService.TryUseChargeItemOnStation` and returns `true`/`false` appropriately.
  - Verify `VehicleStationComponent.GetSwitchHoverText` includes the power/core-charge hover line when provided by `IFabricationService`.
  - Verify `VehicleStationComponent.HandleStationDestroyed` notifies `IFabricationService.OnVehicleStationDestroyed`.
  - Verify `VehicleStationUIPanel` Overview displays Surtling Core Charge when `PowerSystem` is inactive and `VehicleTools` is active.

**Mandatory CI Gate**:
```powershell
.\mod.ps1 test -CI
```
- Confirm **zero failures** across both `Debug` and `Release`.
- Confirm **≥ 95% line coverage** (100% target on `StationPowerCore` and updated pure cores; hard 90% minimum) on every changed `.cs` file.
- Confirm `UnityCSharp9CompatibilityTests` passes for all modified/added files under `SharedScripts/Fabrication/`.
- Do **not** add `[ExcludeFromCodeCoverage]` to bypass logic, orchestration, or `MonoBehaviour` testing — test real methods via `NUnity`.

---

## Documentation & Localization Checklist

Per `.agents/rules/mod-documentation.md`:
- Update `VehicleTools` / `ValheimRAFT` `README.md` (and Station Builder guide, if present) to document:
  - Charging Vehicle Stations with **Surtling Cores** (hotbar use or Station UI buttons) to build and disassemble vehicles without `PowerSystem`.
  - Automatic `PowerSystem` Eitr network priority and off-grid Surtling Core backup behavior.
  - New `[Vehicle Fabrication]` config options.
- Ensure all updated markdown remains parsable by `MarkdownDocumentParser`.
- Update **only English** translation JSON files (`valheimraft.json`, `vehicletools.json`).

---

## Decisions & Open Questions

### Confirmed Decisions
- **No Coal Fallback**: Coal is explicitly **excluded** from Vehicle Station power (`CoalFallback` / `AllowCoalFallback` removed from station power resolution).
- **Dismantle Refund Confirmed (`RefundUnspentCoresOnDestroy = true`)**: Destroying a charged Vehicle Station drops `floor(StationCoreCharge / ChargePerSurtlingCore)` `SurtlingCore` items. Because `PowerSystem` never charges `StationCoreCharge`, dismantling a powered station cannot dupe cores from Eitr network energy.

### Remaining Open Question
1. **Default Surtling Core Charge Value & Cap**: Is `1 Surtling Core = 100 Energy` with a station cap of `500 Energy` (5 cores) — where a ~30-piece raft costs ~80 energy (1 core) and disassembling costs 50% (40 energy) — the right balance, or would you prefer a flat **1 Surtling Core = 1 Build / 1 Disassemble** model by default?
