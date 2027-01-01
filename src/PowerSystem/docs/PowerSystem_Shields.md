# PowerSystem Shields Guide

PowerSystem Shields add Eitr-powered physical energy barriers to bases and vehicles. Shields block incoming movement and attacks, draw Eitr upkeep and recharge bandwidth from connected **Shield Generators**, and dynamically reflect their remaining integrity visually.

## Overview

- **Physical Barriers:** Active shields act as solid colliders that absorb melee and projectile hits.
- **One-Way Exit & Shield Remote:** Players inside a shield can step out through the barrier, but cannot re-enter until the shield is turned off using a **Shield Remote** (or by interacting with the emitter).
- **Transfer-Rate Balance:** Incoming damage depletes shield integrity while connected **Shield Generators** draw Eitr from the network up to their transfer rate to recharge the barrier. Fewer Shield Generators make a shield easier to overwhelm.
- **Overload Cooldown:** If a shield is overwhelmed and reaches 0 integrity, it breaks into an **Overloaded** cooldown (default `300s` / 5 minutes, configurable). Broken shields will not re-deploy or drain Eitr until cooled down.
- **Attack Pass-Through Rule:** Configure shields globally or per emitter to either **Block Both Sides** or **Allow Interior Attacks** outward.
- **Adaptive Visual Feedback:** Shield color shifts continuously from **Blue** (healthy) through **Amber** to **Red** (critical), cracks intensify as integrity drops, impact points distort with a ripple, and pattern tiling adapts cleanly across 4x4 panels, 8x8 panels, large domes, and custom convex hulls.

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
      <td><strong>Shield Generator</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_power_shield_generator.png" width="64" alt="Shield Generator"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Power_Shield_Generator</code>. Supplies Eitr-to-shield transfer capacity, integrity bonus, and Dome max-radius expansion.</td>
    </tr>
    <tr>
      <td><strong>Shield Emitter (Dome)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_power_shield_emitter_dome.png" width="64" alt="Shield Emitter (Dome)"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Power_Shield_Emitter_Dome</code>. Projects a spherical bubble shield with configurable radius.</td>
    </tr>
    <tr>
      <td><strong>Shield Emitter (4x4)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_power_shield_emitter_4x4.png" width="64" alt="Shield Emitter (4x4)"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Power_Shield_Emitter_4x4</code>. Projects a 4x4m planar shield barrier panel.</td>
    </tr>
    <tr>
      <td><strong>Shield Emitter (8x8)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_power_shield_emitter_8x8.png" width="64" alt="Shield Emitter (8x8)"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Power_Shield_Emitter_8x8</code>. Projects an 8x8m planar shield barrier panel.</td>
    </tr>
    <tr>
      <td><strong>Shield Emitter (Custom)</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/mechanism_power_shield_emitter_custom.png" width="64" alt="Shield Emitter (Custom)"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Power_Shield_Emitter_Custom</code>. Wraps a vehicle or surrounding base pieces in a 3D convex hull barrier.</td>
    </tr>
    <tr>
      <td><strong>Shield Remote</strong></td>
      <td><img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/item_power_shield_remote.png" width="64" alt="Shield Remote"/></td>
      <td>Prefab ID: <code>ValheimVehicles_Power_Shield_Remote</code>. Craftable Workbench tool used to remotely toggle shields on your bound channel.</td>
    </tr>
  </tbody>
</table>

## Setup & How to Use

1. Build an **Eitr Power Generator** and **Eitr Power Storage** (linked via **Power Pylons** if needed).
2. Place one or more **Shield Generators** on the same power network and channel.
3. Place a **Shield Emitter** (**Dome**, **4x4**, **8x8**, or **Custom**) within range of the network.
4. Craft a **Shield Remote** at a Workbench before stepping outside your barrier.

## Controls & UI

- **Tap `E` on an Emitter:** Quickly toggle the shield barrier on or off.
- **Hold `E` on an Emitter or Shield Generator:** Open the **Power & Shield Settings** panel to configure Power Channel, Sharing Mode, Shield Enabled state, Attack Rule (`Block Both Sides` / `Allow Interior Attacks`), Dome Radius, Panel Width/Height, or Rebuild Convex Hull.
- **Shield Remote (Equipped) — Left Click:** Toggle all non-overloaded shields on your bound channel within range (`Shield_RemoteMaxRange`).
- **Shield Remote (Equipped) — Right Click:** Bind the remote to the power channel of the piece you are aiming at (or reset to `default` when aiming at empty space).

## Config Options

All shield settings are ServerSync'd under `[PowerSystem]` in BepInEx Configuration Manager:

- `Shield_OverloadCooldownSeconds` (default `300s`) — Cooldown duration after a shield breaks.
- `Shield_GeneratorTransferRatePerSecond` (default `15`) — Eitr/s transfer rate per Shield Generator.
- `Shield_EnergyPerHealthPoint` (default `0.25`) — Eitr cost per point of shield integrity recharged.
- `Shield_BaseHealth` / `Shield_HealthPerGeneratorBonus` — Base integrity and per-generator bonus.
- `Shield_DomeMinRadius`, `Shield_DomeBaseMaxRadius`, `Shield_DomeRadiusBonusPerGenerator`, `Shield_DomeRadiusBonusPerNearbyEmitter`, `Shield_DomeHardMaxRadius` — Dome radius scaling bounds.
- `Shield_DomeUpkeepPerMeter`, `Shield_RectangleUpkeepPerSquareMeter`, `Shield_CustomUpkeepPerSquareMeter` — Continuous Eitr upkeep rates.
- `Shield_DefaultAttackMode` — Default attack rule (`BlockBothSides` or `AllowInteriorAttacks`).
- `Shield_RemoteMaxRange` (default `120m`) — Remote activation radius.
- `Shield_AllowOneWayExit` (default `true`) — Allows exiting from inside while requiring the remote to re-enter.
- `Shield_CustomHullPadding` / `Shield_CustomScanRadius` — Custom convex hull padding and standalone base scan radius.
- `Shield_UseValheimBubbleMaterialFirst` (default `true`) — Uses Valheim's shield bubble material when available and falls back to the custom adaptive `PowerShield` shader.

## Multiplayer & Known Limitations

- All shield state transitions, damage absorption, overload cooldowns, and remote channel toggles are server-authoritative and synchronized via ZDOs and RPCs.
- Custom Convex Hull shields automatically wrap a host vehicle when mounted on a ValheimVehicles ship/vehicle, or scan nearby building colliders when placed on a land base. Use **Rebuild Convex Hull** in the settings panel after major construction changes.
