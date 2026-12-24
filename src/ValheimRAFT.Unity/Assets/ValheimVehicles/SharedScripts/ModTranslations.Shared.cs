// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

namespace ValheimVehicles.SharedScripts
{

  /// <summary>
  /// Localization/Translation controller for the entire valheim-vehicles mod.
  ///
  /// - All static translations should be added here. There should be no dynamic values added here that call Localization.
  /// </summary>
  // ReSharper disable once PartialTypeWithSinglePart
  public partial class ModTranslations
  {
    public static string GuiShow = null!;
    public static string GuiHide = null!;
    public static string GuiCommandsMenuTitle = null!;
    public static string GuiDeleteItems = null!;
    public static string GuiConfirmDeleteItems = null!;
    public static string GuiDeleteItemsSuccess = null!;
    public static string GuiDeleteItemsError = null!;
    public static string GuiAutoIgnoreColliderConflicts = null!;
    public static string GuiFlipShip = null!;
    public static string GuiFlipShipNotOnboardError = null!;
    public static string GuiFlipShipSuccess = null!;
    public static string GuiDestructiveActions = null!;
    public static string GuiDeleteAllSails = null!;
    public static string GuiConfirmDeleteAllSails = null!;
    public static string GuiTargetNoPiecesControllerError = null!;
    public static string GuiDeleteVehicle = null!;
    public static string GuiConfirmDeleteVehicle = null!;
    public static string GuiDeleteVehicleSuccess = null!;
    public static string GuiDeleteVehicleNamedSuccess = null!;
    public static string GuiDeleteVehicleError = null!;
    public static string GuiDeleteVehicleNamedError = null!;
    public static string GuiWorldVehiclesQueryError = null!;
    public static string GuiWorldVehiclesHeader = null!;
    public static string GuiWorldVehiclesHeaderFiltered = null!;
    public static string GuiRefresh = null!;
    public static string GuiSortDistance = null!;
    public static string GuiSearchWorldVehicles = null!;
    public static string GuiLoadingWorldVehicles = null!;
    public static string GuiNoWorldVehiclesFound = null!;
    public static string GuiWorldVehicleSummaryFormat = null!;
    public static string GuiWorldVehicleNoPrefabs = null!;

    public static string EditMenu = null!;
    public static string CreativeMode = null!;
    public static string EditMode = null!;

    public static string EnabledText = null!;
    public static string DisabledText = null!;

    public static string VehicleBuildMode_Fixed = null!;
    public static string VehicleBuildMode_FixedDesc = null!;
    public static string VehicleBuildMode_Disabled = null!;
    public static string VehicleBuildMode_DisabledDesc = null!;
    public static string VehicleBuildMode_Expandable = null!;
    public static string VehicleBuildMode_ExpandableDesc = null!;
    public static string VehicleMode_Title = null!;

    public static string ValheimInput_KeyUse = null!;
    public static string ValheimInput_KeyAltPlace = null!;

    public static string SailVariant = null!;
    public static string CustomSail = null!;
    public static string DrakkalSail = null!;
    public static string RaftSail = null!;
    public static string KarveSail = null!;


    public static string MechanismSwitch_CommandsHudText = null!;
    public static string MechanismSwitch_MaskColliderEditMode = null!;
    public static string MechanismSwitch_SwitchName = null!;
    public static string MechanismSwitch_CurrentActionString = null!;
    public static string MechanismSwitch_AltActionString = null!;
    public static string MechanismSwitch_AltHoldActionString = null!;

    // modes
    public static string MechanismMode_None = null!;
    public static string MechanismMode_VehicleDock = null!;
    public static string MechanismMode_FireCannonGroup = null!;
    public static string MechanismMode_VehicleConfig = null!;
    public static string MechanismMode_Swivel_Edit = null!;
    public static string MechanismMode_Hold_To_Edit = null!;

    public static string DockingMessages_Undocked = null!;
    public static string DockingMessages_NoVehicleToDockFound = null!;
    public static string DockingMessages_NotAttachedToVehicle = null!;
    public static string DockingMessages_Docked = null!;

    public static string VehicleConfig_CustomFloatationHeight = null!;

    public static string WheelControls_Name = null!;
    public static string WheelControls_Error = null!;

    // harness
    public static string Harness_Name = null!;
    public static string Harness_HoverText = null!;
    public static string Harness_LineReleaseText = null!;

    // anchor
    public static string Anchor_WheelUse_EnableAnchor = null!;
    public static string Anchor_WheelUse_DisableAnchor = null!;
    public static string Anchor_WheelUse_UseText = null!;

