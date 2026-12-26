// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using Zolantris.ModUtils;

namespace VehicleTools.Integrations;

/// <summary>
/// Per-mod localization class for <c>VehicleTools</c> (Section 0.10).
/// </summary>
public static class ToolsTranslations
{
  public const string ModId = VehicleToolsPlugin.ModGuid;

  public static string HarnessName = "Player Harness";
  public static string HarnessSaved = "Saved";
  public static string HarnessUI_BounceToggleLabel = "Bounce at max distance (hang-glide mode)";
  public static string HarnessUI_Close = "Close";
  public static string HarnessUI_ErrorUnavailable = "Error: Harness is no longer available.";
  public static string HarnessUI_MaxDistanceLabelFormat = "Max Harness Distance ({0:0}-{1:0}m):";
  public static string HarnessUI_Save = "Save";
  public static string HarnessUI_StatusSaved = "Saved";
  public static string HarnessUI_Title = "Harness Configurator";
  public static string HarnessUI_VehicleDistanceLabelFormat = "Additional Distance Beyond Vehicle ({0:0}-{1:0}m):";
  public static string Harness_HoverText = "[E] Attach/Detach\\n[Shift + E] Open harness config";
  public static string Harness_LineReleaseText = "[E] Pull back to harness\\n[Shift + E] Release";
  public static string Harness_Name = "Vehicle Harness";
  public static string Harness_HoverModeActivatingFormat = "Hover Mode ({0:0.0}s / {1:0.0}s)";
  public static string Harness_HoverModeActive = "Hover Mode: Holding";
  public static string Harness_HoverModeAscending = "Hover Mode: Ascending";
  public static string Harness_HoverModeDescending = "Hover Mode: Descending";
  public static string Harness_HoverModeOff = "Hover Mode: Off";
  public static string Harness_HoverModeControlsFormat = "[{0}] Up | [{1}] Down | [{2}] Release";
  public static string Harness_HoverModeLineReleaseHintFormat = "Press [<color=yellow><b>{0}</b></color>] to release hover";
  public static string StationBuilder_BuildDisabledInsufficientPower = "Build Disabled (Insufficient Power)";
  public static string StationBuilder_BuildDisabledMissingResources = "Build Disabled (Missing Resources)";
  public static string StationBuilder_BuildDisabledMissingResourcesAndPower = "Build Disabled (Missing Resources & Power)";
  public static string StationBuilder_BuildDisabledScrapping = "Build Disabled (Scrapping In Progress)";
  public static string StationBuilder_BuildVehicle = "Build Vehicle";
  public static string StationBuilder_BuildZoneCoordsFormat = "Build Zone (Server-Owned): X={0:0.#}  Y={1:0.#}  Z={2:0.#}  Yaw={3:0}°";
  public static string StationBuilder_BuildZoneRotMinus = "Rot -15°";
  public static string StationBuilder_BuildZoneRotPlus = "Rot +15°";
  public static string StationBuilder_BuildZoneXMinus = "X -2";
  public static string StationBuilder_BuildZoneXPlus = "X +2";
  public static string StationBuilder_BuildZoneYMinus = "Y -1";
  public static string StationBuilder_BuildZoneYPlus = "Y +1";
  public static string StationBuilder_BuildZoneZMinus = "Z -2";
  public static string StationBuilder_BuildZoneZPlus = "Z +2";
  public static string StationBuilder_Cancel = "Cancel";
  public static string StationBuilder_CategoryLocal = "Local";
  public static string StationBuilder_CategoryMigrations = "Migrations";
  public static string StationBuilder_CategoryPublic = "Public";
  public static string StationBuilder_ConfirmScrap = "Confirm Scrap";
  public static string StationBuilder_ConfirmScrapPromptFormat = "Confirm scrapping {0}? A timestamped backup will be saved under SavedVehicles/Scrap before dismantling.";
  public static string StationBuilder_DistanceFromStationFormat = "{0:0}m from station";
  public static string StationBuilder_DoneBuildZone = "Done Build Zone";
  public static string StationBuilder_EditBuildZone = "Edit Build Zone";
  public static string StationBuilder_ErrorCouldNotBuildFormat = "Error: Could not build {0}: {1}";
  public static string StationBuilder_ErrorCouldNotDownloadSnapshot = "Could not download snapshot.";
  public static string StationBuilder_ErrorCouldNotLoadFormat = "Error: Could not load {0}: {1}";
  public static string StationBuilder_ErrorCouldNotLoadPublicSnapshotsFormat = "Error: Could not load public snapshots: {0}";
  public static string StationBuilder_ErrorCouldNotLoadRemoteSourcesFormat = "Error: Could not load remote snapshot sources: {0}";
  public static string StationBuilder_ErrorCouldNotMigrateSnapshot = "Could not migrate snapshot.";
  public static string StationBuilder_ErrorCouldNotSaveSnapshot = "Error: Could not save vehicle snapshot.";
  public static string StationBuilder_ErrorMissingModsFormat = "Error: Missing {0} required mod(s) for {1}.";
  public static string StationBuilder_ErrorPrefixFormat = "Error: {0}";
  public static string StationBuilder_ErrorVehicleIdNotSynced = "Error: Vehicle ID is not synced.";
  public static string StationBuilder_FabricatingProgressFormat = "Fabricating: {0} / {1}";
  public static string StationBuilder_FabricationWaitBeforeScrapFormat = "Fabrication in progress ({0} / {1}). Please wait before scrapping.";
  public static string StationBuilder_HologramModeFormat = "Hologram: {0}";
  public static string StationBuilder_InfoPinBlueprintPrompt = "Pin a vehicle blueprint in the Build tab to inspect its prefabs.";
  public static string StationBuilder_InfoPrefabsHeaderFormat = "Prefabs in {0} ({1} unique types):";
  public static string StationBuilder_LoadingPublicSnapshots = "Loading public snapshots...";
  public static string StationBuilder_NoPublicSnapshotsMatchSearch = "No public snapshots match the current search.";
  public static string StationBuilder_NoSavedSnapshotsFound = "No saved vehicle snapshots found.";
  public static string StationBuilder_NoSnapshotsRequireMigration = "No snapshots require migration.";
  public static string StationBuilder_NoVehiclesInSaveRadius = "No vehicles within Rail Station save radius.";
  public static string StationBuilder_NoVehiclesInScrapRadius = "No vehicles within Rail Station scrapping radius.";
  public static string StationBuilder_NoVehiclesMatchSearch = "No vehicles match the current search.";
  public static string StationBuilder_PiecesAndStacksFormat = "{0} pieces, {1} onboard stacks";
  public static string StationBuilder_PiecesCountFormat = "{0} pieces";
  public static string StationBuilder_PinnedVehicleFormat = "Pinned Vehicle: {0} ({1} pieces)";
  public static string StationBuilder_PowerEitrFormat = "Power: {0:0}/{1:0} Eitr";
  public static string StationBuilder_PowerWithCoalFormat = "Power: {0:0}/{1:0} Eitr (or {2}/{3} Coal)";
  public static string StationBuilder_RefreshPublicSnapshots = "Refresh Public Snapshots";
  public static string StationBuilder_RequiredResourcesHeader = "Required Resources (Current / Required):";
  public static string StationBuilder_SaveSnapshot = "Save Snapshot";
  public static string StationBuilder_ScrapSlotsMissingFormat = "Need {0} more container slots ({1} needed / {2} free)";
  public static string StationBuilder_ScrapSlotsOkFormat = "Slots OK ({0} needed / {1} free)";
  public static string StationBuilder_ScrappingProgressFormat = "Scrapping in progress: {0} / {1} pieces ({2}%)";
  public static string StationBuilder_ScrappingWaitBeforeAnother = "Please wait for the current vehicle scrap to finish before scrapping another vehicle.";
  public static string StationBuilder_ScrappingWaitBeforeBuildFormat = "Scrapping in progress ({0} / {1}) — wait before building.";
  public static string StationBuilder_SearchSnapshotPlaceholder = "Search snapshot name or source...";
  public static string StationBuilder_SearchVehiclePlaceholder = "Search vehicle name or type...";
  public static string StationBuilder_SelectBlueprintPrompt = "Select a saved vehicle blueprint to pin for this Rail Station:";
  public static string StationBuilder_SelectedPrefix = "[SELECTED] ";
  public static string StationBuilder_SortDistance = "Sort: Distance";
  public static string StationBuilder_SortFormat = "Sort: {0}";
  public static string StationBuilder_SpawnTypeInherit = "Inherit";
  public static string StationBuilder_SpawnTypeLand = "Land";
  public static string StationBuilder_SpawnTypeRail = "Rail";
  public static string StationBuilder_SpawnTypeWater = "Water";
  public static string StationBuilder_SpawnVehicleTypeFormat = "Spawn Vehicle Type: {0}";
  public static string StationBuilder_StationNotLoaded = "Station instance not loaded.";
  public static string StationBuilder_StatusPinningFormat = "Pinning {0}...";
  public static string StationBuilder_StatusSavedFormat = "Saved {0}";
  public static string StationBuilder_StatusSpawnVehicleTypeFormat = "Spawn vehicle type: {0}";
  public static string StationBuilder_StatusStartingFabrication = "Starting vehicle fabrication...";
  public static string StationBuilder_StatusStartingScrap = "Starting vehicle scrap...";
  public static string StationBuilder_StatusUnpinningBlueprint = "Unpinning blueprint...";
  public static string StationBuilder_TabBuild = "Build";
  public static string StationBuilder_TabInfoPrefabs = "Info (Prefabs)";
  public static string StationBuilder_TabSaveVehicle = "Save Vehicle";
  public static string StationBuilder_TabScrap = "Scrap";
  public static string StationBuilder_Unpin = "Unpin";
  public static string StationBuilder_VehicleTypeFormat = "Type: {0}";

