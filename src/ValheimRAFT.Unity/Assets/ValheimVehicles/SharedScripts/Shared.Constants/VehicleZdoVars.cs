// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

#if !TEST && VALHEIM
using System.Collections.Generic;
#endif
namespace ValheimVehicles.Shared.Constants
{

#if !VALHEIM
  public static class StringExtensions
  {
    public static int GetStableHashCode(this string str)
    {
      return str.GetHashCode();
    }
  }
#endif
  /// <summary>
  /// ZdoVars do not need to be a hashcode. Using a Hashcode makes it harder to see what the ZDO value relates to as well. So for any future ZDOVars they should be strings.
  /// </summary>
  public static class VehicleZdoVars
  {
    public const string ZdoKeyBaseVehicleInitState =
      "ValheimVehicles_BaseVehicle_Initialized";

    public const string ModVersion = "ValheimVehicles_ModVersion";

    public const string VehicleFloatationHeight = "ValheimVehicles_VehicleFloatationHeight";
    public const string VehicleFloatationCustomModeEnabled = "ValheimVehicles_VehicleFloatationCustomModeEnabled";

    public const string ToggleSwitchAction = "ValheimVehicles_ToggleSwitchAction";
    public const string Mechanism_Dock_Role = "ValheimVehicles_MechanismDockRole";
    public const string Mechanism_Dock_TargetStationId = "ValheimVehicles_MechanismDockTargetStationId";

    // Unified vehicle docking ZDO state
    public const string DockedStationId = "ValheimVehicles_DockedStationId";
    public const string DockedPosition = "ValheimVehicles_DockedPosition";
    public const string DockedParentLocalPosition = "ValheimVehicles_DockedParentLocalPosition";
    public const string DockedParentLocalRotation = "ValheimVehicles_DockedParentLocalRotation";
    public const string DockedClampIndex = "ValheimVehicles_DockedClampIndex";
    public const string DockedWorldYaw = "ValheimVehicles_DockedWorldYaw";
    public const string DockedExitPosition = "ValheimVehicles_DockedExitPosition";
    public const string DockedExitYaw = "ValheimVehicles_DockedExitYaw";
    public const string StationDockedNoDamage = "ValheimVehicles_StationDockedNoDamage";
    public const string VehicleMinDockClearance = "ValheimVehicles_VehicleMinDockClearance";
    public const string VehicleEntryExitOffset = "ValheimVehicles_VehicleEntryExitOffset";
    public const string VehicleExitYawOffset = "ValheimVehicles_VehicleExitYawOffset";
    public const string VehicleDockChannels = "ValheimVehicles_DockChannels";

    // Vehicle Recall Teleporter ZDO state
    public const string VehicleRecallEpoch = "ValheimVehicles_RecallEpoch";
    public const string RecallBeaconEnergy = "ValheimVehicles_RecallBeaconEnergy";
    public const string RecallBeaconEnergyCapacity = "ValheimVehicles_RecallBeaconEnergyCapacity";

    public const string RopeConnections = "MBRopeAnchor_Ropes"; // connection points for the rope prefabs

    // For Components that are within a Swivel
    public const string SwivelParentId = "SwivelParentId";
    public const string Mechanism_Swivel_TargetId = "Mechanism_swivelTargetId";
    public const string Mechanism_Swivel_TriggerMode = "ValheimVehicles_MechanismSwivelTriggerMode";
    public const string Mechanism_Swivel_Targets = "ValheimVehicles_MechanismSwivelTargets";
    public const string Mechanism_Swivel_SyncPhaseAtTarget = "ValheimVehicles_MechanismSwivelSyncPhaseAtTarget";

    // for swivels
    public const string SwivelSyncPosition = "SwivelSync_Position";
    public const string SwivelSyncRotation = "SwivelSync_Rotation";
    public const string SwivelSyncVelocity = "SwivelSync_Velocity";
    public const string SwivelSyncAngularVelocity = "SwivelSync_AngularVelocity";

    // for power systems
    public const string PowerSystem_IsActive = "PowerSystem_IsActive";
    public const string PowerSystem_NetworkId = "PowerSystem_NetworkId";
    public const string PowerSystem_Energy = "PowerSystem_StoredEnergy";
    public const string PowerSystem_Fuel = "PowerSystem_StoredFuel";
    public const string PowerSystem_FuelOutputRate = "PowerSystem_FuelOutputRate";
    public const string PowerSystem_FuelType = "PowerSystem_FuelType";
    public const string PowerSystem_EnergyCapacity = "PowerSystem_StoredEnergyCapacity";
    public const string PowerSystem_StoredFuelCapacity = "PowerSystem_StoredFuelCapacity";

