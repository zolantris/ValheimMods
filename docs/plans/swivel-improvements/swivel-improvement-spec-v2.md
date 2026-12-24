# Swivel Vehicle Station Triggers, Custom Start Pose & Looping Plan

Upgrade Swivels across SharedScripts, ValheimVehicles runtime/RPCs, and the Config Panel GUI with three major features plus comprehensive test coverage:
1. **Vehicle Station Activation Trigger**: Automatically activate a swivel on arriving at a Vehicle Station and activate it again on exiting, with a configurable dock-condition mapping (`Docked = Target` vs `Docked = Start`).
2. **Configurable Start Position & Start Rotation**: Support custom local `StartPosition` (`Vector3`) and `StartEuler` (`Vector3`) instead of hardcoded `Vector3.zero` / `Quaternion.identity` / `Quaternion.Euler(Vector3.zero)`.
3. **Direction-Safe Looping Swivels**: Support continuous (`Infinite`) and bounded (`Max Loops`) looping (mutually exclusive) with `Instant` or `Delayed` turnaround pauses, using parametric progress interpolation so rotational return paths always unwind in the exact opposite direction and never shortcut along the shortest quaternion arc.
4. **Full Config Panel GUI & Comprehensive Tests**: Expose all Position, Rotation, Activation Trigger, and Loop settings in the Swivel Config Panel GUI, and thoroughly test both **current** and **new** swivel features via NUnit and `NUnity`.

---

## Key Design Decisions

> [!IMPORTANT]
> Please review these key design choices before we proceed:
> 1. **Parametric Rotation Progress (Fixes Shortest-Path Bug)**: Rather than `Quaternion.Slerp(fromRot, toRot, t)` (which always takes the shortest arc `<= 180°`, breaks `> 180°`/`360°` angles, and can flip direction on return), swivel motion will interpolate a **scalar progress `p ∈ [0, 1]`**:
>    - `Position(p) = Vector3.Lerp(StartPosition, StartPosition + MovementOffset, p)`
>    - `Rotation(p) = Quaternion.Euler(StartEuler) * Quaternion.Euler(hingeDeltaEuler * p)`
>    - Forward (`ToTarget`) sweeps `p` monotonically toward `1`; Return (`ToStart`) unwinds `p` monotonically back toward `0` along the **exact reverse path** (even for `180°`, `270°`, `360°`, or mid-motion reversals).
>    - `ComputeMotionDuration` uses full parametric angular travel (`hingeDeltaEuler.magnitude`) instead of `Quaternion.Angle` (which wraps at `180°` and returns `0°` for `360°`).
> 2. **Dock-Condition State Mapping (Idempotent)**: Instead of blind toggling (which can invert after manual activation or reload), `StationDockedState` maps dock condition (`isDocked`) directly to the desired endpoint:
>    - **`Docked = Target` (default)**: Arriving at a station drives the swivel to **Target** (or starts looping if looping is enabled); exiting stops any loop and returns to **Start**.
>    - **`Docked = Start`**: Exiting a station drives the swivel to **Target** (or starts looping if looping is enabled); arriving stops any loop and returns to **Start**.
> 3. **On-Vehicle & Station-Side Swivels**:
>    - **On-vehicle swivels** (parented to a Rail Vehicle) react to their vehicle arriving (`RailCarStatus.Docked`) and exiting (`ExitingDock` / `Moving`).
>    - **Station-side (world-placed) swivels** (placed near a `VehicleStationComponent`, not parented to a vehicle) react to station occupancy (first car docks → docked; last docked car exits → exited).
> 4. **Loop Definition & Exclusivity**:
>    - **Loop Mode** is a 3-way mutually exclusive enum: `Off` | `Infinite` | `Max Loops` (so `Infinite` and `Max Loops` cannot both be active).
>    - **1 Loop = 1 complete out-and-back cycle** (`Start -> Target -> Start`, i.e., 2 legs; `MaxLoops = 3` performs 3 full round-trips and comes to rest at its starting endpoint).
>    - **Loop Delay** is a 2-way mutually exclusive enum: `Instant` (`0s` pause) | `Delayed` (`LoopDelaySeconds` pause at each turnaround before reversing/continuing).
>    - Manually activating an actively looping swivel cancels the loop and settles it cleanly so an `Infinite` loop can always be turned off.
> 5. **Immediate Reconciliation on Config Save**: Saving a swivel configured with the `Vehicle Station` trigger immediately reconciles its state against its current dock condition so players can test settings live while docked.