  public static void Initialize(string? translationsDirectory = null)
  {
    if (!string.IsNullOrWhiteSpace(translationsDirectory))
    {
      LocalizationHelper.RegisterModuleTranslationSource(ModId, translationsDirectory!);
    }

    LocalizationHelper.RegisterLanguageChangedCallback(ModId, UpdateTranslations);
    UpdateTranslations();
  }

  public static void UpdateTranslations()
  {
    HarnessName = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness", "Player Harness");
    HarnessSaved = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness_ui_status_saved", "Saved");
    HarnessUI_BounceToggleLabel = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness_ui_bounce_toggle_label", "Bounce at max distance (hang-glide mode)");
    HarnessUI_Close = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness_ui_close", "Close");
    HarnessUI_ErrorUnavailable = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness_ui_error_unavailable", "Error: Harness is no longer available.");
    HarnessUI_MaxDistanceLabelFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness_ui_max_distance_label_format", "Max Harness Distance ({0:0}-{1:0}m):");
    HarnessUI_Save = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness_ui_save", "Save");
    HarnessUI_StatusSaved = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness_ui_status_saved", "Saved");
    HarnessUI_Title = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness_ui_title", "Harness Configurator");
    HarnessUI_VehicleDistanceLabelFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness_ui_vehicle_distance_label_format", "Additional Distance Beyond Vehicle ({0:0}-{1:0}m):");
    Harness_HoverText = LocalizationHelper.SafeLocalize("[<color=yellow><b>$KEY_Use</b></color>] $valheim_vehicles_harness_hover_attach_toggle\n[<color=yellow><b>$KEY_Run + $KEY_Use</b></color>] Open harness config", "[E] Attach/Detach\n[Shift + E] Open harness config");
    Harness_LineReleaseText = LocalizationHelper.SafeLocalize("[<color=yellow><b>$KEY_Use</b></color>] Pull back to harness\n[<color=yellow><b>$KEY_Run + $KEY_Use</b></color>] $valheim_vehicles_harness_hover_release", "[E] Pull back to harness\n[Shift + E] Release");
    Harness_Name = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness", "Vehicle Harness");
    Harness_HoverModeActivatingFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness_hover_activating_format", "Hover Mode ({0:0.0}s / {1:0.0}s)");
    Harness_HoverModeActive = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness_hover_active", "Hover Mode: Holding");
    Harness_HoverModeAscending = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness_hover_ascending", "Hover Mode: Ascending");
    Harness_HoverModeDescending = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness_hover_descending", "Hover Mode: Descending");
    Harness_HoverModeOff = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness_hover_off", "Hover Mode: Off");
    Harness_HoverModeControlsFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness_hover_controls_format", "[{0}] Up | [{1}] Down | [{2}] Release");
    Harness_HoverModeLineReleaseHintFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_harness_hover_line_release_hint_format", "Press [<color=yellow><b>{0}</b></color>] to release hover");
    StationBuilder_BuildDisabledInsufficientPower = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_build_disabled_insufficient_power", "Build Disabled (Insufficient Power)");
    StationBuilder_BuildDisabledMissingResources = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_build_disabled_missing_resources", "Build Disabled (Missing Resources)");
    StationBuilder_BuildDisabledMissingResourcesAndPower = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_build_disabled_missing_resources_and_power", "Build Disabled (Missing Resources & Power)");
    StationBuilder_BuildDisabledScrapping = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_build_disabled_scrapping", "Build Disabled (Scrapping In Progress)");
    StationBuilder_BuildVehicle = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_build_vehicle", "Build Vehicle");
    StationBuilder_BuildZoneCoordsFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_build_zone_coords_format", "Build Zone (Server-Owned): X={0:0.#}  Y={1:0.#}  Z={2:0.#}  Yaw={3:0}°");
    StationBuilder_BuildZoneRotMinus = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_build_zone_rot_minus", "Rot -15°");
    StationBuilder_BuildZoneRotPlus = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_build_zone_rot_plus", "Rot +15°");
    StationBuilder_BuildZoneXMinus = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_build_zone_x_minus", "X -2");
    StationBuilder_BuildZoneXPlus = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_build_zone_x_plus", "X +2");
    StationBuilder_BuildZoneYMinus = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_build_zone_y_minus", "Y -1");
    StationBuilder_BuildZoneYPlus = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_build_zone_y_plus", "Y +1");
    StationBuilder_BuildZoneZMinus = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_build_zone_z_minus", "Z -2");
    StationBuilder_BuildZoneZPlus = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_build_zone_z_plus", "Z +2");
    StationBuilder_Cancel = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_cancel", "Cancel");
    StationBuilder_CategoryLocal = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_category_local", "Local");
    StationBuilder_CategoryMigrations = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_category_migrations", "Migrations");
    StationBuilder_CategoryPublic = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_category_public", "Public");
    StationBuilder_ConfirmScrap = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_confirm_scrap", "Confirm Scrap");
    StationBuilder_ConfirmScrapPromptFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_confirm_scrap_prompt_format", "Confirm scrapping {0}? A timestamped backup will be saved under SavedVehicles/Scrap before dismantling.");
    StationBuilder_DistanceFromStationFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_distance_from_station_format", "{0:0}m from station");
    StationBuilder_DoneBuildZone = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_done_build_zone", "Done Build Zone");
    StationBuilder_EditBuildZone = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_edit_build_zone", "Edit Build Zone");
    StationBuilder_ErrorCouldNotBuildFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_error_could_not_build_format", "Error: Could not build {0}: {1}");
    StationBuilder_ErrorCouldNotDownloadSnapshot = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_error_could_not_download_snapshot", "Could not download snapshot.");
    StationBuilder_ErrorCouldNotLoadFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_error_could_not_load_format", "Error: Could not load {0}: {1}");
    StationBuilder_ErrorCouldNotLoadPublicSnapshotsFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_error_could_not_load_public_snapshots_format", "Error: Could not load public snapshots: {0}");
    StationBuilder_ErrorCouldNotLoadRemoteSourcesFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_error_could_not_load_remote_sources_format", "Error: Could not load remote snapshot sources: {0}");
    StationBuilder_ErrorCouldNotMigrateSnapshot = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_error_could_not_migrate_snapshot", "Could not migrate snapshot.");
    StationBuilder_ErrorCouldNotSaveSnapshot = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_error_could_not_save_snapshot", "Error: Could not save vehicle snapshot.");
    StationBuilder_ErrorMissingModsFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_error_missing_mods_format", "Error: Missing {0} required mod(s) for {1}.");
    StationBuilder_ErrorPrefixFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_error_prefix_format", "Error: {0}");
    StationBuilder_ErrorVehicleIdNotSynced = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_error_vehicle_id_not_synced", "Error: Vehicle ID is not synced.");
    StationBuilder_FabricatingProgressFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_fabricating_progress_format", "Fabricating: {0} / {1}");
    StationBuilder_FabricationWaitBeforeScrapFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_fabrication_wait_before_scrap_format", "Fabrication in progress ({0} / {1}). Please wait before scrapping.");
    StationBuilder_HologramModeFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_hologram_mode_format", "Hologram: {0}");
    StationBuilder_InfoPinBlueprintPrompt = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_info_pin_blueprint_prompt", "Pin a vehicle blueprint in the Build tab to inspect its prefabs.");
    StationBuilder_InfoPrefabsHeaderFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_info_prefabs_header_format", "Prefabs in {0} ({1} unique types):");
    StationBuilder_LoadingPublicSnapshots = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_loading_public_snapshots", "Loading public snapshots...");
    StationBuilder_NoPublicSnapshotsMatchSearch = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_no_public_snapshots_match_search", "No public snapshots match the current search.");
    StationBuilder_NoSavedSnapshotsFound = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_no_saved_snapshots_found", "No saved vehicle snapshots found.");
    StationBuilder_NoSnapshotsRequireMigration = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_no_snapshots_require_migration", "No snapshots require migration.");
    StationBuilder_NoVehiclesInSaveRadius = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_no_vehicles_in_save_radius", "No vehicles within Rail Station save radius.");
    StationBuilder_NoVehiclesInScrapRadius = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_no_vehicles_in_scrap_radius", "No vehicles within Rail Station scrapping radius.");
    StationBuilder_NoVehiclesMatchSearch = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_no_vehicles_match_search", "No vehicles match the current search.");
    StationBuilder_PiecesAndStacksFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_pieces_and_stacks_format", "{0} pieces, {1} onboard stacks");
    StationBuilder_PiecesCountFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_pieces_count_format", "{0} pieces");
    StationBuilder_PinnedVehicleFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_pinned_vehicle_format", "Pinned Vehicle: {0} ({1} pieces)");
    StationBuilder_PowerEitrFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_power_eitr_format", "Power: {0:0}/{1:0} Eitr");
    StationBuilder_PowerWithCoalFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_power_with_coal_format", "Power: {0:0}/{1:0} Eitr (or {2}/{3} Coal)");
    StationBuilder_RefreshPublicSnapshots = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_refresh_public_snapshots", "Refresh Public Snapshots");
    StationBuilder_RequiredResourcesHeader = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_required_resources_header", "Required Resources (Current / Required):");
    StationBuilder_SaveSnapshot = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_save_snapshot", "Save Snapshot");
    StationBuilder_ScrapSlotsMissingFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_scrap_slots_missing_format", "Need {0} more container slots ({1} needed / {2} free)");
    StationBuilder_ScrapSlotsOkFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_scrap_slots_ok_format", "Slots OK ({0} needed / {1} free)");
    StationBuilder_ScrappingProgressFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_scrapping_progress_format", "Scrapping in progress: {0} / {1} pieces ({2}%)");
    StationBuilder_ScrappingWaitBeforeAnother = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_scrapping_wait_before_another", "Please wait for the current vehicle scrap to finish before scrapping another vehicle.");
    StationBuilder_ScrappingWaitBeforeBuildFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_scrapping_wait_before_build_format", "Scrapping in progress ({0} / {1}) — wait before building.");
    StationBuilder_SearchSnapshotPlaceholder = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_search_snapshot_placeholder", "Search snapshot name or source...");
    StationBuilder_SearchVehiclePlaceholder = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_search_vehicle_placeholder", "Search vehicle name or type...");
    StationBuilder_SelectBlueprintPrompt = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_select_blueprint_prompt", "Select a saved vehicle blueprint to pin for this Rail Station:");
    StationBuilder_SelectedPrefix = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_selected_prefix", "[SELECTED] ");
    StationBuilder_SortDistance = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_sort_distance", "Sort: Distance");
    StationBuilder_SortFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_sort_format", "Sort: {0}");
    StationBuilder_SpawnTypeInherit = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_spawn_type_inherit", "Inherit");
    StationBuilder_SpawnTypeLand = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_spawn_type_land", "Land");
    StationBuilder_SpawnTypeRail = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_spawn_type_rail", "Rail");
    StationBuilder_SpawnTypeWater = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_spawn_type_water", "Water");
    StationBuilder_SpawnVehicleTypeFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_spawn_vehicle_type_format", "Spawn Vehicle Type: {0}");
    StationBuilder_StationNotLoaded = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_station_not_loaded", "Station instance not loaded.");
    StationBuilder_StatusPinningFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_status_pinning_format", "Pinning {0}...");
    StationBuilder_StatusSavedFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_status_saved_format", "Saved {0}");
    StationBuilder_StatusSpawnVehicleTypeFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_status_spawn_vehicle_type_format", "Spawn vehicle type: {0}");
    StationBuilder_StatusStartingFabrication = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_status_starting_fabrication", "Starting vehicle fabrication...");
    StationBuilder_StatusStartingScrap = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_status_starting_scrap", "Starting vehicle scrap...");
    StationBuilder_StatusUnpinningBlueprint = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_status_unpinning_blueprint", "Unpinning blueprint...");
    StationBuilder_TabBuild = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_tab_build", "Build");
    StationBuilder_TabInfoPrefabs = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_tab_info_prefabs", "Info (Prefabs)");
    StationBuilder_TabSaveVehicle = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_tab_save_vehicle", "Save Vehicle");
    StationBuilder_TabScrap = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_tab_scrap", "Scrap");
    StationBuilder_Unpin = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_unpin", "Unpin");
    StationBuilder_VehicleTypeFormat = LocalizationHelper.SafeLocalize("$valheim_vehicles_station_builder_vehicle_type_format", "Type: {0}");
  }
}
