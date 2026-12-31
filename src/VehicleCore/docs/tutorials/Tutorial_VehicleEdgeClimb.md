# Vehicle Edge Grab & Convex-Hull Climbing

**Vehicle Edge Grab & Perimeter Climbing** lets swimming players grab the outer edge of **any** `ValheimVehicles` vehicle, climb upward or shimmy 360° around the hull perimeter (including corners, bows, and sterns), and automatically mantle onto the deck — with **zero stamina cost**.

**Owning package:** `zolantris-VehicleCore`

---

## Overview

Every vehicle builds convex hull `MeshCollider` clusters around its pieces. Edge climbing projects your character onto that authoritative outer surface instead of individual planks:

- Keeps you on the **true outer perimeter** without snagging in recessed pockets.
- Wraps smoothly around sharp 90° corners, bows, sterns, and multi-cluster hulls.
- Tracks position in **vehicle-local coordinates** so moving, pitching, or turning vehicles carry you with zero jitter.
- Automatically detects the top gunwale/deck crest and mantles you onboard when headroom is clear.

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
      <td><b>1. Swim Up &amp; Grab Edge</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/docs/assets/edge_climb/climb_01_swim_grab_prompt.png" width="320" alt="Swim Grab Vehicle Edge Prompt"/></td>
      <td>While swimming next to any vehicle hull with no higher-priority interactable targeted (ladder, door, wheel, chest), aim at the hull within grab range and press <b>E</b> (<code>[E] Grab Vehicle Edge</code>).</td>
    </tr>
    <tr>
      <td><b>2. Climb &amp; Shimmy 360°</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/docs/assets/edge_climb/climb_02_hull_edge_climbing.png" width="320" alt="Hull Edge Climbing"/></td>
      <td>Hold <b>W / S</b> to climb up or down and <b>A / D</b> to shimmy sideways around the hull perimeter while in <code>[Hull Edge]</code> mode. Hold Run/Sprint to move faster.</td>
    </tr>
    <tr>
      <td><b>3. Piece-Surface Mode (Optional)</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/docs/assets/edge_climb/climb_03_piece_climb_mode.png" width="320" alt="Piece Surface Climb Mode"/></td>
      <td>Hold <b>Shift</b> while climbing to switch into <code>[Piece Climb]</code> mode, climbing directly along individual piece faces and stepping smoothly through open cabin doorways or hatches.</td>
    </tr>
    <tr>
      <td><b>4. Mantle or Hop Onto Deck</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/VehicleCore/docs/assets/edge_climb/climb_04_mantle_onto_deck.png" width="320" alt="Mantle Onto Deck"/></td>
      <td>Keep holding <b>W</b> at the top gunwale to mantle automatically, or press <b>W + Jump</b> to hop forward onto the deck. Press <b>S + Jump</b> to kick outward into the water.</td>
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
    <tr><td><code>E</code> / <code>JoyUse</code> (swimming)</td><td>Grab vehicle outer hull edge (fallback when no other interactable is targeted)</td></tr>
    <tr><td><code>W</code> / <code>S</code></td><td>Climb up / down</td></tr>
    <tr><td><code>A</code> / <code>D</code></td><td>Shimmy left / right around perimeter (combines diagonally with W/S)</td></tr>
    <tr><td>Hold <code>Shift</code></td><td>Switch between <code>[Hull Edge]</code> and <code>[Piece Climb]</code> modes</td></tr>
    <tr><td><code>W + Jump</code></td><td>Hop forward/upward onto deck or through an opening</td></tr>
    <tr><td><code>S + Jump</code></td><td>Kick outward into the water</td></tr>
    <tr><td><code>Crouch</code> / <code>Block</code></td><td>Drop / release from hull</td></tr>
  </tbody>
</table>

### Vehicle Support