---

## Proposed Changes

### 1. Config Data Model, ZDO Keys & Blueprint Serialization

#### [NEW] [SwivelActivationTrigger.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/SwivelActivationTrigger.cs)
- `SwivelActivationTrigger`: `Manual = 0`, `VehicleStationDock = 1`.
- `SwivelStationDockedState`: `AtTarget = 0` (Docked = Target, Exit = Start), `AtStart = 1` (Docked = Start, Exit = Target).
- `SwivelLoopMode`: `None = 0`, `Infinite = 1`, `MaxLoops = 2` (mutually exclusive).
- `SwivelLoopDelayMode`: `Instant = 0`, `Delayed = 1` (mutually exclusive).

#### [MODIFY] [ISwivelConfig.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/ISwivelConfig.cs)
- Add properties:
  - `Vector3 StartPosition { get; set; }`
  - `Vector3 StartEuler { get; set; }`
  - `SwivelActivationTrigger ActivationTrigger { get; set; }`
  - `SwivelStationDockedState StationDockedState { get; set; }`
  - `SwivelLoopMode LoopMode { get; set; }`
  - `int MaxLoops { get; set; }`
  - `SwivelLoopDelayMode LoopDelayMode { get; set; }`
  - `float LoopDelaySeconds { get; set; }`

#### [MODIFY] [SwivelCustomConfig.cs (SharedScripts)](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/SwivelCustomConfig.cs)
- Add backing properties with backward-compatible defaults (`Vector3.zero`, `Vector3.zero`, `Manual`, `AtTarget`, `LoopMode = None`, `MaxLoops = 1`, `LoopDelayMode = Instant`, `LoopDelaySeconds = 1f`).
- Normalize and copy all fields in `ApplyTo` and `ApplyFrom`.

#### [MODIFY] [SwivelCustomConfig.cs (Integrations)](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Integrations/SwivelCustomConfig.cs)
- Add canonical `ValheimVehicles_` ZDO keys:
  - `Key_StartPosition = "ValheimVehicles_Swivel_StartPosition"` (`Vec3`)
  - `Key_StartEuler = "ValheimVehicles_Swivel_StartEuler"` (`Vec3`)
  - `Key_ActivationTrigger = "ValheimVehicles_Swivel_ActivationTrigger"` (`int`)
  - `Key_StationDockedState = "ValheimVehicles_Swivel_StationDockedState"` (`int`)
  - `Key_LoopMode = "ValheimVehicles_Swivel_LoopMode"` (`int`)
  - `Key_MaxLoops = "ValheimVehicles_Swivel_MaxLoops"` (`int`)
  - `Key_LoopDelayMode = "ValheimVehicles_Swivel_LoopDelayMode"` (`int`)
  - `Key_LoopDelaySeconds = "ValheimVehicles_Swivel_LoopDelaySeconds"` (`float`)
- Update `GetStableHashCode`, `Serialize`, `Deserialize` (guarding newly appended fields with `pkg.GetPos() < pkg.Size()` for safe defaults), `LoadByKey`, `SaveAll`, `SaveByKey`, `LoadAll`, `SerializeToJson`, and `DeserializeFromJson`.
- Fix the pre-existing bug in `CreateVector3(x, y, z)` (currently returns `new Vector3(x, y, x)`) and `Key_MaxY`/`Key_MaxZ`/`Key_OffsetY`/`Key_OffsetZ` in `LoadByKey` (which passed `.z` for X).

