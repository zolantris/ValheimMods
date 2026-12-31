# Vehicle Station: Fabrication & Scrapping

Build complete vehicles in survival mode from saved blueprints using hologram previews and automated Eitr batch assembly — or safely scrap old vessels into filtered storage chests with automatic backups.

**Owning packages:** `zolantris-VehicleTools` & `zolantris-VehicleCore` *(optional: `zolantris-Logistics` for routing inputs/outputs)*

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
      <td><b>Vehicle Station</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/vehicle_station.png" width="64" alt="Vehicle Station"/></td>
      <td>Prefab ID: <code>ValheimVehicles_VehicleStation</code> (<code>Vehicles</code> tab in <code>VehicleCore</code>). Hosts the <b>Builder</b> tab for blueprint fabrication, saving, and scrapping.</td>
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
      <td><b>1. Open Builder &gt; Build Tab</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleTools/docs/assets/fabrication/fab_01_builder_tab_select.png" width="320" alt="Builder Tab Blueprint Select"/></td>
      <td>Interact with a <b>Vehicle Station</b> and switch to <b>Builder &gt; Build</b>. Pick a blueprint from <b>Local</b>, <b>Public</b>, or <b>Migrations</b> to inspect its required materials and Eitr/Coal power indicator.</td>
    </tr>
    <tr>
      <td><b>2. Position Hologram Preview</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleTools/docs/assets/fabrication/fab_02_hologram_preview.png" width="320" alt="Fabrication Hologram Preview"/></td>
      <td>Use the station build-zone controls to preview the translucent vehicle hologram, rotate/offset its placement, and verify clearance before committing resources.</td>
    </tr>
    <tr>
      <td><b>3. Start Batch Fabrication</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleTools/docs/assets/fabrication/fab_03_fabrication_vfx.png" width="320" alt="Active Batch Fabrication VFX"/></td>
      <td>Click <b>Build</b> to begin automated concurrent batch fabrication. Eitr lightning beams assemble pieces in batches until the vehicle is complete and ready to launch.</td>
    </tr>
    <tr>
      <td><b>4. Inspect Info &amp; Save Sub-Tabs</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleTools/docs/assets/fabrication/fab_04_builder_save_subtab.png" width="320" alt="Builder Save Sub-Tab"/></td>
      <td>Use <b>Builder &gt; Info</b> to review every prefab count in a blueprint, and <b>Builder &gt; Save</b> to capture timestamped vehicle snapshots into <code>SavedVehicles</code>.</td>
    </tr>
    <tr>
      <td><b>5. Scrap Unwanted Vehicles</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleTools/docs/assets/fabrication/fab_05_scrap_highlight.png" width="320" alt="Scrap Sub-Tab Highlight"/></td>
      <td>Open <b>Builder &gt; Scrap</b> to select and highlight a target vehicle, validate destination chest slots (with container filtering), and confirm dismantling. A backup snapshot is automatically written to <code>SavedVehicles/Scrap</code>.</td>
    </tr>
  </tbody>
</table>

---

## Controls & UI

- **Builder Sub-Tabs:**
  - **Build:** Select blueprint (`Local` / `Public` / `Migrations`), view live `Current / Required` item counts with icons, edit build zone hologram, and start/cancel fabrication.
  - **Info:** Lists all prefabs and piece counts required by the selected blueprint.
  - **Save:** Saves nearby vehicles to restorable timestamped snapshot files under `SavedVehicles`.
  - **Scrap:** Highlights the target vehicle, checks destination storage capacity, backs up to `SavedVehicles/Scrap`, and refunds recovered materials.

---

## Key Config Options

- Configure fabrication speed, batch settings, power costs, and scrap behavior in `FabricationConfig` via BepInEx Configuration Manager.
- When `zolantris-Logistics` is installed, fabrication pulls inputs and routes scrap outputs through connected logistics containers automatically.

---

## Troubleshooting & Multiplayer Notes

- **Missing resources or power:** Check the red/green indicators beside each item and the Eitr/Coal status row before clicking Build.
- **Accidental scrap recovery:** Every scrapped vehicle writes an automatic timestamped backup under `SavedVehicles/Scrap` that can be reloaded in **Builder > Build**.
- **Edge grab disabled mid-build:** Fabricating vehicles cannot be edge-grabbed until construction completes.

---

## Further Reading

- [Vehicle GUI, Commands & Blueprint Snapshots](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleGuiAndSnapshots.md)
- [Unified Vehicle Docking & Towing](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleDocking.md)
- [Automated Logistics Crates](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleLogistics/docs/tutorials/Tutorial_Logistics.md)
