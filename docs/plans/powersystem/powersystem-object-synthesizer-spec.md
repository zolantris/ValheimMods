# PowerSystem Object Synthesizer — Technical Specification & Implementation Plan

## Goal

Add a buildable **Object Synthesizer** (`ValheimVehicles_Power_Object_Synthesizer`) to **`PowerSystem`** that consumes energy over time from a connected Eitr power network to synthesize configured item prefabs — defaulting to **Refined Eitr** (`Eitr`) and **Surtling Cores** (`SurtlingCore`) — directly into its own built-in output chest (`Container`).

When **`VehicleLogistics`** is installed, the synthesizer's output chest automatically integrates as a **Logistics Supply Chest** (`LogisticsCrateRole.Supply`) so players can add it to their logistics network to pull synthesized items into storage, smelters, vehicle stations, or rail cargo automatically — with **zero hard DLL coupling** between `PowerSystem` and `VehicleLogistics`.

Core invariants:
- **Over-Time Network Power Consumption**: The synthesizer registers as a real `PowerConsumer` on its connected `PowerSystem` network and only advances synthesis progress while receiving power (pausing cleanly when brownout/unpowered or when its output chest is full, without losing partial progress).
- **Zero-Loss Output Chest**: Synthesized items spawn directly into the prefab's own Valheim `Container` via server-authoritative ZDO/inventory mutations. When the chest is full, synthesis pauses in `OutputFull` state instead of wasting energy or dropping items on the floor.
- **Native `VehicleLogistics` Supplier Support**: The output chest can act as a `LogisticsCrateRole.Supply` container via a soft-dependency `ILogisticsBridge` hook in `ModUtils` (players can toggle/configure supplier role, channel, and radius directly when `VehicleLogistics` is installed).
- **No Unintended Infinite Energy Loops**: Default Eitr synthesis energy cost must be **strictly higher** than the Eitr fuel value yielded if that synthesized Refined Eitr were fed back into a `PowerSource` (preventing perpetual-motion Eitr loops). Surtling Core synthesis pairs cleanly with [vehicle-station-fallback-power-spec.md](../qol/vehicle-station-fallback-power-spec.md) so powered bases can automate core production for off-grid Vehicle Stations.

> **Related Specs**:
> - [vehicle-station-fallback-power-spec.md](../qol/vehicle-station-fallback-power-spec.md) (Vehicle Stations powered by `PowerSystem` Eitr or Surtling Core charge, no Coal fallback)
> - [storage-network-spec.md](../storage-network/storage-network-spec.md) (`VehicleLogistics` Supply/Demand/Buffer crate architecture)

---

## Architecture Overview

```mermaid
flowchart LR
    subgraph Shared["Pure C# 9.0 Core (SharedScripts/PowerSystem/)"]
        Models["ObjectSynthesizerModels\n(SynthesizerRecipe, SynthesizerState,\nSynthesizerStatus, SynthesizerSnapshot)"]
        Core["ObjectSynthesizerCore\n(Progress Tick, Energy Cost Math,\nOutput-Full Pause, Loop Guard)"]
    end

    subgraph ModUtils["Cross-Mod Bridges (src/ModUtils/)"]
        IPrefabs["PowerPrefabNames\n(Mechanism_Power_Object_Synthesizer)"]
        ILogistics["ILogisticsBridge\n(TryEnsureSupplierChest / RegisterSupplier)"]
    end

    subgraph Power["PowerSystem Runtime (src/PowerSystem/)"]
        Prefab["PowerSystemPrefabs\n(Registers ValheimVehicles_Power_Object_Synthesizer\nwith Container + PowerConsumerBridge)"]
        Config["PowerSystemConfig\n(Recipes, Energy Costs, Cycle Times,\nChest Size, Auto-Enable Logistics Supplier)"]
        Comp["PowerObjectSynthesizerComponent\n(Server Tick, Power Demand, Output Insert,\nZDO Persistence, Interact/Hover)"]
        UI["PowerObjectSynthesizerPanel\n(Recipe Selector, Pause/Resume,\nProgress Bar, Power/Chest Status,\nConfigure Logistics Supplier Button)"]
    end

    subgraph Logistics["Optional: VehicleLogistics (src/VehicleLogistics/)"]
        Bridge["LogisticsBridgeService\n(Implements TryEnsureSupplierChest)"]
        Crate["LogisticsCrateComponent\n(DefaultRole = Supply, Channel/Radius GUI)"]
    end

    Prefab --> Comp
    Config --> Core
    Core --> Comp
    Comp --> Models
    Comp --> UI
    Comp -.->|"Soft Bridge (Optional)"| ILogistics
    ILogistics -.-> Bridge
    Bridge -.-> Crate
    Prefab --> IPrefabs
```