#### [MODIFY] [StoredSwivelCustomConfig.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Serialization/StoredSwivelCustomConfig.cs)
- Persist `StartPosition`, `StartEuler`, `ActivationTrigger`, `StationDockedState`, `LoopMode`, `MaxLoops`, `LoopDelayMode`, and `LoopDelaySeconds` in vehicle blueprints/snapshots with backward-compatible defaults for older JSON files.

---

### 2. Custom Start Pose & Parametric Direction-Safe Rotation Math

#### [NEW] [SwivelPoseCore.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/SwivelPoseCore.cs)
- Pure C# deterministic pose & duration engine:
  - `SanitizeVector(Vector3 value)` — replaces `NaN`/Infinity components with `0f`.
  - `GetStartLocalPosition(Vector3 startPosition)` and `GetTargetLocalPosition(Vector3 startPosition, Vector3 movementOffset)`.
  - `EvaluatePosition(Vector3 startPosition, Vector3 movementOffset, float progress)` — `Vector3.Lerp(start, start + offset, Clamp01(progress))`.
  - `GetStartLocalRotation(Vector3 startEuler)` → `Quaternion.Euler(SanitizeVector(startEuler))`.
  - `ComputeHingeDeltaEuler(HingeAxis hingeAxes, Vector3 maxEuler, HingeDirection xDir, HingeDirection yDir, HingeDirection zDir)`.
  - `EvaluateRotation(Vector3 startEuler, HingeAxis hingeAxes, Vector3 maxEuler, float progress, HingeDirection xDir, HingeDirection yDir, HingeDirection zDir)` → `Quaternion.Euler(startEuler) * Quaternion.Euler(hingeDeltaEuler * Mathf.Clamp01(progress))`.
  - `EvaluateProgress(float fromProgress, float toProgress, float t)` — linear progress interpolation ensuring return motion always unwinds along the exact reverse direction (`1 -> 0` or `fromProgress -> 0`).
  - `ComputeMotionDuration(SwivelCustomConfig config, MotionState direction)` — uses `MovementOffset.magnitude` for `Move` and `hingeDeltaEuler.magnitude` for `Rotate` so `180°..360°` sweeps have exact duration.

#### [MODIFY] [SwivelComponent.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/SwivelComponent.cs)
- Add serialized fields and `ISwivelConfig` implementations for `StartPosition`, `StartEuler`, `ActivationTrigger`, `StationDockedState`, `LoopMode`, `MaxLoops`, `LoopDelayMode`, and `LoopDelaySeconds`.
- Track scalar authoritative motion endpoints `_motionFromProgress` and `_motionToProgress` (alongside `_motionLerp ∈ [0, 1]`).
- Replace `Quaternion.Slerp` rotation interpolation in `SwivelRotateUpdate` with parametric `SwivelPoseCore.EvaluateRotation(..., progress)` via `InterpolateProgress(t)` so rotations of any magnitude (including `180°`, `270°`, `360°`) always reverse along the exact return path and never shortcut!
- **Fix `Awake()` & `OnTransformParentChanged()`**: Preserve configured `StartPosition` and `Quaternion.Euler(StartEuler)` instead of resetting to `Vector3.zero` / `Quaternion.identity`.
- **Fix `InterpolateAndMove()`**: Always use `transform.TransformPoint(pos)` instead of snapping to `transform.position` in `Rotate` mode; also apply `transform.TransformPoint(startLocalPosition)` in `SwivelTargetWindUpdate()` and `SwivelTargetEnemyUpdate()`.
- **Fix `CalculateRotationTarget(float lerp)` & `GetCurrentTargetRotation()`**: Delegate to `SwivelPoseCore.EvaluateRotation(...)`, respect `currentMotionState`, and return `startRotation` (not `Quaternion.identity`) when not rotating.
- **Update `SetStartPosition` / `SetStartEuler`**: Sanitize values, update `startLocalPosition`/`startRotation`, and refresh `animatedTransform` immediately when idle.

