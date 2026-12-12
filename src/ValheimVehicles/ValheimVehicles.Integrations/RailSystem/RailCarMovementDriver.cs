using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Kinematic rail movement driver attached to a Rail Platform (VehicleVariant.Rail).
/// Evaluates deterministic time-based spline position & oncoming vertical clearance
/// on all clients with zero vehicle physics simulation.
/// </summary>
public class RailCarMovementDriver : MonoBehaviour
{
  public const string ZdoKeyCarId = "VV_RailCarId";

  private readonly RailCarMovementDriverCore _core = new();
  private Rigidbody? _body;
  private ZNetView? _nview;
  private VehicleMovementController? _movementController;
  private string _carId = string.Empty;
  private bool? _lastAppliedDisableDamageColliders;

  public string CarId => _carId;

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

    _carId = zdo.GetString(ZdoKeyCarId, string.Empty);
    if (string.IsNullOrEmpty(_carId))
    {
      _carId = $"railcar_{zdo.m_uid.UserID}_{zdo.m_uid.ID}";
      if (_nview.IsOwner())
      {
        zdo.Set(ZdoKeyCarId, _carId);
      }
    }

    var controller = RailNetworkController.EnsureInstance();
    if (controller == null) return;

    controller.RegisterCarZdo(_carId, zdo.m_uid);

    // If built directly with the Vehicle Hammer, register and auto-dock to the nearest Rail Station within 40m.
    if (!controller.Simulation.TryGetCar(_carId, out _))
    {
      var nearestStationId = FindNearestStationId(controller, transform.position, 40f);
      var carState = new RailCarState
      {
        CarId = _carId,
        Name = $"Rail Car {_carId.Substring(Mathf.Max(0, _carId.Length - 4))}",
        CurrentStationId = nearestStationId,
        Status = RailCarStatus.Docked,
        Speed = RailConfig.DefaultRailSpeed?.Value ?? 12f,
        LocalWoodCapacity = RailConfig.LocalWoodCapacity?.Value ?? 200f,
        OnboardEitrCapacity = RailConfig.OnboardEitrCapacity?.Value ?? 500f,
        HeightOffset = RailConfig.DefaultHeightOffset?.Value ?? 0f,
        DisableDamageColliders = RailConfig.DisableDamageCollidersByDefault?.Value ?? true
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
        zdo.Set(ZdoKeyCarId, _carId);
        RailNetworkController.EnsureInstance()?.RegisterCarZdo(_carId, zdo.m_uid);
      }
    }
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

    var currentTicks = ZNet.instance.GetTime().Ticks;
    var passingSnapshots = controller.Simulation.BuildActivePassingSnapshots(currentTicks);
    var encounterDist = RailConfig.PassingEncounterDistance?.Value ?? 40f;
    var clearance = RailConfig.PassingVerticalClearance?.Value ?? 6f;
    var yawSpeed = RailConfig.YawTurnSpeed?.Value ?? 90f;

    if (!_core.TryStep(car, controller.Simulation.Graph, currentTicks, Time.fixedDeltaTime, passingSnapshots, encounterDist, clearance, yawSpeed, out var output) || !output.HasValidPose)
    {
      return;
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
        output.Position,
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
        output.Position,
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
    if (_movementController == null)
    {
      _movementController = GetComponent<VehicleMovementController>();
    }
    if (_movementController == null) return;

    var shouldBeActive = !disableDamageColliders;
    var damageColliders = _movementController.DamageColliders;
    if (damageColliders != null && damageColliders.gameObject.activeSelf != shouldBeActive)
    {
      damageColliders.gameObject.SetActive(shouldBeActive);
    }

    var ram = _movementController.vehicleRam;
    if (ram != null && ram.enabled != shouldBeActive)
    {
      ram.enabled = shouldBeActive;
    }

    _lastAppliedDisableDamageColliders = disableDamageColliders;
  }
}
