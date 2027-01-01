using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Prefabs;
using ValheimVehicles.RPC;
using ValheimVehicles.Integrations;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.Enums;
using ValheimVehicles.Enums;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Controllers;

/// <summary>
/// Unified per-vehicle docking controller managing Vehicle-to-Station docking,
/// Rail-to-Vehicle towing, and Vehicle-to-Vehicle tethering using a two-phase
/// rotate-first-then-translate kinematic state machine and server-synced zero-damage safety.
/// </summary>
public class VehicleDockController : MonoBehaviour
{
  private VehicleManager? _manager;
  private StationDockPhase _currentPhase = StationDockPhase.Undocked;
  private StationDockTargetKind _activeTargetKind = StationDockTargetKind.Station;
  private string _dockedStationId = string.Empty;
  private VehicleStationComponent? _dockedStation;
  private VehicleManager? _dockedParentVehicle;
  private int _dockedParentVehicleId;
  private int _selectedClampIndex = -1;
  private float _snappedWorldYawDegrees;
  private bool _isNoDamageActive;
  private string _dockChannels = StationDockConstants.DefaultDockChannel;
  private StationDockFailureReason _lastFailureReason = StationDockFailureReason.None;

  // Three-phase approach + guided exit state
  private Vector3 _startPosition;
  private Quaternion _startRotation = Quaternion.identity;
  private Vector3 _stagingPosition;
  private Vector3 _targetPosition;
  private Quaternion _targetRotation = Quaternion.identity;
  private Vector3 _exitPosition;
  private Quaternion _exitRotation = Quaternion.identity;
  private bool _hasExitPose;
  private Vector3 _dockedParentLocalPosition = InvalidDockedPosition;
  private Quaternion _dockedParentLocalRotation = Quaternion.identity;
  private bool _hasDockedParentLocalPose;
  private Vector3 _approachParentLocalTargetPos = InvalidDockedPosition;
  private Quaternion _approachParentLocalTargetRot = Quaternion.identity;
  private bool _hasApproachParentLocalTarget;
  private float _stageDurationSeconds;
  private float _turnDurationSeconds;
  private float _moveDurationSeconds;
  private float _elapsedApproachSeconds;
  private float _approachTimeoutSeconds = StationDockConstants.DefaultApproachTimeoutSeconds;
  private float _exitMoveDurationSeconds;
  private float _exitTurnDurationSeconds;
  private float _elapsedExitSeconds;
  private float _exitTimeoutSeconds = StationDockConstants.DefaultApproachTimeoutSeconds;
  private float _undockRemainingSeconds;
  private int _suppressJumpFrame = -1;
  private bool _hasRestoredFromZdo;
  private bool _hasResolvedActiveTarget;
  private float _restoredTargetGraceRemainingSeconds;
  private bool _collidersDisabledForTransit;
  private bool _damageCollidersDisabledForDock;

  internal const float DefaultRestoredTargetGraceSeconds = 15f;
  private const float LargePoseDeltaSnapDistanceSqr = 0.25f;
  private const float LargePoseDeltaSnapAngleDegrees = 5f;
  private static readonly Vector3 InvalidDockedPosition = new(float.NaN, float.NaN, float.NaN);

  // Per-vehicle docking defaults (shared configurator)
  private float _minDockClearance = StationDockConstants.DefaultMinDockClearanceMeters;
  private Vector3 _entryExitOffset = StationDockConstants.DefaultEntryExitOffset;
  private float _exitYawOffset;
  private bool _visualizeDockPoints;

  private readonly List<(Collider A, Collider B)> _ignoredUndockCollisions = [];
  private readonly List<(Collider A, Collider B)> _ignoredTetherCollisions = [];
  private readonly HashSet<string> _autoDockRearmStations = new(StringComparer.Ordinal);
  private readonly List<string> _autoDockRearmClearScratch = [];
  private int _cachedPersistentZdoId;

  // Standalone dock tether rope visual (works with or without VehicleTools).
  private const int TetherRopeSegments = 12;
  private const int MaxTetherRopeVertices =
    DockTieOffRopeCore.CleatWrapPrefixVertices +
    (TetherRopeSegments + 1) +
    DockTieOffRopeCore.CleatWrapSuffixVertices;
  private const float TetherRopeWidth = 0.09f;
  internal static readonly Vector3 StationTetherLocalOffset = new(0f, 1.1f, 0f);
  private static readonly Color TetherRopeColor = new(0.62f, 0.46f, 0.28f, 0.95f);
  private static Material? _sharedRopeTetherMaterial;
  private static Material? _sharedFallbackTetherMaterial;
  private GameObject? _tetherRopeObject;
  private LineRenderer? _tetherLine;
  private readonly Vector3[] _tetherPositions = new Vector3[MaxTetherRopeVertices];

  internal LineRenderer? DockTetherLine => _tetherLine;
  internal bool IsDockTetherRopeVisible => _tetherRopeObject != null && _tetherRopeObject.activeSelf;

  internal static void ClearCachedTetherMaterialsForTests()
  {
    _sharedRopeTetherMaterial = null;
    _sharedFallbackTetherMaterial = null;
  }

  // Session-scoped mutual no-damage pairs between vehicles that have docked/undocked together.
  // Cleared on world reload via WorldSessionState so releasing vehicles never damage each other.
  private static readonly HashSet<(int LowId, int HighId)> SessionNoDamageVehiclePairs = new();

  public static void RegisterSessionNoDamageVehiclePair(int vehicleIdA, int vehicleIdB)
  {
    if (vehicleIdA == 0 || vehicleIdB == 0 || vehicleIdA == vehicleIdB) return;
    var pair = vehicleIdA < vehicleIdB ? (vehicleIdA, vehicleIdB) : (vehicleIdB, vehicleIdA);
    SessionNoDamageVehiclePairs.Add(pair);
  }

  public static bool IsSessionNoDamageVehiclePair(int vehicleIdA, int vehicleIdB)
  {
    if (vehicleIdA == 0 || vehicleIdB == 0 || vehicleIdA == vehicleIdB) return false;
    var pair = vehicleIdA < vehicleIdB ? (vehicleIdA, vehicleIdB) : (vehicleIdB, vehicleIdA);
    return SessionNoDamageVehiclePairs.Contains(pair);
  }

  public static void ClearSessionNoDamageVehiclePairs()
  {
    SessionNoDamageVehiclePairs.Clear();
  }

  // Thin integration boundaries for headless NUnity testing.
  internal Func<Vector3, float>? WaterLevelProvider;
  internal Func<Vector3, float>? GroundHeightProvider;
  internal Func<string, bool>? StationFabricationLockProvider;
  internal Func<Bounds?>? HullBoundsProvider;

  public static event Action<VehicleDockController>? OnAnyDockStateChanged;
  public event Action<VehicleDockController>? OnDockStateChanged;

  public VehicleManager? Manager
  {
    get => _manager != null ? _manager : (_manager = GetComponent<VehicleManager>());
    internal set => _manager = value;
  }

  public StationDockPhase CurrentPhase => _currentPhase;
  public StationDockTargetKind ActiveTargetKind => _activeTargetKind;
  public string DockedStationId => _dockedStationId;
  public VehicleStationComponent? DockedStation => _dockedStation;
  public VehicleManager? DockedParentVehicle => _dockedParentVehicle;
  public int DockedParentVehicleId => _dockedParentVehicleId;
  public int SelectedClampIndex
  {
    get => _selectedClampIndex;
    set => _selectedClampIndex = value;
  }

  public float SnappedWorldYawDegrees => _snappedWorldYawDegrees;
  public Vector3 TargetPosition => _targetPosition;
  public Quaternion TargetRotation => _targetRotation;
  public bool IsNoDamageActive => _isNoDamageActive;
  public string DockChannels => GetEffectiveDockChannels();
  public StationDockFailureReason LastFailureReason => _lastFailureReason;

  public bool TryGetAuthoritativeStationDockPose(out Vector3 position, out Quaternion rotation)
  {
    if (IsDockedAtStation &&
        StationDockAlignmentCore.IsFinite(_targetPosition) &&
        StationDockAlignmentCore.IsFinite(_targetRotation))
    {
      position = _targetPosition;
      rotation = _targetRotation;
      return true;
    }

    position = Vector3.zero;
    rotation = Quaternion.identity;
    return false;
  }

  /// <summary>
  /// Returns true with the authoritative world pose whenever this vehicle is docked at a station
  /// OR tethered to a resolved parent vehicle (so <see cref="VehicleZSyncTransform"/> never fights
  /// <see cref="VehicleDockController"/> on non-owner clients).
  /// </summary>
  public bool TryGetAuthoritativeDockedPose(out Vector3 position, out Quaternion rotation)
  {
    if (TryGetAuthoritativeStationDockPose(out position, out rotation))
    {
      return true;
    }

    if (IsTetheredToVehicle && _dockedParentVehicle != null)
    {
      var manager = Manager;
      if (manager != null &&
          manager.MovementController != null &&
          manager.MovementController.m_frozenSync != null &&
          manager.MovementController.m_frozenSync.isFrozen &&
          manager.MovementController.m_frozenSync.m_targetBody != null)
      {
        var syncPos = manager.MovementController.m_frozenSync.GetFrozenSyncPoint();
        var syncRot = manager.MovementController.m_frozenSync.GetFrozenSyncRotation();
        if (StationDockAlignmentCore.IsFinite(syncPos) && StationDockAlignmentCore.IsFinite(syncRot))
        {
          position = syncPos;
          rotation = syncRot;
          return true;
        }
      }

      if (TryComputeParentWorldPose(_dockedParentVehicle, out position, out rotation))
      {
        return true;
      }
    }

    position = Vector3.zero;
    rotation = Quaternion.identity;
    return false;
  }

  public bool EnsureRestoredFromZdo()
  {
    if (_hasRestoredFromZdo) return true;
    var manager = Manager;
    if (manager == null || manager.m_nview == null || !manager.m_nview.IsValid()) return false;
    if (manager.m_nview.GetZDO() == null) return false;
    RestoreFromZdo();
    return _hasRestoredFromZdo;
  }

  public List<string> GetDockChannels()
  {
    return DockingChannelCore.ParseChannels(DockChannels);
  }

  public void ApplyDockChannels(string? rawChannels, bool persistToZdo = true)
  {
    _dockChannels = DockingChannelCore.NormalizeChannelsString(rawChannels);
    if (persistToZdo)
    {
      var manager = Manager;
      if (manager != null && manager.m_nview != null && manager.m_nview.IsValid())
      {
        var zdo = manager.m_nview.GetZDO();
        if (zdo != null && zdo.IsValid())
        {
          if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
          zdo.Set(VehicleZdoVars.VehicleDockChannels, _dockChannels);
        }
      }
    }

    RaiseDockStateChanged();
  }

  private string GetEffectiveDockChannels()
  {
    var manager = Manager;
    if (manager != null && manager.m_nview != null && manager.m_nview.IsValid())
    {
      var zdo = manager.m_nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        var persisted = zdo.GetString(VehicleZdoVars.VehicleDockChannels, string.Empty);
        if (!string.IsNullOrWhiteSpace(persisted))
        {
          _dockChannels = DockingChannelCore.NormalizeChannelsString(persisted);
        }
      }
    }