    public static string AnchorPrefab_RecoveredAnchorText = null!;
    public static string AnchorPrefab_reelingText = null!;
    public static string AnchorPrefab_anchoredText = null!;
    public static string AnchorPrefab_loweringText = null!;
    public static string AnchorPrefab_breakingText = null!;
    public static string AnchorPrefab_idleText = null!;


    public static string Swivel_Connected = null!;
    public static string Swivel_Name = null!;
    public static string NoMechanismNearby = null!;

    public static string PowerState_HasPower = null!;
    public static string PowerState_NoPower = null!;
    public static string PowerState_ConnectToGrid = null!;
    public static string PowerState_Active = null!;
    public static string PowerState_Inactive = null!;
    public static string PowerState_Inactive_NoEitrOnPlayers = null!;
    public static string PowerState_StorageFull = null!;
    public static string Power_NetworkInfo_NetworkData = null!;
    public static string Power_NetworkInfo_NetworkId = null!;
    public static string Power_NetworkInfo_NetworkPower = null!;
    public static string Power_NetworkInfo_NetworkFuel = null!;
    public static string Power_NetworkInfo_NetworkDemand = null!;
    public static string Power_NetworkInfo_NetworkFuelCapacity = null!;
    public static string Power_NetworkInfo_NetworkPowerCapacity = null!;
    public static string Power_NetworkInfo_NetworkLowPower = null!;
    public static string Power_NetworkInfo_NetworkPartialPower = null!;
    public static string Power_NetworkInfo_NetworkFullPower = null!;
    public static string Power_NetworkInfo_NetworkStatus = null!;

    public static string PowerPylon_Name = null!;
    public static string PowerConduit_DrainPlate_Name = null!;
    public static string PowerConduit_ChargePlate_Name = null!;
    public static string PowerPylon_NetworkInformation_Show = null!;
    public static string PowerPylon_NetworkInformation_Hide = null!;


    public static string PowerSource_Message_AddedFromPlayer = null!;
    public static string PowerSource_Message_FailedToAdd = null!;
    public static string PowerSource_Message_AddedFromContainer = null!;

    public static string PowerSource_Interact_AddOne = null!;
    public static string PowerSource_Interact_AddMany = null!;
    public static string PowerSource_FuelNameEitr = null!;
    public static string PowerSource_NotEnoughFuel = null!;

    // full text string. This is computed from a few values.
    public static string Swivel_HoverText = null!;
    public static string Mechanism_Swivel_MotionState_AtStart;
    public static string Mechanism_Swivel_MotionState_ToStart;
    public static string Mechanism_Swivel_MotionState_AtTarget;
    public static string Mechanism_Swivel_MotionState_ToTarget;

    // generic/shared-keys
    public static string SharedKeys_Owner = null!;
    public static string SharedKeys_Hold = null!;
    public static string SharedKeys_Block = null!;
    public static string SharedKeys_Reset = null!;
    public static string SharedKeys_AddMany = null!;
    public static string SharedKeys_InteractAlt = null!;
    public static string SharedKeys_InteractPrimary = null!;
    public static string SharedKeys_Tutorial = null!;

    public static string CannonGroup_Forward = null!;
    public static string CannonGroup_Backward = null!;
    public static string CannonGroup_Left = null!;
    public static string CannonGroup_Right = null!;

    public static string Cannon_TutorialShort = null!;

    public static string WheelControls_TutorialFlight = null!;
    public static string WheelControls_FlightActivation = null!;
    public static string WheelControls_BallastActivation = null!;

    // vehicle config
    public static string VehicleConfig_Beached = null!;

    public static string CurrentLocalizeLanguage = "";

