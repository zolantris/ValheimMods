# Swivel Improvements — Specification & Implementation Plan

> **UI Standards**: `.agents/rules/ui-panels.md`  
> **Reference Panels**: `src/ValheimVehicles/ValheimVehicles.UI/VehicleUIPanel.cs`, `src/ValheimVehicles/ValheimVehicles.UI/RailUIPanel.cs`  
> **Core Swivel Files**: `SwivelComponent.cs`, `SwivelComponentBridge.cs`, `SwivelCustomConfig.cs`, `SwivelPrefabConfigRPC.cs`, `SwivelUIPanelComponent.cs`, `SwivelUIPanelComponentIntegration.cs`

---

## 1. Goals & Non-Goals

### Goals
1. **Loop / Repeat Motion**: Add configurable automatic looping for swivels in both `Rotate` and `Move` modes, with **initial delay** (`LoopDelay`) and **endpoint interval/dwell** (`LoopInterval`) options. Loops always travel in reverse back to the original location rather than resetting or teleporting.
2. **Directional Reverse Interpolation**: Ensure rotation and linear movement reverse strictly along the exact path they traveled (e.g., `0° -> 180°` returns via `180° -> 170° -> ... -> 10° -> 0°`, never wrapping `180° -> 360° (0°)` via shortest-arc quaternion slerp).
3. **Modern Tabbed Swivel UI**: Migrate swivel configuration from the legacy `SwivelUIPanelComponent` / `SwivelUIHelpers` stack into a modern tabbed uGUI panel (`SwivelUIPanel`) matching `VehicleUIPanel` and `RailUIPanel`.
4. **Valheim Theme**: Replace the legacy purple scroll-view background (`new Color(0.35f, 0.35f, 0.55f, 1f)`) with Valheim's native wood-panel theme (`woodpanel_trophys`, `litpanel`, and Jötunn `GUIManager` styles).
5. **Panel Open / Close Bug Fixes**: Fix lifecycle, input-blocking, stale-target, and toggle/destroy bugs when opening, switching, or closing the swivel panel.
6. **Universal Panel Close Support**: Provide a consistent, reliable way to close **all** ValheimVehicles UI panels (header `X` button + `ESC` / `JoyButtonB` + clean `GUIManager.BlockInput(false)` release).

### Non-Goals
- Rewriting Valheim's `ZNetView` / `ZDO` transport layer or `PowerSystem` architecture.
- Adding new `SwivelMode` types beyond the existing `Rotate`, `Move`, `TargetWind` (and `#if DEBUG TargetEnemy`).

---

## 2. Directional Reverse Interpolation (Rotation & Movement)

### 2.1 Root Cause of Current Wrapping Bug
In `SwivelComponent.cs`:
- `InterpolateAndMove` interpolates rotation with `Quaternion.Slerp(fromRot, toRot, t)`.
- `ComputeMotionDuration` computes rotation distance with `Quaternion.Angle(from, to)`.

Because quaternions represent orientation modulo 360° and `Quaternion.Slerp` always takes the shortest arc:
- At `180°`, the shortest arc is ambiguous and frequently continues `180° -> 360° (0°)` instead of reversing `180° -> 0°`.
- At angles `> 180°` (e.g., `270°` or `360°`), `Quaternion.Angle` returns the shorter complement (`90°` or `0°`), causing wrong durations and wrong-direction snapping.

### 2.2 Solution: Signed Euler-Space Interpolation
Extract pure C# motion math into a testable helper (e.g., `SwivelMotionMath` in `SharedScripts`):

1. **Signed Target Euler**:
   Compute `signedTargetEuler` from `HingeAxes`, per-axis `HingeDirection` (`Forward = +1`, `Backward = -1`), and `MaxEuler`:
   ```csharp
   // Example: Y axis enabled, Forward, MaxEuler.y = 180 => (0, 180, 0)
   ```
2. **Euler Endpoints**:
   Track `_motionFromEuler` and `_motionToEuler` (in addition to `_motionFromLocalPos` / `_motionToLocalPos`):
   - **Forward (`MotionState.ToTarget`)**: `fromEuler = currentEuler` (usually `Vector3.zero`), `toEuler = signedTargetEuler`.
   - **Reverse (`MotionState.ToStart`)**: `fromEuler = currentEuler` (usually `signedTargetEuler`), `toEuler = Vector3.zero`.
