# Automated Logistics Crates

Automate item collection, sorting, and long-distance cargo hauling between bases, ships, land vehicles, and trains using Eitr-animated **Supply**, **Demand**, **Buffer**, and **Collector** crates.

**Owning packages:** `zolantris-Logistics` & `zolantris-VehicleCore` *(optional: `zolantris-PowerSystem` for Eitr power requirements, `zolantris-VehicleRails` for automated train loading/unloading)*

---

## Logistics Flow

```mermaid
flowchart LR
  COL["Collector / Supply Crate"]
  BUF["Buffer Crate (Vehicle / Rail)"]
  DEM["Demand Crate"]

  COL -->|export| BUF
  BUF -->|unload| DEM
  COL -. direct .-> DEM
```

---

## Prefabs & Items

All logistics crates are found in the Vehicle Hammer **Storage** tab.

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
      <td><b>Logistics Supply Crate</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/storage-supply.png" width="64" alt="Logistics Supply Crate"/></td>
      <td>Prefab ID: <code>ValheimVehicles_LogisticsCrate_Supply</code>. Exports configured items (respecting <code>MinReserve</code> and export cap) to nearby Demand and docked Buffer crates.</td>
    </tr>
    <tr>
      <td><b>Logistics Demand Crate</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/storage-demand.png" width="64" alt="Logistics Demand Crate"/></td>
      <td>Prefab ID: <code>ValheimVehicles_LogisticsCrate_Demand</code>. Requests configured target quantities from nearby Supply, Collector, and docked Buffer crates.</td>
    </tr>
    <tr>
      <td><b>Logistics Buffer Crate</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/storage-buffer.png" width="64" alt="Logistics Buffer Crate"/></td>
      <td>Prefab ID: <code>ValheimVehicles_LogisticsCrate_Buffer</code>. Transit storage for vehicles and Rail Platforms; loads from Supply/Collector at origins and unloads to Demand at destinations.</td>
    </tr>
    <tr>
      <td><b>Logistics Collector Crate</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/storage-collector.png" width="64" alt="Logistics Collector Crate"/></td>
      <td>Prefab ID: <code>ValheimVehicles_LogisticsCrate_Collector</code>. Vacuums nearby dropped ground items with Eitr beams using Pull Filters, and exports like a Supply crate by default.</td>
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
      <td><b>1. Know the 4 Crate Types</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleLogistics/docs/assets/logistics/logistics_01_four_crates.png" width="320" alt="Four Logistics Crates Side by Side"/></td>
      <td>Place <b>Supply</b>, <b>Demand</b>, <b>Buffer</b>, and <b>Collector</b> crates from the <b>Storage</b> tab. Each crate has a distinct appearance for quick identification in workshops and harbors.</td>
    </tr>
    <tr>
      <td><b>2. Configure Rules (Shift + E)</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleLogistics/docs/assets/logistics/logistics_02_rules_ui.png" width="320" alt="Logistics UI Rules Tab"/></td>
      <td>Press <b>Shift + E</b> on any crate to open <b>LogisticsUIPanel &gt; Rules</b>. Use the searchable item picker to add rules with target quantities, <code>MinReserve</code>, or export caps.</td>
    </tr>
    <tr>
      <td><b>3. Collector Vacuum &amp; Dual Filters</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleLogistics/docs/assets/logistics/logistics_03_collector_vacuum.png" width="320" alt="Collector Crate Vacuuming Ground Items"/></td>
      <td>On a <b>Collector Crate</b>, use <b>Pull Filters</b> (<code>Allow All</code>, <code>Allow List</code>, or <code>Exclude List</code>) to control which ground drops are vacuumed via <code>EitrTransferBeam</code>, and <b>Supply Filters</b> to control exports.</td>
    </tr>
    <tr>
      <td><b>4. Presets &amp; Crate Settings</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleLogistics/docs/assets/logistics/logistics_04_presets_settings_ui.png" width="320" alt="Logistics UI Presets and Settings"/></td>
      <td>Save/apply reusable Local or Server-Synced JSON templates in <b>Presets</b>. Use <b>Settings</b> to customize Channel ID, transfer radius, docked-only mode, dwell, and stack rate.</td>
    </tr>
    <tr>
      <td><b>5. Base to Vehicle / Rail Transfers</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleLogistics/docs/assets/logistics/logistics_05_docked_transfer_beams.png" width="320" alt="Docked Vehicle Eitr Transfer Beams"/></td>
      <td>Place <b>Buffer Crates</b> on ships, land vehicles, or Rail Platforms. When docked at a Vehicle Station, matching-channel Supply/Collector crates load the Buffer crate and Demand crates unload it automatically.</td>
    </tr>
  </tbody>
</table>

---

## Controls & UI

- **Open Inventory:** Press `E` on any crate.
- **Open Logistics UI:** Press `Shift + E` on any crate (`Rules`, `Presets`, `Settings` tabs; `Pull Filters` and `Supply Filters` sub-tabs on Collectors).
- **Close Panel:** Press `Esc` or `JoyButtonB`.

---

## Key Config Options

- Tune transfer ranges, container sizes, vacuum radius, beam visuals, and `RequireBothCratesPowered` in `LogisticsConfig` via BepInEx Configuration Manager.

---

## Troubleshooting & Multiplayer Notes

- **Crates not transferring:** Confirm both crates share the same **Channel ID**, sit within transfer radius (or docked at a Vehicle Station when docked-only is active), and have power if `PowerSystem` is installed and `RequireBothCratesPowered` is enabled.
- **No `PowerSystem` installed:** Crates operate in free-energy fallback mode.

---

## Further Reading

- [Automated Rail Networks](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleRails/docs/tutorials/Tutorial_RailNetworks.md)
- [Unified Vehicle Docking & Towing](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleDocking.md)
- [Vehicle Station: Fabrication & Scrapping](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleTools/docs/tutorials/Tutorial_FabricationAndScrapping.md)
- [Eitr Power System](https://github.com/zolantris/ValheimMods/blob/main/src/PowerSystem/docs/tutorials/Tutorial_PowerSystem.md)
