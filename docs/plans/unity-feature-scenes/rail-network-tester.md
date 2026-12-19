# Rail Network, Pylon Tower & EitrTransferBeam Test Scene Plan

## 1. Root Cause & Fix: Thin `EitrTransferBeam` on Pylon Towers

### Diagnosis
In [RailPylonTowerController.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Integrations/RailSystem/RailPylonTowerController.cs) and [EitrTransferBeamConfig.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Integrations/RailSystem/RailPylonTowerController.cs#L26):
1. `EitrTransferBeamConfig.CreateRailPylonPreset()` currently sets `StartWidth = 0.28f`, `EndWidth = 0.28f`, and `RadialSoftness = 1.35f` (with `SecondaryBeamWidthScale = 0.65f` yielding `0.182f`), compared to `CreateDefault()` (`StartWidth = 1.05f`, `EndWidth = 0.95f`, `RadialSoftness = 0.65f`).
2. In [S_EitrTransferBeam.shader](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT.Unity/Assets/ValheimVehicles/VFX/EitrTransferBeam/S_EitrTransferBeam.shader#L94-L95), `radialFade = pow(saturate(1.0 - distFromCenter), _RadialSoftness)` acts on `T_EitrTransferBeam.jpeg` (whose lightning tendrils already occupy a narrow central band). Combining a `0.28m` quad with `RadialSoftness = 1.35f` pinches the visible energy core down to a few millimeters over pylon distances.
3. `RailPylonTowerController` stores `RailBeamPreset` as a `private static readonly` field and only sets `lr.startWidth` / `lr.endWidth` once during `CreateBeamRenderer`, so width/shader changes cannot be tuned at runtime or from the scene.

### Planned Fix
- **Update `EitrTransferBeamConfig.CreateRailPylonPreset()`** in [EitrTransferBeamConfig.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Logistics/EitrTransferBeamConfig.cs):
  - Increase `StartWidth` / `EndWidth` to `0.85f` (with `MidWidthMultiplier = 1.05f`) and lower `RadialSoftness` to `0.65f` so the braided lightning tendrils remain clearly visible across 30–60m pylon spans.
- **Make pylon beam config live-updatable & shared with Unity Editor**:
  - Extract/expose a Unity-Editor-compatible `RailPylonBeamDriver` (in `SharedScripts/RailSystem/`) or allow `RailPylonTowerController` to accept a live `EitrTransferBeamConfig` override and re-apply `widthCurve`, `widthMultiplier`, and `MaterialPropertyBlock` properties on demand (using `GetWidthProfile()` just like `EitrTransferBeamController`).
  - Ensure `RailPylonTowerController` in Valheim runtime delegates to the same shared beam-configuration logic so tuning in the Unity scene matches in-game behavior 1:1.

---

## 2. New Unity Test Scene: `RailNetworkTesting.unity`

Create `src/ValheimRAFT.Unity/Assets/ValheimVehicles/Scene/RailNetworkTesting.unity` alongside a modular demo harness under `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/RailSystem/Demo/`.

### Scene Layout & Environment
1. **Stations & Rail Vehicles**:
   - 3–4 `vehicle_station.prefab` instances placed across distinct terrain zones (Flat Plains Depot, Mountain Ridge Station, Over-Water Island Station).
   - 1–2 `vehicle_rail.prefab` instances (with `rail_vehicle_controls.prefab` and `RailThrusterLeft` / `RailThrusterRight`) capable of running in **Manual** mode (direct throttle/reverse/route control) or **Automatic** mode (scheduled/continuous station-to-station travel using `RailNetworkSimulationCore` and `RailSplineEvaluator`).
2. **Pylon Towers (Manual & Automatic)**:
   - **Manual Pylons**: Pre-placed `pylon_tower.prefab` instances forming a manual route segment where individual pylons can be moved, aimed, and tested directly in Scene/Play mode.
   - **Automatic Pylons**: Dynamically spawned/pooled `pylon_tower.prefab` instances generated along spline routes between stations using `RailSplineEvaluator`, `RailObstacleAvoidanceHelper`, and `RailVisualPoleSelector`, testing auto-spacing, turret bisection aiming, and vehicle beam expansion.
3. **Mountains & Obstacles**:
   - Sculpted mountain ridge meshes/colliders and rock/archway obstacle colliders positioned between stations to verify:
     - Obstacle avoidance and vertical clearance (`RailObstacleAvoidanceHelper`).
     - Vertical alignment modes (`RailVerticalAlignMode`).
     - Pylon turret aiming across steep elevation changes.
4. **Water & Pillars Above Water**:
   - A configurable **Water Plane** (semi-transparent water mesh at `WaterLevel`, e.g. `Y = 0f`) over a sculpted **Seabed** (`Y = -8f` to `-18f`).
   - A simulated water-check helper (`RailTestWaterEnvironment`) that provides `GetGroundHeight(Vector3)` (raycasting seabed/terrain) and `GetWaterLevel()` so automatic pylons over water place their tower base above `WaterLevel` and extend `pylon_shaft` segments down to the seabed via `RailPylonShaftMath`.
5. **Power Objects**:
   - Place `mechanism_power_source_eitr.prefab`, `mechanism_power_storage_eitr.prefab`, and `mechanism_power_pylon.prefab` near each station.
   - Wire a lightweight Unity-Editor `PowerNetworkController` harness (`RailTestPowerHarness`) so stations draw power from nearby sources/storage, charge docked rail vehicles, and toggle pylon beam active/idle states when power is enabled or cut.

---

## 3. Pre-Start & Runtime Configuration GameObject (`RailSceneConfigurator`)

Add a root GameObject **`RailSceneConfigurator`** in `RailNetworkTesting.unity` with a `RailTestSceneConfigurator` `MonoBehaviour` (following the pattern in [LogisticsDemoController.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/Logistics/Demo/LogisticsDemoController.cs)):

- **Editable Before Scene Starts (Unity Inspector)** and **Live During Play Mode (`OnValidate` + collapsible OnGUI HUD)**:
  - **EitrTransferBeam Settings**: Full serialized `EitrTransferBeamConfig` (`StartWidth`, `EndWidth`, `MidWidthMultiplier`, `RadialSoftness`, `Intensity`, `Contrast`, `CoreOpacity`, `PulseSpeed`, `PulseWidth`, `PulseIntensity`, `ScrollSpeed`, `TextureTilingPerMeter`, `JitterAmplitude`, `Color`), plus `SecondaryColor`, `EffectCount` (0–2), `BeamDisplayMode` (`ActivePowerDrainOnly`, `AlwaysShow`, `AlwaysHide`), and `UseRouteColors`.
  - **Rail & Station HUD Settings** (mirroring `RailConfig` & `RailUIPanel`):
    - Control Mode: `Manual` vs `Automatic`
    - Route / Pylon settings: `MaxPoleSpacing`, `MinPylonTowersPerLine`, `DefaultHeightOffset`, `VerticalAlignMode`, `EnableGuideBeams`
    - Vehicle Motion: `DefaultRailSpeed`, `StationDwellSeconds`, `YawTurnSpeed`, `PassingVerticalClearance`
    - Water Simulation: `WaterLevel`, `MinClearanceAboveWater`, `EnableWaterChecks`
    - Power Simulation: `PowerEnabled`, `StationChargeRate`, `RequireEitrForAutoTravel`, `SimulatePowerOutage` toggle
  - **Quick Actions (HUD Buttons)**:
    - Rebuild Auto Pylons / Toggle Manual vs Auto Route
    - Dispatch Rail Vehicle / Reverse / Stop
    - Reset `EitrTransferBeamConfig` to `RailPylonPreset` or `Default`

---

## 4. Verification Plan

1. **Automated Offline NUnit Tests (`.\mod.ps1 test`)**:
   - Add/update tests in `tests/ValheimVehicles.Tests/` for:
     - `EitrTransferBeamConfig.CreateRailPylonPreset()` width and `RadialSoftness` values + `GetWidthProfile()`.
     - Pure C# water/seabed pylon placement & shaft extension math (`RailPylonShaftMath` + any new helper).
   - Run `.\mod.ps1 test -CoverageDetails` and verify zero failures and ≥90% (targeting 95%+) coverage on all modified/added `.cs` files.
2. **Unity Editor Verification**:
   - Open `RailNetworkTesting.unity` in Unity Editor, inspect `RailSceneConfigurator` before pressing Play, then enter Play mode to verify:
     - Pylon beams render at full visible width and respond live to Inspector/HUD slider edits.
     - Both manual and automatic pylon routes aim properly over mountains/obstacles and extend shafts down to the seabed over water.
     - Power objects supply stations and toggle active beam states.
