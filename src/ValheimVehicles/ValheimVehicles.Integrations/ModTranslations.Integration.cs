using System;
using System.Diagnostics.CodeAnalysis;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts.Validation;
using Zolantris.Shared;
namespace ValheimVehicles.SharedScripts;

/// <summary>
/// src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/ModTranslations.Shared.cs
/// </summary>
public partial class ModTranslations
{
  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance / ZInput.instance runtime check.")]
  public static bool CanRunLocalization()
  {
    if (Localization.instance == null || ZInput.instance == null || string.IsNullOrEmpty(Localization.instance.GetSelectedLanguage())) return false;
    return true;
  }
  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance runtime check.")]
  public static bool HasRunLocalizationOnCurrentLanguage()
  {
    // must call this otherwise other translation APIs could throw errors.
    if (!CanRunLocalization()) return false;
    if (CurrentLocalizeLanguage == "" || CurrentLocalizeLanguage != Localization.instance.GetSelectedLanguage())
    {
      return false;
    }
    return true;
  }

  /// <summary>
  /// Looks for null values. If any string is null, it will return that it's not healthy.
  /// </summary>
  /// <returns></returns>
  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance runtime health check.")]
  public static bool IsHealthy()
  {
    try
    {
      if (!HasRunLocalizationOnCurrentLanguage()) return false;
      return ClassValidator.ValidateRequiredNonNullFields<ModTranslations>(null, null, null, false);
    }
    catch (Exception e)
    {
      LoggerProvider.LogError($"Problem while validating ModTranslations. \n{e}");
      return false;
    }
  }