    // power system booleans
    public const string PowerSystem_IsForceDeactivated = "PowerSystem_ForceDeactivated"; // generators/storage
    public const string PowerSystem_IsRunning = "PowerSystem_IsRunning"; // generators

    public const string PowerSystem_IsDemanding = "PowerSystem_IsDemanding"; // consumers and storage

    public const string PowerSystem_BasePowerConsumption = "PowerSystem_BasePowerConsumption";
    public const string PowerSystem_Intensity_Level = "PowerSystem_ConsumerLevel"; // levels of power set for the consumer IE engine speed etc.
    public const string PowerSystem_SharingMode = "ValheimVehicles_PowerSharingMode";
    public const string PowerSystem_Channel = "ValheimVehicles_PowerChannel";

    public static string CustomMeshId =
      "ValheimVehicles_CustomMesh";

    public static string CustomMeshScale = "ValheimVehicles_CustomMeshSize";

    public static string CustomMeshPrimitiveType =
      "ValheimVehicles_CustomMeshPrimitiveType";

    public static string CustomMeshHullData =
      "ValheimVehicles_CustomMeshHullData";

    public static string CustomMeshWaterZoneMode =
      "ValheimVehicles_CustomMeshWaterZoneMode";

    public static readonly int MBCultivatableParentIdHash =
      "MBCultivatableParentId".GetStableHashCode();

    public static readonly int TempPieceParentId =
      "VehicleTempPieceParentId".GetStableHashCode();

    // todo remove this flag set as it is deprecated
    public static readonly int DEPRECATED_VehicleFlags =
      "VehicleFlags".GetStableHashCode();

    public static readonly string VehicleAnchorState = "VehicleAnchorState";

    /// <summary>
    /// Set to true while a far-zone teleport is in progress.
    /// All clients read this from the ZDO and block physics/ownership changes
    /// until it clears. Owner sets via RPC_SetIsTeleporting.
    /// </summary>
    public const string VehicleIsTeleporting = "VehicleIsTeleporting";

    public const string VehicleChunkBounds = "VehicleChunkBounds";

    /// <summary>
    /// Binary manifest of actual vehicle piece ZDOIDs (excludes temp pieces and characters):
    /// [int32 count][int64 userId, uint32 id] * count.
    /// </summary>
    public const string VehiclePieceZdoIds = "ValheimVehicles_VehiclePieceZdoIds";

    // The hull data points in binary array format
    public static readonly int VehicleConvexHullData = "VehicleConvexHullData".GetStableHashCode();
    public static readonly int VehicleConvexHullDataVersionHash = "VehicleConvexHullDataVersionHash".GetStableHashCode();

    // The mode of the vehicle
    public static readonly int VehicleBuildMode = "VehicleBuildMode".GetStableHashCode();

    public static readonly int VehicleTargetHeight =
      "VehicleTargetHeight".GetStableHashCode();

    public static readonly int VehicleOceanSway =
      "VehicleOceanSway".GetStableHashCode();

    /// <summary>
    /// Authoritative owner network timestamp (in UTC/ZNet ticks) stamped alongside
    /// vehicle position, rotation, and velocity for buffered non-owner Hermite replay.
    /// </summary>
    public static readonly int VehicleSyncTimeTicks =
      "ValheimVehicles_SyncTimeTicks".GetStableHashCode();


    public static readonly int MBParentId = "MBParentId".GetStableHashCode();

    /// <summary>
    /// This is the main positional hash for an object within the vehicle. This position is relative to the vehicle and coordinates are in local position after parented within the vehicle.
    /// </summary>
    public static readonly int MBPositionHash = "MBPosition".GetStableHashCode();

    /// <summary>
    /// This is the local rotation hash for an object within the vehicle. This rotation is relative to the vehicle and coordinates are in local rotation after parented within the vehicle.
    /// </summary>
    /// todo DEPRECATED this probably can be removed as we use the Vec3 hash instead.
    public static readonly int MBRotationHash = "MBRotation".GetStableHashCode();

    public static readonly int MBRotationVecHash =
      "MBRotationVec".GetStableHashCode();

    public static readonly int MBPieceCount = "MBPieceCount".GetStableHashCode();

#if !TEST && VALHEIM
    // todo ZDO.GetHashZDOID is likely deprecated.
    public static readonly KeyValuePair<int, int> MBCultivatableParentHash =
      ZDO.GetHashZDOID("MBCultivatableParent");
    // todo ZDO.GetHashZDOID is likely deprecated.
    public static readonly KeyValuePair<int, int> MBParentHash =
      ZDO.GetHashZDOID("MBParent");
#endif
  }
}