3. **Interpolation**:
   - Rotation: `var currentEuler = Vector3.Lerp(_motionFromEuler, _motionToEuler, t);` -> `var rot = Quaternion.Euler(currentEuler);`
   - Movement: `var currentPos = Vector3.Lerp(_motionFromLocalPos, _motionToLocalPos, t);`
   - Because `t` advances monotonically `0 -> 1` from `signedTargetEuler` to `Vector3.zero`, a `180°` loop strictly traverses `180° -> 170° -> ... -> 10° -> 0°` (and `270°` strictly traverses `270° -> 180° -> 90° -> 0°`).
4. **Mid-Motion Reversal**:
   If a swivel reverses mid-flight (e.g., at `t = 0.6`, `currentEuler = (0, 108, 0)`), the new leg starts from `currentEuler` back to `Vector3.zero` (or `signedTargetEuler`), preserving exact direction with zero snapping or teleportation.
5. **Duration Calculation**:
   Update `ComputeMotionDuration` for `SwivelMode.Rotate` to use the Euler delta instead of `Quaternion.Angle`:
   ```csharp
   var delta = toEuler - fromEuler;
   var angularDistance = Mathf.Max(Mathf.Abs(delta.x), Mathf.Abs(delta.y), Mathf.Abs(delta.z));
   return Mathf.Max(angularDistance / speed, 0.01f);
   ```
   This guarantees `180°`, `270°`, and `360°` rotations compute accurate, non-zero durations.

### 2.3 Related Config Bug Fix (`SwivelCustomConfig.cs`)
While updating `SwivelCustomConfig.cs` (in `ValheimVehicles.Integrations`), fix two existing bugs:
- `CreateVector3(float x, float y, float z)` currently returns `new Vector3(x, y, x)` (drops `z`). Fix to `new Vector3(x, y, z)`.
- `LoadByKey` for `Key_MaxY`, `Key_MaxZ`, `Key_OffsetY`, `Key_OffsetZ` passes `.z` into the `x` parameter instead of `.x`. Fix to preserve `.x`.

---

## 3. Loop / Repeat System

### 3.1 Configuration Schema
Extend `ISwivelConfig`, `SwivelCustomConfig` (both `SharedScripts` and `Integrations`), and `StoredSwivelCustomConfig` (JSON snapshot persistence) with:

| Property | Type | Default | Range / Clamp | ZDO Key | Description |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `IsLoopEnabled` | `bool` | `false` | `true` / `false` | `swivel_loopEnabled` | Enables automatic back-and-forth looping in `Rotate` and `Move` modes. |
| `LoopDelay` | `float` | `0f` | `0f .. 300f` sec | `swivel_loopDelay` | Initial delay before the first leg starts after activation/trigger. |
| `LoopInterval` | `float` | `0f` | `0f .. 300f` sec | `swivel_loopInterval` | Pause/dwell duration at each endpoint (`AtTarget` and `AtStart`) before reversing into the next leg. |

- Update `GetStableHashCode`, `Serialize(ZPackage)`, `Deserialize(ZPackage)`, `LoadAll`, `LoadByKey`, `SaveAll`, `SaveByKey`, `ApplyTo`, `ApplyFrom`, `SerializeToJson`, and `DeserializeFromJson`.
- Ensure backward compatibility: existing ZDOs and JSON snapshots without these keys default cleanly to `IsLoopEnabled = false`, `LoopDelay = 0f`, `LoopInterval = 0f`.

### 3.2 Loop Lifecycle & Server-Authoritative Scheduling
Looping is driven authoritatively on the server in `SwivelPrefabConfigRPC` (so multiplayer clients stay in sync via `BroadCastMotionRPC` without client drift):

1. **Starting a Loop**:
   - When a swivel with `IsLoopEnabled == true` is triggered (via `Request_NextMotionState`, lever/switch, or saving config with loop enabled):
     - If `LoopDelay > 0`, wait `LoopDelay` seconds before starting the first leg (`AtStart -> ToTarget`, or `AtTarget -> ToStart`).
     - During `LoopDelay`, power demand remains off until motion begins.
