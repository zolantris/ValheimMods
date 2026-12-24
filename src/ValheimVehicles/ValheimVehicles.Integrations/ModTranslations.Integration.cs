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

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance station map translations loader.")]
  private static void UpdateStationMapTranslations()
  {
    StationMap_WorldMapSettingsTitle = SafeLocalize("$valheim_vehicles_station_map_world_map_settings_title");
    StationMap_WorldMapSettingsDesc = SafeLocalize("$valheim_vehicles_station_map_world_map_settings_desc");
    StationMap_TogglePylonsLabel = SafeLocalize("$valheim_vehicles_station_map_toggle_pylons_label");
    StationMap_StatusPylons = SafeLocalize("$valheim_vehicles_station_map_status_pylons");
    StationMap_ToggleStationsLabel = SafeLocalize("$valheim_vehicles_station_map_toggle_stations_label");
    StationMap_StatusStations = SafeLocalize("$valheim_vehicles_station_map_status_stations");
    StationMap_ToggleRailVehiclesLabel = SafeLocalize("$valheim_vehicles_station_map_toggle_rail_vehicles_label");
    StationMap_StatusRailVehicles = SafeLocalize("$valheim_vehicles_station_map_status_rail_vehicles");
    StationMap_Shown = SafeLocalize("$valheim_vehicles_station_map_shown");
    StationMap_Hidden = SafeLocalize("$valheim_vehicles_station_map_hidden");
    StationMap_InteractiveMapTitle = SafeLocalize("$valheim_vehicles_station_map_interactive_map_title");
    StationMap_InteractiveMapDesc = SafeLocalize("$valheim_vehicles_station_map_interactive_map_desc");
    StationMap_OpenInteractiveMap = SafeLocalize("$valheim_vehicles_station_map_open_interactive_map");
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance GUI panel translations loader.")]
  private static void UpdateGuiPanelTranslations()
  {
    RailUI_TitleDefault = SafeLocalize("$valheim_vehicles_rail_ui_title_default");
    RailUI_CloseButton = SafeLocalize("$valheim_vehicles_rail_ui_close_button");
    RailUI_TitleStation = SafeLocalize("$valheim_vehicles_rail_ui_title_station");
    RailUI_TitlePole = SafeLocalize("$valheim_vehicles_rail_ui_title_pole");
    RailUI_TitleCar = SafeLocalize("$valheim_vehicles_rail_ui_title_car");
    RailUI_ControllerUnavailable = SafeLocalize("$valheim_vehicles_rail_ui_controller_unavailable");
    RailUI_TabOverview = SafeLocalize("$valheim_vehicles_rail_ui_tab_overview");
    RailUI_TabVehicles = SafeLocalize("$valheim_vehicles_rail_ui_tab_vehicles");
    RailUI_TabSchedules = SafeLocalize("$valheim_vehicles_rail_ui_tab_schedules");
    RailUI_TabRoutes = SafeLocalize("$valheim_vehicles_rail_ui_tab_routes");
    RailUI_TabRailIds = SafeLocalize("$valheim_vehicles_rail_ui_tab_rail_ids");
    RailUI_TabBuilder = SafeLocalize("$valheim_vehicles_rail_ui_tab_builder");
    RailUI_TabMap = SafeLocalize("$valheim_vehicles_rail_ui_tab_map");
    RailUI_StationLabelFormat = SafeLocalize("$valheim_vehicles_rail_ui_station_label_format");
    RailUI_StationNamePlaceholder = SafeLocalize("$valheim_vehicles_rail_ui_station_name_placeholder");
    RailUI_RenameButton = SafeLocalize("$valheim_vehicles_rail_ui_rename_button");
    RailUI_StatusStationRenameRequested = SafeLocalize("$valheim_vehicles_rail_ui_status_station_rename_requested");
    RailUI_BoardingDockOffset = SafeLocalize("$valheim_vehicles_rail_ui_boarding_dock_offset");
    RailUI_DockVehicleRotationFormat = SafeLocalize("$valheim_vehicles_rail_ui_dock_vehicle_rotation_format");
    RailUI_ResetButton = SafeLocalize("$valheim_vehicles_rail_ui_reset_button");
    RailUI_CreateRailVehicleFormat = SafeLocalize("$valheim_vehicles_rail_ui_create_rail_vehicle_format");
    RailUI_ErrorRecipeDisabled = SafeLocalize("$valheim_vehicles_rail_ui_error_recipe_disabled");
    RailUI_ErrorNoLocalPlayer = SafeLocalize("$valheim_vehicles_rail_ui_error_no_local_player");
    RailUI_ErrorStationNotLoadedNearby = SafeLocalize("$valheim_vehicles_rail_ui_error_station_not_loaded_nearby");
    RailUI_ErrorMissingResourcesFormat = SafeLocalize("$valheim_vehicles_rail_ui_error_missing_resources_format");
    RailUI_ErrorFailedToSpawnVehicle = SafeLocalize("$valheim_vehicles_rail_ui_error_failed_to_spawn_vehicle");
    RailUI_ConnectedRoutesHeader = SafeLocalize("$valheim_vehicles_rail_ui_connected_routes_header");
    RailUI_PickStationOnMapButton = SafeLocalize("$valheim_vehicles_rail_ui_pick_station_on_map_button");
    RailUI_NoConnectedRoutes = SafeLocalize("$valheim_vehicles_rail_ui_no_connected_routes");
    RailUI_SortDistance = SafeLocalize("$valheim_vehicles_rail_ui_sort_distance");
    RailUI_SearchRoutesPlaceholder = SafeLocalize("$valheim_vehicles_rail_ui_search_routes_placeholder");
    RailUI_NoMatchingConnectedRoutes = SafeLocalize("$valheim_vehicles_rail_ui_no_matching_connected_routes");
    RailUI_EditConnectionButton = SafeLocalize("$valheim_vehicles_rail_ui_edit_connection_button");
    RailUI_RemoveButton = SafeLocalize("$valheim_vehicles_rail_ui_remove_button");
    RailUI_StatusRemovedRemoteRouteFormat = SafeLocalize("$valheim_vehicles_rail_ui_status_removed_remote_route_format");
    RailUI_StatusRemovedRouteFormat = SafeLocalize("$valheim_vehicles_rail_ui_status_removed_route_format");
    RailUI_AvailableStationsHeader = SafeLocalize("$valheim_vehicles_rail_ui_available_stations_header");
    RailUI_NoUnconnectedStations = SafeLocalize("$valheim_vehicles_rail_ui_no_unconnected_stations");
    RailUI_SearchStationsPlaceholder = SafeLocalize("$valheim_vehicles_rail_ui_search_stations_placeholder");
    RailUI_NoMatchingAvailableStations = SafeLocalize("$valheim_vehicles_rail_ui_no_matching_available_stations");
    RailUI_StationDistanceAwayFormat = SafeLocalize("$valheim_vehicles_rail_ui_station_distance_away_format");
    RailUI_ConnectButton = SafeLocalize("$valheim_vehicles_rail_ui_connect_button");
    RailUI_StatusMapTextureUnavailable = SafeLocalize("$valheim_vehicles_rail_ui_status_map_texture_unavailable");
    RailUI_StatusSelectedFromMapFormat = SafeLocalize("$valheim_vehicles_rail_ui_status_selected_from_map_format");
    RailUI_StatusMapSelectionCancelled = SafeLocalize("$valheim_vehicles_rail_ui_status_map_selection_cancelled");
    RailUI_StatusWorldMapTextureUnavailable = SafeLocalize("$valheim_vehicles_rail_ui_status_world_map_texture_unavailable");
    RailUI_StatusConnectionPointRemovedRefreshed = SafeLocalize("$valheim_vehicles_rail_ui_status_connection_point_removed_refreshed");
    RailUI_StatusExistingConnectionRemoved = SafeLocalize("$valheim_vehicles_rail_ui_status_existing_connection_removed");
    RailUI_StatusPylonRemovedUpdatedList = SafeLocalize("$valheim_vehicles_rail_ui_status_pylon_removed_updated_list");
    RailUI_ConnectionEditorHeaderFormat = SafeLocalize("$valheim_vehicles_rail_ui_connection_editor_header_format");
    RailUI_ViewOnMapButton = SafeLocalize("$valheim_vehicles_rail_ui_view_on_map_button");
    RailUI_BackToRoutesButton = SafeLocalize("$valheim_vehicles_rail_ui_back_to_routes_button");
    RailUI_CurrentSuffixFormat = SafeLocalize("$valheim_vehicles_rail_ui_current_suffix_format");
    RailUI_NewAutoIdFormat = SafeLocalize("$valheim_vehicles_rail_ui_new_auto_id_format");
    RailUI_RailIdLabel = SafeLocalize("$valheim_vehicles_rail_ui_rail_id_label");
    RailUI_DirectionBiDirectional = SafeLocalize("$valheim_vehicles_rail_ui_direction_bi_directional");
    RailUI_DirectionOutbound = SafeLocalize("$valheim_vehicles_rail_ui_direction_outbound");
    RailUI_DirectionInbound = SafeLocalize("$valheim_vehicles_rail_ui_direction_inbound");
    RailUI_DirectionLabel = SafeLocalize("$valheim_vehicles_rail_ui_direction_label");
    RailUI_ConnectionPoleOrderFormat = SafeLocalize("$valheim_vehicles_rail_ui_connection_pole_order_format");
    RailUI_UpButton = SafeLocalize("$valheim_vehicles_rail_ui_up_button");
    RailUI_DownButton = SafeLocalize("$valheim_vehicles_rail_ui_down_button");
    RailUI_BuildModeLabel = SafeLocalize("$valheim_vehicles_rail_ui_build_mode_label");
    RailUI_NotConnectedToPowerNetwork = SafeLocalize("$valheim_vehicles_rail_ui_not_connected_to_power_network");
    RailUI_NetworkEitrRequiredFormat = SafeLocalize("$valheim_vehicles_rail_ui_network_eitr_required_format");
    RailUI_AutoBuildNoticeFormat = SafeLocalize("$valheim_vehicles_rail_ui_auto_build_notice_format");
    RailUI_AutoBuildSaveButton = SafeLocalize("$valheim_vehicles_rail_ui_auto_build_save_button");
    RailUI_SaveConnectionButton = SafeLocalize("$valheim_vehicles_rail_ui_save_connection_button");
    RailUI_ErrorConnectionPointRemoved = SafeLocalize("$valheim_vehicles_rail_ui_error_connection_point_removed");
    RailUI_ErrorMissingResourcesForPolesFormat = SafeLocalize("$valheim_vehicles_rail_ui_error_missing_resources_for_poles_format");
    RailUI_StatusScheduledVehicleRemoved = SafeLocalize("$valheim_vehicles_rail_ui_status_scheduled_vehicle_removed");
    RailUI_EditingScheduleHeaderFormat = SafeLocalize("$valheim_vehicles_rail_ui_editing_schedule_header_format");
    RailUI_BackToSchedulesButton = SafeLocalize("$valheim_vehicles_rail_ui_back_to_schedules_button");
    RailUI_ConnectedVehicleSchedulesFormat = SafeLocalize("$valheim_vehicles_rail_ui_connected_vehicle_schedules_format");
    RailUI_NoConnectedScheduleVehicles = SafeLocalize("$valheim_vehicles_rail_ui_no_connected_schedule_vehicles");
    RailUI_OtherRegisteredVehiclesFormat = SafeLocalize("$valheim_vehicles_rail_ui_other_registered_vehicles_format");
    RailUI_SearchSchedulesPlaceholder = SafeLocalize("$valheim_vehicles_rail_ui_search_schedules_placeholder");
    RailUI_SortOrderFormat = SafeLocalize("$valheim_vehicles_rail_ui_sort_order_format");
    RailUI_NetworkCurrent = SafeLocalize("$valheim_vehicles_rail_ui_network_current");
    RailUI_NetworkAll = SafeLocalize("$valheim_vehicles_rail_ui_network_all");
    RailUI_ScheduleTableHeader = SafeLocalize("$valheim_vehicles_rail_ui_schedule_table_header");
    RailUI_StatusNoSchedule = SafeLocalize("$valheim_vehicles_rail_ui_status_no_schedule");
    RailUI_StatusActiveFormat = SafeLocalize("$valheim_vehicles_rail_ui_status_active_format");
    RailUI_StatusPausedManual = SafeLocalize("$valheim_vehicles_rail_ui_status_paused_manual");
    RailUI_StatusDisabled = SafeLocalize("$valheim_vehicles_rail_ui_status_disabled");
    RailUI_ScheduleModeStopsFormat = SafeLocalize("$valheim_vehicles_rail_ui_schedule_mode_stops_format");
    RailUI_EditButton = SafeLocalize("$valheim_vehicles_rail_ui_edit_button");
    RailUI_AddScheduleButton = SafeLocalize("$valheim_vehicles_rail_ui_add_schedule_button");
    RailUI_PauseButton = SafeLocalize("$valheim_vehicles_rail_ui_pause_button");
    RailUI_EnableButton = SafeLocalize("$valheim_vehicles_rail_ui_enable_button");
    RailUI_StatusEnabledScheduleFormat = SafeLocalize("$valheim_vehicles_rail_ui_status_enabled_schedule_format");
    RailUI_StatusPausedScheduleFormat = SafeLocalize("$valheim_vehicles_rail_ui_status_paused_schedule_format");
    RailUI_DeleteButton = SafeLocalize("$valheim_vehicles_rail_ui_delete_button");
    RailUI_StatusDeletedScheduleFormat = SafeLocalize("$valheim_vehicles_rail_ui_status_deleted_schedule_format");
    RailUI_PoleNotRegistered = SafeLocalize("$valheim_vehicles_rail_ui_pole_not_registered");
    RailUI_TabAssignRailId = SafeLocalize("$valheim_vehicles_rail_ui_tab_assign_rail_id");
    RailUI_TabPoleInfo = SafeLocalize("$valheim_vehicles_rail_ui_tab_pole_info");
    RailUI_PoleIdFormat = SafeLocalize("$valheim_vehicles_rail_ui_pole_id_format");
    RailUI_PolePositionFormat = SafeLocalize("$valheim_vehicles_rail_ui_pole_position_format");
    RailUI_CurrentRailIdFormat = SafeLocalize("$valheim_vehicles_rail_ui_current_rail_id_format");
    RailUI_PoleNetworkFormat = SafeLocalize("$valheim_vehicles_rail_ui_pole_network_format");
    RailUI_AssignedRailIdFormat = SafeLocalize("$valheim_vehicles_rail_ui_assigned_rail_id_format");
    RailUI_RailIdTableHeaderFormat = SafeLocalize("$valheim_vehicles_rail_ui_rail_id_table_header_format");
    RailUI_ShowAllRailIdsToggle = SafeLocalize("$valheim_vehicles_rail_ui_show_all_rail_ids_toggle");
    RailUI_UnassignPoleButton = SafeLocalize("$valheim_vehicles_rail_ui_unassign_pole_button");
    RailUI_NoNearbyRailIds = SafeLocalize("$valheim_vehicles_rail_ui_no_nearby_rail_ids");
    RailUI_TagConnectedInUseFormat = SafeLocalize("$valheim_vehicles_rail_ui_tag_connected_in_use_format");
    RailUI_TagConnected = SafeLocalize("$valheim_vehicles_rail_ui_tag_connected");
    RailUI_TagUnconnected = SafeLocalize("$valheim_vehicles_rail_ui_tag_unconnected");
    RailUI_TagNew = SafeLocalize("$valheim_vehicles_rail_ui_tag_new");
    RailUI_ActiveButton = SafeLocalize("$valheim_vehicles_rail_ui_active_button");
    RailUI_BindButton = SafeLocalize("$valheim_vehicles_rail_ui_bind_button");
    RailUI_RailIdOutOfRangeFormat = SafeLocalize("$valheim_vehicles_rail_ui_rail_id_out_of_range_format");
    RailUI_CreateNewRailIdHeader = SafeLocalize("$valheim_vehicles_rail_ui_create_new_rail_id_header");
    RailUI_RailIdPlaceholder = SafeLocalize("$valheim_vehicles_rail_ui_rail_id_placeholder");
    RailUI_CreateBindButton = SafeLocalize("$valheim_vehicles_rail_ui_create_bind_button");
    RailUI_StatusClearedPoleRailId = SafeLocalize("$valheim_vehicles_rail_ui_status_cleared_pole_rail_id");
    RailUI_StatusPoleBoundFormat = SafeLocalize("$valheim_vehicles_rail_ui_status_pole_bound_format");
    RailUI_CarStateUnavailable = SafeLocalize("$valheim_vehicles_rail_ui_car_state_unavailable");
    RailUI_NotDockedToStation = SafeLocalize("$valheim_vehicles_rail_ui_not_docked_to_station");
    RailUI_CarStatusLineFormat = SafeLocalize("$valheim_vehicles_rail_ui_car_status_line_format");
    RailUI_CarStationLineFormat = SafeLocalize("$valheim_vehicles_rail_ui_car_station_line_format");
    RailUI_DestinationFallback = SafeLocalize("$valheim_vehicles_rail_ui_destination_fallback");
    RailUI_PhaseExitingDock = SafeLocalize("$valheim_vehicles_rail_ui_phase_exiting_dock");
    RailUI_PhaseEnRoute = SafeLocalize("$valheim_vehicles_rail_ui_phase_en_route");
    RailUI_EtaPrefixFormat = SafeLocalize("$valheim_vehicles_rail_ui_eta_prefix_format");
    RailUI_EnteringDockFormat = SafeLocalize("$valheim_vehicles_rail_ui_entering_dock_format");
    RailUI_TabTravel = SafeLocalize("$valheim_vehicles_rail_ui_tab_travel");
    RailUI_TabOptions = SafeLocalize("$valheim_vehicles_rail_ui_tab_options");
    RailUI_VehicleOptionsHeader = SafeLocalize("$valheim_vehicles_rail_ui_vehicle_options_header");
    RailUI_VehicleNamePlaceholder = SafeLocalize("$valheim_vehicles_rail_ui_vehicle_name_placeholder");
    RailUI_SaveNameButton = SafeLocalize("$valheim_vehicles_rail_ui_save_name_button");
    RailUI_ErrorVehicleNameEmpty = SafeLocalize("$valheim_vehicles_rail_ui_error_vehicle_name_empty");
    RailUI_DisableDamageCollidersToggle = SafeLocalize("$valheim_vehicles_rail_ui_disable_damage_colliders_toggle");
    RailUI_StatusDamageCollidersDisabled = SafeLocalize("$valheim_vehicles_rail_ui_status_damage_colliders_disabled");
    RailUI_StatusDamageCollidersEnabled = SafeLocalize("$valheim_vehicles_rail_ui_status_damage_colliders_enabled");
    RailUI_AlignToLineFormat = SafeLocalize("$valheim_vehicles_rail_ui_align_to_line_format");
    RailUI_TurnSmoothingFormat = SafeLocalize("$valheim_vehicles_rail_ui_turn_smoothing_format");
    RailUI_HeightOffsetFormat = SafeLocalize("$valheim_vehicles_rail_ui_height_offset_format");
    RailUI_VehicleStationOffset = SafeLocalize("$valheim_vehicles_rail_ui_vehicle_station_offset");
    RailUI_UseMinHeightToggleFormat = SafeLocalize("$valheim_vehicles_rail_ui_use_min_height_toggle_format");
    RailUI_MinHeightFormat = SafeLocalize("$valheim_vehicles_rail_ui_min_height_format");
    RailUI_LinkDockNearbyHeaderFormat = SafeLocalize("$valheim_vehicles_rail_ui_link_dock_nearby_header_format");
    RailUI_NearbyRailRouteDetectedFormat = SafeLocalize("$valheim_vehicles_rail_ui_nearby_rail_route_detected_format");
    RailUI_DockAtStationButtonFormat = SafeLocalize("$valheim_vehicles_rail_ui_dock_at_station_button_format");
    RailUI_StatusGlidingToDockFormat = SafeLocalize("$valheim_vehicles_rail_ui_status_gliding_to_dock_format");
    RailUI_StationTooFarToDockFormat = SafeLocalize("$valheim_vehicles_rail_ui_station_too_far_to_dock_format");
    RailUI_NoStationsInDockingRange = SafeLocalize("$valheim_vehicles_rail_ui_no_stations_in_docking_range");
    RailUI_ReconnectSendHeader = SafeLocalize("$valheim_vehicles_rail_ui_reconnect_send_header");
    RailUI_SendButton = SafeLocalize("$valheim_vehicles_rail_ui_send_button");
    RailUI_StatusReconnectedDispatchedFormat = SafeLocalize("$valheim_vehicles_rail_ui_status_reconnected_dispatched_format");
    RailUI_StatusReconnectingDispatchingFormat = SafeLocalize("$valheim_vehicles_rail_ui_status_reconnecting_dispatching_format");
    RailUI_NoNearbyRouteOrStation = SafeLocalize("$valheim_vehicles_rail_ui_no_nearby_route_or_station");
    RailUI_StopButton = SafeLocalize("$valheim_vehicles_rail_ui_stop_button");
    RailUI_StatusStopRequested = SafeLocalize("$valheim_vehicles_rail_ui_status_stop_requested");
    RailUI_StatusResumeRequested = SafeLocalize("$valheim_vehicles_rail_ui_status_resume_requested");
    RailUI_ContinueNextButton = SafeLocalize("$valheim_vehicles_rail_ui_continue_next_button");
    RailUI_StatusContinueRequested = SafeLocalize("$valheim_vehicles_rail_ui_status_continue_requested");
    RailUI_ActiveScheduleLabelFormat = SafeLocalize("$valheim_vehicles_rail_ui_active_schedule_label_format");
    RailUI_InterruptScheduleButton = SafeLocalize("$valheim_vehicles_rail_ui_interrupt_schedule_button");
    RailUI_StatusScheduleInterrupted = SafeLocalize("$valheim_vehicles_rail_ui_status_schedule_interrupted");
    RailUI_ScheduleTip = SafeLocalize("$valheim_vehicles_rail_ui_schedule_tip");
    RailUI_SelectDestinationHeader = SafeLocalize("$valheim_vehicles_rail_ui_select_destination_header");
    RailUI_DockedLabel = SafeLocalize("$valheim_vehicles_rail_ui_docked_label");
    RailUI_LocalDispatchButton = SafeLocalize("$valheim_vehicles_rail_ui_local_dispatch_button");
    RailUI_StatusLocalDispatchFormat = SafeLocalize("$valheim_vehicles_rail_ui_status_local_dispatch_format");
    RailUI_AutoEitrDispatchButton = SafeLocalize("$valheim_vehicles_rail_ui_auto_eitr_dispatch_button");
    RailUI_StatusAutoEitrDispatchFormat = SafeLocalize("$valheim_vehicles_rail_ui_status_auto_eitr_dispatch_format");
    RailUI_NoReachableStations = SafeLocalize("$valheim_vehicles_rail_ui_no_reachable_stations");
    RailUI_StatusActive = SafeLocalize("$valheim_vehicles_rail_ui_status_active");
    RailUI_StatusInactive = SafeLocalize("$valheim_vehicles_rail_ui_status_inactive");
    RailUI_ScheduleStatusFormat = SafeLocalize("$valheim_vehicles_rail_ui_schedule_status_format");
    RailUI_LogisticsInactiveNote = SafeLocalize("$valheim_vehicles_rail_ui_logistics_inactive_note");
    RailUI_PauseScheduleButton = SafeLocalize("$valheim_vehicles_rail_ui_pause_schedule_button");
    RailUI_EnableResumeScheduleButton = SafeLocalize("$valheim_vehicles_rail_ui_enable_resume_schedule_button");
    RailUI_StatusScheduleEnabled = SafeLocalize("$valheim_vehicles_rail_ui_status_schedule_enabled");
    RailUI_StatusSchedulePaused = SafeLocalize("$valheim_vehicles_rail_ui_status_schedule_paused");
    RailUI_CopyScheduleButton = SafeLocalize("$valheim_vehicles_rail_ui_copy_schedule_button");
    RailUI_StatusCopiedScheduleFormat = SafeLocalize("$valheim_vehicles_rail_ui_status_copied_schedule_format");
    RailUI_PasteScheduleButton = SafeLocalize("$valheim_vehicles_rail_ui_paste_schedule_button");
    RailUI_StatusPastedScheduleUnreachableFormat = SafeLocalize("$valheim_vehicles_rail_ui_status_pasted_schedule_unreachable_format");
    RailUI_HidePresetsButton = SafeLocalize("$valheim_vehicles_rail_ui_hide_presets_button");
    RailUI_PresetsButton = SafeLocalize("$valheim_vehicles_rail_ui_presets_button");
    RailUI_ScheduleModeFormat = SafeLocalize("$valheim_vehicles_rail_ui_schedule_mode_format");
    RailUI_ModeTimetableLoopButton = SafeLocalize("$valheim_vehicles_rail_ui_mode_timetable_loop_button");
    RailUI_ModeDemandShuttleButton = SafeLocalize("$valheim_vehicles_rail_ui_mode_demand_shuttle_button");
    RailUI_StopsHeaderFormat = SafeLocalize("$valheim_vehicles_rail_ui_stops_header_format");
    RailUI_NotConnectedSuffix = SafeLocalize("$valheim_vehicles_rail_ui_not_connected_suffix");
    RailUI_StopRowFormat = SafeLocalize("$valheim_vehicles_rail_ui_stop_row_format");
    RailUI_SwitchButton = SafeLocalize("$valheim_vehicles_rail_ui_switch_button");
    RailUI_DwellButton = SafeLocalize("$valheim_vehicles_rail_ui_dwell_button");
    RailUI_AddCondButton = SafeLocalize("$valheim_vehicles_rail_ui_add_cond_button");
    RailUI_AndOrButton = SafeLocalize("$valheim_vehicles_rail_ui_and_or_button");
    RailUI_DelButton = SafeLocalize("$valheim_vehicles_rail_ui_del_button");
    RailUI_AddStopButton = SafeLocalize("$valheim_vehicles_rail_ui_add_stop_button");
    RailUI_PickStopOnMapButton = SafeLocalize("$valheim_vehicles_rail_ui_pick_stop_on_map_button");
    RailUI_ErrorStopNoLongerExists = SafeLocalize("$valheim_vehicles_rail_ui_error_stop_no_longer_exists");
    RailUI_SwitchStopHeaderFormat = SafeLocalize("$valheim_vehicles_rail_ui_switch_stop_header_format");
    RailUI_AddStopForHeaderFormat = SafeLocalize("$valheim_vehicles_rail_ui_add_stop_for_header_format");
    RailUI_BackButton = SafeLocalize("$valheim_vehicles_rail_ui_back_button");
    RailUI_SearchConnectedStopsPlaceholder = SafeLocalize("$valheim_vehicles_rail_ui_search_connected_stops_placeholder");
    RailUI_PickOnMapButton = SafeLocalize("$valheim_vehicles_rail_ui_pick_on_map_button");
    RailUI_ColStation = SafeLocalize("$valheim_vehicles_rail_ui_col_station");
    RailUI_ColDistance = SafeLocalize("$valheim_vehicles_rail_ui_col_distance");
    RailUI_ColAction = SafeLocalize("$valheim_vehicles_rail_ui_col_action");
    RailUI_NoConnectedStops = SafeLocalize("$valheim_vehicles_rail_ui_no_connected_stops");
    RailUI_NoMatchingConnectedStops = SafeLocalize("$valheim_vehicles_rail_ui_no_matching_connected_stops");
    RailUI_CurrentButton = SafeLocalize("$valheim_vehicles_rail_ui_current_button");
    RailUI_AddButton = SafeLocalize("$valheim_vehicles_rail_ui_add_button");
    RailUI_ErrorVehicleNoLongerExists = SafeLocalize("$valheim_vehicles_rail_ui_error_vehicle_no_longer_exists");
    RailUI_ErrorNoConnectedStopsAvailable = SafeLocalize("$valheim_vehicles_rail_ui_error_no_connected_stops_available");
    RailUI_MapSelectReplacementStopFormat = SafeLocalize("$valheim_vehicles_rail_ui_map_select_replacement_stop_format");
    RailUI_MapSelectAddStopFormat = SafeLocalize("$valheim_vehicles_rail_ui_map_select_add_stop_format");
    RailUI_MapSelectStopHint = SafeLocalize("$valheim_vehicles_rail_ui_map_select_stop_hint");
    RailUI_ErrorWorldMapTextureUnavailable = SafeLocalize("$valheim_vehicles_rail_ui_error_world_map_texture_unavailable");
    RailUI_DwellMinLabel = SafeLocalize("$valheim_vehicles_rail_ui_dwell_min_label");
    RailUI_DwellMaxLabel = SafeLocalize("$valheim_vehicles_rail_ui_dwell_max_label");
    RailUI_IdleOnButton = SafeLocalize("$valheim_vehicles_rail_ui_idle_on_button");
    RailUI_IdleOffButton = SafeLocalize("$valheim_vehicles_rail_ui_idle_off_button");
    RailUI_SaveButton = SafeLocalize("$valheim_vehicles_rail_ui_save_button");
    RailUI_ErrorDwellInvalidNumbers = SafeLocalize("$valheim_vehicles_rail_ui_error_dwell_invalid_numbers");
    RailUI_CancelButton = SafeLocalize("$valheim_vehicles_rail_ui_cancel_button");
    RailUI_AddConditionHeader = SafeLocalize("$valheim_vehicles_rail_ui_add_condition_header");
    RailUI_EditConditionHeaderFormat = SafeLocalize("$valheim_vehicles_rail_ui_edit_condition_header_format");
    RailUI_SelectConditionTypeHeader = SafeLocalize("$valheim_vehicles_rail_ui_select_condition_type_header");
    RailUI_ConfigureConditionHeaderFormat = SafeLocalize("$valheim_vehicles_rail_ui_configure_condition_header_format");
    RailUI_DurationLabelFormat = SafeLocalize("$valheim_vehicles_rail_ui_duration_label_format");
    RailUI_ExactSecondsLabel = SafeLocalize("$valheim_vehicles_rail_ui_exact_seconds_label");
    RailUI_ExactSecondsPlaceholder = SafeLocalize("$valheim_vehicles_rail_ui_exact_seconds_placeholder");
    RailUI_TimeWindowStartLabel = SafeLocalize("$valheim_vehicles_rail_ui_time_window_start_label");
    RailUI_TimeWindowEndLabel = SafeLocalize("$valheim_vehicles_rail_ui_time_window_end_label");
    RailUI_PresetDawnButton = SafeLocalize("$valheim_vehicles_rail_ui_preset_dawn_button");
    RailUI_PresetDayButton = SafeLocalize("$valheim_vehicles_rail_ui_preset_day_button");
    RailUI_PresetDuskButton = SafeLocalize("$valheim_vehicles_rail_ui_preset_dusk_button");
    RailUI_PresetNightButton = SafeLocalize("$valheim_vehicles_rail_ui_preset_night_button");
    RailUI_FillThresholdFormat = SafeLocalize("$valheim_vehicles_rail_ui_fill_threshold_format");
    RailUI_CurrentStopFormat = SafeLocalize("$valheim_vehicles_rail_ui_current_stop_format");
    RailUI_TargetStationFormat = SafeLocalize("$valheim_vehicles_rail_ui_target_station_format");
    RailUI_CurrentStopButton = SafeLocalize("$valheim_vehicles_rail_ui_current_stop_button");
    RailUI_ItemThresholdPickerTitle = SafeLocalize("$valheim_vehicles_rail_ui_item_threshold_picker_title");
    RailUI_OptionalItemFilterTitle = SafeLocalize("$valheim_vehicles_rail_ui_optional_item_filter_title");
    RailUI_ThresholdQuantityLabel = SafeLocalize("$valheim_vehicles_rail_ui_threshold_quantity_label");
    RailUI_SaveConditionButton = SafeLocalize("$valheim_vehicles_rail_ui_save_condition_button");
    RailUI_SavedPresetsHeader = SafeLocalize("$valheim_vehicles_rail_ui_saved_presets_header");
    RailUI_PresetNamePlaceholder = SafeLocalize("$valheim_vehicles_rail_ui_preset_name_placeholder");
    RailUI_SavePresetButton = SafeLocalize("$valheim_vehicles_rail_ui_save_preset_button");
    RailUI_NoSavedPresets = SafeLocalize("$valheim_vehicles_rail_ui_no_saved_presets");
    RailUI_PresetRowFormat = SafeLocalize("$valheim_vehicles_rail_ui_preset_row_format");
    RailUI_LoadButton = SafeLocalize("$valheim_vehicles_rail_ui_load_button");
    RailUI_StatusLoadedPresetUnreachableFormat = SafeLocalize("$valheim_vehicles_rail_ui_status_loaded_preset_unreachable_format");
    RailUI_ApplyButton = SafeLocalize("$valheim_vehicles_rail_ui_apply_button");
    RailUI_StationSyncPendingFormat = SafeLocalize("$valheim_vehicles_rail_ui_station_sync_pending_format");
    RailUI_RetrySyncRegisterButton = SafeLocalize("$valheim_vehicles_rail_ui_retry_sync_register_button");
    RailUI_RegisterStationButton = SafeLocalize("$valheim_vehicles_rail_ui_register_station_button");
    RailUI_StatusRequestedStationSync = SafeLocalize("$valheim_vehicles_rail_ui_status_requested_station_sync");
    RailUI_UnknownValue = SafeLocalize("$valheim_vehicles_rail_ui_unknown_value");
    RailUI_UnavailableValue = SafeLocalize("$valheim_vehicles_rail_ui_unavailable_value");
    RailUI_LocalStationNameFormat = SafeLocalize("$valheim_vehicles_rail_ui_local_station_name_format");
    RailUI_StationIdFormat = SafeLocalize("$valheim_vehicles_rail_ui_station_id_format");
    RailUI_WorldPositionFormat = SafeLocalize("$valheim_vehicles_rail_ui_world_position_format");
    RailUI_SyncedSnapshotStateFormat = SafeLocalize("$valheim_vehicles_rail_ui_synced_snapshot_state_format");
    RailUI_NoVehiclesSyncedYet = SafeLocalize("$valheim_vehicles_rail_ui_no_vehicles_synced_yet");
    RailUI_KnownSnapshotVehiclesHeader = SafeLocalize("$valheim_vehicles_rail_ui_known_snapshot_vehicles_header");
    RailUI_ColVehicle = SafeLocalize("$valheim_vehicles_rail_ui_col_vehicle");
    RailUI_ColRelativePosition = SafeLocalize("$valheim_vehicles_rail_ui_col_relative_position");
    RailUI_ColStatus = SafeLocalize("$valheim_vehicles_rail_ui_col_status");
    RailUI_ColActions = SafeLocalize("$valheim_vehicles_rail_ui_col_actions");
    RailUI_NoVehiclesInCurrentNetwork = SafeLocalize("$valheim_vehicles_rail_ui_no_vehicles_in_current_network");
    RailUI_NoMatchingVehicles = SafeLocalize("$valheim_vehicles_rail_ui_no_matching_vehicles");
    RailUI_DockHereButton = SafeLocalize("$valheim_vehicles_rail_ui_dock_here_button");
    RailUI_ScheduleButton = SafeLocalize("$valheim_vehicles_rail_ui_schedule_button");
    RailUI_SearchVehiclesPlaceholder = SafeLocalize("$valheim_vehicles_rail_ui_search_vehicles_placeholder");
    RailUI_SortByFormat = SafeLocalize("$valheim_vehicles_rail_ui_sort_by_format");
    RailUI_SortAsc = SafeLocalize("$valheim_vehicles_rail_ui_sort_asc");
    RailUI_SortDesc = SafeLocalize("$valheim_vehicles_rail_ui_sort_desc");
    RailUI_SendVehicleHeaderFormat = SafeLocalize("$valheim_vehicles_rail_ui_send_vehicle_header_format");
    RailUI_EitrPrefix = SafeLocalize("$valheim_vehicles_rail_ui_eitr_prefix");
    RailUI_ConfirmDisableScheduleSendFormat = SafeLocalize("$valheim_vehicles_rail_ui_confirm_disable_schedule_send_format");
    RailUI_DisableAndSendButton = SafeLocalize("$valheim_vehicles_rail_ui_disable_and_send_button");
    RailUI_NoReachableStationsInChain = SafeLocalize("$valheim_vehicles_rail_ui_no_reachable_stations_in_chain");
    RailUI_NoMatchingReachableStations = SafeLocalize("$valheim_vehicles_rail_ui_no_matching_reachable_stations");
    RailUI_ReturnSuffixFormat = SafeLocalize("$valheim_vehicles_rail_ui_return_suffix_format");
    RailUI_ReturnRouteDetailFormat = SafeLocalize("$valheim_vehicles_rail_ui_return_route_detail_format");
    RailUI_HopRouteDetailFormat = SafeLocalize("$valheim_vehicles_rail_ui_hop_route_detail_format");
    RailUI_ReturnButton = SafeLocalize("$valheim_vehicles_rail_ui_return_button");
    RailUI_SearchStationsShortPlaceholder = SafeLocalize("$valheim_vehicles_rail_ui_search_stations_short_placeholder");
    RailUI_ErrorNoReachableDestinations = SafeLocalize("$valheim_vehicles_rail_ui_error_no_reachable_destinations");
    RailUI_MapSelectDestinationHeaderFormat = SafeLocalize("$valheim_vehicles_rail_ui_map_select_destination_header_format");
    RailUI_MapSelectDestinationHint = SafeLocalize("$valheim_vehicles_rail_ui_map_select_destination_hint");
    RailUI_ErrorSelectedStationNoLongerExists = SafeLocalize("$valheim_vehicles_rail_ui_error_selected_station_no_longer_exists");
    RailUI_StatusConfirmScheduleOverrideFormat = SafeLocalize("$valheim_vehicles_rail_ui_status_confirm_schedule_override_format");
    RailUI_ErrorMinimapNotReady = SafeLocalize("$valheim_vehicles_rail_ui_error_minimap_not_ready");
    RailUI_CostFree = SafeLocalize("$valheim_vehicles_rail_ui_cost_free");
    RailUI_ErrorInventoryUnavailable = SafeLocalize("$valheim_vehicles_rail_ui_error_inventory_unavailable");
    StationBuilder_SortFormat = SafeLocalize("$valheim_vehicles_station_builder_sort_format");
    StationBuilder_TabBuild = SafeLocalize("$valheim_vehicles_station_builder_tab_build");
    StationBuilder_TabInfoPrefabs = SafeLocalize("$valheim_vehicles_station_builder_tab_info_prefabs");
    StationBuilder_TabSaveVehicle = SafeLocalize("$valheim_vehicles_station_builder_tab_save_vehicle");
    StationBuilder_TabScrap = SafeLocalize("$valheim_vehicles_station_builder_tab_scrap");
    StationBuilder_PinnedVehicleFormat = SafeLocalize("$valheim_vehicles_station_builder_pinned_vehicle_format");
    StationBuilder_Unpin = SafeLocalize("$valheim_vehicles_station_builder_unpin");
    StationBuilder_StatusUnpinningBlueprint = SafeLocalize("$valheim_vehicles_station_builder_status_unpinning_blueprint");
    StationBuilder_HologramModeFormat = SafeLocalize("$valheim_vehicles_station_builder_hologram_mode_format");
    StationBuilder_DoneBuildZone = SafeLocalize("$valheim_vehicles_station_builder_done_build_zone");
    StationBuilder_EditBuildZone = SafeLocalize("$valheim_vehicles_station_builder_edit_build_zone");
    StationBuilder_BuildZoneCoordsFormat = SafeLocalize("$valheim_vehicles_station_builder_build_zone_coords_format");
    StationBuilder_BuildZoneXMinus = SafeLocalize("$valheim_vehicles_station_builder_build_zone_x_minus");
    StationBuilder_BuildZoneXPlus = SafeLocalize("$valheim_vehicles_station_builder_build_zone_x_plus");
    StationBuilder_BuildZoneYMinus = SafeLocalize("$valheim_vehicles_station_builder_build_zone_y_minus");
    StationBuilder_BuildZoneYPlus = SafeLocalize("$valheim_vehicles_station_builder_build_zone_y_plus");
    StationBuilder_BuildZoneZMinus = SafeLocalize("$valheim_vehicles_station_builder_build_zone_z_minus");
    StationBuilder_BuildZoneZPlus = SafeLocalize("$valheim_vehicles_station_builder_build_zone_z_plus");
    StationBuilder_BuildZoneRotMinus = SafeLocalize("$valheim_vehicles_station_builder_build_zone_rot_minus");
    StationBuilder_BuildZoneRotPlus = SafeLocalize("$valheim_vehicles_station_builder_build_zone_rot_plus");
    StationBuilder_SpawnTypeWater = SafeLocalize("$valheim_vehicles_station_builder_spawn_type_water");
    StationBuilder_SpawnTypeLand = SafeLocalize("$valheim_vehicles_station_builder_spawn_type_land");
    StationBuilder_SpawnTypeRail = SafeLocalize("$valheim_vehicles_station_builder_spawn_type_rail");
    StationBuilder_SpawnTypeInherit = SafeLocalize("$valheim_vehicles_station_builder_spawn_type_inherit");
    StationBuilder_SpawnVehicleTypeFormat = SafeLocalize("$valheim_vehicles_station_builder_spawn_vehicle_type_format");
    StationBuilder_StatusSpawnVehicleTypeFormat = SafeLocalize("$valheim_vehicles_station_builder_status_spawn_vehicle_type_format");
    StationBuilder_PowerWithCoalFormat = SafeLocalize("$valheim_vehicles_station_builder_power_with_coal_format");
    StationBuilder_PowerEitrFormat = SafeLocalize("$valheim_vehicles_station_builder_power_eitr_format");
    StationBuilder_FabricatingProgressFormat = SafeLocalize("$valheim_vehicles_station_builder_fabricating_progress_format");
    StationBuilder_ScrappingWaitBeforeBuildFormat = SafeLocalize("$valheim_vehicles_station_builder_scrapping_wait_before_build_format");
    StationBuilder_BuildDisabledScrapping = SafeLocalize("$valheim_vehicles_station_builder_build_disabled_scrapping");
    StationBuilder_BuildVehicle = SafeLocalize("$valheim_vehicles_station_builder_build_vehicle");
    StationBuilder_BuildDisabledMissingResourcesAndPower = SafeLocalize("$valheim_vehicles_station_builder_build_disabled_missing_resources_and_power");
    StationBuilder_BuildDisabledMissingResources = SafeLocalize("$valheim_vehicles_station_builder_build_disabled_missing_resources");
    StationBuilder_BuildDisabledInsufficientPower = SafeLocalize("$valheim_vehicles_station_builder_build_disabled_insufficient_power");
    StationBuilder_StatusStartingFabrication = SafeLocalize("$valheim_vehicles_station_builder_status_starting_fabrication");
    StationBuilder_RequiredResourcesHeader = SafeLocalize("$valheim_vehicles_station_builder_required_resources_header");
    StationBuilder_SelectBlueprintPrompt = SafeLocalize("$valheim_vehicles_station_builder_select_blueprint_prompt");
    StationBuilder_CategoryLocal = SafeLocalize("$valheim_vehicles_station_builder_category_local");
    StationBuilder_CategoryPublic = SafeLocalize("$valheim_vehicles_station_builder_category_public");
    StationBuilder_CategoryMigrations = SafeLocalize("$valheim_vehicles_station_builder_category_migrations");
    StationBuilder_SearchSnapshotPlaceholder = SafeLocalize("$valheim_vehicles_station_builder_search_snapshot_placeholder");
    StationBuilder_NoSnapshotsRequireMigration = SafeLocalize("$valheim_vehicles_station_builder_no_snapshots_require_migration");
    StationBuilder_NoSavedSnapshotsFound = SafeLocalize("$valheim_vehicles_station_builder_no_saved_snapshots_found");
    StationBuilder_PiecesCountFormat = SafeLocalize("$valheim_vehicles_station_builder_pieces_count_format");
    StationBuilder_ErrorPrefixFormat = SafeLocalize("$valheim_vehicles_station_builder_error_prefix_format");
    StationBuilder_ErrorCouldNotMigrateSnapshot = SafeLocalize("$valheim_vehicles_station_builder_error_could_not_migrate_snapshot");
    StationBuilder_StatusPinningFormat = SafeLocalize("$valheim_vehicles_station_builder_status_pinning_format");
    StationBuilder_ErrorCouldNotLoadFormat = SafeLocalize("$valheim_vehicles_station_builder_error_could_not_load_format");
    StationBuilder_LoadingPublicSnapshots = SafeLocalize("$valheim_vehicles_station_builder_loading_public_snapshots");
    StationBuilder_RefreshPublicSnapshots = SafeLocalize("$valheim_vehicles_station_builder_refresh_public_snapshots");
    StationBuilder_NoPublicSnapshotsMatchSearch = SafeLocalize("$valheim_vehicles_station_builder_no_public_snapshots_match_search");
    StationBuilder_ErrorCouldNotLoadPublicSnapshotsFormat = SafeLocalize("$valheim_vehicles_station_builder_error_could_not_load_public_snapshots_format");
    StationBuilder_ErrorCouldNotDownloadSnapshot = SafeLocalize("$valheim_vehicles_station_builder_error_could_not_download_snapshot");
    StationBuilder_ErrorMissingModsFormat = SafeLocalize("$valheim_vehicles_station_builder_error_missing_mods_format");
    StationBuilder_ErrorCouldNotBuildFormat = SafeLocalize("$valheim_vehicles_station_builder_error_could_not_build_format");
    StationBuilder_ErrorCouldNotLoadRemoteSourcesFormat = SafeLocalize("$valheim_vehicles_station_builder_error_could_not_load_remote_sources_format");
    StationBuilder_InfoPinBlueprintPrompt = SafeLocalize("$valheim_vehicles_station_builder_info_pin_blueprint_prompt");
    StationBuilder_InfoPrefabsHeaderFormat = SafeLocalize("$valheim_vehicles_station_builder_info_prefabs_header_format");
    StationBuilder_StationNotLoaded = SafeLocalize("$valheim_vehicles_station_builder_station_not_loaded");
    StationBuilder_NoVehiclesInSaveRadius = SafeLocalize("$valheim_vehicles_station_builder_no_vehicles_in_save_radius");
    StationBuilder_SortDistance = SafeLocalize("$valheim_vehicles_station_builder_sort_distance");
    StationBuilder_SearchVehiclePlaceholder = SafeLocalize("$valheim_vehicles_station_builder_search_vehicle_placeholder");
    StationBuilder_NoVehiclesMatchSearch = SafeLocalize("$valheim_vehicles_station_builder_no_vehicles_match_search");
    StationBuilder_SelectedPrefix = SafeLocalize("$valheim_vehicles_station_builder_selected_prefix");
    StationBuilder_VehicleTypeFormat = SafeLocalize("$valheim_vehicles_station_builder_vehicle_type_format");
    StationBuilder_DistanceFromStationFormat = SafeLocalize("$valheim_vehicles_station_builder_distance_from_station_format");
    StationBuilder_SaveSnapshot = SafeLocalize("$valheim_vehicles_station_builder_save_snapshot");
    StationBuilder_ErrorVehicleIdNotSynced = SafeLocalize("$valheim_vehicles_station_builder_error_vehicle_id_not_synced");
    StationBuilder_StatusSavedFormat = SafeLocalize("$valheim_vehicles_station_builder_status_saved_format");
    StationBuilder_ErrorCouldNotSaveSnapshot = SafeLocalize("$valheim_vehicles_station_builder_error_could_not_save_snapshot");
    StationBuilder_ScrappingProgressFormat = SafeLocalize("$valheim_vehicles_station_builder_scrapping_progress_format");
    StationBuilder_ScrappingWaitBeforeAnother = SafeLocalize("$valheim_vehicles_station_builder_scrapping_wait_before_another");
    StationBuilder_FabricationWaitBeforeScrapFormat = SafeLocalize("$valheim_vehicles_station_builder_fabrication_wait_before_scrap_format");
    StationBuilder_NoVehiclesInScrapRadius = SafeLocalize("$valheim_vehicles_station_builder_no_vehicles_in_scrap_radius");
    StationBuilder_ScrapSlotsOkFormat = SafeLocalize("$valheim_vehicles_station_builder_scrap_slots_ok_format");
    StationBuilder_ScrapSlotsMissingFormat = SafeLocalize("$valheim_vehicles_station_builder_scrap_slots_missing_format");
    StationBuilder_PiecesAndStacksFormat = SafeLocalize("$valheim_vehicles_station_builder_pieces_and_stacks_format");
    StationBuilder_ConfirmScrapPromptFormat = SafeLocalize("$valheim_vehicles_station_builder_confirm_scrap_prompt_format");
    StationBuilder_ConfirmScrap = SafeLocalize("$valheim_vehicles_station_builder_confirm_scrap");
    StationBuilder_StatusStartingScrap = SafeLocalize("$valheim_vehicles_station_builder_status_starting_scrap");
    StationBuilder_Cancel = SafeLocalize("$valheim_vehicles_station_builder_cancel");
    LogisticsUI_Title = SafeLocalize("$valheim_vehicles_logistics_ui_title");
    LogisticsUI_TabRules = SafeLocalize("$valheim_vehicles_logistics_ui_tab_rules");
    LogisticsUI_TabPresets = SafeLocalize("$valheim_vehicles_logistics_ui_tab_presets");
    LogisticsUI_TabSettings = SafeLocalize("$valheim_vehicles_logistics_ui_tab_settings");
    LogisticsUI_Close = SafeLocalize("$valheim_vehicles_logistics_ui_close");
    LogisticsUI_PresetUnset = SafeLocalize("$valheim_vehicles_logistics_ui_preset_unset");
    LogisticsUI_PresetModifiedFormat = SafeLocalize("$valheim_vehicles_logistics_ui_preset_modified_format");
    LogisticsUI_PresetFormat = SafeLocalize("$valheim_vehicles_logistics_ui_preset_format");
    LogisticsUI_CrateTitleFormat = SafeLocalize("$valheim_vehicles_logistics_ui_crate_title_format");
    LogisticsUI_LoopFlaggedFormat = SafeLocalize("$valheim_vehicles_logistics_ui_loop_flagged_format");
    LogisticsUI_ClearAndResume = SafeLocalize("$valheim_vehicles_logistics_ui_clear_and_resume");
    LogisticsUI_StatusLoopFlagCleared = SafeLocalize("$valheim_vehicles_logistics_ui_status_loop_flag_cleared");
    LogisticsUI_SubTabPullFiltersActiveFormat = SafeLocalize("$valheim_vehicles_logistics_ui_sub_tab_pull_filters_active_format");
    LogisticsUI_SubTabPullFiltersFormat = SafeLocalize("$valheim_vehicles_logistics_ui_sub_tab_pull_filters_format");
    LogisticsUI_SubTabSupplyFiltersActiveFormat = SafeLocalize("$valheim_vehicles_logistics_ui_sub_tab_supply_filters_active_format");
    LogisticsUI_SubTabSupplyFiltersFormat = SafeLocalize("$valheim_vehicles_logistics_ui_sub_tab_supply_filters_format");
    LogisticsUI_SupplyModeOffHint = SafeLocalize("$valheim_vehicles_logistics_ui_supply_mode_off_hint");
    LogisticsUI_StatusSupplyAllOn = SafeLocalize("$valheim_vehicles_logistics_ui_status_supply_all_on");
    LogisticsUI_StatusSupplyAllOff = SafeLocalize("$valheim_vehicles_logistics_ui_status_supply_all_off");
    LogisticsUI_SupplyAllLabel = SafeLocalize("$valheim_vehicles_logistics_ui_supply_all_label");
    LogisticsUI_SupplyAllDescription = SafeLocalize("$valheim_vehicles_logistics_ui_supply_all_description");
    LogisticsUI_SupplyAllPausedRulesFormat = SafeLocalize("$valheim_vehicles_logistics_ui_supply_all_paused_rules_format");
    LogisticsUI_PickerHeaderSupply = SafeLocalize("$valheim_vehicles_logistics_ui_picker_header_supply");
    LogisticsUI_PickerHeaderRule = SafeLocalize("$valheim_vehicles_logistics_ui_picker_header_rule");
    LogisticsUI_ExportCap = SafeLocalize("$valheim_vehicles_logistics_ui_export_cap");
    LogisticsUI_Qty = SafeLocalize("$valheim_vehicles_logistics_ui_qty");
    LogisticsUI_AddUpdateSupplyRule = SafeLocalize("$valheim_vehicles_logistics_ui_add_update_supply_rule");
    LogisticsUI_AddUpdateRule = SafeLocalize("$valheim_vehicles_logistics_ui_add_update_rule");
    LogisticsUI_ErrorSelectItemFirst = SafeLocalize("$valheim_vehicles_logistics_ui_error_select_item_first");
    LogisticsUI_StatusRuleSavedFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_rule_saved_format");
    LogisticsUI_ActiveSupplyRulesFormat = SafeLocalize("$valheim_vehicles_logistics_ui_active_supply_rules_format");
    LogisticsUI_ActiveRulesFormat = SafeLocalize("$valheim_vehicles_logistics_ui_active_rules_format");
    LogisticsUI_NoSupplyRulesHint = SafeLocalize("$valheim_vehicles_logistics_ui_no_supply_rules_hint");
    LogisticsUI_NoItemRulesHint = SafeLocalize("$valheim_vehicles_logistics_ui_no_item_rules_hint");
    LogisticsUI_All = SafeLocalize("$valheim_vehicles_logistics_ui_all");
    LogisticsUI_SupplyRuleRowFormat = SafeLocalize("$valheim_vehicles_logistics_ui_supply_rule_row_format");
    LogisticsUI_RuleRowFormat = SafeLocalize("$valheim_vehicles_logistics_ui_rule_row_format");
    LogisticsUI_StatusRuleQtyUpdatedFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_rule_qty_updated_format");
    LogisticsUI_Remove = SafeLocalize("$valheim_vehicles_logistics_ui_remove");
    LogisticsUI_StatusRuleRemovedFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_rule_removed_format");
    LogisticsUI_CollectorSupplyHeader = SafeLocalize("$valheim_vehicles_logistics_ui_collector_supply_header");
    LogisticsUI_OnExportsPulledItems = SafeLocalize("$valheim_vehicles_logistics_ui_on_exports_pulled_items");
    LogisticsUI_Off = SafeLocalize("$valheim_vehicles_logistics_ui_off");
    LogisticsUI_ActAsSupplyCrateFormat = SafeLocalize("$valheim_vehicles_logistics_ui_act_as_supply_crate_format");
    LogisticsUI_DisableSupply = SafeLocalize("$valheim_vehicles_logistics_ui_disable_supply");
    LogisticsUI_EnableSupply = SafeLocalize("$valheim_vehicles_logistics_ui_enable_supply");
    LogisticsUI_On = SafeLocalize("$valheim_vehicles_logistics_ui_on");
    LogisticsUI_StatusActAsSupplyFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_act_as_supply_format");
    LogisticsUI_GroundPullFilterHeader = SafeLocalize("$valheim_vehicles_logistics_ui_ground_pull_filter_header");
    LogisticsUI_PullModeFormat = SafeLocalize("$valheim_vehicles_logistics_ui_pull_mode_format");
    LogisticsUI_AllowAll = SafeLocalize("$valheim_vehicles_logistics_ui_allow_all");
    LogisticsUI_StatusPullModeAllowAll = SafeLocalize("$valheim_vehicles_logistics_ui_status_pull_mode_allow_all");
    LogisticsUI_AllowList = SafeLocalize("$valheim_vehicles_logistics_ui_allow_list");
    LogisticsUI_StatusPullModeAllowList = SafeLocalize("$valheim_vehicles_logistics_ui_status_pull_mode_allow_list");
    LogisticsUI_ExcludeList = SafeLocalize("$valheim_vehicles_logistics_ui_exclude_list");
    LogisticsUI_StatusPullModeExcludeList = SafeLocalize("$valheim_vehicles_logistics_ui_status_pull_mode_exclude_list");
    LogisticsUI_AddFromCrate = SafeLocalize("$valheim_vehicles_logistics_ui_add_from_crate");
    LogisticsUI_StatusAddedFromCrateFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_added_from_crate_format");
    LogisticsUI_AddFromPlayerInv = SafeLocalize("$valheim_vehicles_logistics_ui_add_from_player_inv");
    LogisticsUI_StatusAddedFromPlayerInvFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_added_from_player_inv_format");
    LogisticsUI_ClearFilter = SafeLocalize("$valheim_vehicles_logistics_ui_clear_filter");
    LogisticsUI_StatusClearedPullFilter = SafeLocalize("$valheim_vehicles_logistics_ui_status_cleared_pull_filter");
    LogisticsUI_PickerHeaderPullFilter = SafeLocalize("$valheim_vehicles_logistics_ui_picker_header_pull_filter");
    LogisticsUI_AddToPullFilter = SafeLocalize("$valheim_vehicles_logistics_ui_add_to_pull_filter");
    LogisticsUI_StatusAddedPullFilterItemFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_added_pull_filter_item_format");
    LogisticsUI_StatusAlreadyInPullFilterFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_already_in_pull_filter_format");
    LogisticsUI_AddFromPresetHeader = SafeLocalize("$valheim_vehicles_logistics_ui_add_from_preset_header");
    LogisticsUI_PresetItemCountFormat = SafeLocalize("$valheim_vehicles_logistics_ui_preset_item_count_format");
    LogisticsUI_AddPresetToPullFilter = SafeLocalize("$valheim_vehicles_logistics_ui_add_preset_to_pull_filter");
    LogisticsUI_StatusAddedFromPresetFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_added_from_preset_format");
    LogisticsUI_PullFilterItemsHeaderFormat = SafeLocalize("$valheim_vehicles_logistics_ui_pull_filter_items_header_format");
    LogisticsUI_AllowListEmptyHint = SafeLocalize("$valheim_vehicles_logistics_ui_allow_list_empty_hint");
    LogisticsUI_NoPullFilterItemsHint = SafeLocalize("$valheim_vehicles_logistics_ui_no_pull_filter_items_hint");
    LogisticsUI_StatusRemovedPullFilterItemFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_removed_pull_filter_item_format");
    LogisticsUI_SavePresetHeader = SafeLocalize("$valheim_vehicles_logistics_ui_save_preset_header");
    LogisticsUI_PresetNamePlaceholder = SafeLocalize("$valheim_vehicles_logistics_ui_preset_name_placeholder");
    LogisticsUI_ScopeLocal = SafeLocalize("$valheim_vehicles_logistics_ui_scope_local");
    LogisticsUI_ScopeWorldSynced = SafeLocalize("$valheim_vehicles_logistics_ui_scope_world_synced");
    LogisticsUI_SaveNew = SafeLocalize("$valheim_vehicles_logistics_ui_save_new");
    LogisticsUI_ForkedFromPresetFormat = SafeLocalize("$valheim_vehicles_logistics_ui_forked_from_preset_format");
    LogisticsUI_UpdateLinkedPreset = SafeLocalize("$valheim_vehicles_logistics_ui_update_linked_preset");
    LogisticsUI_Detach = SafeLocalize("$valheim_vehicles_logistics_ui_detach");
    LogisticsUI_StatusDetachedPreset = SafeLocalize("$valheim_vehicles_logistics_ui_status_detached_preset");
    LogisticsUI_Local = SafeLocalize("$valheim_vehicles_logistics_ui_local");
    LogisticsUI_WorldSynced = SafeLocalize("$valheim_vehicles_logistics_ui_world_synced");
    LogisticsUI_AvailablePresetsFormat = SafeLocalize("$valheim_vehicles_logistics_ui_available_presets_format");
    LogisticsUI_ScopeTagWorld = SafeLocalize("$valheim_vehicles_logistics_ui_scope_tag_world");
    LogisticsUI_ScopeTagLocal = SafeLocalize("$valheim_vehicles_logistics_ui_scope_tag_local");
    LogisticsUI_PresetRowFormat = SafeLocalize("$valheim_vehicles_logistics_ui_preset_row_format");
    LogisticsUI_ApplySupply = SafeLocalize("$valheim_vehicles_logistics_ui_apply_supply");
    LogisticsUI_Apply = SafeLocalize("$valheim_vehicles_logistics_ui_apply");
    LogisticsUI_StatusAppliedPresetFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_applied_preset_format");
    LogisticsUI_AddPullFilterShort = SafeLocalize("$valheim_vehicles_logistics_ui_add_pull_filter_short");
    LogisticsUI_Delete = SafeLocalize("$valheim_vehicles_logistics_ui_delete");
    LogisticsUI_StatusDeletedPresetFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_deleted_preset_format");
    LogisticsUI_SettingsHeader = SafeLocalize("$valheim_vehicles_logistics_ui_settings_header");
    LogisticsUI_LogisticsActiveFormat = SafeLocalize("$valheim_vehicles_logistics_ui_logistics_active_format");
    LogisticsUI_Disable = SafeLocalize("$valheim_vehicles_logistics_ui_disable");
    LogisticsUI_Enable = SafeLocalize("$valheim_vehicles_logistics_ui_enable");
    LogisticsUI_StatusCrateEnabled = SafeLocalize("$valheim_vehicles_logistics_ui_status_crate_enabled");
    LogisticsUI_StatusCrateDisabled = SafeLocalize("$valheim_vehicles_logistics_ui_status_crate_disabled");
    LogisticsUI_ChannelIdLabel = SafeLocalize("$valheim_vehicles_logistics_ui_channel_id_label");
    LogisticsUI_ApplyChannel = SafeLocalize("$valheim_vehicles_logistics_ui_apply_channel");
    LogisticsUI_StatusChannelSetFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_channel_set_format");
    LogisticsUI_RadiusCustomFormat = SafeLocalize("$valheim_vehicles_logistics_ui_radius_custom_format");
    LogisticsUI_RadiusDefaultFormat = SafeLocalize("$valheim_vehicles_logistics_ui_radius_default_format");
    LogisticsUI_TransferRadiusFormat = SafeLocalize("$valheim_vehicles_logistics_ui_transfer_radius_format");
    LogisticsUI_StatusRadiusSetFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_radius_set_format");
    LogisticsUI_Default = SafeLocalize("$valheim_vehicles_logistics_ui_default");
    LogisticsUI_StatusRadiusReset = SafeLocalize("$valheim_vehicles_logistics_ui_status_radius_reset");
    LogisticsUI_HideRing = SafeLocalize("$valheim_vehicles_logistics_ui_hide_ring");
    LogisticsUI_ShowRing = SafeLocalize("$valheim_vehicles_logistics_ui_show_ring");
    LogisticsUI_DockedOnly = SafeLocalize("$valheim_vehicles_logistics_ui_docked_only");
    LogisticsUI_ProximitySync = SafeLocalize("$valheim_vehicles_logistics_ui_proximity_sync");
    LogisticsUI_InheritDefaultFormat = SafeLocalize("$valheim_vehicles_logistics_ui_inherit_default_format");
    LogisticsUI_OnlyWhenDocked = SafeLocalize("$valheim_vehicles_logistics_ui_only_when_docked");
    LogisticsUI_ProximitySyncAlways = SafeLocalize("$valheim_vehicles_logistics_ui_proximity_sync_always");
    LogisticsUI_VehicleSyncModeFormat = SafeLocalize("$valheim_vehicles_logistics_ui_vehicle_sync_mode_format");
    LogisticsUI_CycleMode = SafeLocalize("$valheim_vehicles_logistics_ui_cycle_mode");
    LogisticsUI_StatusSyncModeUpdated = SafeLocalize("$valheim_vehicles_logistics_ui_status_sync_mode_updated");
    LogisticsUI_CustomTag = SafeLocalize("$valheim_vehicles_logistics_ui_custom_tag");
    LogisticsUI_DefaultTag = SafeLocalize("$valheim_vehicles_logistics_ui_default_tag");
    LogisticsUI_ProximityDwellFormat = SafeLocalize("$valheim_vehicles_logistics_ui_proximity_dwell_format");
    LogisticsUI_StatusDwellSetFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_dwell_set_format");
    LogisticsUI_StatusDwellReset = SafeLocalize("$valheim_vehicles_logistics_ui_status_dwell_reset");
    LogisticsUI_TransferRateFormat = SafeLocalize("$valheim_vehicles_logistics_ui_transfer_rate_format");
    LogisticsUI_MinusStack = SafeLocalize("$valheim_vehicles_logistics_ui_minus_stack");
    LogisticsUI_StatusStacksSetFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_stacks_set_format");
    LogisticsUI_PlusStack = SafeLocalize("$valheim_vehicles_logistics_ui_plus_stack");
    LogisticsUI_StatusIntervalSetFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_interval_set_format");
    LogisticsUI_SameVehicleSyncFormat = SafeLocalize("$valheim_vehicles_logistics_ui_same_vehicle_sync_format");
    LogisticsUI_StatusSameVehicleUpdated = SafeLocalize("$valheim_vehicles_logistics_ui_status_same_vehicle_updated");
    LogisticsUI_ResetAllOverrides = SafeLocalize("$valheim_vehicles_logistics_ui_reset_all_overrides");
    LogisticsUI_StatusOverridesReset = SafeLocalize("$valheim_vehicles_logistics_ui_status_overrides_reset");
    LogisticsUI_DefaultPresetNameFormat = SafeLocalize("$valheim_vehicles_logistics_ui_default_preset_name_format");
    LogisticsUI_StatusSavedPresetFormat = SafeLocalize("$valheim_vehicles_logistics_ui_status_saved_preset_format");
    LogisticsUI_PickerDefaultHeader = SafeLocalize("$valheim_vehicles_logistics_ui_picker_default_header");
    LogisticsUI_PickerAnyItem = SafeLocalize("$valheim_vehicles_logistics_ui_picker_any_item");
    LogisticsUI_PickerNone = SafeLocalize("$valheim_vehicles_logistics_ui_picker_none");
    LogisticsUI_PickerSelectedItemFormat = SafeLocalize("$valheim_vehicles_logistics_ui_picker_selected_item_format");
    LogisticsUI_PickerSelectedWithReserveFormat = SafeLocalize("$valheim_vehicles_logistics_ui_picker_selected_with_reserve_format");
    LogisticsUI_PickerSelectedWithQtyFormat = SafeLocalize("$valheim_vehicles_logistics_ui_picker_selected_with_qty_format");
    LogisticsUI_PickerSelectFromInventoryFormat = SafeLocalize("$valheim_vehicles_logistics_ui_picker_select_from_inventory_format");
    LogisticsUI_PickerHideInventory = SafeLocalize("$valheim_vehicles_logistics_ui_picker_hide_inventory");
    LogisticsUI_PickerShowAllFormat = SafeLocalize("$valheim_vehicles_logistics_ui_picker_show_all_format");
    LogisticsUI_PickerInventoryEmpty = SafeLocalize("$valheim_vehicles_logistics_ui_picker_inventory_empty");
    LogisticsUI_PickerSearchItemsLabel = SafeLocalize("$valheim_vehicles_logistics_ui_picker_search_items_label");
    LogisticsUI_PickerSearchPlaceholder = SafeLocalize("$valheim_vehicles_logistics_ui_picker_search_placeholder");
    LogisticsUI_PickerSearchResultFormat = SafeLocalize("$valheim_vehicles_logistics_ui_picker_search_result_format");
    LogisticsUI_PickerSelect = SafeLocalize("$valheim_vehicles_logistics_ui_picker_select");
    PowerUI_DefaultPieceLabel = SafeLocalize("$valheim_vehicles_power_ui_default_piece_label");
    PowerUI_TitleFormat = SafeLocalize("$valheim_vehicles_power_ui_title_format");
    PowerUI_Title = SafeLocalize("$valheim_vehicles_power_ui_title");
    PowerUI_Close = SafeLocalize("$valheim_vehicles_power_ui_close");
    PowerUI_TabSettings = SafeLocalize("$valheim_vehicles_power_ui_tab_settings");
    PowerUI_TabDebugger = SafeLocalize("$valheim_vehicles_power_ui_tab_debugger");
    PowerUI_PieceNoLongerValid = SafeLocalize("$valheim_vehicles_power_ui_piece_no_longer_valid");
    PowerUI_ScopeVehicle = SafeLocalize("$valheim_vehicles_power_ui_scope_vehicle");
    PowerUI_ScopeBase = SafeLocalize("$valheim_vehicles_power_ui_scope_base");
    PowerUI_ScopeFormat = SafeLocalize("$valheim_vehicles_power_ui_scope_format");
    PowerUI_SharingModeLabel = SafeLocalize("$valheim_vehicles_power_ui_sharing_mode_label");
    PowerUI_ModeInternalSelected = SafeLocalize("$valheim_vehicles_power_ui_mode_internal_selected");
    PowerUI_ModeInternalUnselected = SafeLocalize("$valheim_vehicles_power_ui_mode_internal_unselected");
    PowerUI_ModeSharedSelected = SafeLocalize("$valheim_vehicles_power_ui_mode_shared_selected");
    PowerUI_ModeSharedUnselected = SafeLocalize("$valheim_vehicles_power_ui_mode_shared_unselected");
    PowerUI_ModeInternalHint = SafeLocalize("$valheim_vehicles_power_ui_mode_internal_hint");
    PowerUI_ModeSharedHint = SafeLocalize("$valheim_vehicles_power_ui_mode_shared_hint");
    PowerUI_ChannelLabel = SafeLocalize("$valheim_vehicles_power_ui_channel_label");
    PowerUI_ChannelPlaceholder = SafeLocalize("$valheim_vehicles_power_ui_channel_placeholder");
    PowerUI_ResetDefault = SafeLocalize("$valheim_vehicles_power_ui_reset_default");
    PowerUI_SaveSettings = SafeLocalize("$valheim_vehicles_power_ui_save_settings");
    PowerUI_DemandHistoryHeader = SafeLocalize("$valheim_vehicles_power_ui_demand_history_header");
    PowerUI_ColTime = SafeLocalize("$valheim_vehicles_power_ui_col_time");
    PowerUI_ColEvent = SafeLocalize("$valheim_vehicles_power_ui_col_event");
    PowerUI_ColDemand = SafeLocalize("$valheim_vehicles_power_ui_col_demand");
    PowerUI_ColSupply = SafeLocalize("$valheim_vehicles_power_ui_col_supply");
    PowerUI_ColStatus = SafeLocalize("$valheim_vehicles_power_ui_col_status");
    PowerUI_NoDemandEvents = SafeLocalize("$valheim_vehicles_power_ui_no_demand_events");
    PowerUI_ErrorPieceInvalid = SafeLocalize("$valheim_vehicles_power_ui_error_piece_invalid");
    PowerUI_ErrorChannelTooLong = SafeLocalize("$valheim_vehicles_power_ui_error_channel_too_long");
    PowerUI_StatusSaved = SafeLocalize("$valheim_vehicles_power_ui_status_saved");
    PowerUI_ErrorFormat = SafeLocalize("$valheim_vehicles_power_ui_error_format");
    HarnessUI_VehicleDistanceLabelFormat = SafeLocalize("$valheim_vehicles_harness_ui_vehicle_distance_label_format");
    HarnessUI_MaxDistanceLabelFormat = SafeLocalize("$valheim_vehicles_harness_ui_max_distance_label_format");
    HarnessUI_Title = SafeLocalize("$valheim_vehicles_harness_ui_title");
    HarnessUI_BounceToggleLabel = SafeLocalize("$valheim_vehicles_harness_ui_bounce_toggle_label");
    HarnessUI_Save = SafeLocalize("$valheim_vehicles_harness_ui_save");
    HarnessUI_Close = SafeLocalize("$valheim_vehicles_harness_ui_close");
    HarnessUI_ErrorUnavailable = SafeLocalize("$valheim_vehicles_harness_ui_error_unavailable");
    HarnessUI_StatusSaved = SafeLocalize("$valheim_vehicles_harness_ui_status_saved");
    GuiList_SearchPlaceholder = SafeLocalize("$valheim_vehicles_gui_list_search_placeholder");
    RailMap_TitlePickStation = SafeLocalize("$valheim_vehicles_rail_map_title_pick_station");
    RailMap_TitlePickRoute = SafeLocalize("$valheim_vehicles_rail_map_title_pick_route");
    RailMap_TitleViewOnly = SafeLocalize("$valheim_vehicles_rail_map_title_view_only");
    RailMap_HintPickStation = SafeLocalize("$valheim_vehicles_rail_map_hint_pick_station");
    RailMap_HintPickRoute = SafeLocalize("$valheim_vehicles_rail_map_hint_pick_route");
    RailMap_HintViewOnly = SafeLocalize("$valheim_vehicles_rail_map_hint_view_only");
    RailMap_Title = SafeLocalize("$valheim_vehicles_rail_map_title");
    RailMap_Center = SafeLocalize("$valheim_vehicles_rail_map_center");
    RailMap_Close = SafeLocalize("$valheim_vehicles_rail_map_close");
    RailMap_TogglePylonsOn = SafeLocalize("$valheim_vehicles_rail_map_toggle_pylons_on");
    RailMap_TogglePylonsOff = SafeLocalize("$valheim_vehicles_rail_map_toggle_pylons_off");
    WaterZoneUI_Title = SafeLocalize("$valheim_vehicles_water_zone_ui_title");
    WaterZoneUI_ActiveMasksHeader = SafeLocalize("$valheim_vehicles_water_zone_ui_active_masks_header");
    WaterZoneUI_EditingPlaceholder = SafeLocalize("$valheim_vehicles_water_zone_ui_editing_placeholder");
    WaterZoneUI_DeleteMask = SafeLocalize("$valheim_vehicles_water_zone_ui_delete_mask");
    WaterZoneUI_Close = SafeLocalize("$valheim_vehicles_water_zone_ui_close");
    WaterZoneUI_CloseAndHideMasks = SafeLocalize("$valheim_vehicles_water_zone_ui_close_and_hide_masks");
    WaterZoneUI_NoActiveMasks = SafeLocalize("$valheim_vehicles_water_zone_ui_no_active_masks");
    WaterZoneUI_ErrorMaskMissing = SafeLocalize("$valheim_vehicles_water_zone_ui_error_mask_missing");
    WaterZoneUI_ErrorUpdateFailed = SafeLocalize("$valheim_vehicles_water_zone_ui_error_update_failed");
    WaterZoneUI_ErrorDeleteFailed = SafeLocalize("$valheim_vehicles_water_zone_ui_error_delete_failed");
    WaterZoneUI_StatusSaved = SafeLocalize("$valheim_vehicles_water_zone_ui_status_saved");
    WaterZoneUI_EditingFormat = SafeLocalize("$valheim_vehicles_water_zone_ui_editing_format");
    WaterZoneUI_ActiveBadgeFormat = SafeLocalize("$valheim_vehicles_water_zone_ui_active_badge_format");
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
      UpdateStationMapTranslations();
      UpdateGuiPanelTranslations();
    }
    catch (Exception e)
    {
      LoggerProvider.LogWarning($"Problem while registering ModTranslations this call was likely too early.  \n{e}");
      CurrentLocalizeLanguage = "";
    }
  }
}