### Key Design Decisions

1. **Canonical Prefab Name (`ValheimVehicles_` Prefix)**:
   - Add `PowerPrefabNames.Mechanism_Power_Object_Synthesizer = "ValheimVehicles_Power_Object_Synthesizer"` in `src/ModUtils/Zolantris.ModUtils.Power/PowerPrefabNames.cs` (and include in `AllCorePowerPrefabs`).
   - Built as a single piece containing:
     - **`PowerConsumerBridge`** (connects to the nearest `PowerSystem` network / pylon using `PowerMechanismRange`).
     - **Valheim `Container`** (built-in output chest, e.g. `4 x 3` = `12` slots, configurable via `Synthesizer_ContainerWidth` / `Synthesizer_ContainerHeight`).
     - **`PowerObjectSynthesizerComponent`** (server-authoritative synthesis state machine, progress tracking, hover/interact handling).
     - Optional child connection point (`eitr-pylon-connection-point`) so power beams and `VehicleLogistics` transfer arcs attach cleanly.

2. **Synthesizer Recipes (Default: Refined Eitr & Surtling Cores)**:
   - Configured via pure C# `ObjectSynthesizerRecipe` definitions in `SharedScripts/PowerSystem/` and tunable via `ServerSync` config in `PowerSystemConfig`:

   | Recipe ID | Output Prefab | Output Qty | Energy Cost (Eitr) | Cycle Duration (sec) | Avg Draw (Eitr/sec) |
   |---|---|---|---|---|---|
   | `eitr` | `Eitr` (Refined Eitr) | `1` | `150` *(must exceed `PowerSource_EitrEfficiency`)* | `60s` | `2.5 / s` |
   | `surtling_core` | `SurtlingCore` | `1` | `120` | `45s` | `2.67 / s` |

   - **No Perpetual-Motion Eitr Loop**: `ObjectSynthesizerCore.ValidateRecipeEnergyCost(...)` warns (and optionally clamps if `Synthesizer_PreventInfiniteEitrLoop = true`) when an `Eitr` recipe's `EnergyCost` is `<= PowerSource_EitrEfficiency`.
   - **Data-Driven Extensibility**: Recipes live in a simple list/registry (`ObjectSynthesizerCore`), making it easy to add future synthesized prefabs or server-configured custom recipes without duplicating tick/UI logic.

3. **Over-Time Server-Authoritative Simulation & Pause States**:
   - Synthesis runs **strictly on the server / authoritative ZDO owner** (no client item spawning).
   - Every simulation step (`dt`):
     1. If paused by player → state `Paused`, power demand = `0`.
     2. If output `Container` cannot accept `recipe.OutputQty` of `recipe.OutputPrefabName` → state `OutputFull`, power demand = `0` (**progress preserved**, no energy wasted).
     3. If disconnected from a `PowerSystem` network → state `NoNetwork`, power demand = `0`.
     4. Otherwise request `targetDraw = min(recipe.EnergyPerSecond * dt, remainingEnergyForCycle)` from the connected `PowerSystem` network via `PowerConsumerBridge` / `IPowerService`:
        - Accumulate `deliveredEnergy` into `ProgressEnergy`.
        - If `deliveredEnergy <= 0` → state `WaitingForPower` (**progress preserved**).
        - If `ProgressEnergy >= recipe.EnergyCost` and output chest can accept `OutputQty`:
          - Insert `OutputQty` of `OutputPrefabName` into the built-in `Container`.
          - Reset `ProgressEnergy = 0` (or carry small remainder up to `0f` cleanly to avoid multi-spawn bursts).
          - Increment `TotalSynthesizedCount` and persist to ZDO.
          - If chest is now full after insertion, immediately transition to `OutputFull`.
   - Persist minimal state on the piece's `ZDO` (canonical `ValheimVehicles_` prefix):
     - `ValheimVehicles_PowerSynth_RecipeId` (`string`, default `"surtling_core"` or `"eitr"`)
     - `ValheimVehicles_PowerSynth_Enabled` (`bool`, default `true`)
     - `ValheimVehicles_PowerSynth_ProgressEnergy` (`float`)
     - `ValheimVehicles_PowerSynth_TotalProduced` (`int`)