2. **Endpoint Reversal**:
   - When `WaitAndFinishMotion` completes a leg (`ToTarget -> AtTarget` or `ToStart -> AtStart`):
     - Re-read `IsLoopEnabled` and `LoopInterval` from the ZDO (so disabling loop mid-cycle cleanly stops at the endpoint).
     - If `IsLoopEnabled` is still `true` and `Mode is SwivelMode.Rotate or SwivelMode.Move`:
       - Wait `LoopInterval` seconds (clamped `>= 0f`).
       - Re-verify `zdo.IsValid()` and `IsLoopEnabled == true`.
       - Automatically transition to the reverse state (`AtTarget -> ToStart`, `AtStart -> ToTarget`) via `Internal_SetAndNotifyMotionState(zdo, nextState, true)`.
3. **Stopping / Cancellation**:
   - Any of the following immediately cancels pending delay/interval coroutines via `StopSwivelUpdate(zdoid)`:
     - User disables `IsLoopEnabled` in the UI and saves.
     - Swivel mode is changed to `None`, `TargetWind`, or `TargetEnemy`.
     - Manual stop/override RPC is received.
     - Swivel ZDO becomes invalid / unloaded / destroyed.

---

## 4. Modern Tabbed Swivel UI (`SwivelUIPanel`)

### 4.1 Architecture
Replace the legacy `SwivelUIPanelComponent` + `SwivelUIPanelComponentIntegration` + `SwivelUIHelpers.*` rendering path with a dedicated `SwivelUIPanel : MonoBehaviour` in `src/ValheimVehicles/ValheimVehicles.UI/SwivelUIPanel.cs`, backed by a pure C# state model `SwivelPanelState` in `src/ValheimVehicles/ValheimVehicles.UI/State/SwivelPanelState.cs`.

- **Canvas**: Built on Jötunn's `GUIManager.CustomGUIFront` (matching `VehicleUIPanel` and `RailUIPanel`).
- **Layout**:
  - **Header Bar**: Panel title (`Swivel Configuration` + bound swivel ID/status), draggable header, and top-right **`X` Close Button**.
  - **Tab Bar**: Horizontal row of Valheim-styled tab buttons with clear active/inactive visual distinction.
  - **Scrollable Content Area**: `ScrollRect` with `VerticalLayoutGroup`, clean labeled rows, readable typography (`fontSize >= 18`, `resizeTextMinSize >= 14`, interactive hitboxes `>= 38px` tall).
  - **Footer Action Bar + Bottom Toast Bar** (per `.agents/rules/ui-panels.md`):
    - Action buttons: **Save**, **Trigger / Reverse** (manual test/activation), **Reset Defaults**.
    - Bottom toast/status text:
      - Success: `"Saved"` in green (`#if DEBUG` appends changed fields, e.g., `"Saved (mode=Rotate, loop=true, interval=2s)"`).
      - Error: `"Error: <clear reason>"` in red/coral.

### 4.2 Valheim Theme Styling
Remove the legacy purple `ScrollViewBackgroundColor = new(0.35f, 0.35f, 0.55f, 1f)` and apply Valheim's native UI theme:
- **Panel Background**: `GUIManager.Instance.GetSprite("woodpanel_trophys")` with `Image.Type.Sliced`, `PrefabManager.Cache.GetPrefab<Material>("litpanel")`, and `Color.white` (via `PanelUtil.ApplyPanelStyle` or shared Valheim theme helper).
- **Controls**: Style buttons, toggles, input fields, and labels with `GUIManager.Instance.ApplyButtonStyle`, `ApplyToogleStyle`, `ApplyInputFieldStyle`, and `ApplyTextStyle`.
- **Tab & Card Accents**: Warm dark wood / Valheim gold-amber active tab highlight (`new Color(0.55f, 0.38f, 0.16f, 1f)` or Valheim button highlight) and muted dark timber inactive tabs (`new Color(0.16f, 0.12f, 0.09f, 0.92f)`).

### 4.3 Tab Breakdown

