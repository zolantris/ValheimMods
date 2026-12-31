# ValheimVehicles v7 — Tutorials & Screenshot Plan

This plan tracks all **15 player-facing tutorials** across the **ValheimVehicles v7 modular suite** and the exact screenshots required per step. It is strictly scoped to the v7 vehicle suite (standalone non-vehicle mods such as `Eldritch`, `YggdrasilTerrain`, and `ValheimScalability` are out of scope).

---

## 1. Directory Layout & Conventions

Each tutorial and its screenshots live inside the owning module so Thunderstore/Nexus packages stay modular and self-contained:

- **Tutorials:** `src/<ModName>/docs/tutorials/Tutorial_<Feature>.md`
- **Screenshots:** `src/<ModName>/docs/assets/<feature>/<feature>_<nn>_<slug>.png`
- **Icons:** Reused directly from `src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/` and `Icons/`
- **Links:** Always use full GitHub `main` URLs:
  - Tutorial links: `https://github.com/zolantris/ValheimMods/blob/main/src/<ModName>/docs/tutorials/<file>.md`
  - Image URLs: `https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/<ModName>/docs/assets/<feature>/<filename>`

All tutorial markdown files follow `MarkdownDocumentParser` rules (H1 title first, simple HTML tables without nested `<div>`/`<details>`/`<pre>`/`<a>` inside `<td>`, full GitHub `main` URLs, and images `<= 500 KB`) so they work cleanly on GitHub, Thunderstore, Nexus, and the in-game **Mod Info > Docs** viewer.

---

## 2. Screenshot Technical Standards

