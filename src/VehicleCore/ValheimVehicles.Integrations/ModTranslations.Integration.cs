using System;
using System.Diagnostics.CodeAnalysis;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts.Validation;
using Zolantris.ModUtils;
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
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance anchor translations loader.")]
  private static void UpdateAnchorTranslations()
  {




    AnchorPrefab_anchoredText =
      SafeLocalize("$valheim_vehicles_anchor_state_anchored");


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
    MechanismMode_FireCannonGroup = SafeLocalize("$valheim_vehicles_mechanism_mode_fire_cannon_group");

    DockingMessages_NotAttachedToVehicle = SafeLocalize("$valheim_vehicles_vehicle_dock_messages_not_attached_to_vehicle");
    DockingMessages_NoVehicleToDockFound = SafeLocalize("$valheim_vehicles_vehicle_dock_messages_no_dockable_vehicle_found");
    DockingMessages_Undocked = SafeLocalize("$valheim_vehicles_vehicle_dock_messages_undock_success");
    DockingMessages_Docked = SafeLocalize("$valheim_vehicles_vehicle_dock_messages_dock_success");
    Switch_MultiSwivelHoverFormat = SafeLocalize("$valheim_vehicles_switch_multi_swivel_hover_format") ?? Switch_MultiSwivelHoverFormat;
    Switch_PartialPowerStatusFormat = SafeLocalize("$valheim_vehicles_switch_partial_power_status_format") ?? Switch_PartialPowerStatusFormat;
    Switch_NoPowerSingleSwivel = SafeLocalize("$valheim_vehicles_switch_no_power_single_swivel") ?? Switch_NoPowerSingleSwivel;
    Switch_NoPowerMultiSwivel = SafeLocalize("$valheim_vehicles_switch_no_power_multi_swivel") ?? Switch_NoPowerMultiSwivel;
    Switch_PartialPowerActivatedFormat = SafeLocalize("$valheim_vehicles_switch_partial_power_activated_format") ?? Switch_PartialPowerActivatedFormat;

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


  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance cannon translations loader.")]
  private static void UpdateVehicleCannonTranslations()
  {
    VehicleCannon_FireCannons = SafeLocalize("$valheim_vehicles_cannons_fire");
    VehicleCannon_FireCannonGroup = SafeLocalize("$valheim_vehicles_cannons_fire_group");
    VehicleCannon_ToggleAutoFire = SafeLocalize("$valheim_vehicles_cannons_toggle_auto_fire");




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

    Swivel_TriggerModeLabel = SafeLocalize("$valheim_vehicles_swivel_trigger_mode_label") ?? Swivel_TriggerModeLabel;
    Swivel_TriggerModeSyncAll = SafeLocalize("$valheim_vehicles_swivel_trigger_mode_sync_all") ?? Swivel_TriggerModeSyncAll;
    Swivel_TriggerModeToggleCurrent = SafeLocalize("$valheim_vehicles_swivel_trigger_mode_toggle_current") ?? Swivel_TriggerModeToggleCurrent;
    Swivel_TriggerModeCustomPerSwivel = SafeLocalize("$valheim_vehicles_swivel_trigger_mode_custom_per_swivel") ?? Swivel_TriggerModeCustomPerSwivel;
    Swivel_TriggerModeSyncAllDesc = SafeLocalize("$valheim_vehicles_swivel_trigger_mode_sync_all_desc") ?? Swivel_TriggerModeSyncAllDesc;
    Swivel_TriggerModeToggleCurrentDesc = SafeLocalize("$valheim_vehicles_swivel_trigger_mode_toggle_current_desc") ?? Swivel_TriggerModeToggleCurrentDesc;
    Swivel_TriggerModeCustomPerSwivelDesc = SafeLocalize("$valheim_vehicles_swivel_trigger_mode_custom_per_swivel_desc") ?? Swivel_TriggerModeCustomPerSwivelDesc;
    Swivel_TargetModeStartToEnd = SafeLocalize("$valheim_vehicles_swivel_target_mode_start_to_end") ?? Swivel_TargetModeStartToEnd;
    Swivel_TargetModeEndToStart = SafeLocalize("$valheim_vehicles_swivel_target_mode_end_to_start") ?? Swivel_TargetModeEndToStart;
    Swivel_TargetModeToggle = SafeLocalize("$valheim_vehicles_swivel_target_mode_toggle") ?? Swivel_TargetModeToggle;
    Swivel_TargetModeForceEnd = SafeLocalize("$valheim_vehicles_swivel_target_mode_force_end") ?? Swivel_TargetModeForceEnd;
    Swivel_TargetModeForceStart = SafeLocalize("$valheim_vehicles_swivel_target_mode_force_start") ?? Swivel_TargetModeForceStart;
    Swivel_ConnectButton = SafeLocalize("$valheim_vehicles_swivel_connect_button") ?? Swivel_ConnectButton;
    Swivel_ConnectedButton = SafeLocalize("$valheim_vehicles_swivel_connected_button") ?? Swivel_ConnectedButton;
    Swivel_ClearAllConnections = SafeLocalize("$valheim_vehicles_swivel_clear_all_connections") ?? Swivel_ClearAllConnections;
    Swivel_EditingSwivelLabel = SafeLocalize("$valheim_vehicles_swivel_editing_swivel_label") ?? Swivel_EditingSwivelLabel;
    Swivel_MultiConnectionSummaryFormat = SafeLocalize("$valheim_vehicles_swivel_multi_connection_summary_format") ?? Swivel_MultiConnectionSummaryFormat;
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
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Localization.instance GUI panel translations loader.")]
  private static void UpdateGuiPanelTranslations()
  {
    RailUI_CloseButton = SafeLocalize("$valheim_vehicles_rail_ui_close_button");
    RailUI_TitleStation = SafeLocalize("$valheim_vehicles_rail_ui_title_station");
    RailUI_TabOverview = SafeLocalize("$valheim_vehicles_rail_ui_tab_overview");
    RailUI_TabBuilder = SafeLocalize("$valheim_vehicles_rail_ui_tab_builder");
    RailUI_StationLabelFormat = SafeLocalize("$valheim_vehicles_rail_ui_station_label_format");
    RailUI_StationNamePlaceholder = SafeLocalize("$valheim_vehicles_rail_ui_station_name_placeholder");
    RailUI_RenameButton = SafeLocalize("$valheim_vehicles_rail_ui_rename_button");
    RailUI_BoardingDockOffset = SafeLocalize("$valheim_vehicles_rail_ui_boarding_dock_offset");
    RailUI_DockVehicleRotationFormat = SafeLocalize("$valheim_vehicles_rail_ui_dock_vehicle_rotation_format");
    RailUI_ResetButton = SafeLocalize("$valheim_vehicles_rail_ui_reset_button");
    LogisticsUI_Qty = SafeLocalize("$valheim_vehicles_logistics_ui_qty");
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
    StationUI_OpenVehicleStationHover = SafeLocalize("$valheim_vehicles_station_ui_open_vehicle_station_hover");
    StationUI_OpenRailNetworkHover = SafeLocalize("$valheim_vehicles_station_ui_open_rail_network_hover");
    StationUI_ConnectedLinesFormat = SafeLocalize("$valheim_vehicles_station_ui_connected_lines_format");
    StationUI_PowerFreePower = SafeLocalize("$valheim_vehicles_station_ui_power_free_power");
    StationUI_PowerNetworkFormat = SafeLocalize("$valheim_vehicles_station_ui_power_network_format");
    StationUI_PowerNoNetwork = SafeLocalize("$valheim_vehicles_station_ui_power_no_network");
    StationUI_ApplyButton = SafeLocalize("$valheim_vehicles_station_ui_apply_button");
    StationUI_OpenVehiclePanelButton = SafeLocalize("$valheim_vehicles_station_ui_open_vehicle_panel_button");
    StationUI_StatusSaved = SafeLocalize("$valheim_vehicles_station_ui_status_saved");
    StationUI_ErrorStationUnavailable = SafeLocalize("$valheim_vehicles_station_ui_error_station_unavailable");
    StationUI_ErrorEmptyName = SafeLocalize("$valheim_vehicles_station_ui_error_empty_name");
    StationUI_ErrorInvalidDockOffset = SafeLocalize("$valheim_vehicles_station_ui_error_invalid_dock_offset");
    StationUI_HintInstallTools = SafeLocalize("$valheim_vehicles_station_ui_hint_install_tools");
    StationUI_HintInstallRails = SafeLocalize("$valheim_vehicles_station_ui_hint_install_rails");
    StationUI_TabVehicles = SafeLocalize("$valheim_vehicles_station_ui_tab_vehicles");
    StationUI_SearchVehiclesPlaceholder = SafeLocalize("$valheim_vehicles_station_ui_search_vehicles_placeholder");
    StationUI_NoVehiclesFound = SafeLocalize("$valheim_vehicles_station_ui_no_vehicles_found");
    StationUI_DockHereButton = SafeLocalize("$valheim_vehicles_station_ui_dock_here_button");
    BinaryUI_Title = SafeLocalize("$valheim_vehicles_binary_ui_title");
    BinaryUI_SearchPlaceholder = SafeLocalize("$valheim_vehicles_binary_ui_search_placeholder");
    BinaryUI_SortTree = SafeLocalize("$valheim_vehicles_binary_ui_sort_tree");
    BinaryUI_SortName = SafeLocalize("$valheim_vehicles_binary_ui_sort_name");
    BinaryUI_SortRequirement = SafeLocalize("$valheim_vehicles_binary_ui_sort_requirement");
    BinaryUI_SortVersion = SafeLocalize("$valheim_vehicles_binary_ui_sort_version");
    BinaryUI_SortStatus = SafeLocalize("$valheim_vehicles_binary_ui_sort_status");
    BinaryUI_ColName = SafeLocalize("$valheim_vehicles_binary_ui_col_name");
    BinaryUI_ColRequirement = SafeLocalize("$valheim_vehicles_binary_ui_col_requirement");
    BinaryUI_ColVersion = SafeLocalize("$valheim_vehicles_binary_ui_col_version");
    BinaryUI_ColStatus = SafeLocalize("$valheim_vehicles_binary_ui_col_status");
    BinaryUI_ColDetails = SafeLocalize("$valheim_vehicles_binary_ui_col_details");
    BinaryUI_SeeDetails = SafeLocalize("$valheim_vehicles_binary_ui_see_details");
    BinaryUI_HideDetails = SafeLocalize("$valheim_vehicles_binary_ui_hide_details");
    BinaryUI_CopyMermaid = SafeLocalize("$valheim_vehicles_binary_ui_copy_mermaid");
    BinaryUI_MermaidCopied = SafeLocalize("$valheim_vehicles_binary_ui_mermaid_copied");
    BinaryUI_ViewDiagram = SafeLocalize("$valheim_vehicles_binary_ui_view_diagram");
    BinaryUI_ViewTable = SafeLocalize("$valheim_vehicles_binary_ui_view_table");
    BinaryUI_DiagramHint = SafeLocalize("$valheim_vehicles_binary_ui_diagram_hint");
    BinaryUI_DiagramStatusDetected = SafeLocalize("$valheim_vehicles_binary_ui_diagram_status_detected");
    BinaryUI_DiagramStatusOutdated = SafeLocalize("$valheim_vehicles_binary_ui_diagram_status_outdated");
    BinaryUI_DiagramStatusNotAdded = SafeLocalize("$valheim_vehicles_binary_ui_diagram_status_not_added");
    BinaryUI_DiagramStatusMissing = SafeLocalize("$valheim_vehicles_binary_ui_diagram_status_missing");
    BinaryUI_DiagramStatusBroken = SafeLocalize("$valheim_vehicles_binary_ui_diagram_status_broken");
    BinaryUI_DiagramLegendDetected = SafeLocalize("$valheim_vehicles_binary_ui_diagram_legend_detected");
    BinaryUI_DiagramLegendOutdated = SafeLocalize("$valheim_vehicles_binary_ui_diagram_legend_outdated");
    BinaryUI_DiagramLegendNotAdded = SafeLocalize("$valheim_vehicles_binary_ui_diagram_legend_not_added");
    BinaryUI_DiagramLegendMissing = SafeLocalize("$valheim_vehicles_binary_ui_diagram_legend_missing");
    BinaryUI_DiagramLegendBroken = SafeLocalize("$valheim_vehicles_binary_ui_diagram_legend_broken");
    BinaryUI_DiagramTreeBreakBanner = SafeLocalize("$valheim_vehicles_binary_ui_diagram_tree_break_banner");
    BinaryUI_DiagramTreeBreakNeeds = SafeLocalize("$valheim_vehicles_binary_ui_diagram_tree_break_needs");
    BinaryUI_ViewReadme = SafeLocalize("$valheim_vehicles_binary_ui_view_readme");
    BinaryUI_CloseReadme = SafeLocalize("$valheim_vehicles_binary_ui_close_readme");
    BinaryUI_BackToReadme = SafeLocalize("$valheim_vehicles_binary_ui_back_to_readme");
    BinaryUI_RequiredDepsLabel = SafeLocalize("$valheim_vehicles_binary_ui_required_deps_label");
    BinaryUI_NoDeps = SafeLocalize("$valheim_vehicles_binary_ui_no_deps");
    BinaryUI_EmptyState = SafeLocalize("$valheim_vehicles_binary_ui_empty_state");
    ModDocs_TableTitle = SafeLocalize("$valheim_vehicles_mod_docs_table_title");
    ModDocs_ColMod = SafeLocalize("$valheim_vehicles_mod_docs_col_mod");
    ModDocs_ColReadme = SafeLocalize("$valheim_vehicles_mod_docs_col_readme");
    ModDocs_ReadmeAvailable = SafeLocalize("$valheim_vehicles_mod_docs_readme_available");
    ModDocs_ReadmeMissing = SafeLocalize("$valheim_vehicles_mod_docs_readme_missing");
    ModDocs_BackToReadme = SafeLocalize("$valheim_vehicles_mod_docs_back_to_readme");

    // Unified Vehicle Docking
    DockClamp_Name = SafeLocalize("$valheim_vehicles_dock_clamp_name");
    DockClamp_VehicleRole = SafeLocalize("$valheim_vehicles_dock_clamp_vehicle_role");
    DockClamp_StationRole = SafeLocalize("$valheim_vehicles_dock_clamp_station_role");
    DockClamp_InteractDock = SafeLocalize("$valheim_vehicles_dock_clamp_interact_dock");
    DockClamp_InteractRelease = SafeLocalize("$valheim_vehicles_dock_clamp_interact_release");
    DockClamp_InteractHaulStart = SafeLocalize("$valheim_vehicles_dock_clamp_interact_haul_start");
    DockClamp_InteractHaulStop = SafeLocalize("$valheim_vehicles_dock_clamp_interact_haul_stop");
    DockClamp_HaulUnavailableAnchored = SafeLocalize("$valheim_vehicles_dock_clamp_haul_unavailable_anchored");
    DockClamp_CannotHaulDocked = SafeLocalize("$valheim_vehicles_dock_clamp_cannot_haul_docked");
    DockClamp_CannotHaulAnchored = SafeLocalize("$valheim_vehicles_dock_clamp_cannot_haul_anchored");
    DockVis_DockPointLabel = SafeLocalize("$valheim_vehicles_dock_vis_dock_point_label");
    DockVis_EntryExitPointLabel = SafeLocalize("$valheim_vehicles_dock_vis_entry_exit_point_label");
    DockVis_AutoDockZoneLabel = SafeLocalize("$valheim_vehicles_dock_vis_auto_dock_zone_label");
    DockVis_SafeDockRadiusLabel = SafeLocalize("$valheim_vehicles_dock_vis_safe_dock_radius_label");
    DockVis_KeepOutBoxLabel = SafeLocalize("$valheim_vehicles_dock_vis_keep_out_box_label");
    DockHud_DockAtFormat = SafeLocalize("$valheim_vehicles_dock_hud_dock_at_format");
    DockHud_AligningFormat = SafeLocalize("$valheim_vehicles_dock_hud_aligning_format");
    DockHud_DockingFormat = SafeLocalize("$valheim_vehicles_dock_hud_docking_format");
    DockHud_DockedUndockFormat = SafeLocalize("$valheim_vehicles_dock_hud_docked_undock_format");
    DockHud_MissingClampFormat = SafeLocalize("$valheim_vehicles_dock_hud_missing_clamp_format");
    DockHud_OccupiedFormat = SafeLocalize("$valheim_vehicles_dock_hud_occupied_format");
    DockHud_FabricatingFormat = SafeLocalize("$valheim_vehicles_dock_hud_fabricating_format");
    DockHud_ChannelMismatchFormat = SafeLocalize("$valheim_vehicles_dock_hud_channel_mismatch_format");
    Wheel_ReleaseDockFormat = SafeLocalize("$valheim_vehicles_wheel_release_dock_format");
    Wheel_ReleaseDockedChildrenFormat = SafeLocalize("$valheim_vehicles_wheel_release_docked_children_format");
    DockUI_Title = SafeLocalize("$valheim_vehicles_dock_ui_title");
    DockUI_NoVehicle = SafeLocalize("$valheim_vehicles_dock_ui_no_vehicle");
    DockUI_StatusDockedChildFormat = SafeLocalize("$valheim_vehicles_dock_ui_status_docked_child_format");
    DockUI_StatusParentFormat = SafeLocalize("$valheim_vehicles_dock_ui_status_parent_format");
    DockUI_StatusRotatingFormat = SafeLocalize("$valheim_vehicles_dock_ui_status_rotating_format");
    DockUI_StatusTranslatingFormat = SafeLocalize("$valheim_vehicles_dock_ui_status_translating_format");
    DockUI_StatusNotDocked = SafeLocalize("$valheim_vehicles_dock_ui_status_not_docked");
    DockUI_WorldYawSnapLabel = SafeLocalize("$valheim_vehicles_dock_ui_world_yaw_snap_label");
    DockUI_WorldYawSnapAuto90 = SafeLocalize("$valheim_vehicles_dock_ui_world_yaw_snap_auto_90");
    DockUI_WorldYawSnapAuto45 = SafeLocalize("$valheim_vehicles_dock_ui_world_yaw_snap_auto_45");
    DockUI_RealignButton = SafeLocalize("$valheim_vehicles_dock_ui_realign_button");
    DockUI_ClampsCountFormat = SafeLocalize("$valheim_vehicles_dock_ui_clamps_count_format");
    DockUI_ClampAuto = SafeLocalize("$valheim_vehicles_dock_ui_clamp_auto");
    DockUI_ClampIndexFormat = SafeLocalize("$valheim_vehicles_dock_ui_clamp_index_format");
    DockUI_DockAtNearestFormat = SafeLocalize("$valheim_vehicles_dock_ui_dock_at_nearest_format");
    DockUI_UndockButton = SafeLocalize("$valheim_vehicles_dock_ui_undock_button");
    DockUI_UndockAndExitButton = SafeLocalize("$valheim_vehicles_dock_ui_undock_and_exit_button");
    DockUI_ReleaseAllButton = SafeLocalize("$valheim_vehicles_dock_ui_release_all_button");
    DockUI_DockButton = SafeLocalize("$valheim_vehicles_dock_ui_dock_button");
    DockUI_DockToTargetButton = SafeLocalize("$valheim_vehicles_dock_ui_dock_to_target_button");
    DockUI_PullTargetButton = SafeLocalize("$valheim_vehicles_dock_ui_pull_target_button");
    DockUI_ReleaseButton = SafeLocalize("$valheim_vehicles_dock_ui_release_button");
    DockUI_SearchPlaceholder = SafeLocalize("$valheim_vehicles_dock_ui_search_placeholder");
    DockUI_SortDistance = SafeLocalize("$valheim_vehicles_dock_ui_sort_distance");
    DockUI_SortName = SafeLocalize("$valheim_vehicles_dock_ui_sort_name");
    DockUI_NoTargetsFound = SafeLocalize("$valheim_vehicles_dock_ui_no_targets_found");
    DockUI_ManageDockedVehicleButton = SafeLocalize("$valheim_vehicles_dock_ui_manage_docked_vehicle_button");
    DockUI_ChannelsLabel = SafeLocalize("$valheim_vehicles_dock_ui_channels_label");
    DockUI_ChannelsPlaceholder = SafeLocalize("$valheim_vehicles_dock_ui_channels_placeholder");
    DockUI_ChannelsSaveButton = SafeLocalize("$valheim_vehicles_dock_ui_channels_save_button");
    DockUI_ChannelsResetButton = SafeLocalize("$valheim_vehicles_dock_ui_channels_reset_button");
    DockUI_ErrorChannelMismatch = SafeLocalize("$valheim_vehicles_dock_ui_error_channel_mismatch");
    Switch_DisabledHoverFormat = SafeLocalize("$valheim_vehicles_switch_disabled_hover_format");
    Switch_DockSettingsHeader = SafeLocalize("$valheim_vehicles_switch_dock_settings_header");
    Switch_DockRoleLabel = SafeLocalize("$valheim_vehicles_switch_dock_role_label");
    Switch_DockRoleChild = SafeLocalize("$valheim_vehicles_switch_dock_role_child");
    Switch_DockRoleParent = SafeLocalize("$valheim_vehicles_switch_dock_role_parent");
    Switch_DockRoleStationHint = SafeLocalize("$valheim_vehicles_switch_dock_role_station_hint");
    Switch_TargetStationLabel = SafeLocalize("$valheim_vehicles_switch_target_station_label");
    Switch_TargetStationAuto = SafeLocalize("$valheim_vehicles_switch_target_station_auto");
    Switch_TargetStationSearchPlaceholder = SafeLocalize("$valheim_vehicles_switch_target_station_search_placeholder");
  }

  internal static void UpdateEdgeClimbTranslations()
  {
    EdgeClimb_HoverName = SafeLocalize("$valheim_vehicles_edge_climb_hover_name") ?? EdgeClimb_HoverName;
    EdgeClimb_PromptGrab = SafeLocalize("$valheim_vehicles_edge_climb_prompt_grab") ?? EdgeClimb_PromptGrab;
    EdgeClimb_PromptControls = SafeLocalize("$valheim_vehicles_edge_climb_prompt_controls") ?? EdgeClimb_PromptControls;
    EdgeClimb_ModeHull = SafeLocalize("$valheim_vehicles_edge_climb_mode_hull") ?? EdgeClimb_ModeHull;
    EdgeClimb_ModePiece = SafeLocalize("$valheim_vehicles_edge_climb_mode_piece") ?? EdgeClimb_ModePiece;
  }

  public static void RegisterModuleTranslationSource(string modId, string translationsDirectory)
    => LocalizationHelper.RegisterModuleTranslationSource(modId, translationsDirectory);

  public static System.Collections.Generic.IReadOnlyDictionary<string, string> GetModuleTranslationSources()
    => LocalizationHelper.GetModuleTranslationSources();

  public static void ClearModuleTranslationSources()
    => LocalizationHelper.ClearModuleTranslationSources();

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
      UpdateEdgeClimbTranslations();
    }
    catch (Exception e)
    {
      LoggerProvider.LogWarning($"Problem while registering ModTranslations this call was likely too early.  \n{e}");
      CurrentLocalizeLanguage = "";
    }
  }
}