  /// <summary>
  /// We load localize too soon sometimes. Guard it.
  /// </summary>
  /// <param name="key"></param>
  /// <returns></returns>
  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance lookup wrapper.")]
  private static string SafeLocalize(string key)
  {
    try
    {
      if (Localization.instance == null) return null; // fallback
      return Localization.instance.Localize(key);
    }
    catch (Exception e)
    {
#if DEBUG
      LoggerProvider.LogWarning($"Failed to localize key {key}.\n{e}");
#endif
      return null; // fallback gracefully
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance harness translations loader.")]
  private static void UpdateHarnessTranslations()
  {
    Harness_Name = SafeLocalize("$valheim_vehicles_harness");
    Harness_HoverText = SafeLocalize(
      "[<color=yellow><b>$KEY_Use</b></color>] $valheim_vehicles_harness_hover_attach_toggle\n[<color=yellow><b>$KEY_Run + $KEY_Use</b></color>] Open harness config");
    Harness_LineReleaseText = SafeLocalize(
      "[<color=yellow><b>$KEY_Use</b></color>] Pull back to harness\n[<color=yellow><b>$KEY_Run + $KEY_Use</b></color>] $valheim_vehicles_harness_hover_release");
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance anchor translations loader.")]
  private static void UpdateAnchorTranslations()
  {
    AnchorPrefab_breakingText = SafeLocalize("$valheim_vehicles_land_state_breaking");

    AnchorPrefab_idleText = SafeLocalize("$valheim_vehicles_land_state_idle");

    AnchorPrefab_reelingText =
      SafeLocalize("$valheim_vehicles_anchor_state_reeling");

    AnchorPrefab_RecoveredAnchorText =
      SafeLocalize(
        "$valheim_vehicles_anchor_state_recovered");

    AnchorPrefab_anchoredText =
      SafeLocalize("$valheim_vehicles_anchor_state_anchored");

    AnchorPrefab_loweringText =
      SafeLocalize("$valheim_vehicles_anchor_state_lowering");

    Anchor_WheelUse_EnableAnchor = SafeLocalize("$valheim_vehicles_wheel_use_anchor_enable_detail");

    Anchor_WheelUse_DisableAnchor = SafeLocalize("$valheim_vehicles_wheel_use_anchor_disable_detail");


    Anchor_WheelUse_UseText = SafeLocalize("$valheim_vehicles_wheel_use");
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance mechanism switch translations loader.")]
  private static void UpdateMechanismSwitchTranslations()
  {
    MechanismSwitch_MaskColliderEditMode = SafeLocalize(
      "$valheim_vehicles_commands_mask_edit_mode");
    MechanismSwitch_CommandsHudText = SafeLocalize(
      "$valheim_vehicles_commands_edit_menu");
    MechanismSwitch_SwitchName = SafeLocalize("$valheim_vehicles_toggle_switch");
    MechanismMode_None = SafeLocalize("$valheim_vehicles_mechanism_mode_none");
    MechanismSwitch_CurrentActionString = SafeLocalize(
      "[<color=yellow><b>$KEY_Use</b></color>] $valheim_vehicles_activate");
    MechanismSwitch_AltActionString = SafeLocalize($"[<color=yellow><b>{ValheimInput_KeyAltPlace}+{ValheimInput_KeyUse}</b></color>] $valheim_vehicles_mechanism_mode_configure");

    MechanismSwitch_AltHoldActionString = SafeLocalize($"[<color=yellow><b>{SharedKeys_Hold}+{ValheimInput_KeyAltPlace}+{ValheimInput_KeyUse}</b></color>] $valheim_vehicles_mechanism_swivel_edit");

    MechanismMode_VehicleDock = SafeLocalize("$valheim_vehicles_mechanism_mode_vehicle_dock");
    MechanismMode_VehicleDock = SafeLocalize("$valheim_vehicles_mechanism_mode_fire_cannon_group");

    DockingMessages_NotAttachedToVehicle = SafeLocalize("$valheim_vehicles_vehicle_dock_messages_not_attached_to_vehicle");
    DockingMessages_NoVehicleToDockFound = SafeLocalize("$valheim_vehicles_vehicle_dock_messages_no_dockable_vehicle_found");
    DockingMessages_Undocked = SafeLocalize("$valheim_vehicles_vehicle_dock_messages_undock_success");
    DockingMessages_Docked = SafeLocalize("$valheim_vehicles_vehicle_dock_messages_dock_success");

    // debug exposed for now.
    MechanismMode_VehicleConfig = SafeLocalize($"Vehicle Config");
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance GUI edit menu translations loader.")]
  private static void UpdateGuiEditMenuTranslations()
  {
    EditMenu = SafeLocalize("$valheim_vehicles_commands_edit_menu");
    CreativeMode = SafeLocalize("$valheim_vehicles_commands_creative_mode");
    EditMode = SafeLocalize("$valheim_vehicles_commands_mask_edit_mode");
    GuiShow = SafeLocalize("$valheim_vehicles_gui_show");
    GuiHide = SafeLocalize("$valheim_vehicles_gui_hide");
    GuiCommandsMenuTitle = SafeLocalize("$valheim_vehicles_gui_commands_menu_title");
    GuiDeleteItems = SafeLocalize("$valheim_vehicles_gui_delete_items");
    GuiConfirmDeleteItems = SafeLocalize("$valheim_vehicles_gui_confirm_delete_items");
    GuiDeleteItemsSuccess = SafeLocalize("$valheim_vehicles_gui_delete_items_success");
    GuiDeleteItemsError = SafeLocalize("$valheim_vehicles_gui_delete_items_error");
    GuiAutoIgnoreColliderConflicts = SafeLocalize("$valheim_vehicles_gui_auto_ignore_collider_conflicts");
    GuiFlipShip = SafeLocalize("$valheim_vehicles_gui_flip_ship");
    GuiFlipShipNotOnboardError = SafeLocalize("$valheim_vehicles_gui_flip_ship_not_onboard_error");
    GuiFlipShipSuccess = SafeLocalize("$valheim_vehicles_gui_flip_ship_success");
    GuiDestructiveActions = SafeLocalize("$valheim_vehicles_gui_destructive_actions");
    GuiDeleteAllSails = SafeLocalize("$valheim_vehicles_gui_delete_all_sails");
    GuiConfirmDeleteAllSails = SafeLocalize("$valheim_vehicles_gui_confirm_delete_all_sails");
    GuiTargetNoPiecesControllerError = SafeLocalize("$valheim_vehicles_gui_target_no_pieces_controller_error");
    GuiDeleteVehicle = SafeLocalize("$valheim_vehicles_gui_delete_vehicle");
    GuiConfirmDeleteVehicle = SafeLocalize("$valheim_vehicles_gui_confirm_delete_vehicle");
    GuiDeleteVehicleSuccess = SafeLocalize("$valheim_vehicles_gui_delete_vehicle_success");
    GuiDeleteVehicleNamedSuccess = SafeLocalize("$valheim_vehicles_gui_delete_vehicle_named_success");
    GuiDeleteVehicleError = SafeLocalize("$valheim_vehicles_gui_delete_vehicle_error");
    GuiDeleteVehicleNamedError = SafeLocalize("$valheim_vehicles_gui_delete_vehicle_named_error");
    GuiWorldVehiclesQueryError = SafeLocalize("$valheim_vehicles_gui_world_vehicles_query_error");
    GuiWorldVehiclesHeader = SafeLocalize("$valheim_vehicles_gui_world_vehicles_header");
    GuiWorldVehiclesHeaderFiltered = SafeLocalize("$valheim_vehicles_gui_world_vehicles_header_filtered");
    GuiRefresh = SafeLocalize("$valheim_vehicles_gui_refresh");
    GuiSortDistance = SafeLocalize("$valheim_vehicles_gui_sort_distance");
    GuiSearchWorldVehicles = SafeLocalize("$valheim_vehicles_gui_search_world_vehicles");
    GuiLoadingWorldVehicles = SafeLocalize("$valheim_vehicles_gui_loading_world_vehicles");
    GuiNoWorldVehiclesFound = SafeLocalize("$valheim_vehicles_gui_no_world_vehicles_found");
    GuiWorldVehicleSummaryFormat = SafeLocalize("$valheim_vehicles_gui_world_vehicle_summary_format");
    GuiWorldVehicleNoPrefabs = SafeLocalize("$valheim_vehicles_gui_world_vehicle_no_prefabs");
    // basic states used to combine with other states.
    DisabledText = SafeLocalize("$valheim_vehicles_gui_disabled");
    EnabledText = SafeLocalize("$valheim_vehicles_gui_enabled");

    VehicleMode_Title = SafeLocalize("$valheim_vehicles_buildmode_title");
    VehicleBuildMode_Expandable = SafeLocalize("$valheim_vehicles_buildmode_expandable");
    VehicleBuildMode_ExpandableDesc = SafeLocalize("$valheim_vehicles_buildmode_expandable_desc");
    VehicleBuildMode_Fixed = SafeLocalize("$valheim_vehicles_buildmode_fixed");
    VehicleBuildMode_FixedDesc = SafeLocalize("$valheim_vehicles_buildmode_fixed_desc");
    VehicleBuildMode_Disabled = SafeLocalize("$valheim_vehicles_buildmode_disabled");
    VehicleBuildMode_DisabledDesc = SafeLocalize("$valheim_vehicles_buildmode_disabled_desc");

    SailVariant = SafeLocalize("$valheim_vehicles_sail_variant");

    CustomSail = SafeLocalize("$valheim_vehicles_sail_custom");
    RaftSail = SafeLocalize("$valheim_vehicles_sail_raft");
    KarveSail = SafeLocalize("$valheim_vehicles_sail_karve");
    DrakkalSail = SafeLocalize("$valheim_vehicles_sail_drakkal");
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance cannon translations loader.")]
  private static void UpdateVehicleCannonTranslations()
  {
    VehicleCannon_FireCannons = SafeLocalize("$valheim_vehicles_cannons_fire");
    VehicleCannon_FireCannonGroup = SafeLocalize("$valheim_vehicles_cannons_fire_group");
    VehicleCannon_ToggleAutoFire = SafeLocalize("$valheim_vehicles_cannons_toggle_auto_fire");
    VehicleCannon_SwapCannonBallType = SafeLocalize("$valheim_vehicles_cannons_swap_cannonball_type");
    VehicleCannon_AmmoText = SafeLocalize("$valheim_vehicles_cannons_ammo_text");

    VehicleCannon_CannonBallItemSolid = SafeLocalize(PrefabItemNameToken.CannonSolidAmmo);
    VehicleCannon_CannonBallItemExplosive = SafeLocalize(PrefabItemNameToken.CannonExplosiveAmmo);

    VehicleCannon_CannonMissingNearbyPowderBarrel = SafeLocalize(WithBoldText("$valheim_vehicles_cannons_missing_nearby_powder_barrels", "red"));
    Vehicle_Cannon_Controls_Tutorial = SafeLocalize("$valheim_vehicles_cannon_control_center_tutorial");

    CannonGroup_Forward = SafeLocalize("$valheim_vehicles_cannon_control_center_select_group_forward");
    CannonGroup_Backward = SafeLocalize("$valheim_vehicles_cannon_control_center_select_group_backward");
    CannonGroup_Left = SafeLocalize("$valheim_vehicles_cannon_control_center_select_group_left");
    CannonGroup_Right = SafeLocalize("$valheim_vehicles_cannon_control_center_select_group_right");

    Cannon_TutorialShort = SafeLocalize(WithBoldText("$valheim_vehicles_cannon_controls_tutorial_short"));
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance config translations loader.")]
  private static void UpdateVehicleConfigTranslations()
  {
    VehicleConfig_CustomFloatationHeight = SafeLocalize("$valheim_vehicles_custom_floatation_height");
    VehicleConfig_Beached = SafeLocalize("$valheim_vehicles_gui_vehicle_is_beached");

    // treads
    VehicleConfig_TreadsDistance = SafeLocalize("$valheim_vehicles_config_tread_distance");
    VehicleConfig_TreadsScale = SafeLocalize("$valheim_vehicles_config_treads_scale");
    VehicleConfig_TreadsMaxLength = SafeLocalize("$valheim_vehicles_treads_max_length");

    // vehicle name
    VehicleConfig_VehicleName = SafeLocalize("$valheim_vehicles_config_vehicle_name");


    // section titles
    VehicleConfig_LandVehicle_Section = SafeLocalize("$valheim_vehicles_land_vehicle");

    // water vehicle
    VehicleConfig_WaterVehicle_Section = SafeLocalize("$valheim_vehicles_water_vehicle");
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance wheel translations loader.")]
  private static void UpdateVehicleWheelTranslations()
  {
    WheelControls_Name = SafeLocalize("$valheim_vehicles_wheel");
    WheelControls_Error = SafeLocalize("<color=white><b>$valheim_vehicles_wheel_use_error</b></color>");
    WheelControls_FlightActivation = SafeLocalize($"{SharedKeys_Hold} {WithBoldText("Jump", "yellow")} $valheim_vehicles_wheel_flight_controls");
    WheelControls_BallastActivation = SafeLocalize($"{SharedKeys_Hold} [{WithBoldText("Jump", "yellow")}] [{WithBoldText("Crouch", "yellow")}] $valheim_vehicles_wheel_ballast_controls");
    WheelControls_TutorialFlight = SafeLocalize("$valheim_vehicles_wheel_tutorial_flight");
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance shared translations loader.")]
  public static void UpdateSharedTranslations()
  {
    SharedKeys_Owner = SafeLocalize("$valheim_vehicles_shared_keys_owner");
    SharedKeys_Hold = SafeLocalize("$valheim_vehicles_shared_keys_hold");
    SharedKeys_Reset = SafeLocalize("$valheim_vehicles_shared_keys_reset");
    SharedKeys_AddMany = SafeLocalize("$valheim_vehicles_mechanism_interact_add_many");

    SharedKeys_InteractPrimary = SafeLocalize($"[<color=yellow><b>{ValheimInput_KeyUse}</b></color>]");
    SharedKeys_InteractAlt = SafeLocalize($"[<color=yellow><b>{ValheimInput_KeyAltPlace} + {ValheimInput_KeyUse}</b></color>]");
    SharedKeys_Tutorial = SafeLocalize("$valheim_vehicles_shared_keys_tutorial");
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance language setter.")]
  private static void SetCurrentLocalizedLanguage()
  {
    CurrentLocalizeLanguage = Localization.instance.GetSelectedLanguage();
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance language gate.")]
  public static bool CanLocalizeCurrentLanguage(bool forceUpdate = false)
  {
    if (!CanRunLocalization()) return false;
    try
    {
      if (forceUpdate || !HasRunLocalizationOnCurrentLanguage())
      {
        SetCurrentLocalizedLanguage();
        return true;
      }

      // Can exit, already ran this update.
      return false;
    }
    catch (Exception e)
    {
      return false;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance input translations loader.")]
  public static void UpdateValheimInputTranslations()
  {
    ValheimInput_KeyUse = SafeLocalize("$KEY_Use");
    ValheimInput_KeyAltPlace = SafeLocalize("$KEY_AltPlace");
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance swivel translations loader.")]
  public static void UpdateSwivelTranslations()
  {
    MechanismMode_Swivel_Edit = SafeLocalize("$valheim_vehicles_mechanism_swivel_edit");
    Swivel_Name = SafeLocalize("$valheim_vehicles_mechanism_swivel");
    Swivel_Connected = SafeLocalize("$valheim_vehicles_mechanism_swivel_connected");
    // Swivel_HoverText = $"{WithBoldText(SharedKeys_Hold)} {WithBoldText(ValheimInput_KeyUse, "yellow")} {Swivel_Edit}";
    Swivel_HoverText = $"{WithBoldText(SharedKeys_Hold)} {WithBoldText(ValheimInput_KeyUse, "yellow")} {Swivel_Name}";
  }

  public static void UpdatePowerTranslations()
  {
    // For hud
    PowerPylon_Name = SafeLocalize("$valheim_vehicles_mechanism_power_pylon");
    PowerConduit_DrainPlate_Name = SafeLocalize("$valheim_vehicles_mechanism_power_drain_plate");
    PowerConduit_ChargePlate_Name = SafeLocalize("$valheim_vehicles_mechanism_power_charge_plate");

    PowerState_HasPower = SafeLocalize("$valheim_vehicles_mechanism_power_state_has_power");
    PowerState_NoPower = SafeLocalize("$valheim_vehicles_mechanism_power_state_no_power");
    PowerState_ConnectToGrid = SafeLocalize("$valheim_vehicles_mechanism_power_state_connect_to_grid");

    Swivel_Connected = SafeLocalize("$valheim_vehicles_mechanism_swivel_connected");
    NoMechanismNearby = SafeLocalize("$valheim_vehicles_no_mechanism_nearby");

    PowerState_Active = SafeLocalize("$valheim_vehicles_mechanism_power_state_active");
    PowerState_Inactive = SafeLocalize("$valheim_vehicles_mechanism_power_state_inactive");
    PowerState_Inactive_NoEitrOnPlayers = SafeLocalize("$valheim_vehicles_mechanism_power_state_no_eitr_detected");
    PowerState_StorageFull = SafeLocalize("$valheim_vehicles_mechanism_power_state_storage_full");

    Power_NetworkInfo_NetworkData = SafeLocalize("$valheim_vehicles_mechanism_network_data");
    Power_NetworkInfo_NetworkPower = SafeLocalize("$valheim_vehicles_mechanism_network_power");
    Power_NetworkInfo_NetworkPowerCapacity = SafeLocalize("$valheim_vehicles_mechanism_network_power_capacity");
    Power_NetworkInfo_NetworkFuel = SafeLocalize("$valheim_vehicles_mechanism_network_fuel");
    Power_NetworkInfo_NetworkFuelCapacity = SafeLocalize("$valheim_vehicles_mechanism_network_fuel_capacity");
    Power_NetworkInfo_NetworkDemand = SafeLocalize("$valheim_vehicles_mechanism_network_demand");
    Power_NetworkInfo_NetworkId = SafeLocalize("$valheim_vehicles_mechanism_network_network_id");

    // States for determining if the power system is healthy.
    Power_NetworkInfo_NetworkLowPower = SafeLocalize("$valheim_vehicles_mechanism_network_low_power");
    Power_NetworkInfo_NetworkPartialPower = SafeLocalize("$valheim_vehicles_mechanism_network_partial_power");
    Power_NetworkInfo_NetworkFullPower = SafeLocalize("$valheim_vehicles_mechanism_network_full_power");

    PowerPylon_NetworkInformation_Show = SafeLocalize("[<color=yellow><b>$KEY_Use</b></color>] $valheim_vehicles_mechanism_show_network_data");
    PowerPylon_NetworkInformation_Hide = SafeLocalize("[<color=yellow><b>$KEY_Use</b></color>] $valheim_vehicles_mechanism_show_network_data");


    PowerSource_Interact_AddOne = SafeLocalize("[<color=yellow><b>$KEY_Use</b></color>] $valheim_vehicles_mechanism_interact_add_one");
    PowerSource_Interact_AddMany = SafeLocalize($"[<color=yellow><b>{ValheimInput_KeyAltPlace}+{ValheimInput_KeyUse}</b></color>] $valheim_vehicles_mechanism_interact_add_many");


    PowerSource_NotEnoughFuel = SafeLocalize("$valheim_vehicles_mechanism_not_enough_fuel_in_inventory");
    PowerSource_FuelNameEitr = SafeLocalize("$valheim_vehicles_mechanism_fuel_name_eitr");

    PowerSource_Message_AddedFromContainer = SafeLocalize("$valheim_vehicles_mechanism_added_from_container");
    PowerSource_Message_FailedToAdd = SafeLocalize("$valheim_vehicles_mechanism_failed_to_add");

    PowerSource_Message_AddedFromPlayer = SafeLocalize("$valheim_vehicles_mechanism_added_from_player");
    Power_NetworkInfo_NetworkStatus = SafeLocalize("$valheim_vehicles_mechanism_network_status");
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance swivel UI translations loader.")]
  public static void UpdateSwivelUITranslations()
  {
    Swivel_Saved = SafeLocalize("$valheim_vehicles_swivel_saved");
    Swivel_Save = SafeLocalize("$valheim_vehicles_swivel_save");
    Swivel_Config = SafeLocalize("$valheim_vehicles_swivel_config");
    Swivel_Mode = SafeLocalize("$valheim_vehicles_swivel_mode");
    Swivel_MotionState = SafeLocalize("$valheim_vehicles_swivel_motion_state ($valheim_vehicles_ui_read_only)");
    Swivel_InterpolationSpeed = SafeLocalize("$valheim_vehicles_swivel_interpolation_speed");
    Swivel_RotationSettings = SafeLocalize("$valheim_vehicles_swivel_rotation_settings");
    Swivel_HingeAxes = SafeLocalize("$valheim_vehicles_swivel_hinge_axes");
    Swivel_MaxXAngle = SafeLocalize("$valheim_vehicles_swivel_max_x_angle");
    Swivel_MaxYAngle = SafeLocalize("$valheim_vehicles_swivel_max_y_angle");
    Swivel_MaxZAngle = SafeLocalize("$valheim_vehicles_swivel_max_z_angle");
    Swivel_MovementSettings = SafeLocalize("$valheim_vehicles_swivel_movement_settings");
    Swivel_TargetXOffset = SafeLocalize("$valheim_vehicles_swivel_target_x_offset");
    Swivel_TargetYOffset = SafeLocalize("$valheim_vehicles_swivel_target_y_offset");
    Swivel_TargetZOffset = SafeLocalize("$valheim_vehicles_swivel_target_z_offset");
    Swivel_PositionSettings = SafeLocalize("$valheim_vehicles_swivel_position_settings");
    Swivel_StartXPosition = SafeLocalize("$valheim_vehicles_swivel_start_x_position");
    Swivel_StartYPosition = SafeLocalize("$valheim_vehicles_swivel_start_y_position");
    Swivel_StartZPosition = SafeLocalize("$valheim_vehicles_swivel_start_z_position");
    Swivel_StartXRotation = SafeLocalize("$valheim_vehicles_swivel_start_x_rotation");
    Swivel_StartYRotation = SafeLocalize("$valheim_vehicles_swivel_start_y_rotation");
    Swivel_StartZRotation = SafeLocalize("$valheim_vehicles_swivel_start_z_rotation");
    Swivel_ResetStartPosition = SafeLocalize("$valheim_vehicles_swivel_reset_start_position");
    Swivel_ResetStartRotation = SafeLocalize("$valheim_vehicles_swivel_reset_start_rotation");
    Swivel_ActivationTrigger = SafeLocalize("$valheim_vehicles_swivel_activation_trigger");
    Swivel_TriggerManual = SafeLocalize("$valheim_vehicles_swivel_trigger_manual");
    Swivel_TriggerVehicleStation = SafeLocalize("$valheim_vehicles_swivel_trigger_vehicle_station");
    Swivel_StationDockCondition = SafeLocalize("$valheim_vehicles_swivel_station_dock_condition");
    Swivel_StationDockedAtTarget = SafeLocalize("$valheim_vehicles_swivel_station_docked_at_target");
    Swivel_StationDockedAtStart = SafeLocalize("$valheim_vehicles_swivel_station_docked_at_start");
    Swivel_LoopSettings = SafeLocalize("$valheim_vehicles_swivel_loop_settings");
    Swivel_LoopModeOff = SafeLocalize("$valheim_vehicles_swivel_loop_mode_off");
    Swivel_LoopModeInfinite = SafeLocalize("$valheim_vehicles_swivel_loop_mode_infinite");
    Swivel_LoopModeMaxLoops = SafeLocalize("$valheim_vehicles_swivel_loop_mode_max_loops");
    Swivel_MaxLoops = SafeLocalize("$valheim_vehicles_swivel_max_loops");
    Swivel_LoopDelayMode = SafeLocalize("$valheim_vehicles_swivel_loop_delay_mode");
    Swivel_LoopDelayInstant = SafeLocalize("$valheim_vehicles_swivel_loop_delay_instant");
    Swivel_LoopDelayDelayed = SafeLocalize("$valheim_vehicles_swivel_loop_delay_delayed");
    Swivel_LoopDelaySeconds = SafeLocalize("$valheim_vehicles_swivel_loop_delay_seconds");
    Swivel_CustomName = SafeLocalize("$valheim_vehicles_swivel_custom_name");
    Swivel_CustomNamePlaceholder = SafeLocalize("$valheim_vehicles_swivel_custom_name_placeholder");
    Swivel_PanelTitle = SafeLocalize("$valheim_vehicles_swivel_panel_title");
    Swivel_TabConnection = SafeLocalize("$valheim_vehicles_swivel_tab_connection");
    Swivel_TabConfig = SafeLocalize("$valheim_vehicles_swivel_tab_config");
    Swivel_MechanismMode = SafeLocalize("$valheim_vehicles_swivel_mechanism_mode");
    Swivel_SelectedConnection = SafeLocalize("$valheim_vehicles_swivel_selected_connection");
    Swivel_NoConnectionOption = SafeLocalize("$valheim_vehicles_swivel_no_connection_option");
    Swivel_SaveConnection = SafeLocalize("$valheim_vehicles_swivel_save_connection");
    Swivel_SaveConfig = SafeLocalize("$valheim_vehicles_swivel_save_config");
    Swivel_ConnectionSaved = SafeLocalize("$valheim_vehicles_swivel_connection_saved");
    Swivel_ConfigSaved = SafeLocalize("$valheim_vehicles_swivel_config_saved");
    Swivel_ConnectionNoMechanism = SafeLocalize("$valheim_vehicles_swivel_connection_no_mechanism");
    Swivel_ConfigNoConnection = SafeLocalize("$valheim_vehicles_swivel_config_no_connection");
    Swivel_ConfigConnectionUnavailable = SafeLocalize("$valheim_vehicles_swivel_config_connection_unavailable");
    Swivel_ConfigNoMechanism = SafeLocalize("$valheim_vehicles_swivel_config_no_mechanism");
    Swivel_ErrorPrefix = SafeLocalize("$valheim_vehicles_swivel_error_prefix");
    Swivel_ErrorNoValidMechanism = SafeLocalize("$valheim_vehicles_swivel_error_no_valid_mechanism");
    Swivel_ErrorNoValidSwivel = SafeLocalize("$valheim_vehicles_swivel_error_no_valid_swivel");
    Swivel_Unsaved = SafeLocalize("$valheim_vehicles_swivel_unsaved");
    Swivel_ActionCommandsHud = SafeLocalize("$valheim_vehicles_swivel_action_commands_hud");
    Swivel_ActionCreativeMode = SafeLocalize("$valheim_vehicles_swivel_action_creative_mode");
    Swivel_ActionColliderEdit = SafeLocalize("$valheim_vehicles_swivel_action_collider_edit");
    Swivel_ActionSwivelEdit = SafeLocalize("$valheim_vehicles_swivel_action_swivel_edit");
    Swivel_ActionSwivelActivate = SafeLocalize("$valheim_vehicles_swivel_action_swivel_activate");
    Swivel_ActionNone = SafeLocalize("$valheim_vehicles_swivel_action_none");
    Swivel_ActionVehicleDock = SafeLocalize("$valheim_vehicles_swivel_action_vehicle_dock");
    Swivel_ActionFireCannons = SafeLocalize("$valheim_vehicles_swivel_action_fire_cannons");

// Enum values
    SwivelMode_None = SafeLocalize("$valheim_vehicles_swivel_mode_none");
    SwivelMode_Rotate = SafeLocalize("$valheim_vehicles_swivel_mode_rotate");
    SwivelMode_Move = SafeLocalize("$valheim_vehicles_swivel_mode_move");
    SwivelMode_RotateAndMove = SafeLocalize("$valheim_vehicles_swivel_mode_rotate_and_move");
    SwivelMode_TargetEnemy = SafeLocalize("$valheim_vehicles_swivel_mode_target_enemy");
    SwivelMode_TargetWind = SafeLocalize("$valheim_vehicles_swivel_mode_target_wind");

    Mechanism_Switch_Swivel_SelectedSwivel = SafeLocalize("$valheim_vehicles_mechanism_switch_swivel_target_swivel");
    SharedKey_Mode = SafeLocalize("$valheim_vehicles_shared_keys_mode");
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance command translations loader.")]
  private static void UpdateVehicleCommandsTranslations()
  {
    VehicleCommand_RaftCreative = SafeLocalize("$valheim_vehicles_commands_toggle_creative");
    VehicleCommand_SaveVehicle = SafeLocalize("$valheim_vehicles_commands_save_vehicle");
    VehicleCommand_OpenSelector = SafeLocalize("$valheim_vehicles_commands_open_vehicle_selector");
    VehicleCommand_SpawnSelected = SafeLocalize("$valheim_vehicles_commands_spawn_selected_vehicle");
    VehicleCommand_ZeroRotation = SafeLocalize("$valheim_vehicles_commands_zero_ship_rotation");
    VehicleCommand_ToggleMaskEditor = SafeLocalize("$valheim_vehicles_commands_toggle_mask_editor");
    VehicleCommand_ToggleOceanSway = SafeLocalize("$valheim_vehicles_commands_toggle_ocean_sway");
    VehicleCommand_RebuildBounds = SafeLocalize("$valheim_vehicles_commands_rebuild_bounds");
    VehicleCommand_HullDebugger = SafeLocalize("$valheim_vehicles_commands_hull_debugger");
    VehicleCommand_PhysicsDebugger = SafeLocalize("$valheim_vehicles_commands_physics_debugger");
    VehicleCommand_DestroyVehicle = SafeLocalize("$valheim_vehicles_commands_destroy_vehicle");
    VehicleCommand_ConfigPanel = SafeLocalize("$valheim_vehicles_commands_config_panel");

    // messages to player/console.
    VehicleCommand_Message_VehicleNotFound = SafeLocalize("$valheim_vehicles_commands_message_vehicle_not_found");
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance force-update wrapper.")]
  public static void ForceUpdateTranslations()
  {
    UpdateTranslations(true);
  }

  /// <summary>
  /// Possibly move to a localization generator to generate these on the fly based on the current english translations.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance bulk update wrapper.")]
  public static void UpdateTranslations(bool forceUpdate = false)
  {
    if (!CanLocalizeCurrentLanguage(forceUpdate)) return;
    try
    {
      // these values can be used in other translations.
      UpdateValheimInputTranslations();
      // only updates here.
      UpdateSharedTranslations();
      UpdateVehicleWheelTranslations();
      UpdateGuiEditMenuTranslations();
      UpdateVehicleConfigTranslations();
      UpdateMechanismSwitchTranslations();
      UpdateAnchorTranslations();
      UpdateHarnessTranslations();
      UpdateSwivelTranslations();
      UpdatePowerTranslations();
      UpdateSwivelUITranslations();
      UpdateVehicleCommandsTranslations();
      UpdateVehicleCannonTranslations();
    }
    catch (Exception e)
    {
      LoggerProvider.LogWarning($"Problem while registering ModTranslations this call was likely too early.  \n{e}");
      CurrentLocalizeLanguage = "";
    }
  }
}