#### [MODIFY] [SwivelComponentBridge.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Integrations/SwivelComponentBridge.cs) & [SwivelConfigSync.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Integrations/SwivelConfigSync.cs)
- In `SetAuthoritativeMotion(...)`: Capture `_motionFromProgress` (from current `_motionLerp`, clamped `[0, 1]`, or from `motionUpdateData.FromProgress`) and `_motionToProgress` (`1f` for `ToTarget`/`AtTarget`, `0f` for `ToStart`/`AtStart`), keeping non-animated channels locked to `startLocalPosition` / `startRotation`.
- In `SwivelConfigSync.OnLoad()`: Sync all new config fields, refresh rest pose when idle, and (on server/host) reconcile station dock trigger state after config commit.

---

### 3. Looping Engine & Vehicle Station Arrival/Exit Trigger Pipeline

#### [NEW] [SwivelLoopCore.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/SwivelLoopCore.cs)
- Pure C# loop validation & state machine:
  - `NormalizeMaxLoops(int maxLoops)` → clamps to `[1, 100]` (default `1`).
  - `NormalizeDelaySeconds(float seconds)` → replaces `NaN`/Infinity with `1f`, clamps to `[0.1f, 60f]`.
  - `ResolveEffectiveDelaySeconds(SwivelLoopDelayMode delayMode, float configuredDelaySeconds)` → `0f` when `Instant`, normalized delay when `Delayed`.
  - `SwivelLoopSession` struct/class:
    - `StartSession(SwivelLoopMode mode, int maxLoops, MotionState startingRestState)` — computes `RemainingLegs` (`-1` for `Infinite`, `maxLoops * 2` for `MaxLoops`) and first transition (`ToTarget` from `AtStart`, `ToStart` from `AtTarget`).
    - `TryAdvanceAfterLegComplete(MotionState completedRestState, out MotionState nextTransitionState)` — decrements `RemainingLegs` (if bounded); if legs remain (or `Infinite`), returns the opposite transition (`AtTarget -> ToStart`, `AtStart -> ToTarget`) so every cycle smoothly reverses direction; returns `false` when all loops are finished.

#### [NEW] [SwivelStationTriggerCore.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/SwivelStationTriggerCore.cs)
- Pure C# trigger & dock-condition resolver:
  - `EvaluateRailCarDockCondition(RailCarStatus status, string? currentStationId, bool previousIsDocked)` — `true` for `Docked` with valid `CurrentStationId`; `false` for `EnteringDock`, `ExitingDock`, `Moving`, or empty `CurrentStationId`; preserves `previousIsDocked` for stationary states (`WaitingForPower`, `Stopped`, `OutOfFuel`) while still at a station.
  - `ResolveDesiredEndState(bool isDocked, SwivelStationDockedState dockedState)` → `MotionState.AtTarget` or `MotionState.AtStart`.
  - `TryResolveStationAction(SwivelCustomConfig config, MotionState currentState, bool isLoopRunning, bool isDocked, out SwivelStationAction action)`:
    - Gates to `ActivationTrigger == VehicleStationDock` and `Mode is Rotate or Move`.
    - When `LoopMode == None`: transitions to `desiredEndState` (`ToTarget` or `ToStart`), no-op if already there/moving there.
    - When `LoopMode != None`: if `desiredEndState == MotionState.AtTarget`, starts a loop session (no-op if already looping); if `desiredEndState == MotionState.AtStart`, cancels any active loop and returns smoothly to `AtStart`.
  - `IsStationOccupied(string stationId, IEnumerable<RailCarState> cars)` — checks whether any car is `Docked` at `stationId`.

