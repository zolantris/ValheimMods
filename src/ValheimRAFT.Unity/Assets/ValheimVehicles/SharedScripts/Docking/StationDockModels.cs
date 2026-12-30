// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using UnityEngine;

#nullable enable
namespace ValheimVehicles.SharedScripts.Docking
{
  /// <summary>
  /// Authoritative docking role between two entities.
  /// Invariant: A Parent never moves to dock with a Child; a Child always moves to dock with its Parent.
  /// </summary>
  public enum VehicleDockRole
  {
    Child = 0,
    Parent = 1
  }

  /// <summary>
  /// Kind of docking target in the unified docking system.
  /// </summary>
  public enum StationDockTargetKind
  {
    Station = 0,
    Vehicle = 1
  }

  /// <summary>
  /// Two-phase docking lifecycle state machine for a docking Child vehicle.
  /// </summary>
  public enum StationDockPhase
  {
    Undocked = 0,
    Rotating = 1,
    Translating = 2,
    Docked = 3,
    Undocking = 4,
    StagingToEntry = 5,
    ExitingDock = 6
  }

  /// <summary>
  /// Specific failure reasons returned by docking validation and alignment solvers.
  /// </summary>
  public enum StationDockFailureReason
  {
    None = 0,
    Disabled = 1,
    InvalidVehicle = 2,
    RailCannotBeChild = 3,
    SelfDocking = 4,
    CircularParenting = 5,
    MissingDockClamp = 6,
    TargetUnavailable = 7,
    OutOfRange = 8,
    StationOccupied = 9,
    FabricationLocked = 10,
    BlockedOrTimedOut = 11,
    NotDocked = 12,
    AlreadyDocked = 13,
    ChannelMismatch = 14
  }

  /// <summary>
  /// Proximity and eligibility evaluation result for the nearby-dock HUD prompt.
  /// </summary>
  public enum StationDockAvailability
  {
    OutOfRange = 0,
    Available = 1,
    Docked = 2,
    Rotating = 3,
    Translating = 4,
    MissingClamp = 5,
    Occupied = 6,
    Fabricating = 7,
    Incompatible = 8,
    ChannelMismatch = 9
  }

  /// <summary>
  /// Sort fields supported by the Vehicle GUI Docking targets list.
  /// </summary>
  public enum StationDockSortField
  {
    Distance = 0,
    Name = 1
  }

  /// <summary>
  /// Vehicle mobility class used for variant-aware vertical clamping during station docking.
  /// </summary>
  public enum StationDockVehicleKind
  {
    Water = 0,
    Land = 1,
    Air = 2,
    Submarine = 3,
    Rail = 4
  }

  /// <summary>
  /// Shared defaults and thresholds for the unified docking system.
  /// </summary>
  public static class StationDockConstants
  {
    public const float DefaultDockRangeMeters = 100f;
    public const float MinDockRangeMeters = 5f;
    public const float MaxDockRangeMeters = 200f;
    public const float DefaultStationVehicleDiscoveryRangeMeters = 100f;
    public const float AutoDockManualDockBufferMeters = 5f;
    public const float DefaultStationClampLinkRadiusMeters = 16f;
    public const float DefaultClampClearanceMeters = 0.5f;
    public const float DefaultMinDockClearanceMeters = 3.0f;
    public const float MinConfigurableClearanceMeters = 0f;
    public const float MaxConfigurableClearanceMeters = 30f;
    public const float DefaultAutoDockRadiusMeters = 8.0f;
    public const float MinAutoDockRadiusMeters = 2.0f;
    public const float MaxAutoDockRadiusMeters = 30.0f;
    public const float DefaultAutoDockRearmBufferMeters = 8.0f;
    public const float DefaultSafeDockRadiusMeters = 18.0f;
    public const float MinSafeDockRadiusMeters = 4.0f;
    public const float MaxSafeDockRadiusMeters = 60.0f;
    public const bool DefaultKeepOutBoxEnabled = true;
    public const float DefaultKeepOutBoxSizeX = 6.0f;
    public const float DefaultKeepOutBoxSizeY = 4.0f;
    public const float DefaultKeepOutBoxSizeZ = 6.0f;
    public const float MinKeepOutBoxSizeComponent = 0.5f;
    public const float MaxKeepOutBoxSizeComponent = 100.0f;
    public static readonly Vector3 DefaultKeepOutBoxOffset = Vector3.zero;
    public static readonly Vector3 DefaultKeepOutBoxSize = new Vector3(
      DefaultKeepOutBoxSizeX,
      DefaultKeepOutBoxSizeY,
      DefaultKeepOutBoxSizeZ);
    public const float DefaultKeepOutBoxYawOffset = 0f;
    public const float DefaultEntryExitOffsetX = 0f;
    public const float DefaultEntryExitOffsetY = 0f;
    public const float DefaultEntryExitOffsetZ = 4.0f;
    public static readonly Vector3 DefaultEntryExitOffset = new Vector3(
      DefaultEntryExitOffsetX,
      DefaultEntryExitOffsetY,
      DefaultEntryExitOffsetZ);
    public const float DefaultYawTurnSpeedDegPerSec = 25f;
    public const float DefaultApproachSpeedMetersPerSec = 3f;
    public const float DefaultSnapDistanceMeters = 0.25f;
    public const float DefaultApproachTimeoutSeconds = 12f;
    public const float DefaultMaxWaterDockVerticalDelta = 3.5f;
    public const int AutoWorldYawSnap90Degrees = -90;
    public const int AutoWorldYawSnap45Degrees = -45;
    public const int DefaultWorldYawSnapDegrees = AutoWorldYawSnap90Degrees;
    public const int AlternateWorldYawSnapDegrees = AutoWorldYawSnap45Degrees;
    public const int WorldYawSnapStepDegrees = 45;
    public static readonly int[] WorldYawSnapOptions = new int[]
    {
      AutoWorldYawSnap90Degrees,
      AutoWorldYawSnap45Degrees,
      0,
      45,
      90,
      135,
      180,
      225,
      270,
      315
    };
    public const float DefaultUndockCollisionIgnoreSeconds = 1.5f;
    public const float MinPhaseDurationSeconds = 0.25f;
    public const float SmoothstepPeakFactor = 1.5f;
    public const float RotationCompletionEpsilonDegrees = 0.5f;
    public const float TranslationCompletionEpsilonMeters = 0.05f;
    public const string DefaultDockChannel = "default";
    public const int MaxDockChannels = 16;
    public const int MaxDockChannelLength = 32;
  }

