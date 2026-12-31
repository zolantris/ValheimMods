# Safety Harness, Ropes & Rope Ladders

Stay tethered safely aboard airships and high masts with the **Vehicle Harness**, rig custom decorative lines with **Rope Anchors**, and board effortlessly from water or terrain using auto-extending **Rope Ladders**.

**Owning package:** `zolantris-VehicleTools` *(automatically included with `ValheimRAFT`)*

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
      <td><b>Vehicle Harness</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/harness_mechanism.png" width="64" alt="Vehicle Harness"/></td>
      <td>Prefab ID: <code>ValheimVehicles_HarnessMechanism</code> (<code>Propulsion</code> tab, 10 Wood). Fall-damage safety tether with configurable max distance (1-300m standalone or 0-300m beyond hull radius) and hang-glide bounce mode.</td>
    </tr>
    <tr>
      <td><b>Rope Anchor</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/rope_anchor.png" width="64" alt="Rope Anchor"/></td>
      <td>Prefab ID: <code>MBRopeAnchor</code> (<code>Structure</code> tab, 1 Iron, 4 IronNails). Connects taut decorative ropes between anchor points and target prefabs.</td>
    </tr>
    <tr>
      <td><b>Rope Ladder</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/rope_ladder.png" width="64" alt="Rope Ladder"/></td>
      <td>Prefab ID: <code>MBRopeLadder</code> (<code>Structure</code> tab, 10 Wood). Climbable ladder that automatically extends down to terrain or the seabed.</td>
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
      <td><b>1. Configure the Vehicle Harness</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleTools/docs/assets/harness_ropes/harness_01_configurator_ui.png" width="320" alt="Harness Configurator UI"/></td>
      <td>Place a <b>Vehicle Harness</b> on your ship, airship, or cliffside base. Press <b>Shift + E</b> to open the Configurator, set <b>Max Distance</b>, and optionally enable <b>Bounce at max distance (hang-glide mode)</b>.</td>
    </tr>
    <tr>
      <td><b>2. Attach, Hover &amp; Pull Back</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleTools/docs/assets/harness_ropes/harness_02_tethered_hover.png" width="320" alt="Tethered Hover Below Airship"/></td>
      <td>Press <b>E</b> on the harness to attach. Jump over the side safely: hold <b>LeftShift + E</b> to ascend or <b>LeftCtrl + E</b> to descend (releasing holds Hover Mode). Use <b>LeftCtrl + Space</b> from anywhere to reel back in.</td>
    </tr>
    <tr>
      <td><b>3. Rig Decorative Rope Anchors</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleTools/docs/assets/harness_ropes/harness_03_rope_anchors.png" width="320" alt="Decorative Rope Anchors"/></td>
      <td>Place <b>Rope Anchors</b> on masts, yards, and railings to string decorative rigging lines. Re-attach to the same target to disconnect a line. (Note: decorative only — use <code>Vehicle Dock Tie-Off</code> for hauling/docking.)</td>
    </tr>
    <tr>
      <td><b>4. Place Auto-Extending Rope Ladders</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleTools/docs/assets/harness_ropes/harness_04_rope_ladder.png" width="320" alt="Auto-Extending Rope Ladder"/></td>
      <td>Mount a <b>Rope Ladder</b> along your gunwale or dock edge. It automatically extends downward to meet the ocean floor or terrain as depth changes so you can climb directly back aboard.</td>
    </tr>
  </tbody>
</table>

---

## Controls & UI

<table>
  <thead>
    <tr>
      <th>Input</th>
      <th>Action</th>
    </tr>
  </thead>
  <tbody>
    <tr><td><code>E</code> on Harness</td><td>Attach / release safety tether</td></tr>
    <tr><td><code>Shift + E</code> on Harness</td><td>Open Harness Configurator panel</td></tr>
    <tr><td><code>E</code> on Rope or <code>LeftCtrl + Space</code> (<code>Crouch + Jump</code>)</td><td>Pull back to the harness anchor</td></tr>
    <tr><td>Hold <code>LeftShift + E</code></td><td>Ascend along the tether line</td></tr>
    <tr><td>Hold <code>LeftCtrl + E</code></td><td>Descend along the tether line (releasing holds Hover Mode)</td></tr>
    <tr><td>Double-tap <code>LeftShift</code> or <code>LeftCtrl</code></td><td>Release Hover Mode</td></tr>
    <tr><td><code>Shift + E</code> looking at Rope</td><td>Disconnect from tether</td></tr>
  </tbody>
</table>

---

## Key Config Options

- Tune harness hotkeys, climb/return speeds, safe return offsets, and torso overlay alignment via BepInEx Configuration Manager.

---

## Troubleshooting & Multiplayer Notes

- **Looking to hand-haul a ship?** Classic Rope Anchor hauling moved to the **Vehicle Dock Tie-Off** (`ValheimVehicles_DockAttachpoint`, `Shift + E`) in `VehicleCore`.
- **No ladder nearby while swimming?** You can also grab and climb any vehicle hull perimeter directly — see [Vehicle Edge Grab & Convex-Hull Climbing](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleEdgeClimb.md).

---

## Further Reading

- [ValheimRAFT Basics](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_Basics.md)
- [Vehicle Edge Grab & Convex-Hull Climbing](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleEdgeClimb.md)
- [Vehicle Recall Tool & Recall Beacon](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleTools/docs/tutorials/Tutorial_VehicleRecall.md)