    // Swivel UI Panel Strings
    public static string Swivel_Saved = null!;
    public static string Swivel_Save = null!;
    public static string Swivel_Config = null!;
    public static string Swivel_Mode = null!;
    public static string Swivel_MotionState = null!;
    public static string Swivel_InterpolationSpeed = null!;
    public static string Swivel_RotationSettings = null!;
    public static string Swivel_HingeAxes = null!;
    public static string Swivel_MaxXAngle = null!;
    public static string Swivel_MaxYAngle = null!;
    public static string Swivel_MaxZAngle = null!;
    public static string Swivel_MovementSettings = null!;
    public static string Swivel_TargetXOffset = null!;
    public static string Swivel_TargetYOffset = null!;
    public static string Swivel_TargetZOffset = null!;
    public static string Swivel_PositionSettings = null!;
    public static string Swivel_StartXPosition = null!;
    public static string Swivel_StartYPosition = null!;
    public static string Swivel_StartZPosition = null!;
    public static string Swivel_StartXRotation = null!;
    public static string Swivel_StartYRotation = null!;
    public static string Swivel_StartZRotation = null!;
    public static string Swivel_ResetStartPosition = null!;
    public static string Swivel_ResetStartRotation = null!;
    public static string Swivel_ActivationTrigger = null!;
    public static string Swivel_TriggerManual = null!;
    public static string Swivel_TriggerVehicleStation = null!;
    public static string Swivel_StationDockCondition = null!;
    public static string Swivel_StationDockedAtTarget = null!;
    public static string Swivel_StationDockedAtStart = null!;
    public static string Swivel_LoopSettings = null!;
    public static string Swivel_LoopModeOff = null!;
    public static string Swivel_LoopModeInfinite = null!;
    public static string Swivel_LoopModeMaxLoops = null!;
    public static string Swivel_MaxLoops = null!;
    public static string Swivel_LoopDelayMode = null!;
    public static string Swivel_LoopDelayInstant = null!;
    public static string Swivel_LoopDelayDelayed = null!;
    public static string Swivel_LoopDelaySeconds = null!;
    public static string Swivel_CustomName = null!;
    public static string Swivel_CustomNamePlaceholder = null!;
    public static string Swivel_PanelTitle = null!;
    public static string Swivel_TabConnection = null!;
    public static string Swivel_TabConfig = null!;
    public static string Swivel_MechanismMode = null!;
    public static string Swivel_SelectedConnection = null!;
    public static string Swivel_NoConnectionOption = null!;
    public static string Swivel_SaveConnection = null!;
    public static string Swivel_SaveConfig = null!;
    public static string Swivel_ConnectionSaved = null!;
    public static string Swivel_ConfigSaved = null!;
    public static string Swivel_ConnectionNoMechanism = null!;
    public static string Swivel_ConfigNoConnection = null!;
    public static string Swivel_ConfigConnectionUnavailable = null!;
    public static string Swivel_ConfigNoMechanism = null!;
    public static string Swivel_ErrorPrefix = null!;
    public static string Swivel_ErrorNoValidMechanism = null!;
    public static string Swivel_ErrorNoValidSwivel = null!;
    public static string Swivel_Unsaved = null!;
    public static string Swivel_ActionCommandsHud = null!;
    public static string Swivel_ActionCreativeMode = null!;
    public static string Swivel_ActionColliderEdit = null!;
    public static string Swivel_ActionSwivelEdit = null!;
    public static string Swivel_ActionSwivelActivate = null!;
    public static string Swivel_ActionNone = null!;
    public static string Swivel_ActionVehicleDock = null!;
    public static string Swivel_ActionFireCannons = null!;

    public static string Mechanism_Switch_Swivel_SelectedSwivel = "Selected Swivel";
    public static string SharedKey_Mode = "Mode";

// SwivelMode Enum Values
    public static string SwivelMode_None = null!;
    public static string SwivelMode_Rotate = null!;
    public static string SwivelMode_Move = null!;
    public static string SwivelMode_RotateAndMove = null!;
    public static string SwivelMode_TargetEnemy = null!;
    public static string SwivelMode_TargetWind = null!;

    public static string VehicleCommand_RaftCreative;
    public static string VehicleCommand_SaveVehicle;
    public static string VehicleCommand_OpenSelector;
    public static string VehicleCommand_SpawnSelected;
    public static string VehicleCommand_ZeroRotation;
    public static string VehicleCommand_ToggleMaskEditor;
    public static string VehicleCommand_ToggleOceanSway;
    public static string VehicleCommand_RebuildBounds;
    public static string VehicleCommand_HullDebugger;
    public static string VehicleCommand_PhysicsDebugger;
    public static string VehicleCommand_DestroyVehicle;
    public static string VehicleCommand_ConfigPanel;
    public static string VehicleCommand_Message_VehicleNotFound;

    public static string VehicleCannon_FireCannons;
    public static string VehicleCannon_FireCannonGroup;
    public static string VehicleCannon_ToggleAutoFire;
    public static string Vehicle_Cannon_Controls_Tutorial;
    public static string VehicleCannon_SwapCannonBallType;
    public static string VehicleCannon_AmmoText;
    public static string VehicleCannon_CannonBallItemExplosive;
    public static string VehicleCannon_CannonBallItemSolid;
    public static string VehicleCannon_CannonMissingNearbyPowderBarrel;

    // vehicle config
    public static string VehicleConfig_TreadsDistance;
    public static string VehicleConfig_TreadsScale;
    public static string VehicleConfig_TreadsMaxLength;
    public static string VehicleConfig_VehicleName;
    // vehicle config sections
    public static string VehicleConfig_LandVehicle_Section;
    public static string VehicleConfig_WaterVehicle_Section;

    public static string WithBoldText(string text, string color = "white")
    {
      return $"<color={color}><b>{text}</b></color>";
    }
  }
}