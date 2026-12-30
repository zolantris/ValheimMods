# Vehicle Edge Grab & Convex-Hull Climbing

## Overview

**Vehicle Edge Grab & Perimeter Climbing** lets swimming players grab the outer edge of **any** `ValheimVehicles` vehicle, climb upward or shimmy 360 degrees around the entire hull perimeter (including corners, bows, and sterns), and automatically mantle onto the deck upon reaching the top edge — with **zero stamina cost**.

This feature lives inside `VehicleCore`, so it works out of the box across every vehicle type with zero add-on dependencies.

## How Edge Grab Works (Convex Hull True Edge)

Every vehicle builds one or more convex hull `MeshCollider` clusters around its pieces. Instead of climbing individual planks or decorative trim that can snag or trap players in recessed pockets, edge climbing projects your character onto the vehicle's authoritative convex hull surface:

- Always keeps your character on the **true outer perimeter** of the vessel.
- Wraps smoothly around sharp 90-degree corners, bows, sterns, and multi-cluster hulls.
- Tracks position in **vehicle-local coordinates** via `Player.AttachStart` so moving, pitching, or turning vehicles carry you with zero jitter.
- Automatically detects the top gunwale/deck crest, verifies walkable deck landing and headroom clearance, and mantles you onboard (`VehicleOnboardController.AddPlayerToLocalShip`). If a cabin roof or overhang blocks headroom, you stay clamped at the edge so you can shimmy sideways to an open section of deck.

## Controls & HUD Prompts

- **Swimming-Only Fallback Prompt (`E` / `Use`)**: The grab prompt (`[E] Grab Vehicle Edge`, respecting keyboard rebinds and gamepad `JoyUse`) appears **only while swimming** when aiming at a vehicle within grab range and when **no other interactive object** (such as a Rope Ladder, Steering Wheel, Door, Hatch, Lever, or Chest) is targeted. Higher-priority interactables always win.
- **Climb Up / Down**: Hold **Forward (`W`)** or **Back (`S`)**.
- **Shimmy Around Perimeter**: Hold **Left (`A`)** or **Right (`D`)** (combines diagonally with `W`/`S` for full 360-degree traversal).
- **Piece-Surface Mode (`Shift`)**: Hold **Shift** while climbing to switch from pure outer convex-hull climbing (`[Hull Edge]`) to piece-collider climbing (`[Piece Climb]`). In piece mode, you climb directly along individual vehicle piece faces, wrap smoothly between piece faces, and automatically step/vault forward when climbing into an open doorway or entrance with an interior floor.
- **Vault Onto Deck**: Keep climbing **Up (`W`)** or press **Jump** at the top edge.
- **Jump Forward / Hop Onto Deck (`W + Jump`)**: Press **Jump** while holding **Forward (`W`)** (or while looking inward toward the vehicle) to hop forward and upward onto a deck or through an opening instead of falling back into the sea.
- **Jump Off Into Water (`S + Jump`)**: Press **Jump** while holding **Back (`S`)** (or looking away from the hull) to kick outward cleanly into the water.
- **Drop / Release**: Press **Crouch**, **Block**, or climb down past the bottom edge / water submersion threshold.
- **Zero Stamina Cost**: Grabbing, hanging, climbing, and mantling onto the deck consume no stamina.

## Vehicle Support

Edge grab works universally across all `ValheimVehicles` vehicle types:

<table>
  <thead>
    <tr>
      <th>Vehicle Type</th>
      <th>Support</th>
      <th>Notes</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>Water (Ships &amp; Rafts)</strong></td>
      <td>Full</td>
      <td>Climb any wood/iron hull, bow, stern, or catamaran multi-cluster convex hull from water.</td>
    </tr>
    <tr>
      <td><strong>Land Vehicles</strong></td>
      <td>Full</td>
      <td>Includes land tread convex hulls when swimming beside a flooded or shoreline land vehicle.</td>
    </tr>
    <tr>
      <td><strong>Airships</strong></td>
      <td>Full</td>
      <td>Grab low-hovering airships from water and climb up to the deck.</td>
    </tr>
    <tr>
      <td><strong>Submarines</strong></td>
      <td>Full</td>
      <td>Respects underwater access mode so players can climb submerged hulls when enabled.</td>
    </tr>
    <tr>
      <td><strong>Rail Vehicles</strong></td>
      <td>Full</td>
      <td>Works on rail vehicles crossing bridges or water-level tracks.</td>
    </tr>
  </tbody>
