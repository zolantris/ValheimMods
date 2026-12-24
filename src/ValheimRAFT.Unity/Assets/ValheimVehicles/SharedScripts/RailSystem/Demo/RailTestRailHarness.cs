using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem.Demo
{
  /// <summary>
  /// Standalone Unity harness for the shared rail graph, simulation core, schedule,
  /// and movement pose core. It does not require Valheim ZDO/runtime services.
  /// </summary>
  [DefaultExecutionOrder(-100)]
  public class RailTestRailHarness : MonoBehaviour
  {
    [SerializeField] private float PylonClearanceHeight;
    [SerializeField] private List<RailTestObstacleAvoidanceMarker> AvoidanceMarkers = new();

    [Serializable]
    public class StationSetup
    {
      public string Id;
      public string Name;
    }

    public List<StationSetup> Stations = new();
    public float DwellSeconds = 2f;
    public float RailSpeed = 12f;
    public bool RequireEitr = true;
    [Range(4f, 120f)] public float PylonDistance = 22f;
    public int MinPylonTowersPerLine = 1;
    public Vector3 VehicleDockOffset = new Vector3(0f, 2f, -3f);
    public Vector3 VehicleSize { get; private set; } = new Vector3(4f, 2f, 8f);

    public RailTestPowerHarness? PowerHarness;
    public Transform? RailVehicleRoot;

    public RailNetworkSimulationCore Simulation { get; } = new();

    private readonly RailCarMovementDriverCore _movement = new();
    private readonly List<Transform> _stationAnchors = new();
    private readonly List<RailScheduleStop> _scheduleStops = new();
    private readonly RaycastHit[] _terrainHits = new RaycastHit[32];
    private long _ticks;
    private bool _initialized;

    public void Initialize(
      IReadOnlyList<Transform> stationAnchors,
      Transform? railVehicleRoot,
      RailTestPowerHarness powerHarness,
      IReadOnlyList<string>? stationNames)
    {
      if (_initialized) return;

      _stationAnchors.Clear();
      for (var i = 0; i < stationAnchors.Count; i++)
      {
        if (stationAnchors[i] != null) _stationAnchors.Add(stationAnchors[i]);
      }

      RailVehicleRoot = railVehicleRoot;
      PowerHarness = powerHarness;
      if (_stationAnchors.Count < 2) return;

      Stations.Clear();
      _scheduleStops.Clear();
      Simulation.Graph.MinPylonTowersPerLine = MinPylonTowersPerLine;
      Simulation.Graph.MaxPoleSpacing = Mathf.Max(4f, PylonDistance);
      if (RailVehicleRoot != null)
      {
        var colliders = RailVehicleRoot.GetComponentsInChildren<Collider>();
        var bounds = new Bounds(RailVehicleRoot.position, Vector3.zero);
        for (var c = 0; c < colliders.Length; c++)
        {
          if (colliders[c] != null && !colliders[c].isTrigger) bounds.Encapsulate(colliders[c].bounds);
        }
        if (bounds.size.sqrMagnitude > 0.0001f) VehicleSize = bounds.size;
      }

      for (var i = 0; i < _stationAnchors.Count; i++)
      {
        var id = $"scene_station_{i}";
        var name = stationNames != null && i < stationNames.Count && !string.IsNullOrWhiteSpace(stationNames[i])
          ? stationNames[i]
          : $"Station {i + 1}";
        var stationComponent = _stationAnchors[i].GetComponent<RailTestStationComponent>();
        if (stationComponent == null)
        {
          stationComponent = _stationAnchors[i].gameObject.AddComponent<RailTestStationComponent>();
        }

        stationComponent.StationId = id;
        stationComponent.StationName = name;
        stationComponent.PowerNetworkId = "scene_power";
        Stations.Add(new StationSetup { Id = id, Name = name });
        var stationPosition = _stationAnchors[i].position;
        Simulation.Graph.AddOrUpdateStation(
          new VehicleStationData(
            id,
            name,
            stationPosition,
            0f,
            stationComponent.PowerNetworkId,
            "default",
            VehicleDockOffset),
          out _);

        _scheduleStops.Add(new RailScheduleStop
        {
          StationId = id,
          MinDwellSeconds = DwellSeconds,
          MaxDwellSeconds = DwellSeconds * 2f,
          RequireLogisticsIdle = false
        });
      }

      for (var i = 0; i < _stationAnchors.Count - 1; i++)
      {
        if (!Simulation.Graph.TryGetStation(Stations[i].Id, out var stationA) || stationA == null ||
            !Simulation.Graph.TryGetStation(Stations[i + 1].Id, out var stationB) || stationB == null)
        {
          continue;
        }

        var poles = RailSplineEvaluator.GenerateAutoPylonTowers(
          stationA.GetDockWorldPosition(),
          stationB.GetDockWorldPosition(),
          Simulation.Graph.MinPylonTowersPerLine,
          Simulation.Graph.MaxPoleSpacing,
          (x, z) => ResolveTerrainPosition(new Vector3(x, 0f, z)).y,
          float.NaN);

        Simulation.Graph.AddOrUpdateLine(
          $"scene_line_{i}",
          Stations[i].Id,
          Stations[i + 1].Id,
          poles,
          out _,
          out _,
          directionMode: RailLineDirectionMode.BiDirectional);
      }

      var car = new RailCarState
      {
        CarId = "scene_railcar",
        Name = "Test Rail Vehicle",
        CurrentStationId = Stations[0].Id,
        Status = RailCarStatus.Docked,
        Speed = RailSpeed,
        OnboardEitr = RequireEitr ? 500f : 0f,
        OnboardEitrCapacity = 500f,
        StationDockOffset = Vector3.zero,
        CarBoundsHeight = VehicleSize.y,
        CarBoundsWidth = VehicleSize.x,
        CarBoundsLength = VehicleSize.z,
        CarBoundsMinY = -VehicleSize.y * 0.5f,
        VerticalAlignMode = RailVerticalAlignMode.Center,
        HullLocalReferenceOffset = Vector3.zero,
        HullLocalFrontPoint = Vector3.zero,
        HullLocalRearPoint = Vector3.zero,
        IsAutoDispatch = true,
        Schedule = new RailPlatformSchedule
        {
          Enabled = true,
          Mode = RailScheduleMode.TimetableLoop,
          ChannelId = "default",
          Stops = new List<RailScheduleStop>(_scheduleStops),
          DockedSinceTicks = 1
        }
      };

      if (RailVehicleRoot != null)
      {
        var vehicleComponent = RailVehicleRoot.GetComponent<RailTestVehicleComponent>();
        if (vehicleComponent == null)
        {
          vehicleComponent = RailVehicleRoot.gameObject.AddComponent<RailTestVehicleComponent>();
        }

        vehicleComponent.VehicleId = car.CarId;
        vehicleComponent.VehicleName = car.Name;
        vehicleComponent.ScheduleEnabled = car.Schedule.Enabled;
      }

      Simulation.RegisterOrUpdateCar(car);
      if (RailVehicleRoot != null && _movement.TryStep(
            car, Simulation.Graph, 0L, 0f, null, 40f, 6f, 0f, out var initialPose,
            alignMode: car.VerticalAlignMode))
      {
        RailVehicleRoot.SetPositionAndRotation(initialPose.Position, initialPose.Rotation);
      }
      _initialized = true;
    }

    public bool SetRoutePylonTowers(int segmentIndex, IReadOnlyList<Vector3> pylonTowers)
    {
      if (segmentIndex < 0 || segmentIndex >= Stations.Count - 1 ||
          pylonTowers == null || pylonTowers.Count == 0)
      {
        RailTestDiagnostics.Write(
          $"ROUTE segment={segmentIndex} rejected count={(pylonTowers != null ? pylonTowers.Count : 0)}");
        return false;
      }

      var lineId = $"scene_line_{segmentIndex}";
      Simulation.Graph.MinPylonTowersPerLine = MinPylonTowersPerLine;
      Simulation.Graph.MaxPoleSpacing = Mathf.Max(4f, PylonDistance);
      if (!Simulation.Graph.TryGetStation(Stations[segmentIndex].Id, out var stationA) ||
          stationA == null ||
          !Simulation.Graph.TryGetStation(Stations[segmentIndex + 1].Id, out var stationB) ||
          stationB == null)
      {
        RailTestDiagnostics.Write($"ROUTE segment={segmentIndex} missing station");
        return false;
      }

      var updated = Simulation.Graph.AddOrUpdateLine(
        lineId,
        stationA.StationId,
        stationB.StationId,
        pylonTowers,
        out _,
        out var routeError,
        directionMode: RailLineDirectionMode.BiDirectional);
      if (updated) _movement.ResetCache();
      RailTestDiagnostics.Write(
        $"ROUTE segment={segmentIndex} updated={updated} count={pylonTowers.Count} error={routeError}");
      if (!updated) Debug.LogError($"[RailTestScene] Could not update route {lineId}: {routeError}", this);
      for (var i = 0; i < pylonTowers.Count; i++)
      {
        RailTestDiagnostics.Write(
          $"ROUTE segment={segmentIndex} tower={i} pos={pylonTowers[i]}");
      }

      return updated;
    }

    public bool UpdateVehicleBounds(Bounds localBounds)
    {
      if (localBounds.size.sqrMagnitude <= 0.0001f) return false;
      VehicleSize = localBounds.size;

      if (!Simulation.TryGetCar("scene_railcar", out var car) || car == null) return false;
      car.CarBoundsWidth = Mathf.Max(0.5f, localBounds.size.x);
      car.CarBoundsHeight = Mathf.Max(0.5f, localBounds.size.y);
      car.CarBoundsLength = Mathf.Max(0.5f, localBounds.size.z);
      car.CarBoundsMinY = localBounds.min.y;
      car.HullLocalReferenceOffset = localBounds.center;
      car.HullLocalFrontPoint = localBounds.center + Vector3.forward * (localBounds.extents.z);
      car.HullLocalRearPoint = localBounds.center - Vector3.forward * (localBounds.extents.z);
      return true;
    }

    private void Update()
    {
      if (!_initialized || RailVehicleRoot == null || PowerHarness == null) return;

      _ticks += (long)(Time.deltaTime * TimeSpan.TicksPerSecond);
      var fuelConfig = RailFuelConfig.Default;
      fuelConfig.RequireEitrForAutoTravel = RequireEitr;
      fuelConfig.RequireFuel = !RequireEitr;
      var scheduleConfig = RailScheduleConfig.Default;

      Simulation.ServerStep(
        _ticks,
        Time.deltaTime,
        RailSpeed,
        DwellSeconds,
        in fuelConfig,
        PowerHarness.GetAvailable,
        (networkId, amount) => PowerHarness.Consume(networkId, amount),
        scheduleConfig);

      if (!Simulation.TryGetCar("scene_railcar", out var car) || car == null) return;
      if (_movement.TryStep(
        car,
        Simulation.Graph,
        _ticks,
        Time.deltaTime,
        null,
        40f,
        6f,
        90f,
        out var pose,
        car.YawSmoothingSeconds,
        car.VerticalAlignMode,
        PylonClearanceHeight) && pose.HasValidPose)
      {
        RailVehicleRoot.position = pose.Position;
        RailVehicleRoot.rotation = pose.Rotation;
      }
    }

    private Vector3 ResolveTerrainPosition(Vector3 worldPosition)
    {
      var origin = new Vector3(worldPosition.x, 500f, worldPosition.z);
      var waterEnvironment = FindObjectOfType<RailTestWaterEnvironment>();
      var terrainMask = waterEnvironment != null
        ? waterEnvironment.TerrainRaycastMask.value
        : 1 << 11;
      var count = Physics.RaycastNonAlloc(
        origin,
        Vector3.down,
        _terrainHits,
        1000f,
        terrainMask,
        QueryTriggerInteraction.Ignore);

      var highestY = float.NegativeInfinity;
      var found = false;
      for (var i = 0; i < count; i++)
      {
        var hit = _terrainHits[i];
        if (hit.collider == null) continue;
        if (hit.collider.GetComponentInParent<RailTestObstacleAvoidanceMarker>() != null) continue;
        if (!found || hit.point.y > highestY)
        {
          highestY = hit.point.y;
          found = true;
        }
      }

      return found
        ? new Vector3(worldPosition.x, highestY, worldPosition.z)
        : worldPosition;
    }
  }
}