- **Water (Ships & Rafts):** Full support on wood/iron hulls, bows, sterns, and multi-cluster catamarans.
- **Land Vehicles:** Works when swimming beside flooded or shoreline land vehicles.
- **Airships:** Grab low-hovering airships from water.
- **Submarines:** Respects underwater access settings when submerged.
- **Rail Vehicles:** Works on rail cars crossing bridges or water-level tracks.

---

## Key Config Options

All settings live under `[Edge Climb]` in `zolantris.VehicleCore.cfg`:

<table>
  <thead>
    <tr>
      <th>Config Key</th>
      <th>Default</th>
      <th>Sync</th>
      <th>Description</th>
    </tr>
  </thead>
  <tbody>
    <tr><td><code>EnableVehicleEdgeClimb</code></td><td><code>true</code></td><td>ServerSync</td><td>Master toggle for edge grab and perimeter climbing.</td></tr>
    <tr><td><code>EdgeGrabDetectDistance</code></td><td><code>2.5</code></td><td>ServerSync</td><td>Max grab raycast distance (meters) while swimming.</td></tr>
    <tr><td><code>ClimbVerticalSpeed</code></td><td><code>2.2</code></td><td>ServerSync</td><td>Base upward/downward climb speed (m/s).</td></tr>
    <tr><td><code>ClimbHorizontalSpeed</code></td><td><code>2.0</code></td><td>ServerSync</td><td>Base sideways shimmy speed (m/s).</td></tr>
    <tr><td><code>ClimbRunSpeedMultiplier</code></td><td><code>1.5</code></td><td>ServerSync</td><td>Sprint speed multiplier while climbing.</td></tr>
    <tr><td><code>CancelClimbOnDamage</code></td><td><code>true</code></td><td>ServerSync</td><td>Cancel climbing if the player takes significant damage.</td></tr>
    <tr><td><code>MaxRelativeGrabSpeed</code></td><td><code>12.0</code></td><td>ServerSync</td><td>Max relative vehicle speed (m/s) allowing a grab (<code>0</code> = unlimited).</td></tr>
    <tr><td><code>EnablePieceSurfaceClimbMode</code></td><td><code>true</code></td><td>ServerSync</td><td>Allow holding <code>Shift</code> for piece-collider climbing.</td></tr>
    <tr><td><code>JumpForwardHorizontalSpeed</code></td><td><code>3.2</code></td><td>ServerSync</td><td>Forward launch speed (m/s) for <code>W + Jump</code>.</td></tr>
    <tr><td><code>JumpForwardVerticalSpeed</code></td><td><code>5.5</code></td><td>ServerSync</td><td>Upward launch speed (m/s) for <code>W + Jump</code>.</td></tr>
    <tr><td><code>UseCameraAlignedTraversal</code></td><td><code>true</code></td><td>Client</td><td>Align left/right shimmy direction with camera facing.</td></tr>
    <tr><td><code>ShowEdgeClimbHints</code></td><td><code>true</code></td><td>Client</td><td>Display climbing key hints on HUD while climbing.</td></tr>
  </tbody>
</table>

---

## Troubleshooting & Multiplayer Notes

- **Zero-Jitter Kinematic Sync:** Local and remote climbers sync cleanly in `VehiclePiecesController` space via `ZSyncTransform_VehiclePatches`, procedural 4-limb IK, and `RPC_EdgeClimb_SyncState`.
- **Blocked Overhangs:** If a cabin roof or overhang blocks headroom at the top edge, you stay clamped so you can shimmy sideways to open deck.
- **Fabricating Vehicles:** Vehicles currently mid-fabrication cannot be grabbed. If hull pieces are rebuilt mid-climb, you recover onto the updated hull or detach safely.

---

## Further Reading

- [ValheimRAFT Basics](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_Basics.md)
- [Safety Harness, Ropes & Rope Ladders](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleTools/docs/tutorials/Tutorial_HarnessAndRopes.md)
- [Unified Vehicle Docking & Towing](https://github.com/zolantris/ValheimMods/blob/main/src/VehicleCore/docs/tutorials/Tutorial_VehicleDocking.md)