4. **`VehicleLogistics` Supplier Chest Integration (Zero Hard Coupling)**:
   - Because `PowerSystem` must not take a compile-time dependency on `VehicleLogistics`, extend `ILogisticsBridge` (and `NoOpLogisticsBridge`) in `src/ModUtils/Zolantris.ModUtils.Interfaces/ILogisticsBridge.cs`:
     ```csharp
     bool TryEnsureContainerSupplier(
       GameObject containerGo,
       string? defaultChannelId,
       bool openConfigIfRequested);
     ```
   - When `VehicleLogistics` **is installed**:
     - `LogisticsBridgeService.TryEnsureContainerSupplier(...)` attaches/initializes `LogisticsCrateComponent` on the synthesizer's `GameObject` with `DefaultRole = LogisticsCrateRole.Supply` (sharing the built-in `Container` and `ZNetView` — no second chest needed).
     - Default behavior controlled by `PowerSystemConfig.Synthesizer_AutoRegisterLogisticsSupplier` (`bool`, default `true`): automatically enables the built-in chest as a `Supply` crate on placement/load when `VehicleLogistics` is active, while letting players customize its channel, radius, and whitelist/blacklist via the normal `LogisticsUIPanel`.
     - If the player wants to configure it manually from the Synthesizer UI, show a **"Configure Logistics Supplier"** button (only visible when `LogisticsBridgeRegistry.IsLogisticsActive`).
   - When `VehicleLogistics` **is not installed**:
     - The built-in `Container` still works as a normal Valheim chest that players open directly with `[E]`.

5. **Interaction & UI UX**:
   - **Normal Interact (`[E]`)**: Opens the built-in output chest (`Container.Interact`).
   - **Alt-Interact (`[Shift + E]`)**: Opens the compact **Object Synthesizer Panel** (`PowerObjectSynthesizerPanel`) with:
     - Recipe selector (`Refined Eitr` / `Surtling Core`).
     - Start / Pause toggle.
     - Live progress bar (`ProgressEnergy / EnergyCost` + ETA at current draw rate).
     - Status badge (`Synthesizing`, `Waiting for Power`, `No Network`, `Output Full`, `Paused`).
     - Output chest summary (`X / Y slots used`).
     - Optional **"Configure Logistics Supplier"** button (when `VehicleLogistics` is active).
   - **Hover Text**: Shows active recipe, state, `%` progress, and key hints (`[E] Open Output Chest`, `[Shift+E] Configure Synthesizer`).
   - All user-facing strings localized via `PowerTranslations` and added **only** to `src/PowerSystem/Assets/Translations/English/powersystem.json`.

---

## Configuration Schema (`PowerSystemConfig.cs`)

All new entries live under `[Power Object Synthesizer]` in `src/PowerSystem/PowerSystem.Config/PowerSystemConfig.cs` (`ServerSync`):