#### [MODIFY] [SwivelPrefabConfigRPC.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.RPC/SwivelPrefabConfigRPC.cs)
- Extend `SwivelMotionUpdateData` with `FromProgress` and `ToProgress` (`float`, guarded on read for backward compatibility) so clients always interpolate parametrically along the exact directional path from server-authoritative progress.
- Track active loop sessions and delay coroutines per swivel `ZDOID` (`_activeLoopSessions`, `_pendingLoopDelayCoroutines`):
  - In `RPC_Swivel_NextMotionState`:
    - If a loop is already running for this swivel → cancel loop/delay and smoothly settle (prevents runaway `Infinite` loops!).
    - Else if `config.LoopMode != None` → start a `SwivelLoopSession` via `SwivelLoopCore`.
    - Else → single transition as before.
  - In `WaitAndFinishMotion`:
    - Upon completing a leg (`AtTarget` or `AtStart`), consult `SwivelLoopSession.TryAdvanceAfterLegComplete(...)`:
      - If another leg is scheduled:
        - If `LoopDelayMode == Instant` → immediately start the reverse leg (`Server_StartMotion`).
        - If `LoopDelayMode == Delayed` → set power demand to `false`, yield `WaitForSeconds(effectiveDelay)`, re-verify ZDO/session validity, then start the reverse leg.
      - Otherwise clear session and finish cleanly.
- Add `Server_TryTriggerStationDockState(ZDO swivelZdo, bool isDocked)`:
  - Evaluates `SwivelStationTriggerCore.TryResolveStationAction(...)` and starts/cancels loop or transitions to `ToStart`/`ToTarget` authoritatively.
- Cancel active loops cleanly when `StopSwivelUpdate` is called or swivel config changes `Mode` / `LoopMode` to `None`.

#### [MODIFY] [RailNetworkController.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Integrations/RailSystem/RailNetworkController.cs)
- Track per-car dock state (`_lastCarDockedState`) and per-station occupancy (`_lastStationOccupiedState`) on the server after `Simulation.ServerStep(...)`, `Server_DispatchCar(...)`, `Server_DockCarToStation(...)`, `Server_HandleControlAction(...)`, and `Server_RemoveCar(...)`.
- On car dock-condition change: trigger all on-vehicle swivels matching that vehicle's `PersistentId` (via `SwivelComponentBridge.ActiveInstances` and ZDO `MBParentId` fallback for headless/dedicated servers).
- On station occupancy change: trigger nearby world-placed (`MBParentId == 0`) swivels within station docking range (`RailConfig.MaxDockingDistance`).
- Expose `Server_TryReconcileSwivelDockState(SwivelComponentBridge swivel)` for immediate reconciliation on config save.

---

### 4. Full Config Panel GUI & Localization

#### [MODIFY] [SwivelPanelState.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.UI/SwivelPanelState.cs)
- Add helpers for Start Position/Rotation normalization, Max Loops integer clamping (`1..100`), Loop Delay normalization (`0.5..60s`), and mutually exclusive Loop Mode / Delay Mode state transitions.
- Extend `FormatConfigSavedStatus` to report Start Position, Start Rotation, Trigger, Docked State, Loop Mode, Max Loops, and Loop Delay in `#if DEBUG` builds (keeping Release concise `"Saved"` per `ui-panels.md`).

