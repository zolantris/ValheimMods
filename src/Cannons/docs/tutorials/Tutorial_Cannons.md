# Cannons & Naval Combat

A complete guide to crafting, mounting, grouping, aiming, and firing all cannon types in **ValheimVehicles v7** — including broadside ship cannons, off-vehicle base defenses with the **Cannon Control Center**, the two-handed **Handheld Cannon**, and explosive **Powder Barrels**.

**Owning packages:** `zolantris-Cannons` & `zolantris-VehicleCore`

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
      <td><b>Cannon (Fixed)</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/cannon_fixed.png" width="64" alt="Fixed Cannon"/></td>
      <td><code>Tools</code> tab. Mounts on ships, land vehicles, or bases. Fired from the Steering Wheel (on-vehicle) or a nearby Cannon Control Center (off-vehicle).</td>
    </tr>
    <tr>
      <td><b>Cannon Control Center</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/cannon_control_center.png" width="64" alt="Cannon Control Center"/></td>
      <td><code>Tools</code> tab. Telescope fire-control station managing off-vehicle fixed cannons within its <code>DiscoveryRadius</code> (default <code>15</code> units).</td>
    </tr>
    <tr>
      <td><b>Powder Barrel</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/powder_barrel.png" width="64" alt="Powder Barrel"/></td>
      <td><code>Tools</code> tab. Explosive barrel (250 HP base) required near cannons and detonates immediately when damaged for traps or naval warfare.</td>
    </tr>
    <tr>
      <td><b>Cannon (Handheld)</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/cannon_handheld.png" width="64" alt="Handheld Cannon"/></td>
      <td>Crafted at a Forge. Two-handed portable cannon with crossbow-style reload and full multiplayer sync.</td>
    </tr>
    <tr>
      <td><b>Cannonball (Solid)</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/cannon_ball_bronze.png" width="64" alt="Solid Cannonball"/></td>
      <td>Crafted at a Forge (batch of 10). Piercing bronze shot compatible with fixed and handheld cannons.</td>
    </tr>
    <tr>
      <td><b>Cannonball (Explosive)</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/cannon_ball_blackmetal.png" width="64" alt="Explosive Cannonball"/></td>
      <td>Crafted at a Forge. Blackmetal shot delivering an AoE blast on impact. Compatible with fixed and handheld cannons.</td>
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
      <td><b>1. Craft Handheld Cannon &amp; Ammo</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/Cannons/docs/assets/cannons/cannons_01_forge_recipes.png" width="320" alt="Forge Cannon and Ammo Recipes"/></td>
      <td>At a Forge, craft <b>Solid Bronze Cannonballs</b>, <b>Explosive Blackmetal Cannonballs</b>, and optionally the two-handed <b>Handheld Cannon</b>.</td>
    </tr>
    <tr>
      <td><b>2. Mount Broadside Cannons</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/Cannons/docs/assets/cannons/cannons_02_ship_broadside.png" width="320" alt="Ship Broadside Cannons"/></td>
      <td>Mount <b>Fixed Cannons</b> perpendicular along your ship hull for broadsides. Place a nearby <b>Powder Barrel</b> and a chest stocked with cannonballs within discovery range.</td>
    </tr>
    <tr>
      <td><b>3. Cycle Groups &amp; Fire Salvos</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/Cannons/docs/assets/cannons/cannons_03_steering_salvo.png" width="320" alt="Steering Wheel Cannon Salvo"/></td>
      <td>Take the helm (<b>E</b> on Steering Wheel). Hold <b>Block + A / D</b> to cycle between Forward, Left, Right, and Back groups, <b>Block + W / S</b> to tilt barrels, and tap <b>Block</b> to fire a sequential salvo.</td>
    </tr>
    <tr>
      <td><b>4. Base Defense Control Center</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/Cannons/docs/assets/cannons/cannons_04_control_center.png" width="320" alt="Cannon Control Center"/></td>
      <td>For forts and harbors, place a <b>Cannon Control Center</b> within <code>DiscoveryRadius</code> (default 15 units) of fixed cannons. Face the telescope forward to define group directions, then press <b>E</b> to fire with the same hotkeys.</td>
    </tr>
    <tr>
      <td><b>5. Handheld Cannon &amp; Powder Barrels</b></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/Cannons/docs/assets/cannons/cannons_05_handheld_and_barrel.png" width="320" alt="Handheld Cannon and Powder Barrel"/></td>
      <td>Equip the <b>Handheld Cannon</b> for mobile raids and boss fights (automatic 6s reload default). Set <b>Powder Barrels</b> as explosive traps — any incoming damage detonates them immediately.</td>
    </tr>
  </tbody>
