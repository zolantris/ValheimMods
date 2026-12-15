using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.RPC;
using ValheimVehicles.Serialization;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Kinematic rail movement driver attached to a Rail Platform (VehicleVariant.Rail).
/// Evaluates deterministic time-based spline position & oncoming vertical clearance
/// on all clients with zero vehicle physics simulation.
/// </summary>
[ExcludeFromCodeCoverage]
public class RailCarMovementDriver : MonoBehaviour
{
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

  public string CarId => _carId;
  public ZDOID ZdoId => _zdoId;

  private void Awake()
  {
    _body = GetComponent<Rigidbody>();
    _nview = GetComponent<ZNetView>();
    _movementController = GetComponent<VehicleMovementController>();
  }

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

    // If built directly with the Vehicle Hammer, register and auto-dock to the nearest Rail Station within 40m.
    if (!controller.Simulation.TryGetCar(_carId, out var existingCar) || existingCar == null)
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

      var nearestStationId = FindNearestStationId(controller, transform.position, 40f);
      var carState = new RailCarState
      {
        CarId = _carId,
        Name = resolvedCarName,
        CurrentStationId = nearestStationId,
        Status = RailCarStatus.Docked,
        Speed = RailConfig.DefaultRailSpeed?.Value ?? 12f,
        LocalWoodCapacity = RailConfig.LocalWoodCapacity?.Value ?? 200f,
        OnboardEitrCapacity = RailConfig.OnboardEitrCapacity?.Value ?? 500f,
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

      if (ZNet.instance != null && ZNet.instance.IsServer())
      {
        controller.Server_RegisterCar(carState);
      }
      else
      {
        RailSystemRPC.RequestRegisterCar(carState);
      }
    }
    else
    {
      existingCar.ZdoUserId = zdo.m_uid.UserID;
      existingCar.ZdoId = zdo.m_uid.ID;
      // Keep RailCarState.Name synchronized with the vehicle's canonical VehicleName ZDO key.
      if (!string.IsNullOrWhiteSpace(zdoVehicleName) && !string.Equals(existingCar.Name, resolvedCarName, StringComparison.Ordinal))
      {
        SyncVehicleNameToRailNetwork(resolvedCarName);
      }
      // Ensure ZDO reflects authoritative car settings (or restore from ZDO if server state had defaults).
      SyncSettingsToZdoIfOwned(existingCar);
    }
  }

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

  private void HandleVehicleConfigLoaded()
  {
    if (_vehicleConfigSync == null) return;
    var vehicleName = _vehicleConfigSync.Config.VehicleName;
    if (!string.IsNullOrWhiteSpace(vehicleName))
    {
      SyncVehicleNameToRailNetwork(vehicleName);
    }
  }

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

  private static string FindNearestStationId(RailNetworkController controller, Vector3 position, float maxDistance)
  {
    var maxDistSq = maxDistance * maxDistance;
    var bestDistSq = maxDistSq;
    var bestStationId = string.Empty;

    foreach (var station in controller.Simulation.Graph.Stations.Values)
    {
      var dSq = (station.Position - position).sqrMagnitude;
      if (dSq < bestDistSq)
      {
        bestDistSq = dSq;
        bestStationId = station.StationId;
      }
    }

    return bestStationId;
  }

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
  private VehiclePiecesController? _piecesController;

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

  private void OnEnable()
  {
    if (!ActiveDrivers.Contains(this))
    {
      ActiveDrivers.Add(this);
    }
    ResolvePiecesController();
  }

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

    if (Mathf.Abs(car.CarBoundsWidth - w) > 0.05f ||
        Mathf.Abs(car.CarBoundsHeight - h) > 0.05f ||
        Mathf.Abs(car.CarBoundsLength - l) > 0.05f ||
        Mathf.Abs(car.CarBoundsMinY - minY) > 0.05f)
    {
      car.CarBoundsWidth = w;
      car.CarBoundsHeight = h;
      car.CarBoundsLength = l;
      car.CarBoundsMinY = minY;
      if (ZNet.instance != null && ZNet.instance.IsServer())
      {
        controller.Simulation.IsDirty = true;
      }
    }
  }

  private void OnDisable()
  {
    ActiveDrivers.Remove(this);
  }

  private void FixedUpdate()
  {
    if (ZNet.instance == null || string.IsNullOrEmpty(_carId)) return;

    var controller = RailNetworkController.Instance;
    if (controller == null) return;
    if (!controller.Simulation.TryGetCar(_carId, out var car) || car == null) return;

    if (_body != null && !_body.isKinematic)
    {
      _body.isKinematic = true;
    }

    ApplyDamageColliderState(car.DisableDamageColliders);
    SyncConvexHullBoundsToCar(car, controller);
    SyncSettingsToZdoIfOwned(car);

    var currentTicks = ZNet.instance.GetTime().Ticks;
    var passingSnapshots = controller.Simulation.BuildActivePassingSnapshots(currentTicks);
    var encounterDist = RailConfig.PassingEncounterDistance?.Value ?? 40f;
    var clearance = RailConfig.PassingVerticalClearance?.Value ?? 6f;
    var yawSpeed = RailConfig.YawTurnSpeed?.Value ?? 90f;

    const float DefaultPylonClearanceHeight = 7.5f;
    if (!_core.TryStep(car, controller.Simulation.Graph, currentTicks, Time.fixedDeltaTime, passingSnapshots, encounterDist, clearance, yawSpeed, out var output, car.YawSmoothingSeconds, car.VerticalAlignMode, DefaultPylonClearanceHeight) || !output.HasValidPose)
    {
      return;
    }

    // Apply upward-only dock stacking & world-space proximity avoidance so vehicles never overlap
    // each other or clip downward into docks, terrain, or water.
    var targetPos = output.Position;
    var dockStackPadding = RailPassingResolver.DefaultDockStackPadding;
    var extraVerticalOffset = 0f;
    if (car.Status == RailCarStatus.Docked && !string.IsNullOrEmpty(car.CurrentStationId))
    {
      extraVerticalOffset = RailPassingResolver.ComputeDockStackVerticalOffset(
        car.CarId,
        car.CarBoundsHeight,
        car.CurrentStationId,
        controller.Simulation.Cars.Values,
        dockStackPadding);
    }

    ProximityScratch.Clear();
    for (var i = 0; i < ActiveDrivers.Count; i++)
    {
      var otherDriver = ActiveDrivers[i];
      if (otherDriver == null || otherDriver == this || string.IsNullOrEmpty(otherDriver._carId)) continue;
      if (!controller.Simulation.TryGetCar(otherDriver._carId, out var otherCar) || otherCar == null) continue;
      var otherPos = otherDriver._body != null ? otherDriver._body.position : otherDriver.transform.position;
      ProximityScratch.Add(new RailCarProximitySnapshot
      {
        CarId = otherCar.CarId,
        Position = otherPos,
        CarBoundsHeight = otherCar.CarBoundsHeight,
        IsMoving = otherCar.Status == RailCarStatus.Moving
      });
    }

    var proximityClearance = car.Status == RailCarStatus.Docked ? dockStackPadding : clearance;
    var proximityOffset = RailPassingResolver.ComputeWorldProximityVerticalOffset(
      car.CarId,
      targetPos,
      car.CarBoundsHeight,
      car.Status == RailCarStatus.Moving,
      ProximityScratch,
      encounterDist,
      proximityClearance);
    extraVerticalOffset = Mathf.Max(extraVerticalOffset, proximityOffset);
    if (extraVerticalOffset > 0f)
    {
      targetPos.y += extraVerticalOffset;
    }

    var approachSpeed = RailConfig.DockingApproachSpeed?.Value ?? 6f;
    var maxKinematicSpeed = car.Status == RailCarStatus.Docked
      ? approachSpeed
      : Mathf.Max(car.Speed * 1.5f, approachSpeed);

    if (_body != null)
    {
      RailCarMovementDriverCore.ComputeSafeKinematicStep(
        _body.position,
        _body.rotation,
        targetPos,
        output.Rotation,
        maxKinematicSpeed,
        yawSpeed,
        Time.fixedDeltaTime,
        out var safePos,
        out var safeRot);

      _body.MovePosition(safePos);
      _body.MoveRotation(safeRot);
    }
    else
    {
      RailCarMovementDriverCore.ComputeSafeKinematicStep(
        transform.position,
        transform.rotation,
        targetPos,
        output.Rotation,
        maxKinematicSpeed,
        yawSpeed,
        Time.fixedDeltaTime,
        out var safePos,
        out var safeRot);

      transform.SetPositionAndRotation(safePos, safeRot);
    }
  }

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

  private void SyncSettingsToZdoIfOwned(RailCarState car)
  {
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
