using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.RPC;
using ValheimVehicles.Serialization;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.Shared;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Kinematic rail movement driver attached to a Rail Platform (VehicleVariant.Rail).
/// Evaluates deterministic time-based spline position & oncoming vertical clearance
/// on all clients with zero vehicle physics simulation.
/// </summary>
public class RailCarMovementDriver : MonoBehaviour
{
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  public RailCarMovementDriver()
  {
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  static RailCarMovementDriver()
  {
  }
  private float _lastSavedYawSmoothing = float.NaN;
  private int _lastSavedAlignMode = -1;

  private readonly RailCarMovementDriverCore _core = new();
  private Rigidbody? _body;
  private ZNetView? _nview;
  private VehicleMovementController? _movementController;
  private VehicleConfigSyncComponent? _vehicleConfigSync;
  private string _carId = string.Empty;
  private ZDOID _zdoId = ZDOID.None;
  private float _lastSavedHeightOffset = float.NaN;
  private Vector3 _lastSavedStationDockOffset = new(float.NaN, float.NaN, float.NaN);
  private bool _lastSavedUseMinHeight;
  private float _lastSavedMinHeight = float.NaN;
  private bool? _lastSavedDisableDamageColliders;
  private bool _registrationRequested;
  private float _lastSentBoundsWidth = float.NaN;
  private float _lastSentBoundsHeight = float.NaN;
  private float _lastSentBoundsLength = float.NaN;
  private float _lastSentBoundsMinY = float.NaN;
  private Vector3 _lastSentHullRef;
  private Vector3 _lastSentHullFront;
  private Vector3 _lastSentHullRear;
  private float _debugProgressDistance;
  private bool _hasAppliedCanonicalPose;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  public string CarId => _carId;
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  public ZDOID ZdoId => _zdoId;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  public void MarkRegistrationRequested()
  {
    _registrationRequested = true;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private void Awake()
  {
    _body = GetComponent<Rigidbody>();
    _nview = GetComponent<ZNetView>();
    _movementController = GetComponent<VehicleMovementController>();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private void Start()
  {
    if (_nview == null || !_nview.IsValid()) return;
    var zdo = _nview.GetZDO();
    if (zdo == null) return;

    RailZdoMigration.MigrateIfNeeded(zdo);

    _carId = zdo.GetString(RailZdoVars.RailCarId, string.Empty);
    if (string.IsNullOrEmpty(_carId))
    {
      _carId = $"railcar_{zdo.m_uid.UserID}_{zdo.m_uid.ID}";
      if (_nview.IsOwner())
      {
        zdo.Set(RailZdoVars.RailCarId, _carId);
      }
    }

    var wnt = GetComponent<WearNTear>();
    if (wnt != null)
    {
      wnt.m_onDestroyed += HandleVehicleDestroyed;
    }

    _vehicleConfigSync = GetComponent<VehicleConfigSyncComponent>();
    if (_vehicleConfigSync != null)
    {
      _vehicleConfigSync.OnLoadSubscriptions += HandleVehicleConfigLoaded;
    }

    var controller = RailNetworkController.EnsureInstance();
    if (controller == null) return;

    _zdoId = zdo.m_uid;
    controller.RegisterCarZdo(_carId, zdo.m_uid);

    // Load persisted per-vehicle ZDO settings (matching VehicleConfigSyncComponent pattern).
    var zdoVehicleName = zdo.GetString(VehicleCustomConfig.Key_VehicleName, string.Empty);
    var resolvedCarName = RailCarNaming.ResolveCarName(zdoVehicleName, _carId);
    var defaultHeightOffset = RailConfig.DefaultHeightOffset?.Value ?? 0f;
    var defaultDisableDamage = RailConfig.DisableDamageCollidersByDefault?.Value ?? true;
    var zdoHeightOffset = zdo.GetFloat(RailZdoVars.RailHeightOffset, defaultHeightOffset);
    var zdoStationDockOffset = zdo.GetVec3(RailZdoVars.RailCarDockOffset, Vector3.zero);
    var zdoYawSmoothing = zdo.GetFloat(RailZdoVars.RailYawSmoothing, RailConfig.YawSmoothingSeconds?.Value ?? 0.5f);
    var zdoAlignMode = (RailVerticalAlignMode)zdo.GetInt(RailZdoVars.RailAlignMode, (int)(RailConfig.VerticalAlignMode?.Value ?? RailVerticalAlignMode.Bottom));
    var zdoUseMinHeight = zdo.GetBool(RailZdoVars.RailUseMinHeight, false);
    var zdoMinHeight = zdo.GetFloat(RailZdoVars.RailMinHeight, 0f);
    var zdoDisableDamage = zdo.GetBool(RailZdoVars.RailDisableDamageColliders, defaultDisableDamage);

    // If built directly with the Vehicle Hammer (and not already registered by VehicleStationComponent.SpawnRailPlatformAtDock),
    // register and auto-dock to the persisted station or nearest Rail Station within 40m.
    if (!_registrationRequested && (!controller.Simulation.TryGetCar(_carId, out var existingCar) || existingCar == null))
    {
      if (string.IsNullOrWhiteSpace(zdoVehicleName))
      {
        var existingCarNames = new List<string>(controller.Simulation.Cars.Count);
        foreach (var existing in controller.Simulation.Cars.Values)
        {
          if (existing != null && !string.IsNullOrWhiteSpace(existing.Name))
          {
            existingCarNames.Add(existing.Name);
          }
        }

        resolvedCarName = RailNameCatalog.PickUniqueVehicleName(existingCarNames, _carId);
        ApplyVehicleName(resolvedCarName);
      }

      var persistedStationId = zdo.GetString(RailZdoVars.RailCarStationId, string.Empty);
      var hasValidPersistedStation = !string.IsNullOrEmpty(persistedStationId) &&
                                     controller.Simulation.Graph.TryGetStation(persistedStationId, out _);
      var initialStationId = hasValidPersistedStation ? persistedStationId : string.Empty;
      var carState = new RailCarState
      {
        CarId = _carId,
        Name = resolvedCarName,
        CurrentStationId = initialStationId,
        Status = hasValidPersistedStation ? RailCarStatus.Docked : RailCarStatus.Stopped,
        Speed = RailConfig.DefaultRailSpeed?.Value ?? 12f,
        LocalWoodCapacity = RailConfig.LocalWoodCapacity?.Value ?? 200f,
        OnboardEitrCapacity = RailConfig.OnboardEitrCapacity?.Value ?? RailCarState.DefaultOnboardEitrCapacity,
        HeightOffset = zdoHeightOffset,
        StationDockOffset = zdoStationDockOffset,
        YawSmoothingSeconds = zdoYawSmoothing,
        VerticalAlignMode = zdoAlignMode,
        UseMinHeight = zdoUseMinHeight,
        MinHeight = zdoMinHeight,
        DisableDamageColliders = zdoDisableDamage,
        ZdoUserId = zdo.m_uid.UserID,
        ZdoId = zdo.m_uid.ID
      };

      _registrationRequested = true;
      if (ZNet.instance != null && ZNet.instance.IsServer())
      {
        controller.Server_RegisterCar(carState);
      }
      else
      {
        RailSystemRPC.RequestRegisterCar(carState);
      }
    }
    else if (controller.Simulation.TryGetCar(_carId, out var registeredCar) && registeredCar != null)
    {
      registeredCar.ZdoUserId = zdo.m_uid.UserID;
      registeredCar.ZdoId = zdo.m_uid.ID;
      // Keep RailCarState.Name synchronized with the vehicle's canonical VehicleName ZDO key.
      if (!string.IsNullOrWhiteSpace(zdoVehicleName) && !string.Equals(registeredCar.Name, resolvedCarName, StringComparison.Ordinal))
      {
        SyncVehicleNameToRailNetwork(resolvedCarName);
      }
      // Ensure ZDO reflects authoritative car settings on Server / LAN Host.
      SyncSettingsToZdoIfOwned(registeredCar);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  public void ApplyVehicleName(string newName)
  {
    var resolved = RailCarNaming.ResolveCarName(newName, _carId);
    if (_vehicleConfigSync != null)
    {
      _vehicleConfigSync.Config.VehicleName = resolved;
    }

    if (_nview != null && _nview.IsValid() && _nview.IsOwner())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null)
      {
        zdo.Set(VehicleCustomConfig.Key_VehicleName, resolved);
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  public void SyncVehicleNameToRailNetwork(string? vehicleName)
  {
    if (string.IsNullOrEmpty(_carId)) return;
    var resolved = RailCarNaming.ResolveCarName(vehicleName, _carId);
    var controller = RailNetworkController.Instance;
    if (controller != null && controller.Simulation.TryGetCar(_carId, out var car) && car != null)
    {
      if (string.Equals(car.Name, resolved, StringComparison.Ordinal)) return;
    }

    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      controller?.Server_RenameCar(_carId, resolved);
    }
    else
    {
      RailSystemRPC.RequestRenameCar(_carId, resolved);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private void HandleVehicleConfigLoaded()
  {
    if (_vehicleConfigSync == null) return;
    var vehicleName = _vehicleConfigSync.Config.VehicleName;
    if (!string.IsNullOrWhiteSpace(vehicleName))
    {
      SyncVehicleNameToRailNetwork(vehicleName);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private void OnDestroy()
  {
    if (_vehicleConfigSync != null)
    {
      _vehicleConfigSync.OnLoadSubscriptions -= HandleVehicleConfigLoaded;
    }

    var wnt = GetComponent<WearNTear>();
    if (wnt != null)
    {
      wnt.m_onDestroyed -= HandleVehicleDestroyed;
    }

    if (!string.IsNullOrEmpty(_carId) && !_zdoId.IsNone() && ZDOMan.instance != null)
    {
      var zdo = ZDOMan.instance.GetZDO(_zdoId);
      if (zdo == null || !zdo.IsValid())
      {
        HandleVehicleDestroyed();
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private void HandleVehicleDestroyed()
  {
    if (string.IsNullOrEmpty(_carId)) return;
    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      RailNetworkController.Instance?.Server_RemoveCar(_carId);
    }
    else
    {
      RailSystemRPC.RequestRemoveCar(_carId);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  public void InitializeCarId(string carId)
  {
    _carId = carId ?? string.Empty;
    if (_nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null)
      {
        zdo.Set(RailZdoVars.RailCarId, _carId);
        RailNetworkController.EnsureInstance()?.RegisterCarZdo(_carId, zdo.m_uid);
      }
    }
  }

  internal static readonly List<RailCarMovementDriver> ActiveDrivers = new();
  private static readonly List<RailCarProximitySnapshot> ProximityScratch = new();
  private static readonly Collider[] ObstacleOverlapScratch = new Collider[32];
  private static int _obstacleLayerMask = -1;
  private VehiclePiecesController? _piecesController;
  private float _currentTerrainLiftOffset;
  private readonly List<Collider> _ignoredObstacleColliders = new(16);
  private readonly HashSet<Collider> _activeOverlapScratch = new();
  private Collider? _ignoredPlayerCollider;
  private static readonly RailJitterRecorderCore JitterRecorder = new(1200);
  private static RailJitterDetection _latestJitterDetection;
  [ExcludeFromCodeCoverage(Justification = "Debug console logger wrapper around RailJitterRecorderCore.")]
  public static void StartRailJitterRecording()
  {
    _latestJitterDetection = RailJitterDetection.None;
    JitterRecorder.Start();
    LoggerProvider.LogWarning("[RailJitterRecorder] Recording started.");
  }

  [ExcludeFromCodeCoverage(Justification = "Debug console logger wrapper around RailJitterRecorderCore.")]
  public static void StopRailJitterRecording()
  {
    JitterRecorder.Stop();
    LoggerProvider.LogWarning(JitterRecorder.BuildReport(_latestJitterDetection));
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private VehiclePiecesController? ResolvePiecesController()
  {
    if (_piecesController != null) return _piecesController;
    if (_movementController == null) _movementController = GetComponent<VehicleMovementController>();
    if (_movementController != null && _movementController.PiecesController != null)
    {
      _piecesController = _movementController.PiecesController;
      return _piecesController;
    }
    _piecesController = GetComponentInChildren<VehiclePiecesController>();
    return _piecesController;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private void OnEnable()
  {
    if (!ActiveDrivers.Contains(this))
    {
      ActiveDrivers.Add(this);
    }
    ResolvePiecesController();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private void SyncConvexHullBoundsToCar(RailCarState car, RailNetworkController controller)
  {
    var piecesController = ResolvePiecesController();
    if (piecesController == null) return;

    var bounds = piecesController.GetVehicleBounds();
    if (bounds.size.sqrMagnitude <= 0.01f) return;

    var w = Mathf.Max(1f, bounds.size.x);
    var h = Mathf.Max(1f, bounds.size.y);
    var l = Mathf.Max(1f, bounds.size.z);
    var minY = float.IsNaN(bounds.min.y) || float.IsInfinity(bounds.min.y) ? 0f : bounds.min.y;
    var hullReference = bounds.center;
    var hullFront = new Vector3(bounds.center.x, bounds.center.y, bounds.max.z);
    var hullRear = new Vector3(bounds.center.x, bounds.center.y, bounds.min.z);

    if (Mathf.Abs(car.CarBoundsWidth - w) > 0.05f ||
        Mathf.Abs(car.CarBoundsHeight - h) > 0.05f ||
        Mathf.Abs(car.CarBoundsLength - l) > 0.05f ||
        Mathf.Abs(car.CarBoundsMinY - minY) > 0.05f ||
        (car.HullLocalReferenceOffset - hullReference).sqrMagnitude > 0.0025f ||
        (car.HullLocalFrontPoint - hullFront).sqrMagnitude > 0.0025f ||
        (car.HullLocalRearPoint - hullRear).sqrMagnitude > 0.0025f)
    {
      if (ZNet.instance != null && ZNet.instance.IsServer())
      {
        controller.Server_UpdateCarBounds(_carId, w, h, l, minY, hullReference, hullFront, hullRear);
      }
      else
      {
        var changedSinceLastSend =
          float.IsNaN(_lastSentBoundsWidth) ||
          Mathf.Abs(_lastSentBoundsWidth - w) > 0.05f ||
          Mathf.Abs(_lastSentBoundsHeight - h) > 0.05f ||
          Mathf.Abs(_lastSentBoundsLength - l) > 0.05f ||
          Mathf.Abs(_lastSentBoundsMinY - minY) > 0.05f ||
          (_lastSentHullRef - hullReference).sqrMagnitude > 0.0025f ||
          (_lastSentHullFront - hullFront).sqrMagnitude > 0.0025f ||
          (_lastSentHullRear - hullRear).sqrMagnitude > 0.0025f;

        if (changedSinceLastSend)
        {
          _lastSentBoundsWidth = w;
          _lastSentBoundsHeight = h;
          _lastSentBoundsLength = l;
          _lastSentBoundsMinY = minY;
          _lastSentHullRef = hullReference;
          _lastSentHullFront = hullFront;
          _lastSentHullRear = hullRear;
          RailSystemRPC.RequestUpdateCarBounds(_carId, w, h, l, minY, hullReference, hullFront, hullRear);
        }
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private void OnDisable()
  {
    RestoreIgnoredPlayerCollisions();
    ActiveDrivers.Remove(this);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private void Update()
  {
    UpdateRailPose(Time.deltaTime);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private void FixedUpdate()
  {
    RailCarMovementDriverCore.ConfigureRailKinematicRigidbody(_body);
    var piecesController = ResolvePiecesController();
    if (piecesController != null)
    {
      RailCarMovementDriverCore.ConfigureRailKinematicRigidbody(piecesController.m_localRigidbody);
    }

    TryApplyStraightLineFixedStep();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private void UpdateRailPose(float deltaTime)
  {
    if (ZNet.instance == null) return;

    var controller = RailNetworkController.Instance;
    if (controller == null || string.IsNullOrEmpty(_carId) ||
        !controller.Simulation.TryGetCar(_carId, out var car) || car == null)
    {
      // Before server snapshot arrives, follow the server-authoritative ZDO pose directly.
      if (_nview != null && _nview.IsValid())
      {
        var zdo = _nview.GetZDO();
        if (zdo != null)
        {
          var zdoPos = zdo.GetPosition();
          var zdoRot = zdo.GetRotation();
          var fallbackSpeed = RailConfig.DockingApproachSpeed?.Value ?? 6f;
          var fallbackYaw = RailConfig.YawTurnSpeed?.Value ?? 90f;
          ApplyKinematicPose(zdoPos, zdoRot, fallbackSpeed, fallbackYaw, deltaTime, allowSnapResync: false, useCanonicalRailRotation: false);
        }
      }
      return;
    }

    if ((RailConfig.EnableStraightLineFixedStepDebug?.Value ?? false) &&
        car.Status == RailCarStatus.Moving)
    {
      return;
    }

    ApplyDamageColliderState(car.DisableDamageColliders);
    SyncConvexHullBoundsToCar(car, controller);
    SyncSettingsToZdoIfOwned(car);

    var currentTicks = ZNet.instance.GetTime().Ticks;
    var passingSnapshots = controller.Simulation.BuildActivePassingSnapshots(currentTicks);
    var encounterDist = RailConfig.PassingEncounterDistance?.Value ?? 40f;
    var clearance = RailConfig.PassingVerticalClearance?.Value ?? 6f;
    var yawSpeed = RailConfig.YawTurnSpeed?.Value ?? 90f;

    // Evaluate the exact same canonical server-authoritative pose so client kinematic
    // animation and server ZDO position never diverge or fight each other.
    if (!_core.TryEvaluateAuthoritativePose(
          car,
          controller.Simulation.Graph,
          controller.Simulation.Cars.Values,
          currentTicks,
          deltaTime,
          passingSnapshots,
          encounterDist,
          clearance,
          yawSpeed,
          out var output,
          RailCarMovementDriverCore.DefaultPylonClearanceHeight) || !output.HasValidPose)
    {
      // If the car is unlinked (no valid station or line), stay anchored to the authoritative ZDO pose.
      if (_nview != null && _nview.IsValid())
      {
        var zdo = _nview.GetZDO();
        if (zdo != null)
        {
          var fallbackSpeed = RailConfig.DockingApproachSpeed?.Value ?? 6f;
          ApplyKinematicPose(zdo.GetPosition(), zdo.GetRotation(), fallbackSpeed, yawSpeed, deltaTime, allowSnapResync: false, useCanonicalRailRotation: false);
        }
      }
      return;
    }

    var targetPos = output.Position;
    var targetRot = output.Rotation;
    _debugProgressDistance = output.ProgressDistance;
    if (car.Status == RailCarStatus.Moving ||
        car.Status == RailCarStatus.EnteringDock ||
        car.Status == RailCarStatus.ExitingDock)
    {
      UpdateOnboardPlayerObstaclePassThrough(car, targetPos, targetRot);
    }
    else
    {
      RestoreIgnoredPlayerCollisions();
    }

    var approachSpeed = RailConfig.DockingApproachSpeed?.Value ?? 6f;
    var dockingYawSpeed = RailConfig.DockingYawTurnSpeed?.Value ?? RailCarMovementDriverCore.DefaultDockingYawTurnSpeed;
    var isStationAligning = car.Status == RailCarStatus.Docked ||
                            car.Status == RailCarStatus.EnteringDock ||
                            car.Status == RailCarStatus.ExitingDock;
    var maxKinematicSpeed = isStationAligning
      ? approachSpeed
      : Mathf.Max(car.Speed * 1.5f, approachSpeed);
    var effectiveYawSpeed = isStationAligning ? dockingYawSpeed : yawSpeed;

    ApplyKinematicPose(targetPos, targetRot, maxKinematicSpeed, effectiveYawSpeed, deltaTime, allowSnapResync: true, useCanonicalRailRotation: true);
  }

  [ExcludeFromCodeCoverage(Justification = "Temporary Unity Rigidbody rail jitter diagnostic; straight-line fixed-step math is covered by RailCarMovementDriverCore tests.")]
  private bool TryApplyStraightLineFixedStep()
  {
    if (!(RailConfig.EnableStraightLineFixedStepDebug?.Value ?? false) ||
        ZNet.instance == null ||
        RailNetworkController.Instance == null ||
        string.IsNullOrEmpty(_carId) ||
        !RailNetworkController.Instance.Simulation.TryGetCar(_carId, out var car) ||
        car == null)
    {
      return false;
    }

    if (car.Status != RailCarStatus.Moving ||
        string.IsNullOrEmpty(car.ActiveLineId) ||
        !RailNetworkController.Instance.Simulation.Graph.TryGetLine(car.ActiveLineId, out var line) ||
        line == null ||
        !RailNetworkController.Instance.Simulation.Graph.TryGetStation(line.StationAId, out var stationA) ||
        stationA == null ||
        !RailNetworkController.Instance.Simulation.Graph.TryGetStation(line.StationBId, out var stationB) ||
        stationB == null)
    {
      return false;
    }

    var end = car.Direction == RailTravelDirection.Forward ? stationB.Position : stationA.Position;
    var currentPos = _body != null ? _body.position : transform.position;
    var currentRot = _body != null ? _body.rotation : transform.rotation;
    var nextPos = RailCarMovementDriverCore.ComputeStraightLineFixedStep(
      currentPos,
      end,
      RailConfig.StraightLineFixedStepDistance?.Value ?? 0.24f,
      out _);

    if (_body != null)
    {
      _body.position = nextPos;
      _body.rotation = currentRot;
    }
    else
    {
      transform.SetPositionAndRotation(nextPos, currentRot);
    }

    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private void ApplyKinematicPose(
    Vector3 targetPos,
    Quaternion targetRot,
    float maxKinematicSpeed,
    float yawSpeed,
    float deltaTime,
    bool allowSnapResync = false,
    bool useCanonicalRailRotation = false)
  {
#if DEBUG
    RailJitterDebugMarkers.UpdateCanonicalTarget(
      ResolvePiecesController(),
      _carId,
      _debugProgressDistance,
      RailNetworkController.Instance?.NetworkVersion ?? 0,
      targetPos,
      targetRot);
#endif
    var oldPos = _body != null ? _body.position : transform.position;
    var oldRot = _body != null ? _body.rotation : transform.rotation;

    if (RailCarMovementDriverCore.ShouldSnapScheduledResync(
          allowSnapResync,
          _hasAppliedCanonicalPose,
          oldPos,
          targetPos,
          maxKinematicSpeed,
          deltaTime))
    {
      var localPlayer = Player.m_localPlayer;
      var shouldCarryPlayer = ShouldCarryPlayerDuringSnap(localPlayer, oldPos, oldRot);

      if (_body != null)
      {
        _body.position = targetPos;
        _body.rotation = targetRot;
      }
      transform.SetPositionAndRotation(targetPos, targetRot);

      if (shouldCarryPlayer && localPlayer != null && !localPlayer.transform.IsChildOf(transform))
      {
        RailCarMovementDriverCore.ComputePassengerResyncTransform(
          oldPos,
          oldRot,
          targetPos,
          targetRot,
          localPlayer.transform.position,
          out var newPlayerPos);
        localPlayer.transform.position = newPlayerPos;
        var playerBody = localPlayer.GetComponent<Rigidbody>();
        if (playerBody != null)
        {
          playerBody.position = newPlayerPos;
        }
      }
      var snapPiecesController = ResolvePiecesController();
      if (snapPiecesController != null &&
          snapPiecesController.m_localRigidbody != _body)
      {
        RailCarMovementDriverCore.ConfigureRailKinematicRigidbody(snapPiecesController.m_localRigidbody);
        snapPiecesController.m_localRigidbody.Move(targetPos, targetRot);
      }
      if (useCanonicalRailRotation)
      {
        _hasAppliedCanonicalPose = true;
      }
#if DEBUG
      RecordRailJitterSnapshot(targetPos, targetRot);
#endif
      return;
    }

    if (_body != null)
    {
      RailCarMovementDriverCore.ComputeSafeKinematicStep(
        _body.position,
        _body.rotation,
        targetPos,
        targetRot,
        maxKinematicSpeed,
        useCanonicalRailRotation ? 0f : yawSpeed,
        deltaTime,
        out var safePos,
        out var safeRot);

      _body.Move(safePos, safeRot);
      var bodyPiecesController = ResolvePiecesController();
      if (bodyPiecesController != null &&
          bodyPiecesController.m_localRigidbody != _body)
      {
        RailCarMovementDriverCore.ConfigureRailKinematicRigidbody(bodyPiecesController.m_localRigidbody);
        bodyPiecesController.m_localRigidbody.Move(safePos, safeRot);
      }
    }
    else
    {
      RailCarMovementDriverCore.ComputeSafeKinematicStep(
        transform.position,
        transform.rotation,
        targetPos,
        targetRot,
        maxKinematicSpeed,
        useCanonicalRailRotation ? 0f : yawSpeed,
        deltaTime,
        out var safePos,
        out var safeRot);

      transform.SetPositionAndRotation(safePos, safeRot);
      var transformPiecesController = ResolvePiecesController();
      if (transformPiecesController != null)
      {
        RailCarMovementDriverCore.ConfigureRailKinematicRigidbody(transformPiecesController.m_localRigidbody);
        transformPiecesController.m_localRigidbody.Move(safePos, safeRot);
      }
    }

    if (useCanonicalRailRotation)
    {
      _hasAppliedCanonicalPose = true;
    }

#if DEBUG
    RecordRailJitterSnapshot(targetPos, targetRot);
#endif
  }

#if DEBUG
  [ExcludeFromCodeCoverage(Justification = "Unity Rigidbody, ZDO, and fixed-update debug instrumentation adapter.")]
  private void RecordRailJitterSnapshot(Vector3 targetPos, Quaternion targetRot)
  {
    if (!JitterRecorder.IsRecording) return;

    var movementPos = _body != null ? _body.position : transform.position;
    var movementRot = _body != null ? _body.rotation : transform.rotation;
    var piecesPos = transform.position;
    var piecesRot = transform.rotation;
    var piecesController = ResolvePiecesController();
    if (piecesController != null)
    {
      if (piecesController.m_localRigidbody != null)
      {
        piecesPos = piecesController.m_localRigidbody.position;
        piecesRot = piecesController.m_localRigidbody.rotation;
      }
    }

    var zdoPos = targetPos;
    var zdoRot = targetRot;
    if (_nview != null && _nview.IsValid())
    {
      var zdo = _nview.GetZDO();
      if (zdo != null)
      {
        zdoPos = zdo.GetPosition();
        zdoRot = zdo.GetRotation();
      }
    }

    var detection = JitterRecorder.Record(new RailJitterSnapshot(
      Time.frameCount,
      Time.unscaledTime,
      movementPos,
      piecesPos,
      targetPos,
      zdoPos,
      movementRot,
      piecesRot,
      targetRot));

    if (detection.IsDetected)
    {
      _latestJitterDetection = detection;
      LoggerProvider.LogWarning(
        $"[RailJitter] {detection.Reason}; frame={Time.frameCount}; " +
        $"movementReversal={detection.MovementReversalDistance:F3}; " +
        $"piecesReversal={detection.PiecesReversalDistance:F3}; " +
        $"rbDivergence={detection.RigidbodyDivergence:F3}; " +
        $"movementTarget={detection.MovementTargetDivergence:F3}; " +
        $"piecesTarget={detection.PiecesTargetDivergence:F3}; " +
        $"movement={movementPos:F3}; pieces={piecesPos:F3}; target={targetPos:F3}; zdo={zdoPos:F3}");
    }
  }
#endif

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private bool ShouldCarryPlayerDuringSnap(Player? localPlayer, Vector3 vehiclePos, Quaternion vehicleRot)
  {
    if (localPlayer == null) return false;

    var piecesController = ResolvePiecesController();
    if (piecesController != null)
    {
      if (localPlayer.transform.IsChildOf(piecesController.transform))
      {
        return true;
      }

      if (HarnessMechanismComponent.ShouldSuppressFallDamage(localPlayer))
      {
        var playerId = localPlayer.GetPlayerID();
        var harnesses = piecesController.GetComponentsInChildren<HarnessMechanismComponent>(true);
        for (var i = 0; i < harnesses.Length; i++)
        {
          var h = harnesses[i];
          if (h != null && h.BeltPlayerId == playerId)
          {
            return true;
          }
        }
      }
    }

    var controller = RailNetworkController.Instance;
    if (controller != null && !string.IsNullOrEmpty(_carId) &&
        controller.Simulation.TryGetCar(_carId, out var car) && car != null)
    {
      var halfExtents = new Vector3(
        Mathf.Max(1.5f, car.CarBoundsWidth * 0.5f + 0.75f),
        Mathf.Max(2.0f, car.CarBoundsHeight * 0.5f + 1.5f),
        Mathf.Max(1.5f, car.CarBoundsLength * 0.5f + 0.75f));
      var boxCenter = new Vector3(vehiclePos.x, vehiclePos.y + car.CarBoundsMinY + halfExtents.y, vehiclePos.z);
      var localPlayerPos = Quaternion.Inverse(vehicleRot) * (localPlayer.transform.position - boxCenter);
      return Mathf.Abs(localPlayerPos.x) <= halfExtents.x &&
             Mathf.Abs(localPlayerPos.y) <= halfExtents.y &&
             Mathf.Abs(localPlayerPos.z) <= halfExtents.z;
    }

    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private Vector3 ApplySmoothTerrainFollowing(
    RailCarState car,
    Vector3 targetPos,
    Quaternion targetRot,
    float deltaTime)
  {
    var forward = targetRot * Vector3.forward;
    var lookaheadDist = Mathf.Max(4f, car.CarBoundsLength * 0.5f);
    var waterLevel = ZoneSystem.instance != null ? ZoneSystem.instance.m_waterLevel : float.NaN;

    // Sample live terrain height at current target and ahead along travel direction
    var maxTerrainY = float.NaN;
    if (TrySampleLiveTerrainHeight(targetPos, out var hereY))
    {
      maxTerrainY = hereY;
    }
    if (TrySampleLiveTerrainHeight(targetPos + forward * lookaheadDist, out var aheadY))
    {
      maxTerrainY = float.IsNaN(maxTerrainY) ? aheadY : Mathf.Max(maxTerrainY, aheadY);
    }

    var flooredY = RailObstacleAvoidanceHelper.ComputeTerrainFloorY(
      targetPos.y,
      maxTerrainY,
      waterLevel,
      car.CarBoundsMinY);

    var desiredLift = Mathf.Max(0f, flooredY - targetPos.y);
    var smoothed = RailObstacleAvoidanceHelper.SmoothAvoidanceOffset(
      new Vector3(0f, _currentTerrainLiftOffset, 0f),
      new Vector3(0f, desiredLift, 0f),
      deltaTime);
    _currentTerrainLiftOffset = smoothed.y;

    targetPos.y += _currentTerrainLiftOffset;
    return targetPos;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private void UpdateOnboardPlayerObstaclePassThrough(RailCarState car, Vector3 vehiclePos, Quaternion vehicleRot)
  {
    var localPlayer = Player.m_localPlayer;
    if (localPlayer == null)
    {
      RestoreIgnoredPlayerCollisions();
      return;
    }

    var playerCol = localPlayer.GetCollider();
    if (playerCol == null)
    {
      RestoreIgnoredPlayerCollisions();
      return;
    }

    var halfExtents = new Vector3(
      Mathf.Max(1.5f, car.CarBoundsWidth * 0.5f + 0.75f),
      Mathf.Max(2.0f, car.CarBoundsHeight * 0.5f + 1.5f),
      Mathf.Max(1.5f, car.CarBoundsLength * 0.5f + 0.75f));
    var boxCenter = new Vector3(vehiclePos.x, vehiclePos.y + car.CarBoundsMinY + halfExtents.y, vehiclePos.z);

    // Check if local player is currently within the moving rail vehicle's bounds.
    // The moment the player jumps off and exits these bounds, all obstacle collisions are restored.
    var localPlayerPos = Quaternion.Inverse(vehicleRot) * (localPlayer.transform.position - boxCenter);
    var isOnboard = Mathf.Abs(localPlayerPos.x) <= halfExtents.x &&
                    Mathf.Abs(localPlayerPos.y) <= halfExtents.y &&
                    Mathf.Abs(localPlayerPos.z) <= halfExtents.z;

    if (!isOnboard)
    {
      RestoreIgnoredPlayerCollisions();
      return;
    }

    if (_ignoredPlayerCollider != null && _ignoredPlayerCollider != playerCol)
    {
      RestoreIgnoredPlayerCollisions();
    }
    _ignoredPlayerCollider = playerCol;

    var hitCount = Physics.OverlapBoxNonAlloc(
      boxCenter,
      halfExtents,
      ObstacleOverlapScratch,
      vehicleRot,
      GetObstacleLayerMask(),
      QueryTriggerInteraction.Ignore);

    _activeOverlapScratch.Clear();
    for (var i = 0; i < hitCount; i++)
    {
      var col = ObstacleOverlapScratch[i];
      if (col == null || col == playerCol) continue;
      var colTransform = col.transform;
      if (colTransform == null) continue;

      // Never ignore this vehicle's own deck/piece colliders
      if (colTransform.IsChildOf(transform)) continue;
      if (_piecesController != null && colTransform.IsChildOf(_piecesController.transform)) continue;

      // Never ignore characters
      if (col.GetComponentInParent<Character>() != null) continue;

      _activeOverlapScratch.Add(col);
      if (!_ignoredObstacleColliders.Contains(col))
      {
        Physics.IgnoreCollision(playerCol, col, true);
        _ignoredObstacleColliders.Add(col);
      }
    }

    // Re-enable collisions for obstacles we have already passed
    for (var i = _ignoredObstacleColliders.Count - 1; i >= 0; i--)
    {
      var col = _ignoredObstacleColliders[i];
      if (col == null)
      {
        _ignoredObstacleColliders.RemoveAt(i);
        continue;
      }

      if (!_activeOverlapScratch.Contains(col))
      {
        Physics.IgnoreCollision(playerCol, col, false);
        _ignoredObstacleColliders.RemoveAt(i);
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private void RestoreIgnoredPlayerCollisions()
  {
    if (_ignoredObstacleColliders.Count == 0)
    {
      _ignoredPlayerCollider = null;
      return;
    }

    if (_ignoredPlayerCollider != null)
    {
      for (var i = 0; i < _ignoredObstacleColliders.Count; i++)
      {
        var col = _ignoredObstacleColliders[i];
        if (col != null)
        {
          Physics.IgnoreCollision(_ignoredPlayerCollider, col, false);
        }
      }
    }

    _ignoredObstacleColliders.Clear();
    _ignoredPlayerCollider = null;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private static bool TrySampleLiveTerrainHeight(Vector3 worldPos, out float groundY)
  {
    if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(worldPos, out groundY))
    {
      return true;
    }
    if (Heightmap.GetHeight(worldPos, out groundY))
    {
      return true;
    }
    groundY = float.NaN;
    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private static int GetObstacleLayerMask()
  {
    if (_obstacleLayerMask == -1)
    {
      var mask = LayerMask.GetMask("Default", "Default_small", "piece", "static_solid", "terrain");
      _obstacleLayerMask = mask != 0 ? mask : ~0;
    }
    return _obstacleLayerMask;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private void ApplyDamageColliderState(bool disableDamageColliders)
  {
    var shouldBeActive = !disableDamageColliders;

    // Disable ImpactEffect components (added by VehicleMovementController.SetupImpactEffect)
    // so Rail Platforms never deal collision/impact damage to station supports or nearby pieces.
    var impactEffects = GetComponentsInChildren<ImpactEffect>(true);
    for (var i = 0; i < impactEffects.Length; i++)
    {
      var impact = impactEffects[i];
      if (impact != null && impact.enabled != shouldBeActive)
      {
        impact.enabled = shouldBeActive;
      }
    }

    if (_movementController == null)
    {
      _movementController = GetComponent<VehicleMovementController>();
    }
    if (_movementController == null) return;

    var damageColliders = _movementController.DamageColliders;
    if (damageColliders != null && damageColliders.gameObject.activeSelf != shouldBeActive)
    {
      damageColliders.gameObject.SetActive(shouldBeActive);
    }

    var ram = _movementController.vehicleRam;
    if (ram != null)
    {
      if (ram.enabled != shouldBeActive)
      {
        ram.enabled = shouldBeActive;
      }
      if (ram.gameObject != gameObject && ram.gameObject.activeSelf != shouldBeActive)
      {
        ram.gameObject.SetActive(shouldBeActive);
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNetView/Rigidbody/Physics integration adapter; movement, ETA snap, and passenger carry logic are covered by RailCarMovementDriverCore tests.")]
  private void SyncSettingsToZdoIfOwned(RailCarState car)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    if (_nview == null || !_nview.IsValid() || !_nview.IsOwner()) return;

    var changed = float.IsNaN(_lastSavedHeightOffset) ||
                  Mathf.Abs(_lastSavedHeightOffset - car.HeightOffset) > 0.001f ||
                  float.IsNaN(_lastSavedStationDockOffset.x) ||
                  (_lastSavedStationDockOffset - car.StationDockOffset).sqrMagnitude > 0.0001f ||
                  _lastSavedUseMinHeight != car.UseMinHeight ||
                  float.IsNaN(_lastSavedMinHeight) ||
                  Mathf.Abs(_lastSavedMinHeight - car.MinHeight) > 0.001f ||
                  _lastSavedDisableDamageColliders != car.DisableDamageColliders ||
                  float.IsNaN(_lastSavedYawSmoothing) ||
                  Mathf.Abs(_lastSavedYawSmoothing - car.YawSmoothingSeconds) > 0.001f ||
                  _lastSavedAlignMode != (int)car.VerticalAlignMode;

    if (!changed) return;

    var zdo = _nview.GetZDO();
    if (zdo == null) return;

    zdo.Set(RailZdoVars.RailHeightOffset, car.HeightOffset);
    zdo.Set(RailZdoVars.RailCarDockOffset, car.StationDockOffset);
    zdo.Set(RailZdoVars.RailUseMinHeight, car.UseMinHeight);
    zdo.Set(RailZdoVars.RailMinHeight, car.MinHeight);
    zdo.Set(RailZdoVars.RailDisableDamageColliders, car.DisableDamageColliders);
    zdo.Set(RailZdoVars.RailYawSmoothing, car.YawSmoothingSeconds);
    zdo.Set(RailZdoVars.RailAlignMode, (int)car.VerticalAlignMode);
    _lastSavedYawSmoothing = car.YawSmoothingSeconds;
    _lastSavedAlignMode = (int)car.VerticalAlignMode;

    _lastSavedHeightOffset = car.HeightOffset;
    _lastSavedStationDockOffset = car.StationDockOffset;
    _lastSavedUseMinHeight = car.UseMinHeight;
    _lastSavedMinHeight = car.MinHeight;
    _lastSavedDisableDamageColliders = car.DisableDamageColliders;
  }
}