</table>

---

## Controls & UI

### Cannon Groups (Relative to Steering Wheel or Control Center)

- **Group 1 — Forward:** Cannons facing within ±45° of forward.
- **Group 2 — Left (Port):** Cannons facing left.
- **Group 3 — Right (Starboard):** Cannons facing right.
- **Group 4 — Backward (Aft):** Cannons facing within ±45° of backward.

### Fixed Cannon Hotkeys (Steering Wheel & Control Center)

<table>
  <thead>
    <tr>
      <th>Input</th>
      <th>Action</th>
    </tr>
  </thead>
  <tbody>
    <tr><td><b>Hold Block</b></td><td>Activate cannon controls mode</td></tr>
    <tr><td><b>Hold Block + W / S</b></td><td>Tilt active group barrels <b>down / up</b></td></tr>
    <tr><td><b>Hold Block + A / D</b></td><td>Cycle active group <b>backward / forward</b></td></tr>
    <tr><td><b>Tap Block</b></td><td><b>Fire</b> active group sequentially</td></tr>
  </tbody>
</table>

- **Handheld Cannon:** Primary Attack fires; reloads automatically (default `6 s`).
- **Video Demo:** [Watch Video: Cannon Groups Demo (YouTube)](https://youtu.be/jhxpUrqVfVg)

---

## Key Config Options

<table>
  <thead>
    <tr>
      <th>Setting</th>
      <th>Default</th>
      <th>Description</th>
    </tr>
  </thead>
  <tbody>
    <tr><td><code>Cannon_FireVelocity</code></td><td><code>90</code></td><td>Muzzle velocity of fired cannonballs.</td></tr>
    <tr><td><code>Cannon_FiringDelayPerCannon</code></td><td><code>0.1 s</code></td><td>Sequential delay between cannons in a salvo.</td></tr>
    <tr><td><code>Cannon_ReloadTime</code></td><td><code>6 s</code></td><td>Reload duration for cannons (<code>0.1–60 s</code>).</td></tr>
    <tr><td><code>CannonAimMaxYRotation</code></td><td><code>15°</code></td><td>Horizontal barrel sweep limit.</td></tr>
    <tr><td><code>CannonBarrelAimMin/MaxTiltRotation</code></td><td><code>-180° / 180°</code></td><td>Downward depression and upward elevation limits.</td></tr>
    <tr><td><code>CannonPlayerProtectionRange</code></td><td><code>15 units</code></td><td>Blocks firing if a friendly player is within muzzle radius.</td></tr>
    <tr><td><code>CannonTiltAdjustSpeed</code></td><td><code>0.5</code></td><td>Manual tilt speed for Block + W/S.</td></tr>
    <tr><td><code>DiscoveryRadius</code></td><td><code>15 units</code></td><td>Control Center range for discovering off-vehicle cannons.</td></tr>
    <tr><td><code>Cannon_HasFireAudio</code> / volumes</td><td><code>true</code> / <code>1</code></td><td>Toggle and tune fire/reload audio volumes.</td></tr>
  </tbody>
</table>

---

## Troubleshooting & Multiplayer Notes

- **Cannons won't fire:** Ensure a **Powder Barrel**, a **chest containing cannonballs**, and a **Steering Wheel** or **Cannon Control Center** are all nearby — and verify no friendly player is standing inside `CannonPlayerProtectionRange`.
- **Two Control Centers blocked:** Only one Cannon Control Center can be active within its `DiscoveryRadius`.
- **All shots sync cleanly in multiplayer** across both fixed and handheld cannons.

---

## Further Reading

- [ValheimRAFT Basics](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_Basics.md)
- [Advanced Building: V4 Hulls, Airships, Rams & Boundary Chunks](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/tutorials/Tutorial_AdvancedBuilding.md)
- [Swivel Mechanisms & Mechanism Toggle Switches](https://github.com/zolantris/ValheimMods/blob/main/src/SwivelMechanisms/docs/tutorials/Tutorial_Swivels.md)
