Ran find rail, land, and power files
Ran find SharedScripts land and power files
Analyzed RailPowerAndFuelModel.cs:L1-188
Analyzed RailConfig.cs:L1-250
Analyzed VehicleLandMovementController.cs:L1-250
Ran search LandVehicle references in ValheimVehicles
Analyzed PowerSystemConfig.cs:L1-260
Ran search LandMovementController usages
Analyzed PowerConsumerData.cs:L1-130
Analyzed VehicleManager.cs:L735-815
Ran search PowerConsumerData usages
Analyzed VehicleLandMovementController.cs:L470-620
Analyzed VehicleMovementController.cs:L550-650
Analyzed PowerNetworkSimulator_V1.cs:L1-160
Ran search LandMovementController in VehicleMovementController
Ran search rail power network integration
Analyzed VehicleMovementController.cs:L900-960
Analyzed VehicleMovementController.cs:L2190-2245
Ran search CanRunConsumerForDeltaTime usages
Ran search power network integration in RailNetworkController
Analyzed RailNetworkController.cs:L1405-1510
Analyzed PowerStorageDataBridge.cs:L1-52
Analyzed PowerSystemSimulator.cs:L1-120

Here is the implementation plan for integrating Eitr power requirements into **LandVehicles**, modeled after the Rail system (`RailPowerAndFuelModel` + onboard `PowerStorage` / `PowerSource` integration).

---

### 1. Pure C# Power & Cost Model (`SharedScripts`)
Create `LandVehiclePowerModel.cs` (and `LandVehiclePowerConfig` struct) in `src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/`, mirroring [RailPowerAndFuelModel.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/RailSystem/RailPowerAndFuelModel.cs):
- **Distance-based travel cost**: `distanceMeters * EitrCostPerMeter` (only charged while actively applying movement input; coasting/idle costs `0`).
- **Low-cost turning in place**: When `IsTurningInPlace` (`|inputMovement| < deadzone` and `|inputTurnForce| >= deadzone`), charge based on yaw angle rotated (`abs(deltaYawDegrees) * TurnInPlaceEitrPerDegree`), keeping a full 360° spin very cheap (~0.5–1 Eitr).
- **Combined Eitr pool**:
  - Every LandVehicle has an **internal Eitr buffer** (persisted on the vehicle's ZDO, e.g., default `100` Eitr capacity).
  - Any onboard `PowerStorage` pieces built on the vehicle (`MBParentId == vehiclePersistentId`) act as **optional extra capacity** (not required to run).
  - Draw order: consume from onboard `PowerStorage` pieces first (preserving internal Eitr as reserve), then fall back to the vehicle's internal Eitr buffer.
- **Generator charging**: `ChargeInternalEitr(...)` tops up the vehicle's internal Eitr buffer from onboard/connected `PowerSource` generators (rate-capped by `InternalChargeRatePerSecond`), so a generator alone is enough to charge and run the vehicle without placing a separate `PowerStorage`.

---

### 2. Power System & ZDO Integration
- **Internal Eitr persistence**: Store the LandVehicle's internal Eitr on its ZDO (reusing `VehicleZdoVars.PowerSystem_Energy` / `PowerSystem_EnergyCapacity` or dedicated keys) via [VehicleManager.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Controllers/VehicleManager.cs).
- **Onboard generator & storage sync**:
  - Register or link the LandVehicle's internal buffer with the vehicle's power network / onboard `PowerSource`s so fueled generators on the vehicle automatically charge the internal Eitr buffer (and any onboard `PowerStorage` pieces).
  - Reuse the `MBParentId` scanning pattern from [RailNetworkController.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Integrations/RailSystem/RailNetworkController.cs#L1406-L1500) to read/consume extra energy from onboard `PowerStorage` pieces.

---

### 3. Movement & Power Gate (`VehicleMovementController` & `VehicleLandMovementController`)
- **Fix the current power gate** in [VehicleMovementController.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Controllers/VehicleMovementController.cs#L581-L585) and [lines 913–922](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.Controllers/VehicleMovementController.cs#L913-L922):
  - Instead of returning early from the entire `FixedUpdate` (which skips wheel init, convex hull checks, and idle braking), move the power check into `UpdateVehicleLandSpeed()` / `UpdateLandVehicleStatsIfNecessary()`.
  - If `!PowerSystemConfig.LandVehicle_DoNotRequirePower.Value` and total available Eitr `<= 0`:
    - Zero out `inputMovement` and `inputTurnForce` so the vehicle cannot accelerate or turn.
    - Allow `VehicleLandMovementController` idle-stop/braking to bring the vehicle to a clean halt.
    - Show low-power feedback on the steering wheel hover (`ModTranslations.Power_NetworkInfo_NetworkLowPower`).
- **Consumption tracking**:
  - On the owner client in `UpdateVehicleLandSpeed()`, measure planar distance moved (`deltaMeters`) and yaw delta (`deltaYawDegrees`) since the previous tick whenever drive or turn input is active.
  - Deduct the computed Eitr cost via `LandVehiclePowerModel` and sync updated energy to ZDO (throttled/delta-synced to avoid network spam).

---

### 4. Configuration ([PowerSystemConfig.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimVehicles/ValheimVehicles.BepInExConfig/PowerSystemConfig.cs))
Keep `LandVehicle_DoNotRequirePower` (default `false`) and add/update:
- `LandVehicle_InternalEitrCapacity` — default `100f` (enough for ~1.5–2 km on internal charge alone)
- `LandVehicle_EitrCostPerMeter` — default `0.05f` (5 Eitr per 100m; half of rail's `0.1f` default so it's not extreme)
- `LandVehicle_TurnInPlaceEitrPerDegree` — default `0.002f` (~0.72 Eitr per full 360° turn in place)
- `LandVehicle_InternalChargeRatePerSecond` — default `25f` (matches rail station charge rate)

---

### 5. Player Feedback (Hover / HUD)
- Display current LandVehicle Eitr status (`Internal + Storage / Total Capacity`) on the steering wheel hover text when `IsLandVehicle` and power is required, so players can see charge level and low-power state at a glance.

---

### 6. Unit & Regression Tests (`tests/ValheimVehicles.Tests/`)
- Add NUnit tests for `LandVehiclePowerModel` covering:
  - Distance-based consumption and turning-in-place consumption (verifying turning in place is much cheaper than driving).
  - Zero consumption when idle/stationary or when `DoNotRequirePower` is enabled.
  - Blocking movement when both internal Eitr and onboard storage are empty.
  - Generator charging internal Eitr up to capacity (without requiring extra `PowerStorage`) and rate-clamping.
  - Draw priority between onboard `PowerStorage` and internal Eitr, plus `NaN`/negative/zero edge cases.
- Verify with `.\mod.ps1 test -CoverageDetails` (targeting 100% coverage on new pure C# code).

---

Would you like to adjust any of the default numbers (e.g., `100` internal capacity, `0.05` Eitr/meter, `0.002` Eitr/degree for turning in place) or should I proceed with implementing this plan?