</table>

## Config Options

All settings live under the `[Edge Climb]` section of `zolantris.VehicleCore.cfg` (editable in-game with BepInEx Configuration Manager):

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
    <tr>
      <td><code>EnableVehicleEdgeClimb</code></td>
      <td><code>true</code></td>
      <td>ServerSync</td>
      <td>Master toggle for vehicle convex-hull edge grab and perimeter climbing.</td>
    </tr>
    <tr>
      <td><code>EdgeGrabDetectDistance</code></td>
      <td><code>2.5</code></td>
      <td>ServerSync</td>
      <td>Maximum raycast and grab distance (meters) from a vehicle edge while swimming.</td>
    </tr>
    <tr>
      <td><code>ClimbVerticalSpeed</code></td>
      <td><code>2.2</code></td>
      <td>ServerSync</td>
      <td>Base upward and downward climb speed (m/s).</td>
    </tr>
    <tr>
      <td><code>ClimbHorizontalSpeed</code></td>
      <td><code>2.0</code></td>
      <td>ServerSync</td>
      <td>Base sideways shimmy speed (m/s) around the vehicle perimeter.</td>
    </tr>
    <tr>
      <td><code>ClimbRunSpeedMultiplier</code></td>
      <td><code>1.5</code></td>
      <td>ServerSync</td>
      <td>Speed multiplier when holding Run/Sprint while climbing.</td>
    </tr>
    <tr>
      <td><code>CancelClimbOnDamage</code></td>
      <td><code>true</code></td>
      <td>ServerSync</td>
      <td>Cancel edge climb if the player takes significant incoming damage.</td>
    </tr>
    <tr>
      <td><code>MaxRelativeGrabSpeed</code></td>
      <td><code>12.0</code></td>
      <td>ServerSync</td>
      <td>Max relative vehicle speed (m/s) allowing an edge grab (<code>0</code> = unlimited).</td>
    </tr>
    <tr>
      <td><code>UseCameraAlignedTraversal</code></td>
      <td><code>true</code></td>
      <td>Client</td>
      <td>Align horizontal left/right climb direction with camera facing.</td>
    </tr>
    <tr>
      <td><code>ShowEdgeClimbHints</code></td>
      <td><code>true</code></td>
      <td>Client</td>
      <td>Show climbing control hints on the HUD while actively climbing.</td>
    </tr>
    <tr>
      <td><code>EnablePieceSurfaceClimbMode</code></td>
      <td><code>true</code></td>
      <td>ServerSync</td>
      <td>Holding Shift switches from convex-hull edge climbing to piece-collider surface climbing with open-entrance vaulting.</td>
    </tr>
    <tr>
      <td><code>JumpForwardHorizontalSpeed</code></td>
      <td><code>3.2</code></td>
      <td>ServerSync</td>
      <td>Forward/inward horizontal launch speed (m/s) when exiting with Forward+Jump.</td>
    </tr>
    <tr>
      <td><code>JumpForwardVerticalSpeed</code></td>
      <td><code>5.5</code></td>
      <td>ServerSync</td>
      <td>Upward launch speed (m/s) when exiting with Forward+Jump.</td>
    </tr>
  </tbody>
</table>

## Multiplayer & Known Limitations

- **Zero-Jitter Kinematic Sync**: While climbing or vaulting, the local player's `Rigidbody` switches cleanly into kinematic mode (`body.Move` in `FixedUpdate` + render-frame `LateUpdate` pinning to the interpolated vehicle transform, restoring original `Rigidbody` flags before applying exit jump velocity), eliminating 50Hz-vs-FPS hull jitter.
- **Full Multiplayer Sync (`ZSyncTransform` + RPC)**: Edge-climbing owners publish vehicle-relative poses in `VehiclePiecesController` space via `ZSyncTransform_VehiclePatches` (so remote observers automatically apply smooth vehicle-local interpolation and kinematic `body.Move` with zero jitter), combined with `ZSyncAnimation` blending, procedural 4-limb climbing IK (`IAnimatorHandler`), and throttled `RPC_EdgeClimb_SyncState` updates.
- **Dedicated Servers**: All local HUD, input, and IK hooks automatically no-op on dedicated servers while server-synced config values apply to all connected clients.
- **Hull Rebuilds & Fabricating Vehicles**: Vehicles currently fabricating cannot be grabbed. If pieces are added or removed mid-climb and the convex hull regenerates, the climber recovers smoothly onto the updated hull or detaches safely if the hull moves out of range.