| Key | Type | Default | Description |
|---|---|---|---|
| `Synthesizer_Enabled` | `bool` | `true` | Enable the Power Object Synthesizer piece and simulation. |
| `Synthesizer_EitrEnergyCost` | `float` | `150f` | Network Eitr required to synthesize 1 Refined Eitr (`Eitr`). |
| `Synthesizer_EitrCycleSeconds` | `float` | `60f` | Minimum time (seconds) to synthesize 1 Refined Eitr at full power. |
| `Synthesizer_EitrOutputQty` | `int` | `1` | Quantity of `Eitr` produced per cycle. |
| `Synthesizer_SurtlingCoreEnergyCost` | `float` | `120f` | Network Eitr required to synthesize 1 `SurtlingCore`. |
| `Synthesizer_SurtlingCoreCycleSeconds` | `float` | `45f` | Minimum time (seconds) to synthesize 1 `SurtlingCore` at full power. |
| `Synthesizer_SurtlingCoreOutputQty` | `int` | `1` | Quantity of `SurtlingCore` produced per cycle. |
| `Synthesizer_PreventInfiniteEitrLoop` | `bool` | `true` | Guard/clamp `Eitr` synthesis cost above `PowerSource_EitrEfficiency` to prevent perpetual-motion energy loops. |
| `Synthesizer_ContainerWidth` | `int` | `4` | Output chest column count (`AcceptableValueRange: 2..8`). |
| `Synthesizer_ContainerHeight` | `int` | `3` | Output chest row count (`AcceptableValueRange: 1..6`). |
| `Synthesizer_AutoRegisterLogisticsSupplier` | `bool` | `true` | Automatically mark the output chest as a `VehicleLogistics` Supply crate when `VehicleLogistics` is installed. |

---

## Phased Implementation Breakdown

### Phase 1: Pure C# 9.0 Core (`SharedScripts/PowerSystem/`)
- Strict **C# 9.0** with **block-scoped namespaces** (`namespace PowerSystem.SharedScripts { ... }`):
  - `ObjectSynthesizerModels.cs`: `SynthesizerState`, `SynthesizerRecipe`, `SynthesizerTickInput`, `SynthesizerTickResult`, `SynthesizerSnapshot`.
  - `ObjectSynthesizerCore.cs`:
    - Recipe lookup & default definitions (`eitr` → `Eitr`, `surtling_core` → `SurtlingCore`).
    - `ComputeEnergyPerSecond(recipe)` with `NaN`/infinity/zero-duration guards.
    - `ValidateEitrLoopSafety(recipe, powerSourceEitrEfficiency, enforceGuard)`.
    - `AdvanceCycle(state, recipe, input)` handling `Paused`, `OutputFull`, `NoNetwork`, `WaitingForPower`, `Synthesizing`, and `CompletedCount` output trigger.
- Add canonical prefab constant `Mechanism_Power_Object_Synthesizer = "ValheimVehicles_Power_Object_Synthesizer"` in `src/ModUtils/Zolantris.ModUtils.Power/PowerPrefabNames.cs`.
- Add canonical ZDO key constants (`ValheimVehicles_PowerSynth_*`) to `PowerZdoVars.cs`.

### Phase 2: `VehicleLogistics` Soft Bridge (`ModUtils` + `VehicleLogistics`)
- Extend `ILogisticsBridge` and `NoOpLogisticsBridge` in `src/ModUtils/Zolantris.ModUtils.Interfaces/ILogisticsBridge.cs` with `TryEnsureContainerSupplier(...)`.
- Implement `TryEnsureContainerSupplier(...)` in `src/VehicleLogistics/VehicleLogistics.Services/LogisticsBridgeService.cs` to attach/ensure `LogisticsCrateComponent` (`DefaultRole = LogisticsCrateRole.Supply`) on the synthesizer's existing `Container` + `ZNetView` and optionally open `LogisticsUIPanel`.
- Confirm `LogisticsCrateComponent` cooperates cleanly when hosted alongside `PowerObjectSynthesizerComponent` (normal `[E]` opens `Container`, `[Shift+E]` opens Synthesizer UI with button to open Logistics Supplier config, or Logistics panel directly).