| Rule | Requirement |
| --- | --- |
| **Hard File Size Limit** | **`<= 500 KB` (`512,000` bytes)** — `MarkdownDocumentParser.MaxEmbeddedImageBytes` rejects larger images in-game |
| **Target File Size** | `120–350 KB` per screenshot |
| **Resolution** | Capture at `1920x1080`, then downscale scene shots to `1280x720` (crop UI-only panels to `800–1000px` wide) |
| **Compression** | Compress `.png` with `oxipng` / `pngquant` (or convert to `.jpg` at ~82% quality if a scene won't fit under 500 KB, updating the extension if changed) |
| **Lighting & Weather** | Clear daytime weather (`env Clear`, `tod 0.5`) so hulls, beams, and UI text stay crisp |
| **HUD Prompts** | Keep the hover tooltip / HUD prompt visible whenever a step teaches a keybind (`E`, `Shift+E`, `Alt+E`, `Space`) |

---

## 3. Master Screenshot Checklist (76 New + 6 Reused)

Priority tags: **`[Core]`** = 47 launch-critical shots · **`[Bonus]`** = 29 polish shots.

### Tutorial 1 — Water Vehicles & Basics (`ValheimRAFT`)
- **Guide:** `src/ValheimRAFT/docs/tutorials/Tutorial_Basics.md`
- **Assets folder:** `src/ValheimRAFT/docs/assets/basics/`
- **Reused existing shots (keep as-is in `src/ValheimRAFT/docs/assets/`):**
  - `engine_speed_config_default.png`
  - `engine_speed_config_overrides.png`
  - `vehicle_map_pins_all.png`
  - `haul1_start.png` *(needs recompression/replacement — currently 948 KB, exceeds 500 KB in-game limit)*
  - `haul2_pull_vehicle.png` *(needs recompression/replacement — currently 1.65 MB, exceeds 500 KB in-game limit)*
  - `haul3_stop.png` *(needs recompression/replacement — currently 1.18 MB, exceeds 500 KB in-game limit)*
- **New screenshots:**
  - [ ] `[Core]` `basics_01_vehicle_hammer_menu.png` — Vehicle Hammer equipped with custom build menu open showing modular tabs (`Vehicles`, `Hull`, `Propulsion`, `Structure`, `Tools`, etc.).
  - [ ] `[Core]` `basics_02_place_water_base.png` — Placement ghost of `Water Vehicle` (`ValheimVehicles_WaterVehicleShip`) on open water.
  - [ ] `[Core]` `basics_03_first_raft_built.png` — Starter ship with V4 floor/hull, Steering Wheel facing forward, and a mast/sail placed.
  - [ ] `[Core]` `basics_04_sailing_controls_hud.png` — Player at Steering Wheel underway, showing wind dial + rudder/sail speed tier HUD.
  - [ ] `[Bonus]` `basics_05_custom_sail_points.png` — Corner-point placement or finished Custom Sail with logo (e.g., Pirate Skull / Stag).
  - [ ] `[Core]` `basics_06_anchor_and_ramp.png` — Ship anchored near shore with Wood/Chain Anchor dropped and Boarding Ramp extended onto land/water.
  - [ ] `[Bonus]` `basics_07_dynamic_bed_spawn.png` — Claimed bed onboard a sailing ship (DynamicLocations moving bed/logout respawn).

### Tutorial 2 — Advanced Building: V4 Hulls, Airships, Rams & Boundary Chunks (`ValheimRAFT`)
- **Guide:** `src/ValheimRAFT/docs/tutorials/Tutorial_AdvancedBuilding.md`
- **Assets folder:** `src/ValheimRAFT/docs/assets/advanced_building/`
  - [ ] `[Core]` `build_01_v4_hull_assembly.png` — Partially built V4 hull clearly showing Keels, Floors, Ribs, Expanders, Bows, Aft, Seals, and Iron Porthole Windows.
  - [ ] `[Bonus]` `build_02_custom_floatation_marker.png` — `Custom Floatation Marker` placed at desired waterline on a ship deck.
  - [ ] `[Core]` `build_03_boundary_chunks.png` — Visible collision-hull bounding box overlay from `Boundary Chunk Addition` pieces.
  - [ ] `[Bonus]` `build_04_build_mode_toggle.png` — Interacting with `Vehicle Build Mode Toggle` showing `Expandable` / `Fixed` / `Disabled` state.
  - [ ] `[Bonus]` `build_05_rams_piers_dirt.png` — Ship bow outfitted with Wood/Iron Ram Stakes & Ram Blades (plus onboard Dirt Floor crops or Ocean-Floor Piers).
  - [ ] `[Core]` `build_06_airship_flight.png` — Flying vessel aloft above terrain/ocean showing ascent/descent flight controls.

### Tutorial 3 — Vehicle GUI, Commands & Blueprint Snapshots (`VehicleCore`)
- **Guide:** `src/VehicleCore/docs/tutorials/Tutorial_VehicleGuiAndSnapshots.md`
- **Assets folder:** `src/VehicleCore/docs/assets/vehicle_gui/`
- **Replaces outdated:** `1_build_mechanical_switch.png`, `2_shift_e_open_configure.png`, `3_on_debug_menu_open_config_by_pressing_button.png`, `4_vehicle_config_menu.png`.
  - [ ] `[Core]` `gui_01_local_settings.png` — Tabbed `VehicleUIPanel` open on `Local Settings` showing Vehicle Name, Floatation Height, Ocean Sway, Creative Mode, and Build Mode controls.
  - [ ] `[Core]` `gui_02_snapshots_local.png` — `Snapshots > Local` sub-tab showing saved blueprints list, search/sort controls, Save, Rename, and Spawn actions.
  - [ ] `[Bonus]` `gui_03_snapshots_public.png` — `Snapshots > Public` sub-tab showing remote pack selector and downloadable community vehicles.
  - [ ] `[Bonus]` `gui_04_snapshots_migrations.png` — `Snapshots > Migrations` sub-tab showing `.blueprint`/`.vbuild` import/conversion controls.
  - [ ] `[Core]` `gui_05_mod_info_docs.png` — `Mod Info > Docs` split view listing installed v7 modules on the left and rendered README on the right.
  - [ ] `[Bonus]` `gui_06_mod_info_validation.png` — `Mod Info > Validation` showing module version table / dependency diagram.
  - [ ] `[Core]` `gui_07_commands_and_debugger.png` — `Commands` tab (searchable `vehicle` commands) or `Debugger` tab (world vehicles list & recovery actions).

### Tutorial 4 — Unified Vehicle Docking & Towing (`VehicleCore`)
- **Guide:** `src/VehicleCore/docs/tutorials/Tutorial_VehicleDocking.md`
- **Assets folder:** `src/VehicleCore/docs/assets/docking/`
  - [ ] `[Core]` `docking_01_station_and_pier_clamp.png` — `Vehicle Station` on shore/pier with an optional `Vehicle Dock Tie-Off` (`ValheimVehicles_DockAttachpoint`) mounted at the pier edge.
  - [ ] `[Core]` `docking_02_vehicle_clamp.png` — Close-up of `Vehicle Dock Tie-Off` placed on the bow/side of a ship or land vehicle.
  - [ ] `[Core]` `docking_03_hud_prompt.png` — Piloting within 25m of a station showing the bottom on-screen `[Space] Dock` HUD prompt.
  - [ ] `[Core]` `docking_04_docked_aligned.png` — Vehicle cleanly locked level (90°/45° aligned) next to the station, with mooring ropes if `VehicleTools` is active.
  - [ ] `[Core]` `docking_05_docking_tab_ui.png` — `Docking` tab showing World Yaw Snap dropdown, Clamp selector (`Auto` / `Clamp #1..N`), `Re-Align`, and nearby stations/vehicles (`Dock to Target` vs `Pull Target`).
  - [ ] `[Bonus]` `docking_06_towing_and_undock.png` — Land/Water vehicle tethered to a Rail Platform or carrier ship (or Steering Wheel `[Alt + E] Release Dock` prompt).

### Tutorial 5 — Vehicle Edge Grab & Convex-Hull Climbing (`VehicleCore`)
- **Guide:** `src/VehicleCore/docs/tutorials/Tutorial_VehicleEdgeClimb.md`
- **Assets folder:** `src/VehicleCore/docs/assets/edge_climb/`
  - [ ] `[Core]` `climb_01_swim_grab_prompt.png` — Swimming player looking at a ship hull showing the `[E] Grab Vehicle Edge` prompt.
  - [ ] `[Core]` `climb_02_hull_edge_climbing.png` — Player actively climbing/shimmying along the hull side/corner with `[Hull Edge]` climbing HUD hints visible.
  - [ ] `[Bonus]` `climb_03_piece_climb_mode.png` — Holding `Shift` (`[Piece Climb]`) climbing directly onto pieces / entering an open cabin doorway or hatch.
  - [ ] `[Bonus]` `climb_04_mantle_onto_deck.png` — Player vaulting over the gunwale onto the deck (`W` or `W + Jump`).

### Tutorial 6 — Vehicle Station: Fabrication & Scrapping (`VehicleTools`)
- **Guide:** `src/VehicleTools/docs/tutorials/Tutorial_FabricationAndScrapping.md`
- **Assets folder:** `src/VehicleTools/docs/assets/fabrication/`
  - [ ] `[Core]` `fab_01_builder_tab_select.png` — `VehicleStationUIPanel` (or `RailUIPanel`) on `Builder > Build` showing blueprint list (`Local`/`Public`/`Migrations`) and scrollable required materials + Eitr/Coal indicator.
  - [ ] `[Core]` `fab_02_hologram_preview.png` — Projected translucent vehicle blueprint hologram at the station build zone with rotation/offset controls.
  - [ ] `[Core]` `fab_03_fabrication_vfx.png` — Vehicle mid-fabrication with Eitr lightning beam VFX assembling pieces in batches.
  - [ ] `[Bonus]` `fab_04_builder_save_subtab.png` — `Builder > Save` sub-tab saving a nearby vehicle into timestamped `SavedVehicles`.
  - [ ] `[Core]` `fab_05_scrap_highlight.png` — `Builder > Scrap` sub-tab with target vehicle highlighted and destination chest slot validation shown.

### Tutorial 7 — Vehicle Recall Tool & Recall Beacon (`VehicleTools`)
- **Guide:** `src/VehicleTools/docs/tutorials/Tutorial_VehicleRecall.md`
- **Assets folder:** `src/VehicleTools/docs/assets/recall/`
  - [ ] `[Bonus]` `recall_01_craft_tool.png` — Crafting/upgrading `Vehicle Recall Tool` (`ValheimVehicles_VehicleRecallTool`, 6 quality tiers) at crafting station.
  - [ ] `[Core]` `recall_02_place_beacon.png` — `Vehicle Recall Beacon` (`ValheimVehicles_VehicleRecallBeacon`) placed on a vehicle deck or base landing pad showing hover status (Eitr tank / binding).
  - [ ] `[Core]` `recall_03_bind_and_charge.png` — Interacting with the Beacon to bind the vehicle and charge the Recall Tool with Eitr.
  - [ ] `[Core]` `recall_04_recall_map_ui.png` — Dedicated Recall UI showing the terrain map viewport with bound vehicle markers on the right and searchable/sortable sidebar on the left.
  - [ ] `[Core]` `recall_05_channel_swirl_vfx.png` — Player channeling the handheld Recall Tool with swirl VFX / recalled vehicle materializing at the landing spot or Beacon.

### Tutorial 8 — Safety Harness, Ropes & Rope Ladders (`VehicleTools`)
- **Guide:** `src/VehicleTools/docs/tutorials/Tutorial_HarnessAndRopes.md`
- **Assets folder:** `src/VehicleTools/docs/assets/harness_ropes/`
  - [ ] `[Core]` `harness_01_configurator_ui.png` — `HarnessConfiguratorPanel` (`Shift+E` on `Vehicle Harness`) showing Max Distance input and **Bounce at max distance (hang-glide mode)** toggle.
  - [ ] `[Core]` `harness_02_tethered_hover.png` — Player suspended below a ship/airship on the visible harness tether line (fall protection + hover/ascend/descend).
  - [ ] `[Bonus]` `harness_03_rope_anchors.png` — `MBRopeAnchor` points connected with taut decorative rigging lines on a ship.
  - [ ] `[Core]` `harness_04_rope_ladder.png` — `MBRopeLadder` hanging down from a ship hull/cliff into water or ground, player climbing it.

### Tutorial 9 — Swivel Mechanisms & Mechanism Toggle Switches (`SwivelMechanisms`)
- **Guide:** `src/SwivelMechanisms/docs/tutorials/Tutorial_Swivels.md`
- **Assets folder:** `src/SwivelMechanisms/docs/assets/swivels/`
  - [ ] `[Core]` `swivel_01_place_and_attach.png` — `Swivel` (`ValheimVehicles_Mechanism_Swivel`) placed with building pieces attached (drawbridge ramp, door, or elevator platform).
  - [ ] `[Core]` `swivel_02_switch_config.png` — `Mechanism Toggle Switch` hover/config panel (`Shift+E`) showing mode selector (`None` default -> `Swivel` / `Vehicle Dock`) and target swivel binding.
  - [ ] `[Core]` `swivel_03_swivel_ui_motion.png` — `SwivelUIPanelComponent` showing Mode (`Rotate` / `Move` / `Rotate & Move` / `Wind Tracking`), Start Pose, and `180°–360°` target sliders.
  - [ ] `[Bonus]` `swivel_04_swivel_ui_loops.png` — Loop Mode (`Off` / `Infinite` / `Max Loops`), Turnaround Delay, and Rail Station Docked Trigger dropdowns.
  - [ ] `[Core]` `swivel_05_in_action.png` — Before/after or mid-motion shot of an animated drawbridge/ramp/turret powered by the swivel (optional Eitr arc if `PowerSystem` is installed).

### Tutorial 10 — Eitr Power System (`PowerSystem`)
- **Guide:** `src/PowerSystem/docs/tutorials/Tutorial_PowerSystem.md`
- **Assets folder:** `src/PowerSystem/docs/assets/power/`
  - [ ] `[Core]` `power_01_generator_fuel.png` — `Eitr Power Generator` placed with hover tooltip showing fuel/Refined Eitr status and active output.
  - [ ] `[Core]` `power_02_storage_charge.png` — `Eitr Power Storage` showing visible fill state and hover capacity/energy readout.
  - [ ] `[Core]` `power_03_pylon_arcs.png` — Multiple `Power Pylons` linked across distance with visible electrical arc beams + pylon network info overlay.
  - [ ] `[Core]` `power_04_conduit_plates.png` — Player standing on an `Eitr Charge Plate` or `Eitr Drain Plate` with active Eitr transfer visual & player Eitr bar.
  - [ ] `[Core]` `power_05_settings_ui.png` — `PowerSettingsUIPanel` on `Settings` tab showing Sharing Mode (e.g., `VehicleInternalOnly` / shared) and Channel ID input.
  - [ ] `[Bonus]` `power_06_debugger_ui.png` — `PowerSettingsUIPanel` on `Debugger` tab showing live cluster totals, connected nodes, and demand history.

### Tutorial 11 — Cannons & Naval Combat (`Cannons`)
- **Guide:** `src/Cannons/docs/tutorials/Tutorial_Cannons.md`
- **Assets folder:** `src/Cannons/docs/assets/cannons/`
  - [ ] `[Bonus]` `cannons_01_forge_recipes.png` — Forge UI showing `Handheld Cannon`, `Solid Bronze Cannonball`, and `Explosive Blackmetal Cannonball`.
  - [ ] `[Core]` `cannons_02_ship_broadside.png` — Row of Fixed Cannons mounted perpendicular along a ship hull with a nearby chest (ammo) and `Powder Barrel`.
  - [ ] `[Core]` `cannons_03_steering_salvo.png` — Piloting the ship mid-salvo (cannon smoke/projectiles) with active directional group indicator (`Forward`/`Left`/`Right`/`Back`).
  - [ ] `[Core]` `cannons_04_control_center.png` — Player operating the `Cannon Control Center` telescope overlooking fortified base cannons.
  - [ ] `[Bonus]` `cannons_05_handheld_and_barrel.png` — Player aiming/firing the two-handed `Handheld Cannon` (or detonating a `Powder Barrel`).

### Tutorial 12 — Land Vehicles (`VehicleLand`)
- **Guide:** `src/VehicleLand/docs/tutorials/Tutorial_LandVehicles.md`
- **Assets folder:** `src/VehicleLand/docs/assets/land/`
  - [ ] `[Core]` `land_01_place_chassis.png` — `Land Vehicle` (`ValheimVehicles_VehicleLand`) placed on flat terrain with Vehicle Hammer.
  - [ ] `[Core]` `land_02_treads_and_build.png` — Custom crawler/truck built on chassis clearly showing auto-fitted animated treads/wheels and Steering Wheel.
  - [ ] `[Core]` `land_03_driving_terrain.png` — Land vehicle traversing a hill/biome trail in third person.
  - [ ] `[Bonus]` `land_04_eitr_and_carrier.png` — Land vehicle fitted with `PowerSystem` Eitr storage/generator (or docked onto a water carrier ship).

### Tutorial 13 — Automated Rail Networks (`VehicleRails`)
- **Guide:** `src/VehicleRails/docs/tutorials/Tutorial_RailNetworks.md`
- **Assets folder:** `src/VehicleRails/docs/assets/rails/`
  - [ ] `[Core]` `rails_01_stations_placed.png` — Land-placed `Vehicle Station` at a harbor or outpost base.
  - [ ] `[Core]` `rails_02_pylon_beams.png` — Line of `Rail Pylon Towers` (`ValheimVehicles_RailRelaySpire`) projecting dual Eitr lightning guide beams between stations.
  - [ ] `[Core]` `rails_03_routes_ui.png` — `RailUIPanel` on `Routes` / `RailIds` tab showing connected stations, Bi-Directional/Outbound/Inbound direction, and Auto/Manual link builder.
  - [ ] `[Core]` `rails_04_rail_car_built.png` — Spawned `Rail Platform` (`ValheimVehicles_RailVehicle`) customized with deck, chests/Logistics Buffer Crates, and onboard `Rail Controller`.
  - [ ] `[Core]` `rails_05_schedules_ui.png` — `RailUIPanel > Schedules` tab showing stops, Min/Max Dwell, Logistics Idle / Item Condition editor, and saved presets.
  - [ ] `[Core]` `rails_06_interactive_map.png` — `RailUIPanel > Map` tab (`RailInteractiveMapOverlay`) showing stations, colored routes, active trains, and Summon/ETA controls.
  - [ ] `[Bonus]` `rails_07_onboard_travel.png` — Train traveling along elevated Eitr beams with `RailUIPanel` in `Car > Travel` mode (Stop/Continue, destination picker).

### Tutorial 14 — Automated Logistics Crates (`VehicleLogistics`)
- **Guide:** `src/VehicleLogistics/docs/tutorials/Tutorial_Logistics.md`
- **Assets folder:** `src/VehicleLogistics/docs/assets/logistics/`
  - [ ] `[Core]` `logistics_01_four_crates.png` — Side-by-side placement of `Supply`, `Demand`, `Buffer`, and `Collector` crates (from the `Storage` tab).
  - [ ] `[Core]` `logistics_02_rules_ui.png` — `LogisticsUIPanel > Rules` tab (`Shift+E`) showing item search picker, target quantity / `MinReserve`, and active rules list.
  - [ ] `[Core]` `logistics_03_collector_vacuum.png` — Collector Crate actively vacuuming dropped ground items with `EitrTransferBeam`.
  - [ ] `[Bonus]` `logistics_04_presets_settings_ui.png` — `Presets` tab (Local & Server-Synced) or `Settings` tab (Channel ID, Radius, Docked-Only toggle).
  - [ ] `[Core]` `logistics_05_docked_transfer_beams.png` — Docked ship, land vehicle, or rail car with `Buffer` crates exchanging items with base `Supply`/`Demand` crates via visible `EitrTransferBeam`s.

### Tutorial 15 — Submarines & Dry Underwater Building (`VehicleUnderwater`)
- **Guide:** `src/VehicleUnderwater/docs/tutorials/Tutorial_Underwater.md`
- **Assets folder:** `src/VehicleUnderwater/docs/assets/underwater/`
  - [ ] `[Core]` `underwater_01_place_water_masks.png` — Placing `Water Mask Cube (2x2/4x4)` or 8-point `Water Mask Creator` inside an enclosed hull or underwater room.
  - [ ] `[Core]` `underwater_02_edit_mode_overlays.png` — `Water Mask Edit Mode Toggle` (`vehicle colliderEditMode`) active, showing color-coded blue/tinted mask collider overlays.
  - [ ] `[Core]` `underwater_03_waterzone_editor_ui.png` — `WaterZoneEditorPanel` open showing active mask list with color swatches, `Hide Water` vs `Water Zone Only`, and Delete controls.
  - [ ] `[Core]` `underwater_04_submarine_submerged.png` — Submarine operating underwater via ballast depth control, showing underwater depth shader and lit porthole windows.
  - [ ] `[Core]` `underwater_05_dry_interior.png` — View inside the submerged submarine or ocean-floor base looking out through portholes into the ocean with zero water inside.

---

## 4. Fastest Capture Workflow (4 In-Game Sessions)

Capture by **world setup** instead of tutorial-by-tutorial:

1. **Session A — Harbor & Ocean (33 shots):**
   - Basics: `basics_01`–`basics_07`
   - Vehicle GUI & Snapshots: `gui_01`–`gui_07`
   - Docking (station): `docking_01`–`docking_05`
   - Edge Climb: `climb_01`–`climb_04`
   - Fabrication & Scrapping: `fab_01`–`fab_05`
   - Advanced Building (hull/floatation/chunks/toggle/rams): `build_01`–`build_05`
2. **Session B — Outpost Workshop (16 shots):**
   - PowerSystem: `power_01`–`power_06`
   - Swivels & Switches: `swivel_01`–`swivel_05`
   - Cannons: `cannons_01`–`cannons_05`
3. **Session C — Rail, Land & Logistics Loop (17 shots):**
   - Land Vehicles: `land_01`–`land_04`
   - Rail Networks: `rails_01`–`rails_07`
   - Logistics Crates: `logistics_01`–`logistics_05`
   - Rail Towing / Alt+E Undock: `docking_06`
4. **Session D — Sky & Deep Sea (15 shots):**
   - Airship Flight: `build_06`
   - Safety Harness & Ropes: `harness_01`–`harness_04`
   - Recall Tool & Beacon: `recall_01`–`recall_05`
   - Submarines & Underwater: `underwater_01`–`underwater_05`

---

## 5. Legacy Redirects

The 6 legacy docs under `src/ValheimRAFT/docs/` remain in place as redirect stubs pointing to the canonical per-module v7 guides so existing Discord, Wiki, and Thunderstore links never 404:

| Legacy Path | Canonical v7 Guide |
| --- | --- |
| `src/ValheimRAFT/docs/tutorials/Tutorial_VehicleCommandsInterface.md` | `src/VehicleCore/docs/tutorials/Tutorial_VehicleGuiAndSnapshots.md` |
| `src/ValheimRAFT/docs/tutorials/Tutorial_VehicleStorage.md` | `src/VehicleCore/docs/tutorials/Tutorial_VehicleGuiAndSnapshots.md` & `src/VehicleTools/docs/tutorials/Tutorial_FabricationAndScrapping.md` |
| `src/ValheimRAFT/docs/tutorials/Tutorial_Cannons.md` | `src/Cannons/docs/tutorials/Tutorial_Cannons.md` |
| `src/ValheimRAFT/docs/tutorials/Tutorial_PowerSystem.md` | `src/PowerSystem/docs/tutorials/Tutorial_PowerSystem.md` |
| `src/ValheimRAFT/docs/vehicle-docking.md` | `src/VehicleCore/docs/tutorials/Tutorial_VehicleDocking.md` |
| `src/ValheimRAFT/docs/vehicle-edge-climb.md` | `src/VehicleCore/docs/tutorials/Tutorial_VehicleEdgeClimb.md` |