| Tab | Enum | Contents |
| :--- | :--- | :--- |
| **General** | `SwivelPanelTab.General` | Mode dropdown (`Rotate`, `Move`, `TargetWind`, `#if DEBUG TargetEnemy`), Interpolation Speed slider + numeric input (`1..100`), read-only Motion State badge + manual Trigger button. |
| **Rotation** | `SwivelPanelTab.Rotation` | Hinge Axes toggles (`X`, `Y`, `Z`), per-axis Hinge Direction (`Forward` / `Backward`), Max Rotation Euler (`X`, `Y`, `Z` sliders + numeric inputs, `0°..360°`). Shows a subtle note if current mode is not `Rotate`. |
| **Movement** | `SwivelPanelTab.Movement` | Movement Offset (`X`, `Y`, `Z` sliders + numeric inputs, `-50..50`), Use World Position toggle. Shows a subtle note if current mode is not `Move`. |
| **Loop & Repeat** | `SwivelPanelTab.Loop` | Enable Loop toggle (`IsLoopEnabled`), Initial Delay (`LoopDelay`, `0..300s`), Endpoint Interval/Dwell (`LoopInterval`, `0..300s`), summary preview (e.g., `"0° -> 180° -> wait 2.0s -> 0°"`). |

### 4.4 State Reset & Immediate Refresh (`.agents/rules/ui-panels.md`)
- Opening the panel (especially for a different swivel) resets `ActiveTab` to `SwivelPanelTab.General` and clears any unsaved dirty/toast state.
- Saving applies optimistic local UI refresh immediately, sends `Request_CommitConfigChange`, and reconciles cleanly when `SwivelConfigSync.OnLoad()` fires.

---

## 5. Panel Opening / Closing Bug Fixes & Universal Close Contract

### 5.1 Swivel Panel Lifecycle Bugs to Fix
1. **Destroyed Root / Stale Toggle**: `SwivelUIPanelComponent.BindTo` previously called `Destroy(panelRoot)` when switching targets (`ShouldDestroyOnNewTarget = true`) without cleaning up state or input blocking. New `SwivelUIPanel` reuses a single persistent `_panelRoot` and rebinds data cleanly without destroying/recreating the root.
2. **Input Block Leaks**: Legacy panel never balanced `GUIManager.BlockInput(true/false)` on open, hide, or `OnDestroy`. `SwivelUIPanel` will always pair `OpenPanel` -> `BlockInput(true)` and `ClosePanel` / `OnDestroy` -> `BlockInput(false)`.
3. **Same-Frame Close Race**: Add `_openedRealtime` / `_openedFrame` guard (matching `VehicleUIPanel` and `RailUIPanel`) so pressing `ESC` or the interact key on the opening frame does not immediately dismiss the panel.
4. **Null-Ref on Background ZDO Sync**: `SwivelConfigSync.OnLoad()` will only refresh UI if `SwivelUIPanel.Instance.IsOpen` and `CurrentSwivel == swivel` and `!IsEditing`.

### 5.2 Universal Panel Close Support (All Panels)
Every ValheimVehicles UI panel must support **both**:
1. **Visible Top-Right `X` Close Button** in the panel header (`>= 38x38px` hitbox, Valheim button style).
2. **`ESC` / `JoyButtonB` Close** in `Update()` with open-frame/grace-period guard and `!Console.IsVisible()` check.

Audit and update all panels in `src/ValheimVehicles/ValheimVehicles.UI/`:
- `SwivelUIPanel` (new)
- `VehicleUIPanel` (verify `X` button + `ESC` / `JoyButtonB`)
- `RailUIPanel` (verify `X` button + `ESC` / `JoyButtonB`)
- `LogisticsUIPanel` (verify/add `X` button + `ESC` / `JoyButtonB`)
- `WaterZoneEditorPanel` (verify/add `X` button + `ESC` / `JoyButtonB`)
- `EditSailComponentPanel` (verify/add `X` button + `ESC` / `JoyButtonB`)
- `EditRampComponent` (verify/add `X` button + `ESC` / `JoyButtonB`)
- `PanelUtil.CreateDraggableHideShowPanel` (add optional `onClose` callback and top-right `X` close button so any panel built with `PanelUtil` can be closed cleanly)