  /// <summary>
  /// World-space snapshot of a single dock clamp attach point.
  /// </summary>
  public struct DockClampPose
  {
    public int ClampIndex;
    public Vector3 WorldPosition;
    public Quaternion WorldRotation;
    public Vector3 WorldForward;
    public Vector3 WorldUp;

    public DockClampPose(
      int clampIndex,
      Vector3 worldPosition,
      Quaternion worldRotation,
      Vector3 worldForward,
      Vector3 worldUp)
    {
      ClampIndex = clampIndex;
      WorldPosition = worldPosition;
      WorldRotation = worldRotation;
      WorldForward = worldForward;
      WorldUp = worldUp;
    }
  }

  /// <summary>
  /// Resolved world-space target pose for a station or parent vehicle dock point.
  /// </summary>
  public struct StationDockPose
  {
    public Vector3 WorldPosition;
    public Quaternion WorldRotation;
    public Vector3 WorldForward;
    public Vector3 WorldUp;
    public bool IsStationClamp;
    public float TargetYawDegrees;

    public StationDockPose(
      Vector3 worldPosition,
      Quaternion worldRotation,
      Vector3 worldForward,
      Vector3 worldUp,
      bool isStationClamp,
      float targetYawDegrees)
    {
      WorldPosition = worldPosition;
      WorldRotation = worldRotation;
      WorldForward = worldForward;
      WorldUp = worldUp;
      IsStationClamp = isStationClamp;
      TargetYawDegrees = targetYawDegrees;
    }
  }

  /// <summary>
  /// World-space snapshot of a station's rectangular Keep-Out / Exclusion Box that prevents
  /// docking vehicles from clipping into piers, buildings, or unsafe dock structures.
  /// </summary>
  public struct DockKeepOutBoxPose
  {
    public bool Enabled;
    public Vector3 WorldCenter;
    public Quaternion WorldRotation;
    public Vector3 Size;

    public DockKeepOutBoxPose(
      bool enabled,
      Vector3 worldCenter,
      Quaternion worldRotation,
      Vector3 size)
    {
      Enabled = enabled;
      WorldCenter = worldCenter;
      WorldRotation = worldRotation;
      Size = size;
    }
  }

  /// <summary>
  /// Candidate target (Vehicle Station or nearby Vehicle) shown in the HUD query and Vehicle GUI Docking list.
  /// </summary>
  public sealed class StationDockCandidate
  {
    public StationDockTargetKind TargetKind { get; set; }
    public string TargetId { get; set; } = string.Empty;
    public int VehiclePersistentId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string VariantLabel { get; set; } = string.Empty;
    public Vector3 WorldPosition { get; set; }
    public float DistanceMeters { get; set; }
    public float EffectiveMaxRangeMeters { get; set; }
    public bool IsInRange { get; set; }
    public bool IsOccupied { get; set; }
    public bool IsFabricating { get; set; }
    public bool IsDockedHere { get; set; }
    public bool IsCurrentParent { get; set; }
    public bool IsCurrentChild { get; set; }
    public bool IsRailVehicle { get; set; }
    public bool HasDockClamp { get; set; }
    public int ClampCount { get; set; }
    public string DockChannels { get; set; } = StationDockConstants.DefaultDockChannel;
    public bool IsChannelCompatible { get; set; } = true;
    public string StatusBadge { get; set; } = string.Empty;
  }

