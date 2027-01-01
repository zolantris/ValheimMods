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

    // anchor
    public static string Anchor_WheelUse_EnableAnchor = null!;
    public static string Anchor_WheelUse_DisableAnchor = null!;
    public static string Anchor_WheelUse_UseText = null!;

    public static string AnchorPrefab_anchoredText = null!;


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

    // vehicle config
    public static string VehicleConfig_TreadsDistance;
    public static string VehicleConfig_TreadsScale;
    public static string VehicleConfig_TreadsMaxLength;
    public static string VehicleConfig_VehicleName;
    // vehicle config sections
    public static string VehicleConfig_LandVehicle_Section;
    public static string VehicleConfig_WaterVehicle_Section;

    // vehicle station map tab


    // GUI panel translations
    public static string RailUI_CloseButton = "Close (ESC / B)";
    public static string RailUI_TitleStation = "Vehicle Station";
    public static string RailUI_TabOverview = "Overview";
    public static string RailUI_TabBuilder = "Builder";
    public static string RailUI_StationLabelFormat = "Station: {0} ({1})";
    public static string RailUI_StationNamePlaceholder = "Station Name";
    public static string RailUI_RenameButton = "Rename";
    public static string RailUI_BoardingDockOffset = "Boarding Dock Offset";
    public static string RailUI_DockVehicleRotationFormat = "Dock Vehicle Rotation (Y-Axis: {0}°):";
    public static string RailUI_ResetButton = "Reset";
    public static string LogisticsUI_Qty = "Qty";
    public static string LogisticsUI_PickerDefaultHeader = "Item Selector (Inventory or Search)";
    public static string LogisticsUI_PickerAnyItem = "Any Item";
    public static string LogisticsUI_PickerNone = "(none)";
    public static string LogisticsUI_PickerSelectedItemFormat = "Selected Item: {0}";
    public static string LogisticsUI_PickerSelectedWithReserveFormat = "Selected: {0} | {1}: {2} | Reserve: {3}";
    public static string LogisticsUI_PickerSelectedWithQtyFormat = "Selected: {0} | {1}: {2}";
    public static string LogisticsUI_PickerSelectFromInventoryFormat = "Select from Inventory ({0} items)...";
    public static string LogisticsUI_PickerHideInventory = "Hide Inventory";
    public static string LogisticsUI_PickerShowAllFormat = "Show All ({0})";
    public static string LogisticsUI_PickerInventoryEmpty = "Inventory is empty — use Search Items below.";
    public static string LogisticsUI_PickerSearchItemsLabel = "Search Items:";
    public static string LogisticsUI_PickerSearchPlaceholder = "Type item name (e.g. Wood, Iron)...";
    public static string LogisticsUI_PickerSearchResultFormat = "{0} ({1}) [MaxStack: {2}]";
    public static string LogisticsUI_PickerSelect = "Select";
    public static string PowerUI_DefaultPieceLabel = "Power Piece";
    public static string PowerUI_TitleFormat = "Power Settings — {0}";
    public static string PowerUI_Title = "Power Settings";
    public static string PowerUI_Close = "Close";
    public static string PowerUI_TabSettings = "Settings";
    public static string PowerUI_TabDebugger = "Debugger";
    public static string PowerUI_PieceNoLongerValid = "Power piece is no longer valid.";
    public static string PowerUI_ScopeVehicle = "Mounted on Vehicle #{0}";
    public static string PowerUI_ScopeBase = "Base / World Piece";
    public static string PowerUI_ScopeFormat = "Scope: {0}";
    public static string PowerUI_SharingModeLabel = "Power Sharing Mode:";
    public static string PowerUI_ModeInternalSelected = "[X] Vehicle Internal Only (Default)";
    public static string PowerUI_ModeInternalUnselected = "[ ] Vehicle Internal Only (Default)";
    public static string PowerUI_ModeSharedSelected = "[X] Shared (Same Channel)";
    public static string PowerUI_ModeSharedUnselected = "[ ] Shared (Same Channel)";
    public static string PowerUI_ModeInternalHint = "Does not export stored/generated power outside this vehicle. Same-channel bases can still recharge this vehicle.";
    public static string PowerUI_ModeSharedHint = "Shares power bidirectionally with bases and other opted-in vehicles on the same channel.";
    public static string PowerUI_ChannelLabel = "Power Channel (leave empty for default):";
    public static string PowerUI_ChannelPlaceholder = "default";
    public static string PowerUI_ResetDefault = "Reset Default";
    public static string PowerUI_SaveSettings = "Save Settings";
    public static string PowerUI_DemandHistoryHeader = "Demand History (Last 5 min):";
    public static string PowerUI_ColTime = "Time";
    public static string PowerUI_ColEvent = "Event";
    public static string PowerUI_ColDemand = "Demand";
    public static string PowerUI_ColSupply = "Supply";
    public static string PowerUI_ColStatus = "Status";
    public static string PowerUI_NoDemandEvents = "No demand events recorded in the last 5 minutes.";
    public static string PowerUI_ErrorPieceInvalid = "Error: Power piece is no longer valid.";
    public static string PowerUI_ErrorChannelTooLong = "Error: Channel name must be 48 characters or fewer.";
    public static string PowerUI_StatusSaved = "Saved";
    public static string PowerUI_ErrorFormat = "Error: {0}";
    public static string GuiList_SearchPlaceholder = "Search...";
    public static string RailMap_TitlePickStation = "Rail Map — Select a Station to Connect";
    public static string RailMap_TitlePickRoute = "Rail Map — Select a Route";
    public static string RailMap_TitleViewOnly = "Rail Map — Route & Pole Order View";
    public static string RailMap_HintPickStation = "Click any Station icon to connect. Drag to pan, scroll to zoom. (ESC to cancel)";
    public static string RailMap_HintPickRoute = "Click any numbered Route pole to open that route. Drag to pan, scroll to zoom. (ESC to cancel)";
    public static string RailMap_HintViewOnly = "Inspecting Stations & numbered Route poles. Drag to pan, scroll to zoom. (ESC to return)";
    public static string RailMap_Title = "Rail Map";
    public static string RailMap_Center = "Center";
    public static string RailMap_Close = "Close";
    public static string StationUI_OpenVehicleStationHover = "Open Vehicle Station";
    public static string StationUI_OpenRailNetworkHover = "Open Rail Network";
    public static string StationUI_ConnectedLinesFormat = "Connected Lines: {0}";
    public static string StationUI_PowerFreePower = "Power: Free Power (PowerSystem not installed)";
    public static string StationUI_PowerNetworkFormat = "Power Network: {0}";
    public static string StationUI_PowerNoNetwork = "Power Network: None nearby";
    public static string StationUI_ApplyButton = "Apply";
    public static string StationUI_OpenVehiclePanelButton = "Open Vehicle Panel";
    public static string StationUI_StatusSaved = "Saved";
    public static string StationUI_ErrorStationUnavailable = "Station is no longer available.";
    public static string StationUI_ErrorEmptyName = "Station name cannot be empty.";
    public static string StationUI_ErrorInvalidDockOffset = "Enter valid finite numbers for Dock Offset (X, Y, Z).";
    public static string StationUI_HintInstallTools = "Install VehicleTools to enable the station Builder (blueprint fabrication & scrapping).";
    public static string StationUI_HintInstallRails = "Install VehicleRails to enable Eitr Rail routes, schedules, and network map.";
    public static string StationUI_TabVehicles = "Vehicles";
    public static string StationUI_SearchVehiclesPlaceholder = "Search vehicles...";
    public static string StationUI_NoVehiclesFound = "No vehicles found.";
    public static string StationUI_DockHereButton = "Dock Here";
    public static string BinaryUI_Title = "Binary Validation";
    public static string BinaryUI_SearchPlaceholder = "Search libraries or deps...";
    public static string BinaryUI_SortTree = "Sort: Tree";
    public static string BinaryUI_SortName = "Sort: Name";
    public static string BinaryUI_SortRequirement = "Sort: Req/Opt";
    public static string BinaryUI_SortVersion = "Sort: Version";
    public static string BinaryUI_SortStatus = "Sort: Status";
    public static string BinaryUI_ColName = "Name";
    public static string BinaryUI_ColRequirement = "Req / Optional";
    public static string BinaryUI_ColVersion = "Version";
    public static string BinaryUI_ColStatus = "Status";
    public static string BinaryUI_ColDetails = "Details";
    public static string BinaryUI_SeeDetails = "See Details";
    public static string BinaryUI_HideDetails = "Hide Details";
    public static string BinaryUI_CopyMermaid = "Copy Mermaid";
    public static string BinaryUI_MermaidCopied = "copied Mermaid dependency diagram to clipboard";
    public static string BinaryUI_ViewDiagram = "Diagram View";
    public static string BinaryUI_ViewTable = "Table View";
    public static string BinaryUI_DiagramHint = "Click any mod node to highlight its dependencies and dependents.";
    public static string BinaryUI_DiagramStatusDetected = "ACTIVE";
    public static string BinaryUI_DiagramStatusOutdated = "OUTDATED";
    public static string BinaryUI_DiagramStatusNotAdded = "NOT ADDED";
    public static string BinaryUI_DiagramStatusMissing = "MISSING - BREAKS TREE";
    public static string BinaryUI_DiagramStatusBroken = "TREE BROKEN";
    public static string BinaryUI_DiagramLegendDetected = "Active";
    public static string BinaryUI_DiagramLegendOutdated = "Outdated";
    public static string BinaryUI_DiagramLegendNotAdded = "Not Added";
    public static string BinaryUI_DiagramLegendMissing = "Missing";
    public static string BinaryUI_DiagramLegendBroken = "Broken";
    public static string BinaryUI_DiagramTreeBreakBanner = "TREE BROKEN: Missing {0} — {1} dependent mod(s) affected.";
    public static string BinaryUI_DiagramTreeBreakNeeds = "needs {0}";
    public static string BinaryUI_ViewReadme = "README";
    public static string BinaryUI_CloseReadme = "Close";
    public static string BinaryUI_BackToReadme = "< Back to README.md";
    public static string BinaryUI_RequiredDepsLabel = "Required dependencies:";
    public static string BinaryUI_NoDeps = "None (foundation library)";
    public static string BinaryUI_EmptyState = "No matching libraries found.";
    public static string ModDocs_TableTitle = "Installed Mods";
    public static string ModDocs_ColMod = "Mod";
    public static string ModDocs_ColReadme = "Docs";
    public static string ModDocs_ReadmeAvailable = "README";
    public static string ModDocs_ReadmeMissing = "GitHub";
    public static string ModDocs_BackToReadme = "< Back to README.md";

    // Vehicle Edge Climb
    public static string EdgeClimb_HoverName = "Vehicle Edge";
    public static string EdgeClimb_PromptGrab = "Grab Vehicle Edge";
    public static string EdgeClimb_PromptControls = "WASD: Climb | Shift: Piece Climb\nJump: Hop Forward | Crouch: Drop";
    public static string EdgeClimb_ModeHull = "Hull Edge";
    public static string EdgeClimb_ModePiece = "Piece Climb";

    // Unified Vehicle Docking
    public static string DockClamp_Name = "Vehicle Dock Tie-Off";
    public static string DockClamp_VehicleRole = "Vehicle Dock & Haul Tie-Off";
    public static string DockClamp_StationRole = "Station Dock Alignment Point";
    public static string DockClamp_InteractDock = "Dock to Nearest";
    public static string DockClamp_InteractRelease = "Release Dock Clamp";
    public static string DockClamp_InteractHaulStart = "Haul Vehicle";
    public static string DockClamp_InteractHaulStop = "Stop Hauling Vehicle";
    public static string DockClamp_HaulUnavailableAnchored = "Haul unavailable (Anchored)";
    public static string DockClamp_CannotHaulDocked = "Cannot haul while vehicle is docked.";
    public static string DockClamp_CannotHaulAnchored = "Cannot haul while vehicle is anchored.";
    public static string DockVis_DockPointLabel = "Dock Point";
    public static string DockVis_EntryExitPointLabel = "Exit Point";
    public static string DockVis_AutoDockZoneLabel = "Auto-Dock Zone";
    public static string DockVis_SafeDockRadiusLabel = "Exit / Safe Radius";
    public static string DockVis_KeepOutBoxLabel = "Keep-Out Box";
    public static string DockHud_DockAtFormat = "[{0}] Dock at {1} ({2}m)";
    public static string DockHud_AligningFormat = "Aligning to {0}... ([{1}] Cancel)";
    public static string DockHud_DockingFormat = "Docking at {0}... ([{1}] Cancel)";
    public static string DockHud_DockedUndockFormat = "Docked at {0} — [{1}] Undock";
    public static string DockHud_MissingClampFormat = "{0} ({1}m) — Place a Dock Clamp to dock";
    public static string DockHud_OccupiedFormat = "{0} — Dock Occupied";
    public static string DockHud_FabricatingFormat = "{0} — Fabrication In Progress";
    public static string DockHud_ChannelMismatchFormat = "{0} — Docking Channel Mismatch";
    public static string Wheel_ReleaseDockFormat = "Release Dock ({0})";
    public static string Wheel_ReleaseDockedChildrenFormat = "Release Docked Vehicle(s) ({0})";
    public static string DockUI_Title = "Vehicle Docking";
    public static string DockUI_NoVehicle = "Board or look at a vehicle with the Vehicle Hammer to manage docking.";
    public static string DockUI_StatusDockedChildFormat = "Docked as Child at {0} (Kinematic · No Damage)";
    public static string DockUI_StatusParentFormat = "Parent Controller ({0} Docked Child(ren))";
    public static string DockUI_StatusRotatingFormat = "Rotating to Align ({0})...";
    public static string DockUI_StatusTranslatingFormat = "Moving to Dock ({0})...";
    public static string DockUI_StatusNotDocked = "Not Docked";
    public static string DockUI_WorldYawSnapLabel = "Station World Yaw Snap:";
    public static string DockUI_WorldYawSnapAuto90 = "Auto (Nearest 90°)";
    public static string DockUI_WorldYawSnapAuto45 = "Auto (Nearest 45°)";
    public static string DockUI_RealignButton = "Re-Align";
    public static string DockUI_ClampsCountFormat = "Installed Dock Clamps: {0}";
    public static string DockUI_ClampAuto = "Auto (Nearest)";
    public static string DockUI_ClampIndexFormat = "Clamp #{0}";
    public static string DockUI_DockAtNearestFormat = "Dock at Nearest ({0})";
    public static string DockUI_UndockButton = "Undock";
    public static string DockUI_UndockAndExitButton = "Undock & Exit";
    public static string DockUI_ReleaseAllButton = "Release All Docked Vehicles";
    public static string DockUI_DockButton = "Dock";
    public static string DockUI_DockToTargetButton = "Dock to Target (Target = Controller)";
    public static string DockUI_PullTargetButton = "Pull Target (This = Controller)";
    public static string DockUI_ReleaseButton = "Release";
    public static string DockUI_SearchPlaceholder = "Search stations or nearby vehicles...";
    public static string DockUI_SortDistance = "Sort: Distance";
    public static string DockUI_SortName = "Sort: Name";
    public static string DockUI_NoTargetsFound = "No Vehicle Stations or nearby vehicles found.";
    public static string DockUI_ManageDockedVehicleButton = "Manage Docked Vehicle";
    public static string DockUI_ChannelsLabel = "Docking Channels:";
    public static string DockUI_ChannelsPlaceholder = "default (comma-separated)";
    public static string DockUI_ChannelsSaveButton = "Save";
    public static string DockUI_ChannelsResetButton = "Reset";
    public static string DockUI_ErrorChannelMismatch = "Docking channel mismatch. Add a shared channel on both the vehicle and dock.";
    public static string Switch_DisabledHoverFormat = "Disabled — {0}";
    public static string Switch_DockSettingsHeader = "Vehicle Docking Settings";
    public static string Switch_DockRoleLabel = "Dock Relationship:";
    public static string Switch_DockRoleChild = "Child (Dock to Parent)";
    public static string Switch_DockRoleParent = "Parent (Pull Other Vehicle to Dock)";
    public static string Switch_DockRoleStationHint = "Binding a Vehicle Station always treats the station as Parent.";
    public static string Switch_TargetStationLabel = "Target Vehicle Station:";
    public static string Switch_TargetStationAuto = "Auto (Nearest Vehicle / Station)";
    public static string Switch_TargetStationSearchPlaceholder = "Search stations...";

    // Multi-Swivel Mechanism Switch Strings
    public static string Swivel_TriggerModeLabel = "Trigger Mode";
    public static string Swivel_TriggerModeSyncAll = "Sync All";
    public static string Swivel_TriggerModeToggleCurrent = "Toggle Each";
    public static string Swivel_TriggerModeCustomPerSwivel = "Custom States";
    public static string Swivel_TriggerModeSyncAllDesc = "All connected swivels move in lockstep to the same endpoint.";
    public static string Swivel_TriggerModeToggleCurrentDesc = "Each connected swivel toggles independently from its current state.";
    public static string Swivel_TriggerModeCustomPerSwivelDesc = "Each connected swivel follows its own configured behavior on every pull.";
    public static string Swivel_TargetModeStartToEnd = "Start -> End";
    public static string Swivel_TargetModeEndToStart = "End -> Start";
    public static string Swivel_TargetModeToggle = "Toggle";
    public static string Swivel_TargetModeForceEnd = "Force End";
    public static string Swivel_TargetModeForceStart = "Force Start";
    public static string Swivel_ConnectButton = "Connect";
    public static string Swivel_ConnectedButton = "Connected";
    public static string Swivel_ClearAllConnections = "Clear All";
    public static string Swivel_EditingSwivelLabel = "Editing Swivel";
    public static string Swivel_MultiConnectionSummaryFormat = "{0} Swivels Connected ({1})";
    public static string Switch_MultiSwivelHoverFormat = "{0} Swivels Connected — {1}";
    public static string Switch_PartialPowerStatusFormat = "{0}/{1} Powered";
    public static string Switch_NoPowerSingleSwivel = "Not enough power to activate this swivel.";
    public static string Switch_NoPowerMultiSwivel = "Not enough power to activate connected swivels.";
    public static string Switch_PartialPowerActivatedFormat = "Activated {0}/{1} swivels (some lack power).";

    public static string WithBoldText(string text, string color = "white")
    {
      return $"<color={color}><b>{text}</b></color>";
    }
  }
}