    return string.IsNullOrWhiteSpace(_dockChannels)
      ? StationDockConstants.DefaultDockChannel
      : _dockChannels;
  }

  internal static string ResolveVehicleDockChannels(VehicleManager? vehicle)
  {
    if (vehicle == null) return StationDockConstants.DefaultDockChannel;
    var dockCtrl = vehicle.GetComponent<VehicleDockController>();
    if (dockCtrl != null)
    {
      return dockCtrl.DockChannels;
    }

    if (vehicle.m_nview != null && vehicle.m_nview.IsValid())
    {
      var zdo = vehicle.m_nview.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        return DockingChannelCore.NormalizeChannelsString(
          zdo.GetString(VehicleZdoVars.VehicleDockChannels, StationDockConstants.DefaultDockChannel));
      }
    }

    return StationDockConstants.DefaultDockChannel;
  }
  public float MinDockClearance => _minDockClearance;
  public Vector3 EntryExitOffset => _entryExitOffset;
  public float ExitYawOffset => _exitYawOffset;
  public bool VisualizeDockPoints => _visualizeDockPoints;
  public bool AreTransitCollidersDisabled => _collidersDisabledForTransit;
  public bool AreDamageCollidersDisabled => _damageCollidersDisabledForDock;
  public bool IsAutoDockLockedOutForStation(string? stationId) =>
    !string.IsNullOrEmpty(stationId) && _autoDockRearmStations.Contains(stationId!);

  public bool IsEnteringDock =>
    _currentPhase == StationDockPhase.StagingToEntry ||
    _currentPhase == StationDockPhase.Rotating ||
    _currentPhase == StationDockPhase.Translating;

  public bool IsExitingDock => _currentPhase == StationDockPhase.ExitingDock;

  public bool IsDockingOrDocked =>
    IsEnteringDock ||
    _currentPhase == StationDockPhase.Docked;

  public bool IsDockingOrDockedAtStation =>
    IsDockingOrDocked &&
    _activeTargetKind == StationDockTargetKind.Station &&
    !string.IsNullOrEmpty(_dockedStationId);

  public bool IsDockedAtStation =>
    _currentPhase == StationDockPhase.Docked &&
    _activeTargetKind == StationDockTargetKind.Station &&
    !string.IsNullOrEmpty(_dockedStationId);

  public bool IsTetheredToVehicle =>
    _currentPhase == StationDockPhase.Docked &&
    _activeTargetKind == StationDockTargetKind.Vehicle &&
    _dockedParentVehicleId != 0;

  public bool IsStationDockedNoDamageActive
  {
    get
    {
      // Always guarantee zero collision/ram damage while kinematically transiting into or out of a dock
      // AND while tethered as a child vehicle (only the parent vehicle collides/damages while docked),
      // even if a server admin disabled DisableDamageWhileStationDocked.
      if (IsEnteringDock || IsExitingDock || IsTetheredToVehicle)
      {
        return true;
      }

      if (!DockingConfig.IsDisableDamageWhileStationDocked) return false;
      if (_isNoDamageActive || IsDockingOrDocked || _currentPhase == StationDockPhase.Undocking)
      {
        return true;
      }

      return ReadNoDamageFlagFromZdo();
    }
  }

  public DockingProfileConfig GetDockingProfile()
  {
    return new DockingProfileConfig
    {
      DockOffset = Vector3.zero,
      DockYawOffset = 0f,
      EntryExitOffset = _entryExitOffset,
      ExitYawOffset = _exitYawOffset,
      MinClearanceMeters = _minDockClearance,
      VisualizeDockPoints = _visualizeDockPoints
    };
  }

  public void ApplyMinDockClearance(float clearanceMeters, bool persistToZdo = true)
  {
    _minDockClearance = DockingConfiguratorCore.ClampClearanceMeters(clearanceMeters);
    if (persistToZdo) PersistVehicleDockProfileToZdo();
  }

  public void ApplyEntryExitOffset(Vector3 offset, bool persistToZdo = true)
  {
    _entryExitOffset = DockingConfiguratorCore.ClampOffset(offset);
    if (persistToZdo) PersistVehicleDockProfileToZdo();
  }

  public void ApplyExitYawOffset(float yawDegrees, bool persistToZdo = true)
  {
    _exitYawOffset = DockingConfiguratorCore.NormalizeYawDegrees(yawDegrees);
    if (persistToZdo) PersistVehicleDockProfileToZdo();
  }

  public void SetVisualizeDockPoints(bool visible)
  {
    _visualizeDockPoints = visible;
    var visualizer = VehicleDockPointVisualizer.EnsureForVehicle(this);
    visualizer.SetVisible(visible);
  }

  public bool ShouldSuppressJumpInputThisFrame =>
    StationDockHotkeyCore.ShouldSuppressJumpInput(
      _suppressJumpFrame == Time.frameCount,
      IsDockingOrDocked);

  public string ActiveTargetDisplayName
  {
    get
    {
      if (_activeTargetKind == StationDockTargetKind.Station)
      {
        if (_dockedStation != null && !string.IsNullOrWhiteSpace(_dockedStation.StationName))
        {
          return _dockedStation.StationName;
        }

        return string.IsNullOrEmpty(_dockedStationId) ? "Vehicle Station" : _dockedStationId;
      }

      if (_dockedParentVehicle != null)
      {
        return GetVehicleDisplayName(_dockedParentVehicle);
      }

      return _dockedParentVehicleId != 0 ? $"Vehicle #{_dockedParentVehicleId}" : string.Empty;
    }
  }

  private void Awake()
  {
    _manager = GetComponent<VehicleManager>();
    VehicleStationDockRegistry.EnsureRegisteredWithLogisticsBridge();
  }

  public Vector3 DockedParentLocalPosition => _dockedParentLocalPosition;
  public Quaternion DockedParentLocalRotation => _dockedParentLocalRotation;
  public bool HasDockedParentLocalPose => _hasDockedParentLocalPose;
  public int ActiveIgnoredTetherCollisionCount => _ignoredTetherCollisions.Count;

  private void OnDestroy()
  {
    DestroyDockTetherRope();
    RestoreIgnoredTetherCollisions();
    RestoreIgnoredUndockCollisions();
    var persistentId = Manager != null ? Manager.PersistentZdoId : _cachedPersistentZdoId;
    if (persistentId != 0)
    {
      VehicleStationDockRegistry.UnregisterStationDock(persistentId);
    }
  }

  private void LateUpdate()
  {
    UpdateDockTetherRope();
  }

  public void MarkDockHotkeyPressedThisFrame()
  {
    _suppressJumpFrame = Time.frameCount;
  }

  public int GetDockedChildCount()
  {
    var manager = Manager;
    if (manager == null || manager.PersistentZdoId == 0) return 0;
    return VehicleManager.VehicleParentToChildrenMap.TryGetValue(manager.PersistentZdoId, out var children)
      ? children.Count
      : 0;
  }

  public bool HasDockedChildren => GetDockedChildCount() > 0;

  public StationDockVehicleKind ResolveVehicleKind()
  {
    var manager = Manager;
    if (manager == null) return StationDockVehicleKind.Water;
    if (manager.IsRailVehicle || manager.vehicleVariant == VehicleVariant.Rail) return StationDockVehicleKind.Rail;
    if (manager.IsLandVehicle || manager.vehicleVariant == VehicleVariant.Land) return StationDockVehicleKind.Land;
    if (manager.vehicleVariant == VehicleVariant.Air) return StationDockVehicleKind.Air;
    if (manager.vehicleVariant == VehicleVariant.Sub) return StationDockVehicleKind.Submarine;
    return StationDockVehicleKind.Water;
  }

  public static string GetVehicleDisplayName(VehicleManager? vehicle)
  {
    if (vehicle == null) return "Vehicle";
    var customName = vehicle.VehicleConfigSync != null ? vehicle.Config?.VehicleName : null;
    if (!string.IsNullOrWhiteSpace(customName))
    {
      return customName!.Trim();
    }

    return vehicle.PersistentZdoId != 0
      ? $"Vehicle #{vehicle.PersistentZdoId}"
      : (string.IsNullOrWhiteSpace(vehicle.name) ? "Vehicle" : vehicle.name.Replace("(Clone)", string.Empty).Trim());
  }

  public static string GetVariantLabel(VehicleManager? vehicle)
  {
    if (vehicle == null) return "Water";
    if (vehicle.IsRailVehicle || vehicle.vehicleVariant == VehicleVariant.Rail) return "Rail";
    if (vehicle.IsLandVehicle || vehicle.vehicleVariant == VehicleVariant.Land) return "Land";
    if (vehicle.vehicleVariant == VehicleVariant.Air) return "Air";
    if (vehicle.vehicleVariant == VehicleVariant.Sub) return "Sub";
    return "Water";
  }

  /// <summary>
  /// Resolves the authoritative world-space dock point for a Vehicle Station using its configured
  /// <see cref="VehicleStationComponent.DockOffset"/>. Station-side tie-off clamps only anchor the
  /// visual tether rope and do not override the station's dock offset.
  /// </summary>
  public static Vector3 ResolveStationDockWorldPosition(VehicleStationComponent station)
  {
    if (station == null) return Vector3.zero;
    return station.transform.TransformPoint(station.DockOffset);
  }

  public static Vector3 ResolveStationExitWorldPosition(VehicleStationComponent station)
  {
    if (station == null) return Vector3.zero;
    var targetPose = StationDockAlignmentCore.ComputeStationTargetPose(
      station.transform.position,
      station.transform.rotation,
      station.DockOffset,
      station.DockYawOffset,
      stationClamp: null);
    StationDockAlignmentCore.ComputeEntryExitWorldPose(
      targetPose,
      station.EntryExitOffset,
      station.ExitYawOffset,
      minClearanceMeters: 0f,
      hullSpinRadiusMeters: 0f,
      out var exitWorldPos,
      out _);
    return exitWorldPos;
  }

  /// <summary>
  /// Resolves the vehicle's closest active Dock Clamp attach position to <paramref name="targetWorldPos"/>,
  /// falling back to the vehicle's rigidbody/transform position when no dock clamp is attached.
  /// </summary>
  public static Vector3 ResolveClosestDockReferencePosition(VehicleManager? vehicle, Vector3 targetWorldPos)
  {
    if (vehicle == null) return Vector3.zero;
    var fallback = vehicle.MovementController != null && vehicle.MovementController.m_body != null
      ? vehicle.MovementController.m_body.position
      : vehicle.transform.position;

    var pieces = vehicle.PiecesController;
    if (pieces == null || pieces.m_dockClamps == null || pieces.m_dockClamps.Count == 0)
    {
      return fallback;
    }

    var bestPos = fallback;
    var bestDistSq = float.PositiveInfinity;
    var foundClamp = false;
    var clamps = pieces.m_dockClamps;
    for (var i = 0; i < clamps.Count; i++)
    {
      var clamp = clamps[i];
      if (clamp == null || !clamp.isActiveAndEnabled) continue;
      var pos = clamp.WorldAttachPosition;
      var sq = (pos - targetWorldPos).sqrMagnitude;
      if (sq < bestDistSq)
      {
        bestDistSq = sq;
        bestPos = pos;
        foundClamp = true;
      }
    }

    return foundClamp ? bestPos : fallback;
  }

  /// <summary>
  /// Resolves the physical world-space tether attachment point for a Vehicle Station:
  /// prefers a linked station-side Dock Clamp when present, otherwise attaches to the
  /// actual Vehicle Station (its optional <c>attachpoint</c> child or central post)
  /// rather than the empty-water <see cref="VehicleStationComponent.DockOffset"/>.
  /// </summary>
  public static Vector3 ResolveStationTetherWorldPosition(VehicleStationComponent station)
  {
    if (station == null) return Vector3.zero;
    var linkedClamp = VehicleDockClampComponent.FindNearestStationClamp(
      station.transform.position,
      DockingConfig.ClampLinkRadiusMeters);
    if (linkedClamp != null)
    {
      return linkedClamp.WorldAttachPosition;
    }

    var attachPoint = station.transform.Find("attachpoint");
    if (attachPoint != null)
    {
      return attachPoint.position;
    }

    return station.transform.TransformPoint(StationTetherLocalOffset);
  }

  /// <summary>
  /// Collects all active non-rail vehicles (Water, Land, Air, Submarine) relative to a Vehicle Station
  /// so the station's Vehicles tab can list and dock/undock them alongside rail vehicles.
  /// </summary>
  public static List<StationDockCandidate> BuildStationVehicleCandidates(
    VehicleStationComponent? station,
    float maxRangeMeters)
  {
    if (station == null) return new List<StationDockCandidate>();
    return BuildStationVehicleCandidates(
      station.StationId,
      ResolveStationDockWorldPosition(station),
      maxRangeMeters,
      station.DockChannels);
  }

  /// <summary>
  /// Collects all active non-rail vehicles (Water, Land, Air, Submarine) relative to a station ID
  /// and dock world position.
  /// </summary>
  public static List<StationDockCandidate> BuildStationVehicleCandidates(
    string? stationId,
    Vector3 stationDockWorldPosition,
    float maxRangeMeters,
    string? stationDockChannels = null)
  {
    var results = new List<StationDockCandidate>();
    if (string.IsNullOrWhiteSpace(stationId)) return results;

    var trimmedStationId = stationId!.Trim();
    var resolvedStationChannels = !string.IsNullOrWhiteSpace(stationDockChannels)
      ? DockingChannelCore.NormalizeChannelsString(stationDockChannels)
      : (VehicleStationComponent.ActiveById.TryGetValue(trimmedStationId, out var activeStation) && activeStation != null
        ? activeStation.DockChannels
        : StationDockConstants.DefaultDockChannel);
    var safeRange = StationDockAlignmentCore.IsFinite(maxRangeMeters) && maxRangeMeters > 0f
      ? maxRangeMeters
      : DockingConfig.DockRangeMeters;
    VehicleStationComponent.ActiveById.TryGetValue(trimmedStationId, out var stationForRange);
    var stationAutoDockRadius = stationForRange != null
      ? stationForRange.AutoDockRadius
      : StationDockConstants.DefaultAutoDockRadiusMeters;
    var stationSafeDockRadius = stationForRange != null
      ? stationForRange.SafeDockRadius
      : StationDockConstants.DefaultSafeDockRadiusMeters;
    var stationMaxDockDistance = stationForRange != null
      ? stationForRange.GetEffectiveMaxDockDistance(safeRange)
      : safeRange;
    var stationExitWorldPos = stationForRange != null
      ? ResolveStationExitWorldPosition(stationForRange)
      : stationDockWorldPosition;
    var requireClamp = DockingConfig.IsDockClampRequiredOnVehicle;

    foreach (var kvp in VehicleManager.VehicleInstances)
    {
      var vehicle = kvp.Value;
      if (vehicle == null) continue;
      if (vehicle.IsRailVehicle || vehicle.vehicleVariant == VehicleVariant.Rail) continue;

      var vehiclePos = ResolveClosestDockReferencePosition(vehicle, stationDockWorldPosition);
      var withinManualRange = DockingConfiguratorCore.IsWithinStationManualDockRange(
        vehiclePos,
        stationDockWorldPosition,
        stationExitWorldPos,
        stationMaxDockDistance,
        stationAutoDockRadius,
        stationSafeDockRadius,
        out var dist,
        out var effectiveRange);
      var clampCount = vehicle.PiecesController != null ? vehicle.PiecesController.m_dockClamps.Count : 0;

      var dockCtrl = vehicle.GetComponent<VehicleDockController>();
      var vehicleChannels = ResolveVehicleDockChannels(vehicle);
      var isChannelCompatible = DockingChannelCore.HasSharedChannel(resolvedStationChannels, vehicleChannels);
      var phase = dockCtrl != null ? dockCtrl.CurrentPhase : StationDockPhase.Undocked;
      var vehicleId = vehicle.PersistentZdoId != 0 ? vehicle.PersistentZdoId : kvp.Key;
      var isDockedAtThisStation =
        (dockCtrl != null &&
         dockCtrl.IsDockedAtStation &&
         string.Equals(dockCtrl.DockedStationId, trimmedStationId, StringComparison.Ordinal)) ||
        (vehicleId != 0 &&
         VehicleStationDockRegistry.TryGetDockedStationForVehicle(vehicleId, out var regStationId) &&
         string.Equals(regStationId, trimmedStationId, StringComparison.Ordinal));
      var isDockedElsewhere =
        !isDockedAtThisStation &&
        ((dockCtrl != null && dockCtrl.IsDockedAtStation) ||
         (vehicleId != 0 &&
          VehicleStationDockRegistry.IsVehicleDockedAtAnyStation(vehicleId)));
      var isOccupied = VehicleStationDockRegistry.IsStationOccupiedByOther(trimmedStationId, vehicleId);
      var isFabricating = dockCtrl != null && dockCtrl.IsStationLockedByFabrication(trimmedStationId);
      var inRange = withinManualRange || isDockedAtThisStation;

      var statusBadge = StationDockQueryCore.FormatStationVehicleStatusBadge(
        isDockedHere: isDockedAtThisStation,
        currentPhase: phase,
        isDockedElsewhere: isDockedElsewhere,
        requireDockClampOnVehicle: requireClamp,
        hasDockClamp: clampCount > 0,
        isFabricating: isFabricating,
        isOccupied: isOccupied,
        isInRange: inRange,
        isChannelCompatible: isChannelCompatible,
        distanceMeters: dist,
        maxRangeMeters: effectiveRange);

      results.Add(new StationDockCandidate
      {
        TargetKind = StationDockTargetKind.Vehicle,
        TargetId = vehicleId != 0 ? $"vehicle_{vehicleId}" : vehicle.name,
        VehiclePersistentId = vehicleId,
        DisplayName = GetVehicleDisplayName(vehicle),
        VariantLabel = GetVariantLabel(vehicle),
        WorldPosition = vehiclePos,
        DistanceMeters = dist,
        EffectiveMaxRangeMeters = effectiveRange,
        IsInRange = inRange,
        IsOccupied = isOccupied,
        IsFabricating = isFabricating,
        IsDockedHere = isDockedAtThisStation,
        IsCurrentParent = false,
        IsCurrentChild = isDockedAtThisStation,
        IsRailVehicle = false,
        HasDockClamp = clampCount > 0,
        ClampCount = clampCount,
        DockChannels = vehicleChannels,
        IsChannelCompatible = isChannelCompatible,
        StatusBadge = statusBadge
      });
    }

    return results;
  }

  /// <summary>
  /// Initiates station docking for a non-rail vehicle by its persistent ZDO ID from a Vehicle Station UI.
  /// </summary>
  public static bool TryDockVehicleAtStation(int vehiclePersistentId, string stationId, out string errorReason)
  {
    errorReason = string.Empty;
    if (vehiclePersistentId == 0 ||
        !VehicleManager.VehicleInstances.TryGetValue(vehiclePersistentId, out var vehicle) ||
        vehicle == null)
    {
      errorReason = FormatFailureReason(StationDockFailureReason.TargetUnavailable);
      return false;
    }

    var dockCtrl = vehicle.GetOrAddDockController();
    if (dockCtrl.RequestStationDock(stationId))
    {
      return true;
    }

    errorReason = FormatFailureReason(dockCtrl.LastFailureReason);
    return false;
  }

  /// <summary>
  /// Initiates undocking for a non-rail vehicle by its persistent ZDO ID from a Vehicle Station UI.
  /// </summary>
  public static bool TryUndockVehicleFromStation(int vehiclePersistentId, out string errorReason)
  {
    return TryUndockVehicleFromStationInternal(vehiclePersistentId, useGuidedExit: false, out errorReason);
  }

  /// <summary>
  /// Initiates guided undock &amp; exit (moving to the station's Exit Point before releasing physics)
  /// for a non-rail vehicle by its persistent ZDO ID from a Vehicle Station UI.
  /// </summary>
  public static bool TryUndockAndExitVehicleFromStation(int vehiclePersistentId, out string errorReason)
  {
    return TryUndockVehicleFromStationInternal(vehiclePersistentId, useGuidedExit: true, out errorReason);
  }

  private static bool TryUndockVehicleFromStationInternal(
    int vehiclePersistentId,
    bool useGuidedExit,
    out string errorReason)
  {
    errorReason = string.Empty;
    if (vehiclePersistentId == 0 ||
        !VehicleManager.VehicleInstances.TryGetValue(vehiclePersistentId, out var vehicle) ||
        vehicle == null)
    {
      errorReason = FormatFailureReason(StationDockFailureReason.TargetUnavailable);
      return false;
    }

    var dockCtrl = vehicle.GetOrAddDockController();
    var ok = useGuidedExit ? dockCtrl.RequestUndockAndExit() : dockCtrl.RequestUndock();
    if (ok)
    {
      return true;
    }

    errorReason = FormatFailureReason(dockCtrl.LastFailureReason);
    return false;
  }

  public static string FormatFailureReason(StationDockFailureReason reason)
  {
    return reason switch
    {
      StationDockFailureReason.Disabled => "Vehicle docking is disabled in config.",
      StationDockFailureReason.RailCannotBeChild => "Rail vehicles are Parent-only and cannot dock as a Child.",
      StationDockFailureReason.SelfDocking => "A vehicle cannot dock to itself.",
      StationDockFailureReason.CircularParenting => "Circular parent-child docking is not allowed.",
      StationDockFailureReason.MissingDockClamp => "A Vehicle Dock Clamp is required on the vehicle to dock.",
      StationDockFailureReason.TargetUnavailable => "Selected dock target is no longer available.",
      StationDockFailureReason.OutOfRange => "Target is out of docking range.",
      StationDockFailureReason.StationOccupied => "This Vehicle Station dock is already occupied.",
      StationDockFailureReason.FabricationLocked => "Vehicle Station is busy fabricating.",
      StationDockFailureReason.BlockedOrTimedOut => "Docking approach timed out or was blocked.",
      StationDockFailureReason.NotDocked => "Vehicle is not currently docked.",
      StationDockFailureReason.ChannelMismatch => "Docking channel mismatch. Add a shared channel on both the vehicle and dock.",
      _ => "Unable to complete docking action."
    };
  }

  public bool RequestStationDock(
    string stationId,
    int explicitClampIndex = -1,
    int? worldYawSnapDegrees = null)
  {
    if (Manager == null)
    {
      _lastFailureReason = StationDockFailureReason.InvalidVehicle;
      return false;
    }

    var snap = StationDockAlignmentCore.NormalizeWorldYawSnapDegrees(
      worldYawSnapDegrees ?? DockingConfig.WorldYawSnapDegrees);
    return VehicleDockRPC.RequestStationDock(Manager, stationId, explicitClampIndex, snap);
  }

  public bool RequestVehicleTether(VehicleManager parentVehicle, int explicitChildClampIndex = -1)
  {
    if (Manager == null || parentVehicle == null)
    {
      _lastFailureReason = StationDockFailureReason.InvalidVehicle;
      return false;
    }

    return VehicleDockRPC.RequestVehicleTether(parentVehicle, Manager, explicitChildClampIndex);
  }

  public bool RequestPullChildVehicle(VehicleManager childVehicle, int explicitChildClampIndex = -1)
  {
    if (Manager == null || childVehicle == null)
    {
      _lastFailureReason = StationDockFailureReason.InvalidVehicle;
      return false;
    }

    // Parent NEVER moves: this vehicle stays Parent, childVehicle moves as Child.
    return VehicleDockRPC.RequestVehicleTether(Manager, childVehicle, explicitChildClampIndex);
  }

  public bool RequestUndock()
  {
    if (Manager == null)
    {
      _lastFailureReason = StationDockFailureReason.InvalidVehicle;
      return false;
    }

    return VehicleDockRPC.RequestUndock(Manager, useGuidedExit: false);
  }

  public bool RequestUndockAndExit()
  {
    if (Manager == null)
    {
      _lastFailureReason = StationDockFailureReason.InvalidVehicle;
      return false;
    }

    return VehicleDockRPC.RequestUndock(Manager, useGuidedExit: true);
  }

  public bool RequestUndockOrReleaseAll()
  {
    if (IsDockingOrDocked)
    {
      return RequestUndock();
    }

    if (HasDockedChildren)
    {
      return ReleaseAllDockedChildren() > 0;
    }

    _lastFailureReason = StationDockFailureReason.NotDocked;
    return false;
  }

  /// <summary>
  /// Shared nearest-dock / release entry point used by both <see cref="MechanismSwitch"/>
  /// and <see cref="VehicleDockClampComponent"/>. Releases the dock if currently docking or docked;
  /// otherwise initiates docking to the nearest eligible Station (or Parent Vehicle when
  /// <paramref name="stationsOnly"/> is <c>false</c>) within range.
  /// </summary>
  public bool TryDockOrUndockNearest(
    out string feedbackMessage,
    int explicitClampIndex = -1,
    bool stationsOnly = false)
  {
    var manager = Manager;
    if (manager == null || manager.MovementController == null || manager.PiecesController == null)
    {
      feedbackMessage = FormatFailureReason(StationDockFailureReason.InvalidVehicle);
      return false;
    }

    var parentId = manager.m_nview != null && manager.m_nview.GetZDO() != null
      ? manager.m_nview.GetZDO().GetInt(VehicleZdoVars.MBParentId, 0)
      : manager.ParentManagerId;

    if (MechanismSwitchCore.IsCurrentlyDocked(IsDockingOrDocked, manager.VehicleParent != null, parentId))
    {
      RequestUndock();
      feedbackMessage = string.IsNullOrWhiteSpace(ModTranslations.DockingMessages_Undocked)
        ? "Undocked"
        : ModTranslations.DockingMessages_Undocked;
      return true;
    }

    var candidates = BuildDockCandidates(DockingConfig.DockRangeMeters);
    var sorted = StationDockListCore.FilterAndSort(
      candidates,
      new GuiListState(sortAscending: true),
      StationDockSortField.Distance);

    var resolvedClampIndex = explicitClampIndex >= 0 ? explicitClampIndex : _selectedClampIndex;
    for (var i = 0; i < sorted.Count; i++)
    {
      var candidate = sorted[i];
      if (stationsOnly && candidate.TargetKind != StationDockTargetKind.Station)
      {
        continue;
      }

      if (!candidate.IsInRange || candidate.IsOccupied || candidate.IsFabricating || !candidate.IsChannelCompatible)
      {
        continue;
      }

      if (candidate.TargetKind == StationDockTargetKind.Station)
      {
        if (RequestStationDock(candidate.TargetId, resolvedClampIndex))
        {
          feedbackMessage = string.IsNullOrWhiteSpace(ModTranslations.DockingMessages_Docked)
            ? "Docking at station"
            : ModTranslations.DockingMessages_Docked;
          return true;
        }
      }
      else
      {
        var parentVehicle = VehicleManager.GetVehicle(candidate.VehiclePersistentId);
        if (parentVehicle != null && RequestVehicleTether(parentVehicle, resolvedClampIndex))
        {
          feedbackMessage = string.IsNullOrWhiteSpace(ModTranslations.DockingMessages_Docked)
            ? "Docking to parent vehicle"
            : ModTranslations.DockingMessages_Docked;
          return true;
        }
      }
    }

    feedbackMessage = stationsOnly
      ? "No dockable station in range."
      : (string.IsNullOrWhiteSpace(ModTranslations.DockingMessages_NoVehicleToDockFound)
        ? "No dockable station or vehicle in range."
        : ModTranslations.DockingMessages_NoVehicleToDockFound);
    return false;
  }

  public int ReleaseAllDockedChildren()
  {
    var manager = Manager;
    if (manager == null || manager.PersistentZdoId == 0) return 0;
    if (!VehicleManager.VehicleParentToChildrenMap.TryGetValue(manager.PersistentZdoId, out var children) ||
        children.Count == 0)
    {
      return 0;
    }

    var childIds = new List<int>(children);
    var released = 0;
    for (var i = 0; i < childIds.Count; i++)
    {
      var child = VehicleManager.GetVehicle(childIds[i]);
      if (child != null)
      {
        if (VehicleDockRPC.RequestUndock(child))
        {
          released++;
        }
      }
      else
      {
        VehicleManager.RemoveVehicleChildToParentMap(childIds[i], manager.PersistentZdoId);
        released++;
      }
    }

    if (released > 0)
    {
      RaiseDockStateChanged();
    }

    return released;
  }

  public bool RealignAtCurrentStation(int worldYawSnapDegrees)
  {
    if (!IsDockingOrDockedAtStation || _dockedStation == null)
    {
      _lastFailureReason = StationDockFailureReason.NotDocked;
      return false;
    }

    DockingConfig.SetWorldYawSnapDegrees(worldYawSnapDegrees);
    return RequestStationDock(_dockedStation.StationId, _selectedClampIndex, worldYawSnapDegrees);
  }

  internal void SetLastFailureReason(StationDockFailureReason failureReason)
  {
    _lastFailureReason = failureReason;
  }

  /// <summary>
  /// Validates whether this vehicle (Child) can dock at <paramref name="station"/> (Parent)
  /// without mutating docking phase or physics state. Used both by authoritative execution and
  /// by non-owner clients before forwarding a station-dock RPC so out-of-range or invalid
  /// requests fail immediately with the accurate <see cref="LastFailureReason"/>.
  /// </summary>
  internal bool TryValidateStationDock(
    VehicleStationComponent? station,
    int explicitClampIndex,
    int worldYawSnapDegrees,
    out StationDockAlignmentResult alignment,
    out StationDockFailureReason failureReason)
  {
    alignment = default;
    failureReason = StationDockFailureReason.None;

    if (!DockingConfig.IsStationDockingEnabled)
    {
      failureReason = StationDockFailureReason.Disabled;
      _lastFailureReason = failureReason;
      return false;
    }

    var manager = Manager;
    if (manager == null || manager.MovementController == null || manager.MovementController.m_body == null)
    {
      failureReason = StationDockFailureReason.InvalidVehicle;
      _lastFailureReason = failureReason;
      return false;
    }

    var vehicleKind = ResolveVehicleKind();
    if (vehicleKind == StationDockVehicleKind.Rail)
    {
      failureReason = StationDockFailureReason.RailCannotBeChild;
      _lastFailureReason = failureReason;
      return false;
    }

    if (station == null)
    {
      failureReason = StationDockFailureReason.TargetUnavailable;
      _lastFailureReason = failureReason;
      return false;
    }

    if (!DockingChannelCore.HasSharedChannel(DockChannels, station.DockChannels))
    {
      failureReason = StationDockFailureReason.ChannelMismatch;
      _lastFailureReason = failureReason;
      return false;
    }

    if (IsDockingOrDocked &&
        (_activeTargetKind != StationDockTargetKind.Station ||
         !string.Equals(_dockedStationId, station.StationId, StringComparison.Ordinal)))
    {
      failureReason = StationDockFailureReason.AlreadyDocked;
      _lastFailureReason = failureReason;
      return false;
    }

    if (IsStationLockedByFabrication(station.StationId))
    {
      failureReason = StationDockFailureReason.FabricationLocked;
      _lastFailureReason = failureReason;
      return false;
    }

    var persistentId = manager.PersistentZdoId;
    if (VehicleStationDockRegistry.IsStationOccupiedByOther(station.StationId, persistentId))
    {
      failureReason = StationDockFailureReason.StationOccupied;
      _lastFailureReason = failureReason;
      return false;
    }

    var stationPose = StationDockAlignmentCore.ComputeStationTargetPose(
      station.transform.position,
      station.transform.rotation,
      station.DockOffset,
      station.DockYawOffset,
      stationClamp: null);

    var body = manager.MovementController.m_body;
    var vehiclePos = body.position;
    var vehicleRot = body.rotation;

    var refPos = ResolveClosestDockReferencePosition(manager, stationPose.WorldPosition);
    var exitWorldPos = ResolveStationExitWorldPosition(station);
    var withinManualRange = DockingConfiguratorCore.IsWithinStationManualDockRange(
      refPos,
      stationPose.WorldPosition,
      exitWorldPos,
      station.GetEffectiveMaxDockDistance(DockingConfig.DockRangeMeters),
      station.AutoDockRadius,
      station.SafeDockRadius,
      out _,
      out _);
    if (!withinManualRange && !string.Equals(_dockedStationId, station.StationId, StringComparison.Ordinal))
    {
      failureReason = StationDockFailureReason.OutOfRange;
      _lastFailureReason = failureReason;
      return false;
    }

    var clampPoses = manager.PiecesController != null
      ? manager.PiecesController.GetDockClampPoses()
      : null;

    var waterEqY = vehicleKind == StationDockVehicleKind.Water
      ? ResolveWaterEquilibriumY(stationPose.WorldPosition, vehiclePos.y)
      : float.NaN;
    var groundY = vehicleKind == StationDockVehicleKind.Land
      ? ResolveGroundClearanceY(stationPose.WorldPosition)
      : float.NaN;

    var hullBounds = ResolveVehicleHullBounds();
    station.SyncDockingProfileFromZdo();
    SyncVehicleDockProfileFromZdo();
    var stationKeepOutBox = station.GetWorldKeepOutBoxPose();
    var effectiveMinClearance = stationKeepOutBox.Enabled
      ? 0f
      : DockingConfiguratorCore.ClampClearanceMeters(_minDockClearance);

    alignment = StationDockAlignmentCore.ComputeStationDockAlignment(
      vehiclePos,
      vehicleRot,
      vehicleKind,
      clampPoses,
      stationPose,
      DockingConfig.IsDockClampRequiredOnVehicle,
      explicitClampIndex,
      worldYawSnapDegrees,
      DockingConfig.ClampClearanceMeters,
      DockingConfig.YawTurnSpeedDegPerSec,
      DockingConfig.ApproachSpeedMetersPerSec,
      waterEqY,
      DockingConfig.MaxWaterVerticalDelta,
      groundY,
      hullBounds,
      effectiveMinClearance,
      station.EntryExitOffset,
      station.ExitYawOffset,
      stationKeepOutBox);

    if (!alignment.IsValid)
    {
      failureReason = alignment.FailureReason;
      _lastFailureReason = failureReason;
      return false;
    }

    return true;
  }

  /// <summary>
  /// Authoritatively begins two-phase docking of this vehicle (Child) to <paramref name="station"/> (Parent).
  /// </summary>
  public bool BeginStationDock(
    VehicleStationComponent? station,
    int explicitClampIndex,
    int worldYawSnapDegrees,
    out StationDockFailureReason failureReason)
  {
    if (!TryValidateStationDock(station, explicitClampIndex, worldYawSnapDegrees, out var alignment, out failureReason))
    {
      return false;
    }

    var manager = Manager!;
    var body = manager.MovementController!.m_body!;

    if (manager.MovementController.isPlayerHaulingVehicle)
    {
      manager.MovementController.ForceStopHauling(true);
    }

    // Detach any prior vehicle parent before switching to station dock.
    if (_dockedParentVehicle != null || manager.VehicleParent != null)
    {
      VehicleManager.RemoveVehicleParent(manager);
      _dockedParentVehicle = null;
      _dockedParentVehicleId = 0;
    }

    RestoreIgnoredUndockCollisions();

    _activeTargetKind = StationDockTargetKind.Station;
    _dockedStation = station;
    _dockedStationId = station!.StationId;
    _dockedParentVehicle = null;
    _dockedParentVehicleId = 0;
    _hasRestoredFromZdo = true;
    _hasResolvedActiveTarget = true;
    _restoredTargetGraceRemainingSeconds = 0f;
    _selectedClampIndex = alignment.SelectedClampIndex;
    _snappedWorldYawDegrees = alignment.SnappedWorldYawDegrees;
    _exitPosition = alignment.EntryExitWorldPosition;
    _exitRotation = alignment.EntryExitWorldRotation;
    _hasExitPose = StationDockAlignmentCore.IsFinite(alignment.EntryExitWorldPosition);

    StartTwoPhaseApproach(body, alignment);
    if (_currentPhase != StationDockPhase.Docked)
    {
      PersistNoDamageStateToZdo();
    }
    UpdateDockTetherRope();
    _lastFailureReason = failureReason;
    RaiseDockStateChanged();
    return true;
  }

  /// <summary>
  /// Validates whether this vehicle (Child) can tether to <paramref name="parentVehicle"/> (Parent)
  /// without mutating docking phase or physics state. Used both by authoritative execution and
  /// by non-owner clients before forwarding a vehicle-tether RPC.
  /// </summary>
  internal bool TryValidateVehicleTether(
    VehicleManager? parentVehicle,
    int explicitChildClampIndex,
    out StationDockAlignmentResult alignment,
    out StationDockFailureReason failureReason)
  {
    alignment = default;
    failureReason = StationDockFailureReason.None;

    if (!DockingConfig.IsStationDockingEnabled)
    {
      failureReason = StationDockFailureReason.Disabled;
      _lastFailureReason = failureReason;
      return false;
    }

    var manager = Manager;
    if (manager == null || manager.MovementController == null || manager.MovementController.m_body == null)
    {
      failureReason = StationDockFailureReason.InvalidVehicle;
      _lastFailureReason = failureReason;
      return false;
    }

    if (parentVehicle == null || parentVehicle.MovementController == null || parentVehicle.MovementController.m_body == null)
    {
      failureReason = StationDockFailureReason.TargetUnavailable;
      _lastFailureReason = failureReason;
      return false;
    }

    var childKind = ResolveVehicleKind();
    var hierarchyCheck = StationDockAlignmentCore.ValidateParentChildHierarchy(
      parentVehicle.PersistentZdoId,
      manager.PersistentZdoId,
      childKind == StationDockVehicleKind.Rail,
      id => VehicleManager.VehicleChildToParentMap.TryGetValue(id, out var p) ? p : 0);

    if (hierarchyCheck != StationDockFailureReason.None)
    {
      failureReason = hierarchyCheck;
      _lastFailureReason = failureReason;
      return false;
    }

    // Prevent self-docking even when PersistentZdoId is 0 in local/unit contexts.
    if (ReferenceEquals(parentVehicle, manager))
    {
      failureReason = StationDockFailureReason.SelfDocking;
      _lastFailureReason = failureReason;
      return false;
    }

    if (!DockingChannelCore.HasSharedChannel(DockChannels, ResolveVehicleDockChannels(parentVehicle)))
    {
      failureReason = StationDockFailureReason.ChannelMismatch;
      _lastFailureReason = failureReason;
      return false;
    }

    var childBody = manager.MovementController.m_body;
    var parentBody = parentVehicle.MovementController.m_body;

    var maxRange = DockingConfig.DockRangeMeters;
    var dist = Vector3.Distance(childBody.position, parentBody.position);
    if (dist > maxRange)
    {
      failureReason = StationDockFailureReason.OutOfRange;
      _lastFailureReason = failureReason;
      return false;
    }

    var childClamps = manager.PiecesController != null
      ? manager.PiecesController.GetDockClampPoses()
      : null;
    var parentClamps = parentVehicle.PiecesController != null
      ? parentVehicle.PiecesController.GetDockClampPoses()
      : null;

    alignment = StationDockAlignmentCore.ComputeVehicleTetherAlignment(
      childBody.position,
      childBody.rotation,
      childKind,
      childClamps,
      parentBody.position,
      parentBody.rotation,
      parentClamps,
      DockingConfig.IsDockClampRequiredOnVehicle,
      explicitChildClampIndex,
      DockingConfig.ClampClearanceMeters,
      DockingConfig.YawTurnSpeedDegPerSec,
      DockingConfig.ApproachSpeedMetersPerSec);

    if (!alignment.IsValid)
    {
      failureReason = alignment.FailureReason;
      _lastFailureReason = failureReason;
      return false;
    }

    return true;
  }

  /// <summary>
  /// Authoritatively begins two-phase docking of this vehicle (Child) to <paramref name="parentVehicle"/> (Parent).
  /// Invariant: Parent NEVER moves; only this Child rotates and translates into Parent's clamp.
  /// </summary>
  public bool BeginVehicleTether(
    VehicleManager? parentVehicle,
    int explicitChildClampIndex,
    out StationDockFailureReason failureReason)
  {
    if (!TryValidateVehicleTether(parentVehicle, explicitChildClampIndex, out var alignment, out failureReason))
    {
      return false;
    }

    var manager = Manager!;
    var childBody = manager.MovementController!.m_body!;

    if (manager.MovementController.isPlayerHaulingVehicle)
    {
      manager.MovementController.ForceStopHauling(true);
    }

    // Clear any prior station dock before tethering to a vehicle.
    if (!string.IsNullOrEmpty(_dockedStationId))
    {
      VehicleStationDockRegistry.UnregisterStationDock(manager.PersistentZdoId);
      _dockedStationId = string.Empty;
      _dockedStation = null;
    }

    RestoreIgnoredUndockCollisions();

    _activeTargetKind = StationDockTargetKind.Vehicle;
    _dockedParentVehicle = parentVehicle;
    _dockedParentVehicleId = parentVehicle!.PersistentZdoId;
    _hasRestoredFromZdo = true;
    _hasResolvedActiveTarget = true;
    _restoredTargetGraceRemainingSeconds = 0f;
    _selectedClampIndex = alignment.SelectedClampIndex;
    _snappedWorldYawDegrees = alignment.SnappedWorldYawDegrees;

    // Cache target pose in parent-local space so if the parent vehicle moves or turns
    // during the approach, the child tracks the live clamp position instead of docking into empty space.
    var parentBody = parentVehicle.MovementController != null ? parentVehicle.MovementController.m_body : null;
    var parentPos = parentBody != null ? parentBody.position : parentVehicle.transform.position;
    var parentRot = StationDockAlignmentCore.SafeNormalize(
      parentBody != null ? parentBody.rotation : parentVehicle.transform.rotation);
    var invParentRot = Quaternion.Inverse(parentRot);
    _approachParentLocalTargetPos = invParentRot * (alignment.DesiredWorldPosition - parentPos);
    _approachParentLocalTargetRot = StationDockAlignmentCore.SafeNormalize(invParentRot * alignment.DesiredWorldRotation);
    _hasApproachParentLocalTarget = StationDockAlignmentCore.IsFinite(_approachParentLocalTargetPos) &&
                                    StationDockAlignmentCore.IsFinite(_approachParentLocalTargetRot);

    StartTwoPhaseApproach(childBody, alignment);
    RegisterSessionNoDamageVehiclePair(manager.PersistentZdoId, parentVehicle.PersistentZdoId);
    ApplyTetherCollisionIgnore(parentVehicle);
    if (_currentPhase != StationDockPhase.Docked)
    {
      PersistNoDamageStateToZdo();
    }
    UpdateDockTetherRope();
    _lastFailureReason = failureReason;
    RaiseDockStateChanged();
    return true;
  }

  /// <summary>
  /// Releases the current dock/tether. By default (<paramref name="useGuidedExit"/> = <c>false</c>),
  /// releases the vehicle in place and applies an Auto-Dock rearm lockout until the vehicle leaves
  /// the station's outer rearm boundary. When <paramref name="useGuidedExit"/> is <c>true</c>,
  /// enters <see cref="StationDockPhase.ExitingDock"/> to guide the vehicle to the configured Exit Point
  /// before releasing physics.
  /// </summary>
  public bool BeginUndock(
    bool clearZdo = true,
    StationDockFailureReason failureReason = StationDockFailureReason.None,
    bool immediate = false,
    bool useGuidedExit = false)
  {
    var manager = Manager;
    var wasActive = _currentPhase != StationDockPhase.Undocked ||
                    !string.IsNullOrEmpty(_dockedStationId) ||
                    _dockedParentVehicle != null ||
                    (manager != null && manager.VehicleParent != null);

    if (!wasActive)
    {
      _lastFailureReason = StationDockFailureReason.NotDocked;
      return false;
    }

    var previousStation = _dockedStation;
    var previousStationId = previousStation != null && !string.IsNullOrEmpty(previousStation.StationId)
      ? previousStation.StationId
      : _dockedStationId;
    var previousParent = _dockedParentVehicle ?? manager?.VehicleParent;
    var wasStationDock = _activeTargetKind == StationDockTargetKind.Station &&
                         (previousStation != null || !string.IsNullOrEmpty(_dockedStationId));

    if (wasStationDock && !string.IsNullOrEmpty(previousStationId))
    {
      _autoDockRearmStations.Add(previousStationId);
    }

    if (manager != null)
    {
      VehicleStationDockRegistry.UnregisterStationDock(manager.PersistentZdoId);

      var priorParentId = previousParent != null && previousParent.PersistentZdoId != 0
        ? previousParent.PersistentZdoId
        : (_dockedParentVehicleId != 0 ? _dockedParentVehicleId : manager.ParentManagerId);
      if (priorParentId != 0)
      {
        // Keep parent and released child mutually immune to each other's damage colliders
        // for the rest of the session (cleared on world reload) so separating ships never damage each other.
        RegisterSessionNoDamageVehiclePair(manager.PersistentZdoId, priorParentId);
      }

      if (previousParent != null || manager.ParentManagerId != 0)
      {
        VehicleManager.RemoveVehicleParent(manager);
      }

      if (manager.PiecesController != null)
      {
        var primaryClamp = manager.PiecesController.PrimaryDockClamp;
        if (primaryClamp != null)
        {
          ToolsServiceRegistry.Current.RemoveAllRopes(primaryClamp);
        }
      }
    }

    RestoreIgnoredTetherCollisions();
    ApplyTemporaryUndockCollisionIgnore(previousStation, previousParent);

    _dockedStationId = string.Empty;
    _dockedStation = null;
    _dockedParentVehicle = null;
    _dockedParentVehicleId = 0;
    _dockedParentLocalPosition = InvalidDockedPosition;
    _dockedParentLocalRotation = Quaternion.identity;
    _hasDockedParentLocalPose = false;
    _approachParentLocalTargetPos = InvalidDockedPosition;
    _approachParentLocalTargetRot = Quaternion.identity;
    _hasApproachParentLocalTarget = false;
    _hasRestoredFromZdo = true;
    _hasResolvedActiveTarget = false;
    _restoredTargetGraceRemainingSeconds = 0f;
    _isNoDamageActive = DockingConfig.IsDisableDamageWhileStationDocked;

    if (clearZdo)
    {
      ClearDockStateInZdo();
    }

    var body = manager != null && manager.MovementController != null
      ? manager.MovementController.m_body
      : null;

    var shouldGuidedExit = useGuidedExit || (wasStationDock && previousStation != null && previousStation.AutoDockEnabled);
    var exitTargetPos = _exitPosition;
    var exitTargetRot = _exitRotation;
    if (shouldGuidedExit && wasStationDock && previousStation != null && body != null)
    {
      previousStation.SyncDockingProfileFromZdo();
      var stationPose = StationDockAlignmentCore.ComputeStationTargetPose(
        previousStation.transform.position,
        previousStation.transform.rotation,
        previousStation.DockOffset,
        previousStation.DockYawOffset,
        stationClamp: null);

      StationDockAlignmentCore.ComputeEntryExitWorldPose(
        stationPose,
        previousStation.EntryExitOffset,
        previousStation.ExitYawOffset,
        minClearanceMeters: 0f,
        hullSpinRadiusMeters: 0f,
        out exitTargetPos,
        out exitTargetRot);

      if (manager != null)
      {
        var vehicleKind = ResolveVehicleKind();
        var waterEqY = vehicleKind == StationDockVehicleKind.Water
          ? ResolveWaterEquilibriumY(exitTargetPos, body.position.y)
          : float.NaN;
        var groundY = vehicleKind == StationDockVehicleKind.Land
          ? ResolveGroundClearanceY(exitTargetPos)
          : float.NaN;
        exitTargetPos.y = StationDockAlignmentCore.ApplyVariantVerticalAdjustment(
          vehicleKind,
          exitTargetPos.y,
          waterEqY,
          DockingConfig.MaxWaterVerticalDelta,
          groundY);
      }

      _exitPosition = exitTargetPos;
      _exitRotation = exitTargetRot;
      _hasExitPose = true;
    }

    if (shouldGuidedExit && !immediate && wasStationDock && _hasExitPose && body != null && failureReason == StationDockFailureReason.None)
    {
      StationDockAlignmentCore.ComputeTwoPhaseDurations(
        body.position,
        body.rotation,
        exitTargetPos,
        exitTargetRot,
        DockingConfig.YawTurnSpeedDegPerSec,
        DockingConfig.ApproachSpeedMetersPerSec,
        out var exitTurnDur,
        out var exitMoveDur,
        out var exitTotalDur,
        out _);

      if (exitTotalDur > 0.0001f)
      {
        HideDockTetherRope();
        LockBodyKinematicZeroVelocity(body);
        _startPosition = body.position;
        _startRotation = body.rotation;
        _exitMoveDurationSeconds = exitMoveDur;
        _exitTurnDurationSeconds = exitTurnDur;
        _elapsedExitSeconds = 0f;
        _exitTimeoutSeconds = Mathf.Max(DockingConfig.ApproachTimeoutSeconds, exitTotalDur + 2f);
        _currentPhase = StationDockPhase.ExitingDock;
        ApplyDockingColliderSafety(disablePhysicsCollisions: true, disableDamageColliders: true);
        _lastFailureReason = failureReason;
        RaiseDockStateChanged();
        return true;
      }
    }

    HideDockTetherRope();
    BeginUndockReleaseWindow(failureReason);
    return true;
  }

  private void BeginUndockReleaseWindow(
    StationDockFailureReason failureReason = StationDockFailureReason.None,
    bool broadcastTransition = false)
  {
    _hasExitPose = false;
    _currentPhase = StationDockPhase.Undocking;
    _undockRemainingSeconds = StationDockConstants.DefaultUndockCollisionIgnoreSeconds;
    _isNoDamageActive = DockingConfig.IsDisableDamageWhileStationDocked;
    ApplyDockingColliderSafety(disablePhysicsCollisions: false, disableDamageColliders: true);
    RestoreNormalPhysics();
    _lastFailureReason = failureReason;
    if (broadcastTransition)
    {
      var manager = Manager;
      if (manager != null && ZNet.instance != null && !ZNet.instance.IsDedicated())
      {
        VehicleDockRPC.BroadcastDockState(manager);
      }
    }

    RaiseDockStateChanged();
  }

  /// <summary>
  /// Called from <see cref="VehicleMovementController.GuardedFixedUpdate"/> on every physics step.
  /// Returns true when the docking controller owns rigidbody kinematics for this tick.
  /// </summary>
  public bool TickFixedUpdate(float deltaTime)
  {
    var manager = Manager;
    if (manager == null || manager.MovementController == null || manager.MovementController.m_body == null)
    {
      return false;
    }

    EnsureRestoredFromZdo();

    if (_currentPhase == StationDockPhase.Undocked)
    {
      return EvaluateAutoDockZones(manager);
    }

    var dt = StationDockAlignmentCore.IsFinite(deltaTime) && deltaTime > 0f ? deltaTime : 0f;

    if (_currentPhase == StationDockPhase.Undocking)
    {
      _undockRemainingSeconds -= dt;
      if (_undockRemainingSeconds <= 0f)
      {
        CompleteUndock();
      }

      return false;
    }

    if (_currentPhase == StationDockPhase.ExitingDock)
    {
      var exitBody = manager.MovementController.m_body;
      LockBodyKinematicZeroVelocity(exitBody);
      ApplyDockingColliderSafety(disablePhysicsCollisions: true, disableDamageColliders: true);

      if (!IsLocalAuthoritativeOwner())
      {
        return true;
      }

      _elapsedExitSeconds += dt;

      if (_elapsedExitSeconds >= _exitTimeoutSeconds)
      {
        exitBody.Move(_exitPosition, _exitRotation);
        BeginUndockReleaseWindow(broadcastTransition: true);
        return false;
      }

      StationDockAlignmentCore.EvaluateGuidedExitPose(
        _startPosition,
        _startRotation,
        _exitPosition,
        _exitRotation,
        _elapsedExitSeconds,
        _exitMoveDurationSeconds,
        _exitTurnDurationSeconds,
        out var exitComplete,
        out var exitPos,
        out var exitRot);

      exitBody.Move(exitPos, exitRot);
      if (exitComplete)
      {
        BeginUndockReleaseWindow(broadcastTransition: true);
        return false;
      }

      return true;
    }

    // Verify target still exists; allow a load grace window after ZDO restore so
    // vehicles spawning before their station/parent are never prematurely undocked.
    if (!IsActiveTargetStillValid(dt))
    {
      BeginUndock(clearZdo: true, immediate: true);
      return false;
    }

    var body = manager.MovementController.m_body;
    LockBodyKinematicZeroVelocity(body);

    // Non-owner remote peers hold the authoritative station dock pose directly when docked
    // (avoiding interpolated Rigidbody.Move jitter/bounces) and sync relative to parent vehicle
    // when tethered; otherwise rely on ZSyncTransform.
    if (!IsLocalAuthoritativeOwner())
    {
      if (_activeTargetKind == StationDockTargetKind.Vehicle && _currentPhase == StationDockPhase.Docked)
      {
        ApplyDockingColliderSafety(disablePhysicsCollisions: true, disableDamageColliders: true);
        SyncVehicleTetherFrozenPhysics(manager);
      }
      else if (TryGetAuthoritativeStationDockPose(out var dockPos, out var dockRot))
      {
        HoldNonOwnerStationDockPose(body, dockPos, dockRot);
      }
      return true;
    }

    if (IsEnteringDock)
    {
      // Handle mid-approach ZDO ownership handoff: if this peer just took ownership and has
      // zero local approach durations, recompute remaining turn/move durations from current pose.
      if (_stageDurationSeconds <= 0.0001f &&
          _turnDurationSeconds <= 0.0001f &&
          _moveDurationSeconds <= 0.0001f &&
          StationDockAlignmentCore.IsFinite(_targetPosition) &&
          StationDockAlignmentCore.IsFinite(_targetRotation))
      {
        _startPosition = body.position;
        _startRotation = body.rotation;
        _stagingPosition = body.position;
        StationDockAlignmentCore.ComputeTwoPhaseDurations(
          _startPosition,
          _startRotation,
          _targetPosition,
          _targetRotation,
          DockingConfig.YawTurnSpeedDegPerSec,
          DockingConfig.ApproachSpeedMetersPerSec,
          out _turnDurationSeconds,
          out _moveDurationSeconds,
          out var resumedTotalDur,
          out _);
        _elapsedApproachSeconds = 0f;
        _approachTimeoutSeconds = Mathf.Max(DockingConfig.ApproachTimeoutSeconds, resumedTotalDur + 2f);
      }

      // If docking to a moving parent vehicle, update target pose from parent's live transform
      // and abort cleanly if the parent sails far out of range mid-approach.
      if (_activeTargetKind == StationDockTargetKind.Vehicle &&
          _dockedParentVehicle != null &&
          _hasApproachParentLocalTarget)
      {
        var parentBody = _dockedParentVehicle.MovementController != null
          ? _dockedParentVehicle.MovementController.m_body
          : null;
        var parentPos = parentBody != null ? parentBody.position : _dockedParentVehicle.transform.position;
        var parentRot = StationDockAlignmentCore.SafeNormalize(
          parentBody != null ? parentBody.rotation : _dockedParentVehicle.transform.rotation);
        var maxAbortDist = Mathf.Max(DockingConfig.DockRangeMeters * 1.5f, 30f);
        if (Vector3.Distance(body.position, parentPos) > maxAbortDist)
        {
          BeginUndock(clearZdo: true, failureReason: StationDockFailureReason.OutOfRange, immediate: true);
          return false;
        }

        _targetPosition = parentPos + parentRot * _approachParentLocalTargetPos;
        _targetRotation = StationDockAlignmentCore.SafeNormalize(parentRot * _approachParentLocalTargetRot);
      }

      _elapsedApproachSeconds += dt;

      if (_elapsedApproachSeconds >= _approachTimeoutSeconds)
      {
        var remainingDist = Vector3.Distance(body.position, _targetPosition);
        var snapTolerance = Mathf.Max(DockingConfig.SnapDistanceMeters, 1.5f);
        if (remainingDist <= snapTolerance)
        {
          body.Move(_targetPosition, _targetRotation);
          EnterDockedState();
          return true;
        }

        BeginUndock(clearZdo: true, failureReason: StationDockFailureReason.BlockedOrTimedOut, immediate: true);
        return false;
      }

      StationDockAlignmentCore.EvaluateThreePhasePose(
        _startPosition,
        _startRotation,
        _stagingPosition,
        _targetPosition,
        _targetRotation,
        _elapsedApproachSeconds,
        _stageDurationSeconds,
        _turnDurationSeconds,
        _moveDurationSeconds,
        out var nextPhase,
        out var nextPos,
        out var nextRot);

      body.Move(nextPos, nextRot);

      if (nextPhase == StationDockPhase.Docked)
      {
        EnterDockedState();
      }
      else if (nextPhase != _currentPhase)
      {
        _currentPhase = nextPhase;
        RaiseDockStateChanged();
      }

      return true;
    }

    if (_currentPhase == StationDockPhase.Docked)
    {
      if (_activeTargetKind == StationDockTargetKind.Vehicle)
      {
        ApplyDockingColliderSafety(disablePhysicsCollisions: true, disableDamageColliders: true);
        SyncVehicleTetherFrozenPhysics(manager);
      }
      else
      {
        MaintainStationDockedPoseAndZdo(body);
      }

      return true;
    }

    return false;
  }

  /// <summary>
  /// Restores persisted station-docked or vehicle-tethered state from the vehicle's ZDO on load.
  /// </summary>
  public void RestoreFromZdo()
  {
    var manager = Manager;
    if (manager == null || manager.m_nview == null || !manager.m_nview.IsValid()) return;
    var zdo = manager.m_nview.GetZDO();
    if (zdo == null) return;

    _hasRestoredFromZdo = true;

    _minDockClearance = DockingConfiguratorCore.ClampClearanceMeters(
      zdo.GetFloat(VehicleZdoVars.VehicleMinDockClearance, StationDockConstants.DefaultMinDockClearanceMeters));
    _entryExitOffset = DockingConfiguratorCore.ClampOffset(
      zdo.GetVec3(VehicleZdoVars.VehicleEntryExitOffset, StationDockConstants.DefaultEntryExitOffset));
    _exitYawOffset = DockingConfiguratorCore.NormalizeYawDegrees(
      zdo.GetFloat(VehicleZdoVars.VehicleExitYawOffset, 0f));
    _dockChannels = DockingChannelCore.NormalizeChannelsString(
      zdo.GetString(VehicleZdoVars.VehicleDockChannels, StationDockConstants.DefaultDockChannel));

    var savedStationId = zdo.GetString(VehicleZdoVars.DockedStationId, string.Empty);
    if (!string.IsNullOrEmpty(savedStationId))
    {
      _activeTargetKind = StationDockTargetKind.Station;
      _dockedStationId = savedStationId;
      VehicleStationComponent.ActiveById.TryGetValue(savedStationId, out _dockedStation);
      _hasResolvedActiveTarget = _dockedStation != null;
      _restoredTargetGraceRemainingSeconds = _hasResolvedActiveTarget ? 0f : DefaultRestoredTargetGraceSeconds;
      _selectedClampIndex = zdo.GetInt(VehicleZdoVars.DockedClampIndex, -1);
      _snappedWorldYawDegrees = zdo.GetFloat(VehicleZdoVars.DockedWorldYaw, transform.eulerAngles.y);
      _isNoDamageActive = zdo.GetBool(VehicleZdoVars.StationDockedNoDamage, DockingConfig.IsDisableDamageWhileStationDocked);

      var savedDockedPos = zdo.GetVec3(VehicleZdoVars.DockedPosition, InvalidDockedPosition);
      _targetPosition = StationDockAlignmentCore.IsFinite(savedDockedPos)
        ? savedDockedPos
        : ResolveCurrentWorldPosition(manager);
      _targetRotation = Quaternion.Euler(0f, _snappedWorldYawDegrees, 0f);

      var savedExitPos = zdo.GetVec3(VehicleZdoVars.DockedExitPosition, InvalidDockedPosition);
      if (StationDockAlignmentCore.IsFinite(savedExitPos))
      {
        _exitPosition = savedExitPos;
        _exitRotation = Quaternion.Euler(0f, zdo.GetFloat(VehicleZdoVars.DockedExitYaw, _snappedWorldYawDegrees), 0f);
        _hasExitPose = true;
      }

      _currentPhase = StationDockPhase.Docked;
      ApplyRestoredDockPoseAndSafety();

      _cachedPersistentZdoId = manager.PersistentZdoId;
      VehicleStationDockRegistry.RegisterStationDock(savedStationId, manager.PersistentZdoId);
      RaiseDockStateChanged();
      return;
    }

    var savedParentId = zdo.GetInt(VehicleZdoVars.MBParentId, 0);
    if (savedParentId != 0)
    {
      var parent = VehicleManager.GetVehicle(savedParentId);
      _activeTargetKind = StationDockTargetKind.Vehicle;
      _dockedParentVehicleId = savedParentId;
      _dockedParentVehicle = parent;
      _hasResolvedActiveTarget = parent != null;
      _restoredTargetGraceRemainingSeconds = _hasResolvedActiveTarget ? 0f : DefaultRestoredTargetGraceSeconds;
      _selectedClampIndex = zdo.GetInt(VehicleZdoVars.DockedClampIndex, -1);
      _snappedWorldYawDegrees = zdo.GetFloat(VehicleZdoVars.DockedWorldYaw, transform.eulerAngles.y);
      _isNoDamageActive = zdo.GetBool(VehicleZdoVars.StationDockedNoDamage, DockingConfig.IsDisableDamageWhileStationDocked);

      var savedLocalPos = zdo.GetVec3(VehicleZdoVars.DockedParentLocalPosition, InvalidDockedPosition);
      var savedLocalRot = zdo.GetQuaternion(VehicleZdoVars.DockedParentLocalRotation, Quaternion.identity);
      if (StationDockAlignmentCore.IsFinite(savedLocalPos) && StationDockAlignmentCore.IsFinite(savedLocalRot))
      {
        _dockedParentLocalPosition = savedLocalPos;
        _dockedParentLocalRotation = StationDockAlignmentCore.SafeNormalize(savedLocalRot);
        _hasDockedParentLocalPose = true;
      }
      else
      {
        _dockedParentLocalPosition = InvalidDockedPosition;
        _dockedParentLocalRotation = Quaternion.identity;
        _hasDockedParentLocalPose = false;
      }

      var savedDockedPos = zdo.GetVec3(VehicleZdoVars.DockedPosition, InvalidDockedPosition);
      _targetPosition = StationDockAlignmentCore.IsFinite(savedDockedPos)
        ? savedDockedPos
        : ResolveCurrentWorldPosition(manager);
      _targetRotation = Quaternion.Euler(0f, _snappedWorldYawDegrees, 0f);

      _currentPhase = StationDockPhase.Docked;
      ApplyRestoredDockPoseAndSafety();
      RaiseDockStateChanged();
    }
  }

  /// <summary>
  /// Applies the restored docked pose, kinematic lock, damage-collider safety, and exact ZDO pose
  /// directly (without swept <see cref="Rigidbody.Move"/> impulses) during spawn initialization.
  /// </summary>
  public void ApplyRestoredDockPoseAndSafety()
  {
    if (_currentPhase != StationDockPhase.Docked) return;
    var manager = Manager;
    if (manager == null) return;

    var isVehicleTether = _activeTargetKind == StationDockTargetKind.Vehicle;
    var body = ResolveVehicleRigidbody(manager);
    if (body != null)
    {
      LockBodyKinematicZeroVelocity(body);
    }

    if (!isVehicleTether &&
        StationDockAlignmentCore.IsFinite(_targetPosition) &&
        StationDockAlignmentCore.IsFinite(_targetRotation))
    {
      SafeSnapDockedPose(body, _targetPosition, _targetRotation);
      SyncExactDockedPoseToZdo(forceWrite: false);
    }
    else if (isVehicleTether)
    {
      if (_dockedParentVehicle != null)
      {
        manager.VehicleParent = _dockedParentVehicle;
        manager.ParentManagerId = _dockedParentVehicle.PersistentZdoId;
        if (manager.PersistentZdoId != 0 && _dockedParentVehicle.PersistentZdoId != 0)
        {
          VehicleManager.AddVehicleChildToParentMap(manager.PersistentZdoId, _dockedParentVehicle.PersistentZdoId);
          RegisterSessionNoDamageVehiclePair(manager.PersistentZdoId, _dockedParentVehicle.PersistentZdoId);
        }

        if (_hasDockedParentLocalPose && TryComputeParentWorldPose(_dockedParentVehicle, out var parentWorldPos, out var parentWorldRot))
        {
          _targetPosition = parentWorldPos;
          _targetRotation = parentWorldRot;
          SafeSnapDockedPose(body, _targetPosition, _targetRotation);
        }

        EnsureVehicleParentFrozenSync();
        ApplyTetherCollisionIgnore(_dockedParentVehicle);
      }
      else if (StationDockAlignmentCore.IsFinite(_targetPosition) && StationDockAlignmentCore.IsFinite(_targetRotation))
      {
        SafeSnapDockedPose(body, _targetPosition, _targetRotation);
      }
    }

    ApplyDockingColliderSafety(disablePhysicsCollisions: isVehicleTether, disableDamageColliders: true);
  }

  /// <summary>
  /// Applies a server-broadcast docking state sync onto a remote client.
  /// </summary>
  public void ApplySyncedState(
    StationDockPhase phase,
    StationDockTargetKind targetKind,
    string stationId,
    int parentVehicleId,
    int clampIndex,
    float snappedYaw,
    bool noDamageActive,
    Vector3? targetPosition = null,
    Quaternion? targetRotation = null,
    Vector3? parentLocalPosition = null,
    Quaternion? parentLocalRotation = null)
  {
    _hasRestoredFromZdo = true;
    _currentPhase = phase;
    _activeTargetKind = targetKind;
    _dockedStationId = stationId ?? string.Empty;
    _dockedParentVehicleId = parentVehicleId;
    _selectedClampIndex = clampIndex;
    _snappedWorldYawDegrees = snappedYaw;
    _isNoDamageActive = noDamageActive;

    if (targetPosition.HasValue && StationDockAlignmentCore.IsFinite(targetPosition.Value))
    {
      _targetPosition = targetPosition.Value;
    }

    if (targetRotation.HasValue && StationDockAlignmentCore.IsFinite(targetRotation.Value))
    {
      _targetRotation = StationDockAlignmentCore.SafeNormalize(targetRotation.Value);
    }

    if (parentLocalPosition.HasValue &&
        parentLocalRotation.HasValue &&
        StationDockAlignmentCore.IsFinite(parentLocalPosition.Value) &&
        StationDockAlignmentCore.IsFinite(parentLocalRotation.Value))
    {
      _dockedParentLocalPosition = parentLocalPosition.Value;
      _dockedParentLocalRotation = StationDockAlignmentCore.SafeNormalize(parentLocalRotation.Value);
      _hasDockedParentLocalPose = true;
    }
    else if (phase == StationDockPhase.Undocked || targetKind != StationDockTargetKind.Vehicle)
    {
      _dockedParentLocalPosition = InvalidDockedPosition;
      _dockedParentLocalRotation = Quaternion.identity;
      _hasDockedParentLocalPose = false;
    }

    if (targetKind == StationDockTargetKind.Station && !string.IsNullOrEmpty(_dockedStationId))
    {
      VehicleStationComponent.ActiveById.TryGetValue(_dockedStationId, out _dockedStation);
      _dockedParentVehicle = null;
      _hasResolvedActiveTarget = _dockedStation != null;
      _restoredTargetGraceRemainingSeconds = _hasResolvedActiveTarget ? 0f : DefaultRestoredTargetGraceSeconds;
      if (phase == StationDockPhase.Docked && Manager != null)
      {
        _targetRotation = targetRotation.HasValue && StationDockAlignmentCore.IsFinite(targetRotation.Value)
          ? targetRotation.Value
          : Quaternion.Euler(0f, _snappedWorldYawDegrees, 0f);

        if (targetPosition.HasValue && StationDockAlignmentCore.IsFinite(targetPosition.Value))
        {
          _targetPosition = targetPosition.Value;
        }
        else
        {
          var zdo = Manager.m_nview != null && Manager.m_nview.IsValid() ? Manager.m_nview.GetZDO() : null;
          var savedPos = zdo != null ? zdo.GetVec3(VehicleZdoVars.DockedPosition, InvalidDockedPosition) : InvalidDockedPosition;
          if (StationDockAlignmentCore.IsFinite(savedPos))
          {
            _targetPosition = savedPos;
          }
          else if (!StationDockAlignmentCore.IsFinite(_targetPosition) || _targetPosition == Vector3.zero)
          {
            _targetPosition = ResolveCurrentWorldPosition(Manager);
          }
        }

        if (Manager.MovementController != null && Manager.MovementController.zsyncTransform != null)
        {
          Manager.MovementController.zsyncTransform.ClientSyncCore?.Reset();
        }

        VehicleStationDockRegistry.RegisterStationDock(_dockedStationId, Manager.PersistentZdoId);
      }
    }
    else if (targetKind == StationDockTargetKind.Vehicle && parentVehicleId != 0)
    {
      _dockedStation = null;
      _dockedParentVehicle = VehicleManager.GetVehicle(parentVehicleId);
      _hasResolvedActiveTarget = _dockedParentVehicle != null;
      _restoredTargetGraceRemainingSeconds = _hasResolvedActiveTarget ? 0f : DefaultRestoredTargetGraceSeconds;
      if (phase == StationDockPhase.Docked && _dockedParentVehicle != null && Manager != null)
      {
        Manager.VehicleParent = _dockedParentVehicle;
        Manager.ParentManagerId = parentVehicleId;
        if (Manager.PersistentZdoId != 0)
        {
          VehicleManager.AddVehicleChildToParentMap(Manager.PersistentZdoId, parentVehicleId);
          RegisterSessionNoDamageVehiclePair(Manager.PersistentZdoId, parentVehicleId);
        }

        if (_hasDockedParentLocalPose && TryComputeParentWorldPose(_dockedParentVehicle, out var parentWorldPos, out var parentWorldRot))
        {
          _targetPosition = parentWorldPos;
          _targetRotation = parentWorldRot;
          var syncedBody = ResolveVehicleRigidbody(Manager);
          SafeSnapDockedPose(syncedBody, _targetPosition, _targetRotation);
        }

        if (Manager.MovementController != null && Manager.MovementController.zsyncTransform != null)
        {
          Manager.MovementController.zsyncTransform.ClientSyncCore?.Reset();
        }

        EnsureVehicleParentFrozenSync();
        ApplyTetherCollisionIgnore(_dockedParentVehicle);
      }
    }
    else if (phase == StationDockPhase.Undocked)
    {
      _dockedStation = null;
      _dockedParentVehicle = null;
      _hasResolvedActiveTarget = false;
      _restoredTargetGraceRemainingSeconds = 0f;
      if (Manager != null)
      {
        VehicleStationDockRegistry.UnregisterStationDock(Manager.PersistentZdoId);
      }
    }

    if (Manager != null && Manager.MovementController != null && Manager.MovementController.m_body != null)
    {
      if (IsEnteringDock || IsExitingDock)
      {
        LockBodyKinematicZeroVelocity(Manager.MovementController.m_body);
        ApplyDockingColliderSafety(disablePhysicsCollisions: true, disableDamageColliders: true);
      }
      else if (phase == StationDockPhase.Docked)
      {
        var dockedBody = Manager.MovementController.m_body;
        LockBodyKinematicZeroVelocity(dockedBody);
        if (TryGetAuthoritativeStationDockPose(out var dockPos, out var dockRot))
        {
          SafeSnapDockedPose(dockedBody, dockPos, dockRot);
        }
        ApplyDockingColliderSafety(
          disablePhysicsCollisions: targetKind == StationDockTargetKind.Vehicle,
          disableDamageColliders: true);
      }
      else if (phase == StationDockPhase.Undocking)
      {
        ApplyDockingColliderSafety(disablePhysicsCollisions: false, disableDamageColliders: true);
        RestoreNormalPhysics();
      }
      else if (phase == StationDockPhase.Undocked)
      {
        ApplyDockingColliderSafety(disablePhysicsCollisions: false, disableDamageColliders: false);
        RestoreNormalPhysics();
      }
    }

    RaiseDockStateChanged();
  }

  /// <summary>
  /// Collects all active Vehicle Stations and nearby Vehicles as candidates for the HUD prompt
  /// and the Vehicle GUI Docking tab.
  /// </summary>
  public List<StationDockCandidate> BuildDockCandidates(float maxRangeMeters)
  {
    var results = new List<StationDockCandidate>();
    var manager = Manager;
    if (manager == null) return results;

    var origin = manager.MovementController != null && manager.MovementController.m_body != null
      ? manager.MovementController.m_body.position
      : manager.transform.position;
    var selfId = manager.PersistentZdoId;
    var safeRange = StationDockAlignmentCore.IsFinite(maxRangeMeters) && maxRangeMeters > 0f
      ? maxRangeMeters
      : DockingConfig.DockRangeMeters;
    var myChannels = DockChannels;

    foreach (var kvp in VehicleStationComponent.ActiveById)
    {
      var station = kvp.Value;
      if (station == null) continue;

      var linkedClamp = VehicleDockClampComponent.FindNearestStationClamp(
        station.transform.position,
        DockingConfig.ClampLinkRadiusMeters);
      var dockPos = station.transform.TransformPoint(station.DockOffset);
      var exitPos = ResolveStationExitWorldPosition(station);
      var refPos = ResolveClosestDockReferencePosition(manager, dockPos);

      var withinManualRange = DockingConfiguratorCore.IsWithinStationManualDockRange(
        refPos,
        dockPos,
        exitPos,
        station.GetEffectiveMaxDockDistance(safeRange),
        station.AutoDockRadius,
        station.SafeDockRadius,
        out var dist,
        out var effectiveStationRange);
      var isDockedHere = IsDockedAtStation && string.Equals(_dockedStationId, station.StationId, StringComparison.Ordinal);
      var isOccupied = VehicleStationDockRegistry.IsStationOccupiedByOther(station.StationId, selfId);
      var isFabricating = IsStationLockedByFabrication(station.StationId);
      var stationChannels = station.DockChannels;
      var isChannelCompatible = DockingChannelCore.HasSharedChannel(myChannels, stationChannels);
      var inRange = withinManualRange || isDockedHere;

      string statusBadge;
      if (isDockedHere) statusBadge = "Docked Here";
      else if (!isChannelCompatible) statusBadge = "Channel Mismatch";
      else if (isFabricating) statusBadge = "Fabricating";
      else if (isOccupied) statusBadge = "Occupied";
      else if (inRange) statusBadge = "In Range";
      else statusBadge = StationDockQueryCore.FormatOutOfRangeBadge(dist, effectiveStationRange);

      results.Add(new StationDockCandidate
      {
        TargetKind = StationDockTargetKind.Station,
        TargetId = station.StationId,
        VehiclePersistentId = 0,
        DisplayName = string.IsNullOrWhiteSpace(station.StationName) ? station.StationId : station.StationName,
        VariantLabel = "Station",
        WorldPosition = dockPos,
        DistanceMeters = dist,
        EffectiveMaxRangeMeters = effectiveStationRange,
        IsInRange = inRange,
        IsOccupied = isOccupied,
        IsFabricating = isFabricating,
        IsDockedHere = isDockedHere,
        IsCurrentParent = isDockedHere,
        IsCurrentChild = false,
        IsRailVehicle = false,
        HasDockClamp = linkedClamp != null,
        ClampCount = linkedClamp != null ? 1 : 0,
        DockChannels = stationChannels,
        IsChannelCompatible = isChannelCompatible,
        StatusBadge = statusBadge
      });
    }

    foreach (var kvp in VehicleManager.VehicleInstances)
    {
      var other = kvp.Value;
      if (other == null || ReferenceEquals(other, manager)) continue;

      var otherPos = other.MovementController != null && other.MovementController.m_body != null
        ? other.MovementController.m_body.position
        : other.transform.position;
      var dist = Vector3.Distance(origin, otherPos);
      var clampCount = other.PiecesController != null ? other.PiecesController.m_dockClamps.Count : 0;
      var isParent = _dockedParentVehicle != null && ReferenceEquals(_dockedParentVehicle, other) ||
                     (other.PersistentZdoId != 0 && other.PersistentZdoId == _dockedParentVehicleId);
      var isChild = selfId != 0 &&
                    VehicleManager.VehicleParentToChildrenMap.TryGetValue(selfId, out var children) &&
                    children.Contains(other.PersistentZdoId);
      var otherChannels = ResolveVehicleDockChannels(other);
      var isChannelCompatible = DockingChannelCore.HasSharedChannel(myChannels, otherChannels);
      var inRange = dist <= safeRange || isParent || isChild;

      string statusBadge;
      if (isParent) statusBadge = "Controller (Parent)";
      else if (isChild) statusBadge = "Docked Child";
      else if (!isChannelCompatible) statusBadge = "Channel Mismatch";
      else if (inRange) statusBadge = "In Range";
      else statusBadge = "Out of Range";

      results.Add(new StationDockCandidate
      {
        TargetKind = StationDockTargetKind.Vehicle,
        TargetId = other.PersistentZdoId != 0 ? $"vehicle_{other.PersistentZdoId}" : other.name,
        VehiclePersistentId = other.PersistentZdoId,
        DisplayName = GetVehicleDisplayName(other),
        VariantLabel = GetVariantLabel(other),
        WorldPosition = otherPos,
        DistanceMeters = dist,
        IsInRange = inRange,
        IsOccupied = false,
        IsFabricating = false,
        IsDockedHere = isParent || isChild,
        IsCurrentParent = isParent,
        IsCurrentChild = isChild,
        IsRailVehicle = other.IsRailVehicle || other.vehicleVariant == VehicleVariant.Rail,
        HasDockClamp = clampCount > 0,
        ClampCount = clampCount,
        DockChannels = otherChannels,
        IsChannelCompatible = isChannelCompatible,
        StatusBadge = statusBadge
      });
    }

    return results;
  }

  private bool EvaluateAutoDockZones(VehicleManager manager)
  {
    if (!DockingConfig.IsStationDockingEnabled) return false;
    if (ResolveVehicleKind() == StationDockVehicleKind.Rail) return false;
    if (!IsLocalAuthoritativeOwner()) return false;
    if (VehicleStationComponent.ActiveById.Count == 0)
    {
      _autoDockRearmStations.Clear();
      return false;
    }

    var clampPos = ResolveDockClampWorldPosition(manager);

    if (_autoDockRearmStations.Count > 0)
    {
      _autoDockRearmClearScratch.Clear();
      foreach (var lockedStationId in _autoDockRearmStations)
      {
        if (!VehicleStationComponent.ActiveById.TryGetValue(lockedStationId, out var lockedStation) ||
            lockedStation == null ||
            !lockedStation.AutoDockEnabled)
        {
          _autoDockRearmClearScratch.Add(lockedStationId);
          continue;
        }

        var lockedDockPos = ResolveStationDockWorldPosition(lockedStation);
        var lockedExitPos = ResolveStationExitWorldPosition(lockedStation);
        StationDockAlignmentCore.EvaluateAutoDockZoneWithExitSafeRadius(
          clampPos,
          lockedDockPos,
          lockedExitPos,
          lockedStation.AutoDockEnabled,
          lockedStation.AutoDockRadius,
          lockedStation.SafeDockRadius,
          isLockedOutForRearm: true,
          out _,
          out var clearLockout);
        if (clearLockout)
        {
          _autoDockRearmClearScratch.Add(lockedStationId);
        }
      }

      for (var i = 0; i < _autoDockRearmClearScratch.Count; i++)
      {
        _autoDockRearmStations.Remove(_autoDockRearmClearScratch[i]);
      }
    }

    var persistentId = manager.PersistentZdoId;
    foreach (var kvp in VehicleStationComponent.ActiveById)
    {
      var station = kvp.Value;
      if (station == null || !station.AutoDockEnabled) continue;

      var stationId = station.StationId;
      if (string.IsNullOrEmpty(stationId) || _autoDockRearmStations.Contains(stationId)) continue;

      var dockPos = ResolveStationDockWorldPosition(station);
      var exitPos = ResolveStationExitWorldPosition(station);
      StationDockAlignmentCore.EvaluateAutoDockZoneWithExitSafeRadius(
        clampPos,
        dockPos,
        exitPos,
        station.AutoDockEnabled,
        station.AutoDockRadius,
        station.SafeDockRadius,
        isLockedOutForRearm: false,
        out var shouldTrigger,
        out _);

      if (!shouldTrigger) continue;

      if (!DockingChannelCore.HasSharedChannel(DockChannels, station.DockChannels)) continue;
      if (VehicleStationDockRegistry.IsStationOccupiedByOther(stationId, persistentId)) continue;
      if (IsStationLockedByFabrication(stationId)) continue;

      if (RequestStationDock(stationId, _selectedClampIndex, DockingConfig.WorldYawSnapDegrees))
      {
        return true;
      }
    }

    return false;
  }

  private void StartTwoPhaseApproach(Rigidbody body, StationDockAlignmentResult alignment)
  {
    LockBodyKinematicZeroVelocity(body);

    _startPosition = body.position;
    _startRotation = body.rotation;
    _stagingPosition = alignment.RequiresEntryStaging
      ? alignment.EntryExitWorldPosition
      : body.position;
    _targetPosition = alignment.DesiredWorldPosition;
    _targetRotation = alignment.DesiredWorldRotation;
    _stageDurationSeconds = alignment.RequiresEntryStaging ? alignment.StageDurationSeconds : 0f;
    _turnDurationSeconds = alignment.TurnDurationSeconds;
    _moveDurationSeconds = alignment.MoveDurationSeconds;
    _elapsedApproachSeconds = 0f;
    _approachTimeoutSeconds = Mathf.Max(
      DockingConfig.ApproachTimeoutSeconds,
      alignment.TotalDurationSeconds + 2f);
    _isNoDamageActive = DockingConfig.IsDisableDamageWhileStationDocked;

    if (alignment.TotalDurationSeconds <= 0.0001f)
    {
      ApplyDockingColliderSafety(disablePhysicsCollisions: true, disableDamageColliders: true);
      body.Move(_targetPosition, _targetRotation);
      EnterDockedState(broadcastState: false);
      return;
    }

    if (_stageDurationSeconds > 0.0001f)
    {
      _currentPhase = StationDockPhase.StagingToEntry;
    }
    else
    {
      _currentPhase = _turnDurationSeconds > 0.0001f
        ? StationDockPhase.Rotating
        : StationDockPhase.Translating;
    }

    ApplyDockingColliderSafety(disablePhysicsCollisions: true, disableDamageColliders: true);
  }

  private void EnterDockedState(bool broadcastState = true)
  {
    _currentPhase = StationDockPhase.Docked;
    _isNoDamageActive = DockingConfig.IsDisableDamageWhileStationDocked;
    var isVehicleTether = _activeTargetKind == StationDockTargetKind.Vehicle;
    ApplyDockingColliderSafety(disablePhysicsCollisions: isVehicleTether, disableDamageColliders: true);

    var manager = Manager;
    if (manager != null)
    {
      if (_activeTargetKind == StationDockTargetKind.Station && !string.IsNullOrEmpty(_dockedStationId))
      {
        var body = ResolveVehicleRigidbody(manager);
        if (body != null)
        {
          LockBodyKinematicZeroVelocity(body);
          SafeSnapDockedPose(body, _targetPosition, _targetRotation);
        }

        _cachedPersistentZdoId = manager.PersistentZdoId;
        VehicleStationDockRegistry.RegisterStationDock(_dockedStationId, manager.PersistentZdoId);
      }
      else if (isVehicleTether && _dockedParentVehicle != null)
      {
        var body = ResolveVehicleRigidbody(manager);
        if (body != null)
        {
          LockBodyKinematicZeroVelocity(body);
          if (StationDockAlignmentCore.IsFinite(_targetPosition) &&
              StationDockAlignmentCore.IsFinite(_targetRotation))
          {
            SafeSnapDockedPose(body, _targetPosition, _targetRotation);
          }
        }

        CaptureDockedParentLocalPose(_dockedParentVehicle);
        VehicleManager.AddVehicleParent(_dockedParentVehicle, manager);
        RegisterSessionNoDamageVehiclePair(manager.PersistentZdoId, _dockedParentVehicle.PersistentZdoId);
        EnsureVehicleParentFrozenSync();
        ApplyTetherCollisionIgnore(_dockedParentVehicle);
        AttachOptionalDockRopeVisual(_dockedParentVehicle, manager);
      }
    }

    PersistDockStateToZdo();
    UpdateDockTetherRope();
    if (broadcastState && manager != null && ZNet.instance != null && !ZNet.instance.IsDedicated())
    {
      VehicleDockRPC.BroadcastDockState(manager);
    }

    RaiseDockStateChanged();
  }

  private void CompleteUndock()
  {
    HideDockTetherRope();
    RestoreIgnoredUndockCollisions();
    ApplyDockingColliderSafety(disablePhysicsCollisions: false, disableDamageColliders: false);
    _currentPhase = StationDockPhase.Undocked;
    _undockRemainingSeconds = 0f;
    _isNoDamageActive = false;
    ClearDockStateInZdo();
    var manager = Manager;
    if (manager != null && ZNet.instance != null && !ZNet.instance.IsDedicated())
    {
      VehicleDockRPC.BroadcastDockState(manager);
    }

    RaiseDockStateChanged();
  }

  internal Bounds? ResolveVehicleHullBounds()
  {
    if (HullBoundsProvider != null)
    {
      return HullBoundsProvider();
    }

    var manager = Manager;
    if (manager == null || manager.PiecesController == null) return null;
    var bounds = manager.PiecesController.GetVehicleBounds();
    if (bounds.size.sqrMagnitude <= 0.0001f) return null;
    return bounds;
  }

  private void ApplyDockingColliderSafety(bool disablePhysicsCollisions, bool disableDamageColliders)
  {
    var manager = Manager;
    if (manager == null) return;

    var body = manager.MovementController != null ? manager.MovementController.m_body : null;
    var piecesBody = manager.PiecesController != null ? manager.PiecesController.m_localRigidbody : null;
    if (body != null && body.detectCollisions == disablePhysicsCollisions)
    {
      body.detectCollisions = !disablePhysicsCollisions;
    }

    if (piecesBody != null && piecesBody.detectCollisions == disablePhysicsCollisions)
    {
      piecesBody.detectCollisions = !disablePhysicsCollisions;
    }

    _collidersDisabledForTransit = disablePhysicsCollisions;

    // Always disable damage colliders, ram components, & impact effects during active kinematic
    // transit AND while tethered as a docked child vehicle (only the parent vehicle collides/damages),
    // regardless of DisableDamageWhileStationDocked.
    var forceChildOrTransitNoDamage =
      IsEnteringDock ||
      IsExitingDock ||
      (_activeTargetKind == StationDockTargetKind.Vehicle && _currentPhase == StationDockPhase.Docked);
    var shouldDisableDamage = disableDamageColliders &&
                              (forceChildOrTransitNoDamage || DockingConfig.IsDisableDamageWhileStationDocked);
    if (_damageCollidersDisabledForDock == shouldDisableDamage) return;
    _damageCollidersDisabledForDock = shouldDisableDamage;

    var shouldEnable = !shouldDisableDamage;
    ToggleImpactEffects(manager.gameObject, shouldEnable);
    ToggleVehicleRamDamage(manager.gameObject, shouldEnable);
    if (manager.PiecesController != null)
    {
      ToggleImpactEffects(manager.PiecesController.gameObject, shouldEnable);
      ToggleVehicleRamDamage(manager.PiecesController.gameObject, shouldEnable);
    }

    if (manager.MovementController != null && manager.MovementController.DamageColliders != null)
    {
      var dmgGo = manager.MovementController.DamageColliders.gameObject;
      if (dmgGo != null && dmgGo.activeSelf != shouldEnable)
      {
        dmgGo.SetActive(shouldEnable);
      }
    }
  }

  private static void ToggleImpactEffects(GameObject root, bool enabled)
  {
    if (root == null) return;
    var impactEffects = root.GetComponentsInChildren<ImpactEffect>(true);
    for (var i = 0; i < impactEffects.Length; i++)
    {
      var impact = impactEffects[i];
      if (impact != null && impact.enabled != enabled)
      {
        impact.enabled = enabled;
      }
    }
  }

  private static void ToggleVehicleRamDamage(GameObject root, bool canDamage)
  {
    if (root == null) return;
    var rams = root.GetComponentsInChildren<VehicleRamAoe>(true);
    for (var i = 0; i < rams.Length; i++)
    {
      var ram = rams[i];
      if (ram != null && ram.CanDamage != canDamage)
      {
        ram.CanDamage = canDamage;
      }
    }
  }

  internal void SyncVehicleDockProfileFromZdo()
  {
    var manager = Manager;
    if (manager == null || manager.m_nview == null || !manager.m_nview.IsValid()) return;
    var zdo = manager.m_nview.GetZDO();
    if (zdo == null) return;

    _minDockClearance = DockingConfiguratorCore.ClampClearanceMeters(
      zdo.GetFloat(VehicleZdoVars.VehicleMinDockClearance, _minDockClearance));
    _entryExitOffset = DockingConfiguratorCore.ClampOffset(
      zdo.GetVec3(VehicleZdoVars.VehicleEntryExitOffset, _entryExitOffset));
    _exitYawOffset = DockingConfiguratorCore.NormalizeYawDegrees(
      zdo.GetFloat(VehicleZdoVars.VehicleExitYawOffset, _exitYawOffset));
  }

  private void PersistVehicleDockProfileToZdo()
  {
    var manager = Manager;
    if (manager == null || manager.m_nview == null || !manager.m_nview.IsValid()) return;
    var zdo = manager.m_nview.GetZDO();
    if (zdo == null || !zdo.IsValid()) return;
    if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());

    zdo.Set(VehicleZdoVars.VehicleMinDockClearance, _minDockClearance);
    zdo.Set(VehicleZdoVars.VehicleEntryExitOffset, _entryExitOffset);
    zdo.Set(VehicleZdoVars.VehicleExitYawOffset, _exitYawOffset);
  }

  private bool IsLocalAuthoritativeOwner()
  {
    var manager = Manager;
    if (manager == null) return false;
    if (manager.m_nview == null || !manager.m_nview.IsValid()) return true;
    var zdo = manager.m_nview.GetZDO();
    return zdo == null || zdo.IsOwner();
  }

  private void CaptureDockedParentLocalPose(VehicleManager parentVehicle)
  {
    var parentBody = parentVehicle.MovementController != null ? parentVehicle.MovementController.m_body : null;
    var parentPos = parentBody != null ? parentBody.position : parentVehicle.transform.position;
    var parentRot = parentBody != null ? parentBody.rotation : parentVehicle.transform.rotation;
    var invParentRot = Quaternion.Inverse(StationDockAlignmentCore.SafeNormalize(parentRot));
    var childPos = StationDockAlignmentCore.IsFinite(_targetPosition) ? _targetPosition : ResolveCurrentWorldPosition(Manager);
    var childRot = StationDockAlignmentCore.IsFinite(_targetRotation) ? _targetRotation : transform.rotation;

    _dockedParentLocalPosition = invParentRot * (childPos - parentPos);
    _dockedParentLocalRotation = StationDockAlignmentCore.SafeNormalize(invParentRot * childRot);
    _hasDockedParentLocalPose = StationDockAlignmentCore.IsFinite(_dockedParentLocalPosition) &&
                                StationDockAlignmentCore.IsFinite(_dockedParentLocalRotation);
  }

  private bool TryComputeParentWorldPose(VehicleManager parentVehicle, out Vector3 worldPos, out Quaternion worldRot)
  {
    worldPos = Vector3.zero;
    worldRot = Quaternion.identity;
    if (!_hasDockedParentLocalPose || parentVehicle == null) return false;

    var parentBody = parentVehicle.MovementController != null ? parentVehicle.MovementController.m_body : null;
    var parentPos = parentBody != null ? parentBody.position : parentVehicle.transform.position;
    var parentRot = StationDockAlignmentCore.SafeNormalize(
      parentBody != null ? parentBody.rotation : parentVehicle.transform.rotation);
    worldPos = parentPos + parentRot * _dockedParentLocalPosition;
    worldRot = StationDockAlignmentCore.SafeNormalize(parentRot * _dockedParentLocalRotation);
    return StationDockAlignmentCore.IsFinite(worldPos) && StationDockAlignmentCore.IsFinite(worldRot);
  }

  private void SyncVehicleTetherFrozenPhysics(VehicleManager manager)
  {
    if (manager.MovementController == null) return;
    if (manager.MovementController.m_frozenSync != null &&
        manager.MovementController.m_frozenSync.isFrozen)
    {
      manager.MovementController.m_frozenSync.FixedUpdate();
    }
    else if (_dockedParentVehicle != null &&
             _dockedParentVehicle.MovementController != null &&
             _dockedParentVehicle.MovementController.m_body != null)
    {
      EnsureVehicleParentFrozenSync();
    }
  }

  private void EnsureVehicleParentFrozenSync()
  {
    var manager = Manager;
    if (manager == null || manager.MovementController == null || _dockedParentVehicle == null) return;
    manager.VehicleParent = _dockedParentVehicle;
    manager.MovementController.TryAddOrRemoveFrozenSync();
    if (manager.MovementController.m_frozenSync != null)
    {
      var syncBody = ResolveVehicleRigidbody(manager);
      manager.MovementController.m_frozenSync.OnLargeJumpSnap =
        (snapPos, snapRot) => SafeSnapDockedPose(syncBody, snapPos, snapRot);

      if (_hasDockedParentLocalPose)
      {
        manager.MovementController.m_frozenSync.SetFrozenLocalPose(
          _dockedParentLocalPosition,
          _dockedParentLocalRotation);
        manager.MovementController.m_frozenSync.SetFrozenState(true, preserveLocalPose: true);
      }
      else
      {
        manager.MovementController.m_frozenSync.SetFrozenState(true);
      }
    }
  }

  private void AttachOptionalDockRopeVisual(VehicleManager parentVehicle, VehicleManager childVehicle)
  {
    if (parentVehicle.PiecesController == null || childVehicle.PiecesController == null) return;
    var childClamp = _selectedClampIndex >= 0 && _selectedClampIndex < childVehicle.PiecesController.m_dockClamps.Count
      ? childVehicle.PiecesController.m_dockClamps[_selectedClampIndex]
      : childVehicle.PiecesController.PrimaryDockClamp;
    var parentClamp = parentVehicle.PiecesController.PrimaryDockClamp;
    if (childClamp != null && parentClamp != null)
    {
      ToolsServiceRegistry.Current.AddDockPoint(childClamp, parentClamp);
    }
  }

  private bool IsActiveTargetStillValid(float deltaTime)
  {
    if (_activeTargetKind == StationDockTargetKind.Station)
    {
      if (_dockedStation != null)
      {
        _hasResolvedActiveTarget = true;
        _restoredTargetGraceRemainingSeconds = 0f;
        return true;
      }

      if (!string.IsNullOrEmpty(_dockedStationId) &&
          VehicleStationComponent.ActiveById.TryGetValue(_dockedStationId, out var resolved) &&
          resolved != null)
      {
        _dockedStation = resolved;
        _hasResolvedActiveTarget = true;
        _restoredTargetGraceRemainingSeconds = 0f;
        return true;
      }

      if (!_hasResolvedActiveTarget && _restoredTargetGraceRemainingSeconds > 0f)
      {
        _restoredTargetGraceRemainingSeconds -= deltaTime;
        return _restoredTargetGraceRemainingSeconds > 0f;
      }

      return false;
    }

    if (_dockedParentVehicle != null)
    {
      _hasResolvedActiveTarget = true;
      _restoredTargetGraceRemainingSeconds = 0f;
      return true;
    }

    if (_dockedParentVehicleId != 0)
    {
      var resolvedParent = VehicleManager.GetVehicle(_dockedParentVehicleId);
      if (resolvedParent != null)
      {
        _dockedParentVehicle = resolvedParent;
        _hasResolvedActiveTarget = true;
        _restoredTargetGraceRemainingSeconds = 0f;
        ApplyRestoredDockPoseAndSafety();
        return true;
      }
    }

    if (!_hasResolvedActiveTarget && _restoredTargetGraceRemainingSeconds > 0f)
    {
      _restoredTargetGraceRemainingSeconds -= deltaTime;
      return _restoredTargetGraceRemainingSeconds > 0f;
    }

    return false;
  }

  private Vector3 ResolveCurrentWorldPosition(VehicleManager? manager)
  {
    if (manager != null && manager.MovementController != null && manager.MovementController.m_body != null)
    {
      return manager.MovementController.m_body.position;
    }

    return transform.position;
  }

  private Rigidbody? ResolveVehicleRigidbody(VehicleManager manager)
  {
    if (manager.MovementController != null && manager.MovementController.m_body != null)
    {
      return manager.MovementController.m_body;
    }

    return GetComponent<Rigidbody>();
  }

  internal const float NonOwnerDockDriftSnapDistanceSqr = 0.000001f;
  internal const float NonOwnerDockDriftSnapAngleDegrees = 0.05f;

  internal bool HoldNonOwnerStationDockPose(Rigidbody body, Vector3 dockPos, Quaternion dockRot)
  {
    if (!StationDockAlignmentCore.IsFinite(dockPos) || !StationDockAlignmentCore.IsFinite(dockRot))
    {
      return false;
    }

    var bodyPosErrSqr = Vector3.SqrMagnitude(body.position - dockPos);
    var bodyRotErrDeg = Quaternion.Angle(body.rotation, dockRot);
    var piecesBody = Manager != null && Manager.PiecesController != null
      ? Manager.PiecesController.m_localRigidbody
      : null;
    var piecesPosErrSqr = piecesBody != null ? Vector3.SqrMagnitude(piecesBody.position - dockPos) : 0f;
    var piecesRotErrDeg = piecesBody != null ? Quaternion.Angle(piecesBody.rotation, dockRot) : 0f;

    var maxPosErrSqr = Mathf.Max(bodyPosErrSqr, piecesPosErrSqr);
    var maxRotErrDeg = Mathf.Max(bodyRotErrDeg, piecesRotErrDeg);
    if (maxPosErrSqr <= NonOwnerDockDriftSnapDistanceSqr && maxRotErrDeg <= NonOwnerDockDriftSnapAngleDegrees)
    {
      return false;
    }

    LoggerProvider.LogDebugDebounced(
      $"[DockJitter] Non-owner docked drift detected on vehicleId={Manager?.PersistentZdoId}: " +
      $"bodyDelta={Mathf.Sqrt(bodyPosErrSqr):F4}m/{bodyRotErrDeg:F2}deg, " +
      $"piecesDelta={Mathf.Sqrt(piecesPosErrSqr):F4}m/{piecesRotErrDeg:F2}deg; snapping to authoritative dock pose.");
    SafeSnapDockedPose(body, dockPos, dockRot);
    return true;
  }

  private void MaintainStationDockedPoseAndZdo(Rigidbody body)
  {
    if (!StationDockAlignmentCore.IsFinite(_targetPosition) || !StationDockAlignmentCore.IsFinite(_targetRotation))
    {
      return;
    }

    var posErrSqr = Vector3.SqrMagnitude(body.position - _targetPosition);
    var rotErrDeg = Quaternion.Angle(body.rotation, _targetRotation);

    if (posErrSqr > LargePoseDeltaSnapDistanceSqr || rotErrDeg > LargePoseDeltaSnapAngleDegrees)
    {
      // Never use Rigidbody.Move across a large jump: PhysX computes v = delta / dt
      // and violently launches any onboard player across the map.
      SafeSnapDockedPose(body, _targetPosition, _targetRotation);
    }
    else if (posErrSqr > 0.0004f || rotErrDeg > 0.1f)
    {
      body.Move(_targetPosition, _targetRotation);
    }

    SyncExactDockedPoseToZdo(forceWrite: false);
  }

  private void SafeSnapDockedPose(Rigidbody? body, Vector3 targetPos, Quaternion targetRot)
  {
    var oldPos = body != null ? body.position : transform.position;
    var oldRot = body != null ? body.rotation : transform.rotation;
    var hasDelta = Vector3.SqrMagnitude(oldPos - targetPos) > 0.000025f ||
                   Quaternion.Angle(oldRot, targetRot) > 0.01f;

    var manager = Manager;
    if (hasDelta && manager != null && manager.OnboardController != null &&
        manager.OnboardController.m_localPlayers != null &&
        manager.OnboardController.m_localPlayers.Count > 0)
    {
      var invOldRot = Quaternion.Inverse(StationDockAlignmentCore.SafeNormalize(oldRot));
      foreach (var player in manager.OnboardController.m_localPlayers)
      {
        if (player == null || player.IsAttached()) continue;
        var localOffset = invOldRot * (player.transform.position - oldPos);
        player.transform.position = targetPos + targetRot * localOffset;
        if (player.m_body != null && !player.m_body.isKinematic)
        {
          player.m_body.linearVelocity = Vector3.zero;
          player.m_body.angularVelocity = Vector3.zero;
        }
      }
    }

    transform.SetPositionAndRotation(targetPos, targetRot);
    if (body != null)
    {
      body.position = targetPos;
      body.rotation = targetRot;
    }

    if (manager != null && manager.PiecesController != null)
    {
      manager.PiecesController.transform.SetPositionAndRotation(targetPos, targetRot);
      var piecesBody = manager.PiecesController.m_localRigidbody;
      if (piecesBody != null)
      {
        piecesBody.position = targetPos;
        piecesBody.rotation = targetRot;
      }
    }
  }

  private void SyncExactDockedPoseToZdo(bool forceWrite)
  {
    if (!IsDockedAtStation) return;
    if (!StationDockAlignmentCore.IsFinite(_targetPosition) || !StationDockAlignmentCore.IsFinite(_targetRotation))
    {
      return;
    }

    var manager = Manager;
    if (manager == null || manager.m_nview == null || !manager.m_nview.IsValid()) return;
    var zdo = manager.m_nview.GetZDO();
    if (zdo == null || !zdo.IsOwner()) return;

    var needsPoseWrite = forceWrite ||
                         Vector3.SqrMagnitude(zdo.GetPosition() - _targetPosition) > 0.000025f ||
                         Quaternion.Angle(zdo.GetRotation(), _targetRotation) > 0.01f;
    if (needsPoseWrite)
    {
      zdo.SetPosition(_targetPosition);
      zdo.SetRotation(_targetRotation);
      zdo.Set(ZDOVars.s_velHash, Vector3.zero);
      zdo.Set(ZDOVars.s_bodyVelHash, Vector3.zero);
      zdo.Set(ZDOVars.s_bodyAVelHash, Vector3.zero);
    }

    if (manager.MovementController != null && manager.MovementController.zsyncTransform != null)
    {
      manager.MovementController.zsyncTransform.m_positionCached = _targetPosition;
      manager.MovementController.zsyncTransform.m_velocityCached = Vector3.zero;
    }
  }

  private static void LockBodyKinematicZeroVelocity(Rigidbody body)
  {
    if (body == null) return;
    if (!body.isKinematic)
    {
      body.linearVelocity = Vector3.zero;
      body.angularVelocity = Vector3.zero;
      body.isKinematic = true;
    }

    body.useGravity = false;
  }

  private void RestoreNormalPhysics()
  {
    var manager = Manager;
    if (manager == null || manager.MovementController == null || manager.MovementController.m_body == null) return;
    if (manager.IsRailVehicle || manager.isCreative) return;

    var body = manager.MovementController.m_body;
    body.isKinematic = false;
    body.useGravity = true;
  }

  /// <summary>
  /// Re-applies active collision ignores between this vehicle and its tethered parent or any
  /// docked child vehicles (called whenever colliders are rebuilt or spawned).
  /// </summary>
  public void RefreshTetherCollisionIgnore()
  {
    var manager = Manager;
    if (manager == null) return;

    if (_activeTargetKind == StationDockTargetKind.Vehicle && _dockedParentVehicle != null)
    {
      ApplyTetherCollisionIgnore(_dockedParentVehicle);
    }

    if (manager.PersistentZdoId != 0 &&
        VehicleManager.VehicleParentToChildrenMap.TryGetValue(manager.PersistentZdoId, out var childIds) &&
        childIds.Count > 0)
    {
      foreach (var childId in childIds)
      {
        var child = VehicleManager.GetVehicle(childId);
        if (child != null && child.DockController != null)
        {
          child.DockController.ApplyTetherCollisionIgnore(manager);
        }
      }
    }
  }

  private static List<Collider> CollectAllVehicleColliders(VehicleManager? vehicle)
  {
    var result = new List<Collider>();
    if (vehicle == null) return result;

    var seen = new HashSet<Collider>();
    var rootColliders = vehicle.GetComponentsInChildren<Collider>(true);
    for (var i = 0; i < rootColliders.Length; i++)
    {
      var c = rootColliders[i];
      if (c != null && seen.Add(c)) result.Add(c);
    }

    if (vehicle.PiecesController != null)
    {
      var pieceColliders = vehicle.PiecesController.GetComponentsInChildren<Collider>(true);
      for (var i = 0; i < pieceColliders.Length; i++)
      {
        var c = pieceColliders[i];
        if (c != null && seen.Add(c)) result.Add(c);
      }
    }

    return result;
  }

  private void ApplyTetherCollisionIgnore(VehicleManager? parentVehicle)
  {
    RestoreIgnoredTetherCollisions();
    var manager = Manager;
    if (manager == null || parentVehicle == null) return;

    var childColliders = CollectAllVehicleColliders(manager);
    var parentColliders = CollectAllVehicleColliders(parentVehicle);
    IgnoreColliderPairs(childColliders, parentColliders, _ignoredTetherCollisions);
  }

  private void RestoreIgnoredTetherCollisions()
  {
    for (var i = 0; i < _ignoredTetherCollisions.Count; i++)
    {
      var (a, b) = _ignoredTetherCollisions[i];
      if (a != null && b != null)
      {
        Physics.IgnoreCollision(a, b, false);
      }
    }

    _ignoredTetherCollisions.Clear();
  }

  private void ApplyTemporaryUndockCollisionIgnore(
    VehicleStationComponent? station,
    VehicleManager? parentVehicle)
  {
    RestoreIgnoredUndockCollisions();
    var manager = Manager;
    if (manager == null) return;

    var vehicleColliders = CollectAllVehicleColliders(manager);
    if (vehicleColliders.Count == 0) return;

    if (station != null)
    {
      var stationColliders = station.GetComponentsInChildren<Collider>(true);
      IgnoreColliderPairs(vehicleColliders, stationColliders, _ignoredUndockCollisions);
    }

    if (parentVehicle != null)
    {
      var parentColliders = CollectAllVehicleColliders(parentVehicle);
      IgnoreColliderPairs(vehicleColliders, parentColliders, _ignoredUndockCollisions);
    }
  }

  private static void IgnoreColliderPairs(
    IReadOnlyList<Collider> left,
    IReadOnlyList<Collider>? right,
    List<(Collider A, Collider B)> trackedPairs)
  {
    if (right == null || right.Count == 0) return;
    for (var i = 0; i < left.Count; i++)
    {
      var a = left[i];
      if (a == null) continue;
      for (var j = 0; j < right.Count; j++)
      {
        var b = right[j];
        if (b == null || a == b) continue;
        Physics.IgnoreCollision(a, b, true);
        trackedPairs.Add((a, b));
      }
    }
  }

  private void RestoreIgnoredUndockCollisions()
  {
    for (var i = 0; i < _ignoredUndockCollisions.Count; i++)
    {
      var (a, b) = _ignoredUndockCollisions[i];
      if (a != null && b != null)
      {
        Physics.IgnoreCollision(a, b, false);
      }
    }

    _ignoredUndockCollisions.Clear();
  }

  private float ResolveWaterEquilibriumY(Vector3 targetPos, float fallbackY)
  {
    if (WaterLevelProvider != null)
    {
      return WaterLevelProvider(targetPos);
    }

    if (ZoneSystem.instance != null)
    {
      return ZoneSystem.instance.m_waterLevel;
    }

    return fallbackY;
  }

  private float ResolveGroundClearanceY(Vector3 targetPos)
  {
    if (GroundHeightProvider != null)
    {
      return GroundHeightProvider(targetPos);
    }

    if (ZoneSystem.instance != null)
    {
      return ZoneSystem.instance.GetGroundHeight(targetPos);
    }

    return float.NaN;
  }

  private bool IsStationLockedByFabrication(string stationId)
  {
    if (string.IsNullOrWhiteSpace(stationId)) return false;
    if (StationFabricationLockProvider != null)
    {
      return StationFabricationLockProvider(stationId);
    }

    return false;
  }

  private bool ReadNoDamageFlagFromZdo()
  {
    var manager = Manager;
    if (manager == null || manager.m_nview == null || !manager.m_nview.IsValid()) return false;
    var zdo = manager.m_nview.GetZDO();
    return zdo != null && zdo.GetBool(VehicleZdoVars.StationDockedNoDamage, false);
  }

  private void PersistNoDamageStateToZdo()
  {
    var manager = Manager;
    if (manager == null || manager.m_nview == null || !manager.m_nview.IsValid()) return;
    var zdo = manager.m_nview.GetZDO();
    if (zdo == null || !zdo.IsOwner()) return;

    zdo.Set(VehicleZdoVars.StationDockedNoDamage, _isNoDamageActive);
  }

  private void PersistDockStateToZdo()
  {
    var manager = Manager;
    if (manager == null || manager.m_nview == null || !manager.m_nview.IsValid()) return;
    var zdo = manager.m_nview.GetZDO();
    if (zdo == null || !zdo.IsOwner()) return;

    var isStationDock = _activeTargetKind == StationDockTargetKind.Station && !string.IsNullOrEmpty(_dockedStationId);
    var isVehicleTether = _activeTargetKind == StationDockTargetKind.Vehicle && _dockedParentVehicleId != 0;
    zdo.Set(VehicleZdoVars.DockedStationId, isStationDock ? _dockedStationId : string.Empty);
    zdo.Set(VehicleZdoVars.DockedClampIndex, _selectedClampIndex);
    zdo.Set(VehicleZdoVars.DockedWorldYaw, _snappedWorldYawDegrees);
    zdo.Set(VehicleZdoVars.StationDockedNoDamage, _isNoDamageActive);

    if (isStationDock && StationDockAlignmentCore.IsFinite(_targetPosition))
    {
      zdo.Set(VehicleZdoVars.DockedPosition, _targetPosition);
      zdo.Set(VehicleZdoVars.DockedParentLocalPosition, InvalidDockedPosition);
      zdo.Set(VehicleZdoVars.DockedParentLocalRotation, Quaternion.identity);
      if (_hasExitPose && StationDockAlignmentCore.IsFinite(_exitPosition))
      {
        zdo.Set(VehicleZdoVars.DockedExitPosition, _exitPosition);
        zdo.Set(VehicleZdoVars.DockedExitYaw, _exitRotation.eulerAngles.y);
      }
      else
      {
        zdo.Set(VehicleZdoVars.DockedExitPosition, InvalidDockedPosition);
        zdo.Set(VehicleZdoVars.DockedExitYaw, 0f);
      }

      SyncExactDockedPoseToZdo(forceWrite: true);
    }
    else if (isVehicleTether)
    {
      zdo.Set(VehicleZdoVars.MBParentId, _dockedParentVehicleId);
      if (StationDockAlignmentCore.IsFinite(_targetPosition))
      {
        zdo.Set(VehicleZdoVars.DockedPosition, _targetPosition);
      }
      if (_hasDockedParentLocalPose)
      {
        zdo.Set(VehicleZdoVars.DockedParentLocalPosition, _dockedParentLocalPosition);
        zdo.Set(VehicleZdoVars.DockedParentLocalRotation, _dockedParentLocalRotation);
      }
    }
  }

  private void ClearDockStateInZdo()
  {
    var manager = Manager;
    if (manager == null || manager.m_nview == null || !manager.m_nview.IsValid()) return;
    var zdo = manager.m_nview.GetZDO();
    if (zdo == null || !zdo.IsOwner()) return;

    zdo.Set(VehicleZdoVars.DockedStationId, string.Empty);
    zdo.Set(VehicleZdoVars.DockedPosition, InvalidDockedPosition);
    zdo.Set(VehicleZdoVars.DockedParentLocalPosition, InvalidDockedPosition);
    zdo.Set(VehicleZdoVars.DockedParentLocalRotation, Quaternion.identity);
    zdo.Set(VehicleZdoVars.DockedExitPosition, InvalidDockedPosition);
    zdo.Set(VehicleZdoVars.DockedExitYaw, 0f);
    zdo.Set(VehicleZdoVars.DockedClampIndex, -1);
    zdo.Set(VehicleZdoVars.DockedWorldYaw, 0f);
    zdo.Set(VehicleZdoVars.StationDockedNoDamage, false);
  }

  private void RaiseDockStateChanged()
  {
    VehicleDockSwivelTriggerService.HandleVehicleDockStateChanged(this);
    OnDockStateChanged?.Invoke(this);
    OnAnyDockStateChanged?.Invoke(this);
  }

  internal Vector3 ResolveDockClampWorldPosition(VehicleManager manager)
  {
    if (manager.PiecesController != null && manager.PiecesController.m_dockClamps.Count > 0)
    {
      var clamps = manager.PiecesController.m_dockClamps;
      if (_selectedClampIndex >= 0 && _selectedClampIndex < clamps.Count && clamps[_selectedClampIndex] != null)
      {
        return clamps[_selectedClampIndex].WorldAttachPosition;
      }

      var primary = manager.PiecesController.PrimaryDockClamp;
      if (primary != null)
      {
        return primary.WorldAttachPosition;
      }
    }

    return ResolveCurrentWorldPosition(manager);
  }

  internal bool TryResolveDockTetherEndpoints(out Vector3 vehicleAnchor, out Vector3 targetAnchor)
  {
    return TryResolveDockTetherEndpoints(
      out vehicleAnchor,
      out targetAnchor,
      out _,
      out _);
  }

  internal bool TryResolveDockTetherEndpoints(
    out Vector3 vehicleAnchor,
    out Vector3 targetAnchor,
    out VehicleDockClampComponent? vehicleClamp,
    out VehicleDockClampComponent? targetClamp)
  {
    vehicleAnchor = Vector3.zero;
    targetAnchor = Vector3.zero;
    vehicleClamp = null;
    targetClamp = null;

    if (!IsDockingOrDocked)
    {
      return false;
    }

    var manager = Manager;
    if (manager == null)
    {
      return false;
    }

    if (manager.PiecesController != null && manager.PiecesController.m_dockClamps.Count > 0)
    {
      var clamps = manager.PiecesController.m_dockClamps;
      if (_selectedClampIndex >= 0 && _selectedClampIndex < clamps.Count && clamps[_selectedClampIndex] != null)
      {
        vehicleClamp = clamps[_selectedClampIndex];
      }
      else
      {
        vehicleClamp = manager.PiecesController.PrimaryDockClamp;
      }
    }

    if (_activeTargetKind == StationDockTargetKind.Station)
    {
      var station = _dockedStation;
      if (station == null && !string.IsNullOrEmpty(_dockedStationId))
      {
        VehicleStationComponent.ActiveById.TryGetValue(_dockedStationId, out station);
        _dockedStation = station;
      }

      if (station == null)
      {
        return false;
      }

      targetClamp = VehicleDockClampComponent.FindNearestStationClamp(
        station.transform.position,
        DockingConfig.ClampLinkRadiusMeters);
      targetAnchor = targetClamp != null
        ? targetClamp.WorldAttachPosition
        : ResolveStationTetherWorldPosition(station);
      vehicleAnchor = vehicleClamp != null
        ? vehicleClamp.ResolveConnectionPoint(targetAnchor)
        : ResolveCurrentWorldPosition(manager);
      if (targetClamp != null)
      {
        targetAnchor = targetClamp.ResolveConnectionPoint(vehicleAnchor);
      }

      return StationDockAlignmentCore.IsFinite(vehicleAnchor) && StationDockAlignmentCore.IsFinite(targetAnchor);
    }

    var parent = _dockedParentVehicle ?? manager.VehicleParent;
    if (parent == null && _dockedParentVehicleId != 0)
    {
      parent = VehicleManager.GetVehicle(_dockedParentVehicleId);
      _dockedParentVehicle = parent;
    }

    if (parent == null)
    {
      return false;
    }

    targetClamp = parent.PiecesController != null ? parent.PiecesController.PrimaryDockClamp : null;
    targetAnchor = targetClamp != null
      ? targetClamp.WorldAttachPosition
      : ResolveCurrentWorldPosition(parent);
    vehicleAnchor = vehicleClamp != null
      ? vehicleClamp.ResolveConnectionPoint(targetAnchor)
      : ResolveCurrentWorldPosition(manager);
    if (targetClamp != null)
    {
      targetAnchor = targetClamp.ResolveConnectionPoint(vehicleAnchor);
    }

    return StationDockAlignmentCore.IsFinite(vehicleAnchor) && StationDockAlignmentCore.IsFinite(targetAnchor);
  }

  internal void UpdateDockTetherRope()
  {
    if (!TryResolveDockTetherEndpoints(out var start, out var end, out var vehicleClamp, out var targetClamp))
    {
      HideDockTetherRope();
      return;
    }

    EnsureDockTetherRopeCreated();
    if (_tetherRopeObject == null || _tetherLine == null) return;

    if (!_tetherRopeObject.activeSelf)
    {
      _tetherRopeObject.SetActive(true);
    }

    CleatWrapPoints startCleat = default;
    var hasStartCleat = vehicleClamp != null && vehicleClamp.TryGetWrapPoints(out startCleat);
    CleatWrapPoints endCleat = default;
    var hasEndCleat = targetClamp != null && targetClamp.TryGetWrapPoints(out endCleat);

    var count = DockTieOffRopeCore.BuildDockTetherPoints(
      startCleat,
      hasStartCleat,
      start,
      endCleat,
      hasEndCleat,
      end,
      TetherRopeSegments,
      _tetherPositions);

    if (count < 2)
    {
      HideDockTetherRope();
      return;
    }

    _tetherLine.positionCount = count;
    for (var i = 0; i < count; i++)
    {
      _tetherLine.SetPosition(i, _tetherPositions[i]);
    }
  }

  internal static Material? ResolveDockTetherMaterial(out bool usesRopeMaterial)
  {
    if (_sharedRopeTetherMaterial != null)
    {
      usesRopeMaterial = true;
      return _sharedRopeTetherMaterial;
    }

    if (LoadValheimAssets.raftMast != null)
    {
      var baseRope = LoadValheimAssets.raftMast.GetComponentInChildren<LineRenderer>(true);
      if (baseRope != null)
      {
        var ropeMat = baseRope.sharedMaterial != null ? baseRope.sharedMaterial : baseRope.material;
        if (ropeMat != null)
        {
          _sharedRopeTetherMaterial = ropeMat;
          usesRopeMaterial = true;
          return _sharedRopeTetherMaterial;
        }
      }
    }

    if (_sharedFallbackTetherMaterial == null)
    {
      var shader = Shader.Find("Sprites/Default");
      if (shader != null)
      {
        _sharedFallbackTetherMaterial = new Material(shader);
      }
    }

    usesRopeMaterial = false;
    return _sharedFallbackTetherMaterial;
  }

  private void EnsureDockTetherRopeCreated()
  {
    if (_tetherRopeObject != null && _tetherLine != null) return;

    _tetherRopeObject = new GameObject("ValheimVehicles_DockTetherRope");
    _tetherRopeObject.transform.SetParent(transform, false);
    _tetherLine = _tetherRopeObject.AddComponent<LineRenderer>();
    _tetherLine.useWorldSpace = true;
    _tetherLine.loop = false;
    _tetherLine.startWidth = TetherRopeWidth;
    _tetherLine.endWidth = TetherRopeWidth;
    _tetherLine.textureMode = LineTextureMode.Tile;
    _tetherLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    _tetherLine.receiveShadows = false;

    var tetherMaterial = ResolveDockTetherMaterial(out var usesRopeMaterial);
    var color = usesRopeMaterial ? Color.white : TetherRopeColor;
    _tetherLine.startColor = color;
    _tetherLine.endColor = color;

    if (tetherMaterial != null)
    {
      _tetherLine.sharedMaterial = tetherMaterial;
    }
  }

  private void HideDockTetherRope()
  {
    if (_tetherRopeObject != null && _tetherRopeObject.activeSelf)
    {
      _tetherRopeObject.SetActive(false);
    }
  }

  private void DestroyDockTetherRope()
  {
    if (_tetherRopeObject != null)
    {
      Destroy(_tetherRopeObject);
    }

    _tetherRopeObject = null;
    _tetherLine = null;
  }
}