---

## 6. Implementation Phases

1. **Phase 1 — Pure C# Motion Math & Config Schema**:
   - Add `SwivelMotionMath` (signed Euler interpolation, mid-motion reversal, Euler-based duration).
   - Add `IsLoopEnabled`, `LoopDelay`, `LoopInterval` to `ISwivelConfig`, `SwivelCustomConfig`, `StoredSwivelCustomConfig`.
   - Fix `CreateVector3` and `LoadByKey` bugs in `SwivelCustomConfig.cs`.
2. **Phase 2 — Swivel Runtime & Server Loop RPC**:
   - Update `SwivelComponent` and `SwivelComponentBridge` to use `SwivelMotionMath` for directional Euler rotation and linear movement.
   - Update `SwivelPrefabConfigRPC` (`WaitAndFinishMotion`, `Server_StartMotion`, `StopSwivelUpdate`) to handle `LoopDelay` and `LoopInterval` reversal cycles.
3. **Phase 3 — `SwivelUIPanel` & Valheim Theme**:
   - Implement `SwivelPanelState` (pure C#) and `SwivelUIPanel` (Valheim wood-panel theme, 4 tabs, bottom toast bar).
   - Wire `SwivelComponentBridge` and `SwivelConfigSync` to `SwivelUIPanel`, deprecating the legacy purple `SwivelUIPanelComponent` UI.
4. **Phase 4 — Universal Panel Close Audit**:
   - Ensure every panel in `ValheimVehicles.UI` and `PanelUtil` has a working `X` close button, `ESC` / `JoyButtonB` handling, and leak-free `GUIManager.BlockInput(false)`.
5. **Phase 5 — Tests & Verification**:
   - Add NUnit tests under `tests/ValheimVehicles.Tests/` and verify `.\mod.ps1 test -CoverageDetails` passes with `>= 90%` (target `100%`) coverage on all changed `.cs` files.

---

## 7. Test & Verification Plan

### Offline NUnit Tests (`tests/ValheimVehicles.Tests/`)
- **`SwivelMotionMathTests`**:
  - `180°` rotation forward (`0 -> 180`) and reverse (`180 -> 170 -> ... -> 10 -> 0`) verifies intermediate samples never cross `181°..359°`.
  - `270°` and `360°` rotations compute accurate non-zero durations and reverse along the exact path.
  - `HingeDirection.Backward` negates axis direction and reverses cleanly (`0 -> -180 -> 0`).
  - Mid-motion reversal from `t = 0.5` retraces smoothly back to `0`.
  - Linear movement (`SwivelMode.Move`) interpolates `start -> target` and `target -> start` without teleporting.
- **`SwivelCustomConfigTests`**:
  - `ZPackage` serialize/deserialize round-trip for `IsLoopEnabled`, `LoopDelay`, `LoopInterval`, `MaxEuler`, `MovementOffset`.
  - JSON `SerializeToJson` / `DeserializeFromJson` round-trip and backward-compatible defaults.
  - Regression test for `CreateVector3(x, y, z)` preserving `z` and `LoadByKey` preserving `x`.
- **`SwivelPanelStateTests`**:
  - Open/close lifecycle, tab reset to `SwivelPanelTab.General` on new target, `CanCloseOnEscape` grace-period and console-visibility guards, clamping of `LoopDelay` / `LoopInterval` / `InterpolationSpeed`.

### Manual In-Game Verification
- Place a swivel, set `Rotate` mode to `Y = 180°`, enable Loop with `Delay = 1s`, `Interval = 2s`, save, and verify smooth `0° -> 180° -> wait 2s -> 180° -> 0°` motion.
- Repeat with `Move` mode (`Offset = (0, 5, 0)`) and verify smooth back-and-forth without teleporting.
- Open Swivel UI, verify Valheim wood-panel theme (no purple background), switch tabs, close via `X` and `ESC`, reopen on a different swivel, and verify input is never stuck blocked.
- Verify `X` and `ESC` close behavior across `VehicleUIPanel`, `RailUIPanel`, `LogisticsUIPanel`, `WaterZoneEditorPanel`, `EditSailComponentPanel`, and `EditRampComponent`.