#### [MODIFY] [SwivelUIPanelComponentIntegration.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.UI/SwivelUIPanelComponentIntegration.cs)
- Fully support all settings in the **Config** tab with immediate UI refresh, gamepad `_focusables` tracking, unsaved-state indication, and bottom status-bar feedback:
  1. **Swivel Mode & Speed Card**: Mode selector (`None`, `Rotate`, `Move`, `Target Wind`), Motion State display, Interpolation Speed slider.
  2. **Activation Trigger Card** *(when `Mode is Rotate or Move`)*:
     - Trigger buttons: **`Manual`** | **`Vehicle Station`**.
     - When `Vehicle Station`: Dock Condition buttons (**`Docked = Target / Exit = Start`** | **`Docked = Start / Exit = Target`**) + descriptive helper text.
  3. **Loop Settings Card** *(when `Mode is Rotate or Move`)*:
     - Mutually exclusive Loop Mode buttons: **`Off`** | **`Infinite`** | **`Max Loops`**.
     - When `Max Loops`: **Max Loops** slider (`1..100`, step `1`) — hidden in `Off` and `Infinite` modes.
     - When `Infinite` or `Max Loops`: mutually exclusive Delay Mode buttons (**`Instant`** | **`Delayed`**).
     - When `Delayed`: **Loop Delay** slider (`0.5s..60s`, step `0.5s`).
  4. **Position Settings Card** *(when `Mode != None`)*:
     - **Start Position** X / Y / Z sliders (`-50m..50m`, step `0.5m`) + **Reset Start Position** button.
     - *(When `Mode == Move`)* **Target Offset** X / Y / Z sliders (`-50m..50m`, step `0.5m`).
  5. **Rotation Settings Card** *(when `Mode != None`)*:
     - **Start Rotation** X / Y / Z sliders (`-180°..180°`, step `1°`) + **Reset Start Rotation** button.
     - *(When `Mode == Rotate`)* **Hinge Axes** (`X`, `Y`, `Z` toggles) + **Target Angle X / Y / Z** sliders (`0°..360°`, step `1°`).
     - *(When `Mode == TargetWind`)* **Max Y Angle** slider (`0°..360°`, step `1°`).
  6. **Save Config** button + bottom status bar.

#### [MODIFY] [SwivelUIPanelComponent.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/SwivelUIPanelComponent.cs)
- Keep the Unity standalone UI panel updated with Start Position, Start Rotation, Activation Trigger, Docked State, and Loop controls for Unity Editor test scenes.

#### [MODIFY] [ModTranslations.Shared.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/ModTranslations.Shared.cs), `ModTranslations.Integration.cs`, & [valheimraft.json](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT/Assets/Translations/English/valheimraft.json)
- Add English localization keys and safe fallbacks for all new labels (Activation Trigger, Manual, Vehicle Station, Dock Condition, Loop Settings, Off, Infinite, Max Loops, Loop Delay, Instant, Delayed, Position Settings, Start Position X/Y/Z, Start Rotation X/Y/Z, Reset).

---

## Verification & Comprehensive Test Plan

All tests run headlessly via `.\mod.ps1 test -CoverageDetails` with **zero failures** and **>= 90% line coverage** (targeting **95–100%**) on every new and modified `.cs` file, covering both **existing** and **new** swivel functionality:

1. **[NEW] `tests/ValheimVehicles.Tests/Services/SwivelPoseCoreTests.cs`**
   - Current behavior: default `(0,0,0)` start pose, `HingeAxes` bitmask combinations, `Forward`/`Backward` hinge directions, `MovementOffset`, interpolation speed multipliers & clamping.
   - New Start Pose: custom non-zero `StartPosition` and `StartEuler`, `NaN`/Infinity sanitization, combined `StartPosition + MovementOffset`, combined `StartEuler` + hinge rotation.
   - **Directional Rotation & Anti-Shortest-Path Regression Tests**:
     - Verify `180°`, `270°`, `350°`, and `360°` rotations sweep monotonically forward (`p: 0 -> 1`) and unwind through the exact same intermediate orientations in reverse (`p: 1 -> 0`) without ever jumping the shortest quaternion arc.
     - Verify mid-motion reversal (`p: 0.6 -> 0`) unwinds cleanly without flipping direction.
     - Verify `ComputeMotionDuration` scales linearly with full angular travel for `> 180°` (e.g., `270°` = 3× `90°`, `360°` = 4× `90°`).
2. **[NEW] `tests/ValheimVehicles.Tests/Services/SwivelLoopCoreTests.cs`**
   - `None`, `Infinite`, and `MaxLoops` (`1`, `2`, `5`, invalid clamping) lifecycle and exact `MaxLoops * 2` leg counts.
   - Reversal sequencing (`AtStart -> ToTarget -> AtTarget -> ToStart -> AtStart`) ensuring each return leg reverses cleanly.
   - `Instant` (`0s`) vs `Delayed` (clamped positive seconds, `NaN`/negative guards) resolution.
   - Mutual exclusivity invariants (`Infinite` vs `MaxLoops`, `Instant` vs `Delayed`).