### Phase 3: `PowerSystem` Prefab, Config & Runtime Component
- Add `[Power Object Synthesizer]` ServerSync entries to `src/PowerSystem/PowerSystem.Config/PowerSystemConfig.cs`.
- Register `ValheimVehicles_Power_Object_Synthesizer` in `src/PowerSystem/PowerSystem.Prefabs/PowerSystemPrefabs.cs` (with `Container`, `PowerConsumerBridge`, `PowerObjectSynthesizerComponent`, and `eitr-pylon-connection-point`).
- Create `src/PowerSystem/PowerSystem.Components/PowerObjectSynthesizerComponent.cs` handling:
  - ZDO load/save of recipe, enabled flag, progress energy, and total produced count.
  - Server-authoritative simulation tick driving `ObjectSynthesizerCore.AdvanceCycle(...)`.
  - Network power demand & consumption via `PowerConsumerBridge` / `PowerNetworkControllerIntegration`.
  - Safe item insertion into built-in `Container` (`Inventory.CanAddItem` check before consuming cycle completion).
  - Auto-registration with `LogisticsBridgeRegistry.Current.TryEnsureContainerSupplier(...)` when `Synthesizer_AutoRegisterLogisticsSupplier` is enabled.
  - Hover text and `[E]` / `[Shift+E]` interaction routing.
- Add RPC handlers in `src/PowerSystem/PowerSystem.RPC/PowerSystemRPC.cs` for recipe switching and pause/resume toggle (validated server-side).

### Phase 4: Synthesizer UI & English Localization
- Create `src/PowerSystem/PowerSystem.UI/PowerObjectSynthesizerPanel.cs` (following `.agents/rules/ui-panels.md`).
- Add user-facing keys to `PowerTranslations` and **only** `src/PowerSystem/Assets/Translations/English/powersystem.json`.

### Phase 5: Automated Tests & Documentation
- **`tests/PowerSystem.Tests/ObjectSynthesizerCoreTests.cs`** (100% line coverage target):
  - Default recipe validation (`Eitr`, `SurtlingCore`), `NaN`/infinity/negative/zero-duration guards.
  - `ValidateEitrLoopSafety` warning & clamp behavior.
  - Full state transition matrix: `Paused`, `OutputFull` (progress preserved), `NoNetwork`, `WaitingForPower` (partial progress preserved), `Synthesizing` → cycle completion, exact boundary checks.
- **`tests/PowerSystem.Tests/PowerObjectSynthesizerComponentTests.cs`** (`NUnity` + `NSubstitute`):
  - ZDO hydration/persistence across reload.
  - Server-authoritative tick inserting into `Container` when cycle completes and pausing when full.
  - `ILogisticsBridge.TryEnsureContainerSupplier` called when `VehicleLogistics` is active and skipped gracefully when inactive.
  - `[E]` vs `[Shift+E]` interaction and hover text formatting.
- **`tests/VehicleLogistics.Tests/LogisticsBridgeServiceTests.cs`** (Update):
  - Verify `TryEnsureContainerSupplier` attaches/initializes `LogisticsCrateComponent` with `DefaultRole = LogisticsCrateRole.Supply` on an existing `Container` prefab without duplicating components.
- Update `src/PowerSystem/README.md` with prefab details, recipes, energy loop safety, and `VehicleLogistics` supplier integration (parsable by `MarkdownDocumentParser`).
- Run `.\mod.ps1 test -CI` (zero failures in `Debug` & `Release`, `>= 95%` target / `90%` minimum on changed files).

---

## Open Questions for Alignment

1. **Default Recipe Balance**: Are `Refined Eitr` (`150` Eitr / `60s`) and `Surtling Core` (`120` Eitr / `45s`) good starting defaults?
2. **Synthesizer Build Recipe**: Should `ValheimVehicles_Power_Object_Synthesizer` be Mistlands-tier (matching `PowerSystem` Eitr tech, e.g., `BlackMetal`, `Eitr`, `SurtlingCore`, `FineWood`)?
3. **Auto-Register as Logistics Supplier**: Confirm `Synthesizer_AutoRegisterLogisticsSupplier = true` by default (so placing the synthesizer automatically makes its output chest visible to `VehicleLogistics` as a `Supply` chest, while still allowing players to adjust its channel/radius/filters in `LogisticsUIPanel`).