  /// <summary>
  /// Shared docking configuration profile used by both Vehicle Stations and Vehicles.
  /// </summary>
  public struct DockingProfileConfig
  {
    public Vector3 DockOffset;
    public float DockYawOffset;
    public Vector3 EntryExitOffset;
    public float ExitYawOffset;
    public float MinClearanceMeters;
    public bool VisualizeDockPoints;
    public bool AutoDockEnabled;
    public float AutoDockRadiusMeters;
    public float SafeDockRadiusMeters;
    public float MaxDockDistanceMeters;
    public bool KeepOutBoxEnabled;
    public Vector3 KeepOutBoxOffset;
    public Vector3 KeepOutBoxSize;
    public float KeepOutBoxYawOffset;

    public static DockingProfileConfig CreateStationDefault(Vector3 defaultDockOffset)
    {
      return new DockingProfileConfig
      {
        DockOffset = defaultDockOffset,
        DockYawOffset = 0f,
        EntryExitOffset = StationDockConstants.DefaultEntryExitOffset,
        ExitYawOffset = 0f,
        MinClearanceMeters = StationDockConstants.DefaultMinDockClearanceMeters,
        VisualizeDockPoints = false,
        AutoDockEnabled = false,
        AutoDockRadiusMeters = StationDockConstants.DefaultAutoDockRadiusMeters,
        SafeDockRadiusMeters = StationDockConstants.DefaultSafeDockRadiusMeters,
        MaxDockDistanceMeters = StationDockConstants.DefaultDockRangeMeters,
        KeepOutBoxEnabled = StationDockConstants.DefaultKeepOutBoxEnabled,
        KeepOutBoxOffset = StationDockConstants.DefaultKeepOutBoxOffset,
        KeepOutBoxSize = StationDockConstants.DefaultKeepOutBoxSize,
        KeepOutBoxYawOffset = StationDockConstants.DefaultKeepOutBoxYawOffset
      };
    }

    public static DockingProfileConfig CreateVehicleDefault()
    {
      return new DockingProfileConfig
      {
        DockOffset = Vector3.zero,
        DockYawOffset = 0f,
        EntryExitOffset = StationDockConstants.DefaultEntryExitOffset,
        ExitYawOffset = 0f,
        MinClearanceMeters = StationDockConstants.DefaultMinDockClearanceMeters,
        VisualizeDockPoints = false,
        AutoDockEnabled = false,
        AutoDockRadiusMeters = StationDockConstants.DefaultAutoDockRadiusMeters,
        MaxDockDistanceMeters = StationDockConstants.DefaultDockRangeMeters,
        KeepOutBoxEnabled = false,
        KeepOutBoxOffset = StationDockConstants.DefaultKeepOutBoxOffset,
        KeepOutBoxSize = StationDockConstants.DefaultKeepOutBoxSize,
        KeepOutBoxYawOffset = StationDockConstants.DefaultKeepOutBoxYawOffset
      };
    }
  }

  /// <summary>
  /// Output of the deterministic docking pose and two-phase duration solver.
  /// </summary>
  public struct StationDockAlignmentResult
  {
    public bool IsValid;
    public StationDockFailureReason FailureReason;
    public int SelectedClampIndex;
    public Vector3 DesiredWorldPosition;
    public Quaternion DesiredWorldRotation;
    public Vector3 EntryExitWorldPosition;
    public Quaternion EntryExitWorldRotation;
    public bool RequiresEntryStaging;
    public float StageDurationSeconds;
    public float EffectiveClearanceMeters;
    public float HullHalfExtentAlongNormal;
    public float HullSpinRadiusMeters;
    public float SnappedWorldYawDegrees;
    public float TurnDurationSeconds;
    public float MoveDurationSeconds;
    public float TotalDurationSeconds;
    public float TurnFraction;
  }

  /// <summary>
  /// Result of evaluating nearby docking targets for the HUD prompt.
  /// </summary>
  public sealed class StationDockHudQueryResult
  {
    public StationDockAvailability Availability { get; set; }
    public StationDockCandidate? NearestCandidate { get; set; }
    public string TargetName { get; set; } = string.Empty;
    public float DistanceMeters { get; set; }
    public bool CanTriggerHotkey { get; set; }
    public bool IsUndockAction { get; set; }
  }
}