3. **[NEW] `tests/ValheimVehicles.Tests/Services/SwivelStationTriggerCoreTests.cs`**
   - All `RailCarStatus` values (`Docked`, `EnteringDock`, `ExitingDock`, `Moving`, `Stopped`, `OutOfFuel`, `WaitingForPower`) with and without `CurrentStationId`.
   - Both `AtTarget` and `AtStart` dock-condition mappings for arrival and exit.
   - Station Trigger + Looping combinations (starts loop on active dock condition, cancels loop and returns cleanly on opposite condition).
   - Idempotency, `Manual` gating, non-Move/Rotate mode gating, and multi-car station occupancy (`IsStationOccupied`).
4. **[NEW] `tests/ValheimVehicles.Tests/Services/SwivelComponentNUnityTests.cs`** (`NUnity` `UnityTestHarness`)
   - **Existing features**: `Awake`, `Start`, `OnDestroy` (`Instances` tracking), `Rotate`/`Move`/`TargetWind` updates, `SetInterpolationSpeed`, `GetPowerIntensityLevelFromLerp`, `UpdatePowerConsumer`/`ActivatePowerConsumer`/`DeactivatePowerConsumer`, `CanUpdate`, `CanUpdateMotionState`, `SetPositionIfNotNear`/`SetRotationIfNotNear`, `GuardSwivelValues`, and motion completion callbacks.
   - **New features**: `OnTransformParentChanged` preserving custom `StartPosition`/`StartEuler`; parametric directional rotation over `> 180°` forward & return; custom `StartPosition` preserved during `Rotate`/`TargetWind` and custom `StartEuler` preserved during `Move`; immediate rest-pose refresh when editing Start Position/Rotation.
5. **[MODIFY] `tests/ValheimVehicles.Tests/Services/SwivelInitializationTests.cs` & [NEW] `SwivelCustomConfigTests.cs`**
   - Full `SwivelCustomConfig` `ApplyTo`/`ApplyFrom`, `GetNextMotionState`/`GetCompleteMotionState`, `GetStableHashCode`, `ZPackage` `Serialize`/`Deserialize` (including legacy truncated packet fallback), `StoredSwivelCustomConfig` JSON round-trip & legacy defaults, and ZDO `SaveAll`/`LoadAll`/`SaveByKey`/`LoadByKey` (including regression tests for the `CreateVector3` & `LoadByKey` bug fix).
6. **[MODIFY] `tests/ValheimVehicles.Tests/Services/SwivelPanelStateTests.cs` & [NEW] `SwivelUIPanelIntegrationNUnityTests.cs`** (`NUnity` UI tests)
   - Exercise real `SwivelUIPanelComponentIntegration`: opening Connection & Config tabs, switching modes, editing **Position Settings** (Start Position + Target Offset + Reset) and **Rotation Settings** (Start Rotation + Hinge Axes + Max Angles + Reset), toggling **Activation Trigger** (`Manual` vs `Vehicle Station`, `Docked = Target` vs `Docked = Start`), toggling **Loop Settings** (`Off` / `Infinite` / `Max Loops` exclusivity, `Instant` / `Delayed` exclusivity, Max Loops & Loop Delay sliders), verifying committed `SwivelCustomConfig`, and verifying bottom status-bar feedback.
7. **[MODIFY] `tests/ValheimVehicles.Tests/RailSystem/RailDockingAndDepartureTests.cs`** (or new `RailStationSwivelTriggerTests.cs`)
   - Verify end-to-end `RailNetworkSimulationCore` arrival (`CompleteDocking`) and departure (`StartExitingDockLeg`) transitions drive the expected station dock triggers.

### Final Verification Commands
- `.\mod.ps1 test -CoverageDetails` — confirm zero test failures and >= 90% (targeting 95–100%) coverage on every touched `.cs` file.
- `.\mod.ps1 build` — confirm clean compilation across all projects.
