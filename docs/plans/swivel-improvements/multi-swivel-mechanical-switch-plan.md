# Multi-Swivel Mechanical Switch Support — Implementation Plan

Upgrade `MechanismSwitch` so a single mechanical switch can connect to and trigger **multiple swivels**, with configurable **Sync All**, **Toggle Current**, and **Custom Per-Swivel** trigger modes, while remaining fully forward- and backward-compatible with existing single-swivel saves and the upcoming swivel migration.

---

## Key Design Decisions

> [!IMPORTANT]
> 1. **Three Switch-Level Trigger Modes (`MechanismSwivelTriggerMode`)**:
>    - **`SyncAll` (default for multi-swivel)**: All connected swivels move in lockstep to the same endpoint. The switch tracks a persisted phase (`SwivelSyncPhaseAtTarget`, `bool`). Each press flips the switch phase (`Start -> End` or `End -> Start`) and drives **every** connected swivel to that unified endpoint — so even if swivels started out of sync (e.g., one open, one closed), the first pull synchronizes them all.
>    - **`ToggleCurrent`**: Each connected swivel toggles independently from its own current state (`AtStart`/`ToStart` -> `ToTarget`, `AtTarget`/`ToTarget` -> `ToStart`), preserving intentional offsets between swivels.
>    - **`CustomPerSwivel`**: Each connected swivel has its own `MechanismSwivelTargetMode` evaluated against the switch's toggle phase:
>      - **`StartToEnd`** *(default)*: Switch ON -> `End` (`AtTarget`), Switch OFF -> `Start` (`AtStart`).
>      - **`EndToStart`**: Switch ON -> `Start` (`AtStart`), Switch OFF -> `End` (`AtTarget`) — inverted phase, allowing one switch to open one swivel while simultaneously closing another in sync.
>      - **`ToggleCurrent`**: Toggles independently from its current state on every pull.
>      - **`ForceToEnd`** / **`ForceToStart`**: Always drives this swivel to `End` (`AtTarget`) or `Start` (`AtStart`) on every pull (one-shot "Open All" / "Close All" behavior).
>
> 2. **Server-Authoritative Batch Triggering (True Sync + Loop Compatibility)**:
>    - Add a server-authoritative batch trigger RPC (`SwivelPrefabConfigRPC.TriggerBatchRPC`) so all connected swivels start on the **same server tick** (`ZNet.instance.GetTimeSeconds()`) with zero per-swivel network jitter.
>    - Endpoint-targeted commands (`AtTarget` / `AtStart`) reuse the same idempotent transition & loop semantics as `SwivelStationTriggerCore` (`TryResolveSingleTransition` + `SwivelLoopSession`): driving a looping swivel to `AtTarget` starts its loop; driving it to `AtStart` cancels any active loop and returns cleanly to `Start`.
>    - **Power check**: If `PowerServiceRegistry.Current.DoSwivelsRequirePower` is enabled, power-denied swivels are skipped cleanly; if all connected swivels are power-denied, the switch notifies the player and does not flip its phase.
>
> 3. **Swivel Migration Compatibility (Designed for Post-Feature Migration)**:
>    - **Decoupled Pure Core in `SharedScripts/Core/` (Unity C# 9.0)**: All multi-swivel enums, target entry structs, string codec, and trigger resolution logic live in pure C# 9.0 classes (`MechanismSwivelTriggerCore`, `MechanismSwivelTargetsCodec`) with zero dependency on `SwivelComponentBridge` internals.
>    - **ZDO Backward & Forward Compatibility**:
>      - Keep `VehicleZdoVars.Mechanism_Swivel_TargetId` (`"Mechanism_swivelTargetId"`) written with the primary (first) swivel ID and read as a fallback whenever the new multi-target ZDO key is absent/empty. Existing saves upgrade seamlessly with zero data loss.
>      - Store new multi-swivel data under canonical `ValheimVehicles_*` ZDO keys (`ValheimVehicles_MechanismSwivelTriggerMode`, `ValheimVehicles_MechanismSwivelTargets`, `ValheimVehicles_MechanismSwivelSyncPhaseAtTarget`) using a compact, deterministic string codec (`"<id>:<mode>,<id>:<mode>"`) so any future swivel migration or `LegacyZdoKeyMapper` pass can inspect, rewrite, or remap persistent IDs in one place.
>    - **1-to-Many Snapshot / Scrap / Fabrication Remapping**:
>      - Extend `StoredMechanismSwitchData` and `StoredMechanismSwitchDataSerializer` to preserve all targets + modes, link every target swivel's `ConnectedMechanismSwitchIds`, support 1-to-many reverse indexing (`switchOldId -> List<swivelOldId>`), and remap all swivel persistent IDs when vehicles are restored/fabricated/migrated, while keeping legacy single-ID overloads and JSON fields backward-compatible.

---

## Proposed Changes

### 1. Pure Data Model, Codec & Trigger Resolution (`SharedScripts/Core/`, Unity C# 9.0)

> All files under `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/` will use block-scoped namespaces and strict C# 9.0 syntax.

#### [NEW] `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Core/MechanismSwivelTriggerCore.cs`
- **`MechanismSwivelTriggerMode`** enum:
  - `SyncAll = 0`
  - `ToggleCurrent = 1`
  - `CustomPerSwivel = 2`
- **`MechanismSwivelTargetMode`** enum:
  - `StartToEnd = 0`
  - `EndToStart = 1`
  - `ToggleCurrent = 2`
  - `ForceToEnd = 3`
  - `ForceToStart = 4`
- **`MechanismSwivelTargetEntry`** struct (`int SwivelId`, `MechanismSwivelTargetMode TargetMode`) with equality & normalization.
- **`MechanismSwivelCommandKind`** enum (`None`, `ToggleNext`, `DriveToEnd`, `DriveToStart`) and **`MechanismSwivelCommand`** struct (`int SwivelId`, `MechanismSwivelCommandKind Kind`).
- **`MechanismSwivelTargetsCodec`** static class:
  - `Serialize(IReadOnlyList<MechanismSwivelTargetEntry>? entries)` -> deterministic `"id:mode,id:mode"` (deduplicated by `SwivelId`, skipping `<= 0`).
  - `Deserialize(string? raw, int legacySingleTargetId = 0)` -> parses `"id:mode,..."`, falls back to `[(legacySingleTargetId, StartToEnd)]` when `raw` is empty and `legacySingleTargetId != 0`, and tolerates malformed entries safely.
  - `RemapIds(IReadOnlyList<MechanismSwivelTargetEntry>? entries, IReadOnlyDictionary<int, int>? oldToNewIdMap)` -> reusable helper for snapshot restoration and future swivel migration.
- **`MechanismSwivelTriggerCore`** static class:
  - `NormalizeTriggerMode(MechanismSwivelTriggerMode)` / `NormalizeTargetMode(MechanismSwivelTargetMode)`.
  - `ResolveNextSwitchPhase(MechanismSwivelTriggerMode triggerMode, bool currentPhaseAtTarget, IReadOnlyList<MotionState>? currentSwivelStates)`:
    - Computes the next switch phase (`!currentPhaseAtTarget`, or flips cleanly from the unanimous rest state if all swivels already match `currentPhaseAtTarget` so a player never has to press twice when swivels were manually moved).
  - `ResolveCommands(MechanismSwivelTriggerMode triggerMode, IReadOnlyList<MechanismSwivelTargetEntry> targets, bool nextPhaseAtTarget)` -> returns exact `MechanismSwivelCommand` per connected swivel.
  - `ResolveSwivelAction(SwivelCustomConfig config, MotionState currentState, bool isLoopRunning, MechanismSwivelCommandKind commandKind, out SwivelStationAction action)` -> maps `DriveToEnd`/`DriveToStart` cleanly onto `SwivelStationTriggerCore.TryResolveSingleTransition` + loop start/cancel logic (and `ToggleNext` onto standard next-motion/loop toggle).

#### [MODIFY] `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Shared.Constants/VehicleZdoVars.cs`
- Add canonical `ValheimVehicles_*` keys:
  - `Mechanism_Swivel_TriggerMode = "ValheimVehicles_MechanismSwivelTriggerMode"`
  - `Mechanism_Swivel_Targets = "ValheimVehicles_MechanismSwivelTargets"`
  - `Mechanism_Swivel_SyncPhaseAtTarget = "ValheimVehicles_MechanismSwivelSyncPhaseAtTarget"`
- Keep `Mechanism_Swivel_TargetId = "Mechanism_swivelTargetId"` intact for backward compatibility with existing worlds and future `LegacyZdoKeyMapper` migration.

#### [MODIFY] `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Interfaces/IMechanismSwitchConfig.cs`
- Add:
  - `MechanismSwivelTriggerMode SwivelTriggerMode { get; set; }`
  - `List<MechanismSwivelTargetEntry> SwivelTargets { get; set; }`
  - `bool SwivelSyncPhaseAtTarget { get; set; }`
- Keep `TargetSwivel` and `TargetSwivelId` (representing the primary/first connected swivel) for full ABI/caller compatibility.

---

### 2. Config Sync, Network Transport & Server-Authoritative Batch RPC (`VehicleCore`)

#### [MODIFY] `src/VehicleCore/ValheimVehicles.Integrations/MechanismSwitchCustomConfig.cs`
- Add `SwivelTriggerMode`, `SwivelTargets`, and `SwivelSyncPhaseAtTarget` fields.
- Keep `TargetSwivelId` synchronized with `SwivelTargets[0].SwivelId` (or `0` when empty).
- **`Load(ZDO, ...)`**: Read `Mechanism_Swivel_TriggerMode`, `Mechanism_Swivel_Targets` (falling back to `Mechanism_Swivel_TargetId`), and `Mechanism_Swivel_SyncPhaseAtTarget`.
- **`Save(ZDO, ...)`**: Write all three new keys plus `Mechanism_Swivel_TargetId` = primary swivel ID.
- **`Serialize` / `Deserialize` (`ZPackage`)**: Append `SwivelTriggerMode` (`int`), serialized `SwivelTargets` (`string`), and `SwivelSyncPhaseAtTarget` (`bool`) after `TargetStationId`, guarded with `pkg.GetPos() < pkg.Size()` for backward-compatible wire deserialization.
- **`GetStableHashCode()`**: Include trigger mode, targets, and sync phase.

#### [MODIFY] `src/VehicleCore/ValheimVehicles.Integrations/MechanismSwitchConfigSync.cs`
- Add `Request_SetSwivelTargets(List<MechanismSwivelTargetEntry> targets, MechanismSwivelTriggerMode triggerMode)` and `Request_SetSwivelSyncPhase(bool phaseAtTarget)` (owner-authoritative with RPC forwarding to ZDO owner, matching existing `Request_SetSelectedAction` / `Request_SetSwivelTargetId`).
- Update `HandleSetSelectedSwivelId(int)` to keep `SwivelTargets` in sync (sets single-element target list or clears when `0`).

#### [MODIFY] `src/VehicleCore/ValheimVehicles.RPC/SwivelPrefabConfigRPC.cs`
- Register `TriggerBatchRPC` (`RPC_Swivel_TriggerBatch`).
- Add `Request_TriggerBatch(IReadOnlyList<(ZDO SwivelZdo, MechanismSwivelCommandKind Command)> commands)`:
  - Packages `count` + `[ZDOID, (int)CommandKind]` into a single `ZPackage` and sends to the server peer.
- Add `Server_ExecuteSwivelCommand(ZDO swivelZdo, MechanismSwivelCommandKind command)`:
  - For `ToggleNext`: executes the same logic as `RPC_Swivel_NextMotionState` (cancel active loop or start loop or transition to next motion state).
  - For `DriveToEnd` / `DriveToStart`: evaluates `MechanismSwivelTriggerCore.ResolveSwivelAction(...)` and transitions cleanly (`ToTarget` / `ToStart`), starts a loop, or cancels a loop and returns to `AtStart` — all sharing the same server clock timestamp inside the batch loop.

#### [MODIFY] `src/VehicleCore/ValheimVehicles.Components/MechanismSwitch.cs` & `src/VehicleCore/ValheimVehicles.Services/MechanismSwitchCore.cs`
- Expose `SwivelTargets`, `SwivelTriggerMode`, and `SwivelSyncPhaseAtTarget` on `MechanismSwitch` (backed by `Config`).
- **`UpdateIntendedAction()`**:
  - When multiple targets exist, verify each target via `ZdoWatchController` and prune only missing IDs rather than clearing all targets.
- **`TriggerSwivelAction()`**:
  - Resolve all target swivels from `SwivelTargets` (falling back to nearest swivel when `SwivelTargets` is empty, preserving existing single-swivel auto-fallback behavior).
  - Filter/check power via `PowerServiceRegistry.Current.DoSwivelsRequirePower`:
    - If all resolved swivels are power-denied, notify the local player and abort without flipping phase.
    - Otherwise compute `nextPhase` via `MechanismSwivelTriggerCore.ResolveNextSwitchPhase(...)` and commands via `MechanismSwivelTriggerCore.ResolveCommands(...)`.
  - Persist `SwivelSyncPhaseAtTarget = nextPhase` via `prefabConfigSync.Request_SetSwivelSyncPhase(nextPhase)` when `SwivelTriggerMode != ToggleCurrent`.
  - Dispatch all powered swivel commands in a single `SwivelPrefabConfigRPC.Request_TriggerBatch(...)` call.
- **`GetHoverText()` & `MechanismSwitchCore.BuildHoverText`**:
  - Support multi-swivel display: show connected count (e.g., `"3 Swivels Connected — Sync All"`), aggregate power status (powered / partial / denied), and keep single-swivel hover text clean and concise.

---

### 3. Snapshot, Scrap & Fabrication Migration Compatibility (`VehicleCore`)

#### [MODIFY] `src/VehicleCore/ValheimVehicles.Serialization/StoredMechanismSwitchData.cs`
- Add `[Serializable] public class StoredMechanismSwivelTarget { public int SwivelPersistentId; public MechanismSwivelTargetMode TargetMode; }`.
- Add to `StoredMechanismSwitchData`:
  - `public MechanismSwivelTriggerMode SwivelTriggerMode = MechanismSwivelTriggerMode.SyncAll;`
  - `public List<StoredMechanismSwivelTarget>? SwivelTargets;`
  - `public bool SwivelSyncPhaseAtTarget;`
- Keep `public int TargetSwivelPersistentId;` for backward compatibility with existing JSON snapshots.

#### [MODIFY] `src/VehicleCore/ValheimVehicles.Serialization/StoredMechanismSwitchDataSerializer.cs`
- **`FromZdo` / `FromMechanismSwitch`**: Read/write `SwivelTriggerMode`, `SwivelTargets`, `SwivelSyncPhaseAtTarget`, and primary `TargetSwivelPersistentId`.
- **`PopulateSwivelConnectionLinks`**: Register the switch's persistent ID onto **every** target swivel's `ConnectedMechanismSwitchIds` list.
- **`BuildSwitchToSwivelMultiReverseIndex`**: Return `Dictionary<int, List<int>>` (keep existing `BuildSwitchToSwivelReverseIndex` returning first target for API compatibility).
- **`RemapConnections` / `ApplyRestoredSwitchData` / `RestorePendingMechanismSwitches`**:
  - Remap every `StoredMechanismSwivelTarget.SwivelPersistentId` via `oldToNewPersistentIdMap`, preserving each target's `TargetMode` and the switch's `SwivelTriggerMode` / `SwivelSyncPhaseAtTarget`, and falling back to legacy `TargetSwivelPersistentId` / reverse index for older blueprints.

---

### 4. Unified Switch / Swivel UI Panel & Localization (`VehicleCore`)

#### [MODIFY] `src/VehicleCore/ValheimVehicles.UI/SwivelPanelState.cs`
- Extend `SwivelConnectionOption` with `bool IsConnected` and `MechanismSwivelTargetMode TargetMode`.
- Add pure helpers:
  - `CycleTargetMode(MechanismSwivelTargetMode current)` (`StartToEnd -> EndToStart -> ToggleCurrent -> ForceToEnd -> ForceToStart -> StartToEnd`).
  - `FormatMultiSwivelSelectionSummary(IReadOnlyList<MechanismSwivelTargetEntry> targets, MechanismSwivelTriggerMode triggerMode, Func<int, string?>? nameResolver, string? noConnectionLabel)`.
  - `FormatTargetModeLabel(MechanismSwivelTargetMode mode)` and `FormatTriggerModeLabel(MechanismSwivelTriggerMode mode)`.
  - Update `FormatConnectionSavedStatus` to report connected count & trigger mode in `#if DEBUG` (keeping Release concise `"Saved"`).

#### [MODIFY] `src/VehicleCore/ValheimVehicles.UI/SwivelUIPanelComponentIntegration.cs`
- **Connection Tab (when `SelectedAction == SwivelActivateMode`)**:
  - Add **Trigger Mode** selector row (`Sync All` | `Toggle Each` | `Custom States`) with short helper description explaining how the selected mode behaves.
  - Keep **Clear All** button and connected-swivels summary (`"3 Swivels Connected (Sync All)"`).
  - Keep the searchable, distance-sorted (`ASC` default) `VehicleGuiListComponent` list of nearby swivels:
    - Primary right-side toggle button (`Connect` / `Connected`) adds/removes that swivel from `_mechanismConfig.SwivelTargets` (multi-select).
    - When `SwivelTriggerMode == CustomPerSwivel` and the row is connected, show a per-swivel mode button on the row (cycling `Start -> End`, `End -> Start`, `Toggle`, `Force End`, `Force Start`).
- **Config Tab**:
  - When opened from a switch connected to multiple swivels, show a compact **Editing Swivel** selector bar at the top of the Config tab so the player can switch between any connected swivel and edit its settings directly.
- **`SaveConnection()`**: Commit the full `MechanismSwitchCustomConfig` (`SwivelTriggerMode`, `SwivelTargets`, `SwivelSyncPhaseAtTarget`, and primary `TargetSwivelId`).

#### [MODIFY] Localization (English Source of Truth Only)
- `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Core/ModTranslations.Shared.cs`, `src/VehicleCore/ValheimVehicles.Integrations/ModTranslations.Integration.cs`, and `src/VehicleCore/Assets/Translations/English/vehiclecore.json`:
  - Add English keys for Trigger Mode labels (`Sync All`, `Toggle Each`, `Custom States`), per-swivel modes (`Start -> End`, `End -> Start`, `Toggle`, `Force End`, `Force Start`), `Connect` / `Connected`, `Clear All`, multi-swivel hover/summary text, and partial/denied power messages.

---

## Verification & Testing Plan

All new and modified `.cs` files will be covered by NUnit and `NUnity` tests (targeting **95–100%** line coverage, >= 90% hard gate) and verified via `.\mod.ps1 test -CI`:

1. **[NEW] `tests/ValheimVehicles.Tests/Services/MechanismSwivelTriggerCoreTests.cs`**
   - `MechanismSwivelTargetsCodec`: round-trip serialization, deduplication, invalid/malformed token handling, legacy `TargetSwivelId` fallback, and `RemapIds` for swivel migration.
   - `SyncAll`: mixed/out-of-sync swivels snap into sync on first press and alternate `AtTarget <-> AtStart` on subsequent presses; unanimous-state phase alignment avoids double-presses.
   - `ToggleCurrent`: each swivel toggles independently from its own state.
   - `CustomPerSwivel`: `StartToEnd` vs `EndToStart` move in opposite directions in lockstep and reverse together on next press; `ToggleCurrent`, `ForceToEnd`, and `ForceToStart` behave deterministically.
   - Looping swivel interaction: `DriveToEnd` starts loop, `DriveToStart` cancels loop and returns to `AtStart`, idempotency when already at desired endpoint.
2. **[NEW/MODIFY] `tests/ValheimVehicles.Tests/Services/MechanismSwitchCustomConfigTests.cs` & `MechanismSwitchTests.cs`**
   - `MechanismSwitchCustomConfig` ZDO `Load`/`Save` (including legacy single-ID fallback and dual-write), `ZPackage` `Serialize`/`Deserialize` (including truncated legacy packets), and `GetStableHashCode`.
   - `MechanismSwitch` (`NUnity`): multi-swivel `TriggerSwivelAction`, partial/full power denial, phase persistence, `UpdateIntendedAction` partial-prune, and multi-swivel `GetHoverText`.
3. **[MODIFY] `tests/ValheimVehicles.Tests/Services/SwivelPrefabConfigRpcTests.cs`**
   - `RPC_Swivel_TriggerBatch` and `Server_ExecuteSwivelCommand` covering `ToggleNext`, `DriveToEnd`, `DriveToStart`, and looping swivels across multiple ZDOs on the same tick.
4. **[MODIFY] `tests/ValheimVehicles.Tests/Services/StoredMechanismSwitchDataSerializerTests.cs`** (or new multi-swivel test fixture)
   - Multi-swivel snapshot save/load, 1-to-many `PopulateSwivelConnectionLinks` & reverse index, `RemapConnections` with partial/missing swivel IDs, legacy single-ID JSON upgrade, and `RestorePendingMechanismSwitches`.
5. **[MODIFY] `tests/ValheimVehicles.Tests/Services/SwivelPanelStateTests.cs` & `SwivelUIPanelComponentIntegrationTests.cs`** (`NUnity`)
   - Multi-select swivel connection toggling, switching between `Sync All` / `Toggle Each` / `Custom States`, cycling per-swivel target modes, saving/loading connection config, and switching between connected swivels on the Config tab.

### Final Verification Command
- `.\mod.ps1 test -CI` (Debug + Release + Unity C# 9.0 compatibility + changed-file coverage gate).
