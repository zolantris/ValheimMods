# Vehicle Recall Tool & Recall Beacon

Bind, charge, track on a dedicated map, and teleport your vehicles to your location or landing pad using the 6-tier **Vehicle Recall Tool** and buildable **Vehicle Recall Beacon**.

**Owning packages:** `zolantris-VehicleTools` & `zolantris-VehicleCore` *(optional: `zolantris-PowerSystem` for automatic beacon charging)*

---

## Prefabs & Items

<table>
  <thead>
    <tr>
      <th>Name</th>
      <th>Icon</th>
      <th>Description</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><b>Vehicle Recall Tool</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/vehicle_recall_beacon_handheld.png" width="64" alt="Vehicle Recall Tool"/></td>
      <td>Prefab ID: <code>ValheimVehicles_VehicleRecallTool</code>. Craftable 6-level Eitr-charged handheld tool (Levels 1-3 Bronze + Surtling Core; Levels 4-6 Ashlands Flametal + Eitr).</td>
    </tr>
    <tr>
      <td><b>Vehicle Recall Beacon</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/vehicle_recall_beacon.png" width="64" alt="Vehicle Recall Beacon"/></td>
      <td>Prefab ID: <code>ValheimVehicles_VehicleRecallBeacon</code> (<code>Structure</code> tab). Serves as binding anchor, Priority 1 landing pad, internal Eitr tank, and tool charger.</td>
    </tr>
  </tbody>
</table>

---

## Step-by-Step Guide

<table>
  <thead>
    <tr>
      <th>Step</th>
      <th>Screenshot</th>
      <th>Instructions</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><b>1. Craft &amp; Upgrade Recall Tool</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleTools/docs/assets/recall/recall_01_craft_tool.png" width="320" alt="Craft Vehicle Recall Tool"/></td>
      <td>Craft the <b>Vehicle Recall Tool</b> and upgrade up to Quality 6 to increase stored Eitr capacity, reduce recall energy cost, extend max recall range, and unlock ore-bypass tiers.</td>
    </tr>
    <tr>
      <td><b>2. Place a Recall Beacon</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleTools/docs/assets/recall/recall_02_place_beacon.png" width="320" alt="Place Recall Beacon"/></td>
      <td>Place a <b>Vehicle Recall Beacon</b> on your vehicle deck (binding anchor) and optionally at bases as a Priority 1 landing pad. Hover to inspect stored Eitr and binding status.</td>
    </tr>
    <tr>
      <td><b>3. Bind &amp; Charge Tool</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleTools/docs/assets/recall/recall_03_bind_and_charge.png" width="320" alt="Bind and Charge Recall Tool"/></td>
      <td>Fuel the Beacon with Refined Eitr or Surtling Cores (or link it to a <code>PowerSystem</code> grid), then interact with the Beacon to bind the vehicle and charge your handheld Recall Tool.</td>
    </tr>
    <tr>
      <td><b>4. Open Recall Map UI</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleTools/docs/assets/recall/recall_04_recall_map_ui.png" width="320" alt="Vehicle Recall Map UI"/></td>
      <td>Open the dedicated <b>Vehicle Recall UI</b> to browse all bound/discovered vehicles on the independent world map viewport (does not open the vanilla world map). Search, sort (default: Distance ASC), rename, and select a vehicle.</td>
    </tr>
    <tr>
      <td><b>5. Channel &amp; Recall Vehicle</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleTools/docs/assets/recall/recall_05_channel_swirl_vfx.png" width="320" alt="Recall Channeling Swirl VFX"/></td>
      <td>Channel the handheld Recall Tool while remaining safe from damage and drift limits. Swirling Eitr VFX animate the teleport until your vehicle arrives at your target landing spot or Beacon.</td>
    </tr>
  </tbody>
</table>

---

## Controls & UI

- **Upgrade Scaling (per Quality Level):**
  - Increases max Eitr charge (`BaseMaxChargeCapacity = 100`, `+50` per level).
  - Applies energy cost discount and extends max recall distance.
  - Higher tiers unlock configurable portal-restriction bypass (`AllowUpgradeToBypassPortalRestrictions`).
- **Recall Map UI (`VehicleRecallUIPanel`):**
  - Left sidebar: Searchable, sortable vehicle list (default closest first, `Distance ASC`).
  - Right viewport: Independent world terrain map showing bound vehicles and standalone beacons.
  - Selected bar: Rename vehicle, inspect status/cost/distance, and trigger recall.

---

## Key Config Options

All settings live under `[Vehicle Recall]` in `RecallConfig`:

- `EnableVehicleRecallTool` (`true`): Master toggle for Recall Tool and Recall Beacon.
- `MaxToolQuality` (`6`): Maximum upgrade tier (`1`–`10`).
- `BaseMaxChargeCapacity` (`100`) & `UpgradeChargeCapacityBonusPerLevel` (`50`).
- `BaseEnergyCostPerRecall` (`25`) & `DistanceEnergyCostPer1000m`.
- `RecallChannelDurationSeconds`, `RecallCooldownSeconds`, & `CancelChannelOnDamage`.
- `RequireBeaconOnVehicleToBind` & `RequireBeaconOnVehicleToRecall`.
- `RespectVanillaPortalRestrictions`, `AllowUpgradeToBypassPortalRestrictions`, & `OreBypassRequiredQuality`.
- `TeleportAnimationSet`, `TeleportVfxColor`, `TeleportVfxWidthScale`, & `TeleportVfxOpacity`.

---

## Troubleshooting & Multiplayer Notes

- **Channel cancelled:** Taking damage (when `CancelChannelOnDamage = true`) or drifting beyond land/water drift thresholds aborts the recall cleanly without losing your vehicle.
- **Standalone charging without `PowerSystem`:** Fuel beacons directly with Refined Eitr or Surtling Cores, or toggle `AllowFreeChargeWhenPowerSystemMissing` in config.
- **Item recipes & enable toggles:** Customizable and ServerSync'd via `PrefabRecipeConfig`.

---

## Further Reading

- [Unified Vehicle Docking & Towing](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleDocking.md)
- [Eitr Power System](https://github.com/zolantris/ValheimMods/blob/main/src/PowerSystem/docs/tutorials/Tutorial_PowerSystem.md)
- [Safety Harness, Ropes & Rope Ladders](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleTools/docs/tutorials/Tutorial_HarnessAndRopes.md)
