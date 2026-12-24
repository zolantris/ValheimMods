using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.SharedScripts.RailSystem.Demo
{
  public enum RailTestControlMode
  {
    Automatic = 0,
    Manual = 1
  }

  public enum RailTestRouteMode
  {
    AutomaticSpline = 0,
    ManualPylons = 1,
    Both = 2
  }

  /// <summary>
  /// Pre-start (Inspector) and runtime (OnValidate + HUD) configurator and test harness for
  /// RailNetworkTesting.unity: tests Vehicle Stations, Rail Vehicles, Manual &amp; Automatic
  /// Pylon Towers, Mountains/Obstacles, Water/Seabed pillar checks, Power Objects, and
  /// live EitrTransferBeam tuning.
  /// </summary>
  public class RailTestSceneConfigurator : MonoBehaviour
  {
    [Header("Prefabs & Materials")]
    public Material? EitrBeamMaterial;
    public GameObject? PylonTowerPrefab;
    public GameObject? VehicleStationPrefab;
    public GameObject? RailVehiclePrefab;
    public GameObject? PowerSourcePrefab;
    public GameObject? PowerStoragePrefab;
    public GameObject? PowerPylonPrefab;

    [Header("Scene References (Optional — Auto-Discovered If Unset)")]
    public RailTestWaterEnvironment? WaterEnvironment;
    public List<Transform> StationAnchors = new();
    public List<string> StationNames = new() { "Plains Depot", "Mountain Ridge", "Island Terminal" };
    public List<RailTestPylonDriver> ManualPylons = new();
    public Transform? RailVehicleRoot;
    public List<Transform> PowerObjectAnchors = new();

    [Header("EitrTransferBeam Configuration (Pre-Start & Live)")]
    public EitrTransferBeamConfig BeamConfig = EitrTransferBeamConfig.CreateRailPylonPreset();
    public Color PrimaryBeamColor = RailPylonBeamMath.DefaultPrimaryBeamColor;
    public Color SecondaryBeamColor = RailPylonBeamMath.DefaultSecondaryBeamColor;
    [Range(0, 2)] public int BeamEffectCount = 2;
    public bool AlwaysShowBeams = true;
    public bool UseRouteColors;

    [Header("Rail & Pylon Configuration (HUD / Runtime)")]
    public RailTestControlMode ControlMode = RailTestControlMode.Automatic;
    public RailTestRouteMode RouteMode = RailTestRouteMode.Both;
    public bool EnableGuideBeams = true;
    [Range(8f, 120f)] public float MaxPoleSpacing = 22f;
    [Range(1, 12)] public int MinPylonTowersPerLine = 1;
    [Range(1f, 15f)] public float MaxRoutePitchDegrees = 15f;
    [Range(0f, 12f)] public float DefaultHeightOffset = 3.8f;
    public RailVerticalAlignMode VerticalAlignMode = RailVerticalAlignMode.Center;
    [Range(1f, 35f)] public float DefaultRailSpeed = 12f;
    [Range(0f, 10f)] public float StationDwellSeconds = 2f;
    [Range(-1f, 1f)] public float ManualThrottle;

    [Header("Water & Pillar Checks")]
    public bool EnableWaterChecks = true;
    public float WaterLevel = RailTestWaterPlacementMath.DefaultWaterLevel;
    [Range(0f, 8f)] public float MinClearanceAboveWater = RailTestWaterPlacementMath.DefaultMinClearanceAboveWater;

    [Header("Power Network Simulation")]
    public bool PowerEnabled = true;
    public bool SimulatePowerOutage;
    public bool RequireEitrForAutoTravel = true;
    [Range(1f, 100f)] public float StationChargeRatePerSecond = 25f;
    public float VehicleEitrCapacity = 100f;
    public float VehicleEitrCharge = 80f;
    public bool ShowPowerTransferBeams = true;

    [Header("Real Piece & Live Convex Hull Testing")]
    public bool EnableRealPieceHullTesting = true;
    public GameObject? TestFloorPiecePrefab;
    public GameObject? TestWallPiecePrefab;
    public RailTestConvexHullPieceGenerator? ConvexHullPieceGenerator;

    [Header("HUD Overlay")]
    public bool ShowHudOverlay = true;

    private readonly List<RailTestPylonDriver> _autoPylons = new();
    private readonly List<EitrTransferBeamController> _powerBeams = new();
    private Transform? _autoPylonContainer;
    private Transform? _powerBeamContainer;

    private bool _configDirty = true;
    private bool _routeDirty = true;
    private Vector2 _hudScroll;
    private RailTestPowerHarness? _standalonePowerHarness;
    private RailTestRailHarness? _standaloneRailHarness;

    private bool HasActivePower => PowerEnabled && !SimulatePowerOutage;

    private void OnValidate()
    {
      _configDirty = true;
      _routeDirty = true;
      if (Application.isPlaying)
      {
        ApplyWaterSettings();
        PushBeamConfigToAllPylons();
      }
    }

    private void Start()
    {
      RailTestDiagnostics.BeginSession();
      RailTestDiagnostics.Write(
        $"START scene={gameObject.scene.name} stations={StationAnchors.Count} vehicle={(RailVehicleRoot != null ? RailVehicleRoot.name : "none")}");

      if (BeamConfig == null || BeamConfig.StartWidth <= 0.01f)
      {
        BeamConfig = EitrTransferBeamConfig.CreateRailPylonPreset();
      }

      EnsureWaterEnvironment();
      EnsureObstacleMarkers();
      DiscoverSceneReferences();
      EnsureRailVehicle();
      EnsureStandaloneHarnesses();
      EnsureConvexHullPieceGenerator();
      Debug.Log(
        $"[RailTestScene] Started: stations={StationAnchors.Count}, vehicle={(RailVehicleRoot != null ? RailVehicleRoot.name : "none")}, " +
        $"power={(_standalonePowerHarness != null)}, rail={(_standaloneRailHarness != null)}",
        this);
      ApplyWaterSettings();
      InitializeManualPylons();
      RebuildAutomaticPylons();
      RebuildPowerTransferBeams();
      PushBeamConfigToAllPylons();
      _configDirty = false;
      _routeDirty = false;
    }

    private void EnsureObstacleMarkers()
    {
      var roots = FindObjectsOfType<Transform>(true);
      for (var i = 0; i < roots.Length; i++)
      {
        var root = roots[i];
        if (root == null) continue;
        if (root.name.IndexOf("Obstacle", System.StringComparison.OrdinalIgnoreCase) < 0 &&
            root.name.IndexOf("Tree", System.StringComparison.OrdinalIgnoreCase) < 0 &&
            root.name.IndexOf("Rock", System.StringComparison.OrdinalIgnoreCase) < 0)
        {
          continue;
        }

        if (root.GetComponent<RailTestObstacleAvoidanceMarker>() == null)
        {
          root.gameObject.AddComponent<RailTestObstacleAvoidanceMarker>();
        }
      }
    }

    private void Update()
    {
      if (_configDirty)
      {
        ApplyWaterSettings();
        PushBeamConfigToAllPylons();
        _configDirty = false;
      }

      if (_routeDirty)
      {
        RebuildAutomaticPylons();
        _routeDirty = false;
      }

      if (_standalonePowerHarness != null)
      {
        _standalonePowerHarness.PowerEnabled = PowerEnabled;
        _standalonePowerHarness.SimulatePowerOutage = SimulatePowerOutage;
        _standalonePowerHarness.StorageCapacity = VehicleEitrCapacity;
        _standalonePowerHarness.SourceOutputPerSecond = StationChargeRatePerSecond;
        VehicleEitrCharge = _standalonePowerHarness.StorageEnergy;
      }

      if (_standaloneRailHarness != null)
      {
        _standaloneRailHarness.DwellSeconds = StationDwellSeconds;
        _standaloneRailHarness.RailSpeed = DefaultRailSpeed;
        _standaloneRailHarness.RequireEitr = RequireEitrForAutoTravel;
        _standaloneRailHarness.PylonDistance = Mathf.Max(4f, MaxPoleSpacing);
        _standaloneRailHarness.MinPylonTowersPerLine = MinPylonTowersPerLine;
      }

      UpdatePowerTransferBeams();
    }

    private void EnsureStandaloneHarnesses()
    {
      if (StationAnchors.Count < 2)
      {
        Debug.LogError(
          "[RailTestScene] Rail harness requires at least two station anchors. " +
          "Expected Station_Plains, Station_Mountain, and/or Station_Island.",
          this);
      }

      _standalonePowerHarness = GetComponent<RailTestPowerHarness>();
      if (_standalonePowerHarness == null)
      {
        _standalonePowerHarness = gameObject.AddComponent<RailTestPowerHarness>();
      }

      _standalonePowerHarness.PowerEnabled = PowerEnabled;
      _standalonePowerHarness.SimulatePowerOutage = SimulatePowerOutage;
      _standalonePowerHarness.StorageCapacity = VehicleEitrCapacity;
      _standalonePowerHarness.StorageEnergy = VehicleEitrCharge;
      _standalonePowerHarness.SourceOutputPerSecond = StationChargeRatePerSecond;

      _standaloneRailHarness = GetComponent<RailTestRailHarness>();
      if (_standaloneRailHarness == null)
      {
        _standaloneRailHarness = gameObject.AddComponent<RailTestRailHarness>();
      }

      _standaloneRailHarness.PowerHarness = _standalonePowerHarness;
      _standaloneRailHarness.RailVehicleRoot = RailVehicleRoot;
      _standaloneRailHarness.DwellSeconds = StationDwellSeconds;
      _standaloneRailHarness.RailSpeed = DefaultRailSpeed;
      _standaloneRailHarness.RequireEitr = RequireEitrForAutoTravel;
      _standaloneRailHarness.PylonDistance = Mathf.Max(4f, MaxPoleSpacing);
      _standaloneRailHarness.MinPylonTowersPerLine = MinPylonTowersPerLine;
      if (RailVehicleRoot == null)
      {
        Debug.LogError("[RailTestScene] Rail harness could not find or create a vehicle root.", this);
        return;
      }

      _standaloneRailHarness.Initialize(
        StationAnchors,
        RailVehicleRoot,
        _standalonePowerHarness,
        StationNames);
    }

    private void EnsureConvexHullPieceGenerator()
    {
      if (!EnableRealPieceHullTesting) return;

      if (ConvexHullPieceGenerator == null)
      {
        ConvexHullPieceGenerator = GetComponent<RailTestConvexHullPieceGenerator>();
      }

      if (ConvexHullPieceGenerator == null)
      {
        ConvexHullPieceGenerator = gameObject.AddComponent<RailTestConvexHullPieceGenerator>();
      }

      ConvexHullPieceGenerator.Initialize(
        RailVehicleRoot,
        _standaloneRailHarness,
        TestFloorPiecePrefab,
        TestWallPiecePrefab);
    }

    private void LateUpdate()
    {
      var showBeams = EnableGuideBeams && (AlwaysShowBeams || (HasActivePower && VehicleEitrCharge > 0.1f));
      var now = Time.time;

      if (RouteMode == RailTestRouteMode.AutomaticSpline || RouteMode == RailTestRouteMode.Both)
      {
        UpdatePylonChainBeams(_autoPylons, showBeams, now, 10f);
      }
      else
      {
        SetChainBeamsEnabled(_autoPylons, false);
      }

      if (RouteMode == RailTestRouteMode.ManualPylons || RouteMode == RailTestRouteMode.Both)
      {
        UpdatePylonChainBeams(ManualPylons, showBeams, now, 100f);
      }
      else
      {
        SetChainBeamsEnabled(ManualPylons, false);
      }
    }

    public void RebuildAutomaticPylons()
    {
      EnsureAutoPylonContainer();
      for (var i = 0; i < _autoPylons.Count; i++)
      {
        if (_autoPylons[i] != null)
        {
          Destroy(_autoPylons[i].gameObject);
        }
      }

      _autoPylons.Clear();
      if (StationAnchors.Count < 2) return;
      RailTestDiagnostics.Write(
        $"PYLONS rebuild stations={StationAnchors.Count} maxSpacing={MaxPoleSpacing}");

      for (var s = 0; s < StationAnchors.Count - 1; s++)
      {
        var a = StationAnchors[s];
        var b = StationAnchors[s + 1];
        if (a == null || b == null) continue;

        var dockOffset = _standaloneRailHarness != null ? _standaloneRailHarness.VehicleDockOffset : Vector3.zero;
        var startPos = a.position + dockOffset;
        var endPos = b.position + dockOffset;
        var vehicleSize = _standaloneRailHarness != null
          ? _standaloneRailHarness.VehicleSize
          : new Vector3(4f, 2f, 8f);
        var clearance = Mathf.Max(2f, vehicleSize.magnitude * 0.5f);
        var obstacleSnapshots = CollectObstacleSnapshots();
        var pylonTowers = RailSplineEvaluator.GenerateAutoPylonTowers(
          startPos,
          endPos,
          MinPylonTowersPerLine,
          Mathf.Max(4f, MaxPoleSpacing),
          (x, z) =>
          {
            var samplePos = new Vector3(x, 0f, z);
            return (WaterEnvironment != null ? WaterEnvironment.SampleGroundHeight(samplePos) : samplePos.y)
                   + DefaultHeightOffset;
          },
          EnableWaterChecks ? WaterLevel + DefaultHeightOffset : float.NaN,
          MinClearanceAboveWater,
          obstacleSnapshots,
          clearance,
          Mathf.Tan(MaxRoutePitchDegrees * Mathf.Deg2Rad));

        var routePylonTowers = new List<Vector3>(pylonTowers.Count);
        for (var p = 0; p < pylonTowers.Count; p++)
        {
          var routePoint = pylonTowers[p];
          var pylonPos = routePoint - Vector3.up * DefaultHeightOffset;
          var groundY = WaterEnvironment != null ? WaterEnvironment.SampleGroundHeight(routePoint) : pylonPos.y;
          routePylonTowers.Add(routePoint);

          var mount = RailPylonMountMath.Resolve(routePoint, Mathf.Max(0.01f, DefaultHeightOffset), SampleMountSurface);
          var pylonGo = SpawnPylonObject(
            $"AutoPylon_{s}_{p}", mount.Position, mount.Rotation, _autoPylonContainer!);
          RailTestDiagnostics.Write(
            $"PYLON segment={s} index={p} pos={pylonPos} ground={groundY}");
          var driver = pylonGo.GetComponent<RailTestPylonDriver>() ?? pylonGo.AddComponent<RailTestPylonDriver>();
          driver.EnsureInitialized(EitrBeamMaterial);
          driver.SetBeamConfig(BeamConfig);
          if (mount.IsWallMounted) driver.ClearOceanShaftExtensions();
          else driver.UpdateOceanShaftExtensions(groundY);
          _autoPylons.Add(driver);
        }

        if (_standaloneRailHarness != null)
        {
          _standaloneRailHarness.SetRoutePylonTowers(s, routePylonTowers);
        }
      }

      AimPylonChain(_autoPylons);
    }

    private RailPylonSurfaceHit? SampleMountSurface(Vector3 origin, Vector3 direction, float distance)
    {
      var mask = WaterEnvironment != null ? WaterEnvironment.TerrainRaycastMask.value : 1 << 11;
      return Physics.Raycast(origin, direction, out var hit, distance, mask, QueryTriggerInteraction.Ignore)
        ? new RailPylonSurfaceHit { Point = hit.point, Normal = hit.normal }
        : (RailPylonSurfaceHit?)null;
    }

    private static List<RailObstacleSnapshot> CollectObstacleSnapshots()
    {
      var result = new List<RailObstacleSnapshot>();
      var markers = FindObjectsOfType<RailTestObstacleAvoidanceMarker>(true);
      for (var i = 0; i < markers.Length; i++)
      {
        var marker = markers[i];
        if (marker == null) continue;
        var colliders = marker.GetComponentsInChildren<Collider>(true);
        for (var c = 0; c < colliders.Length; c++)
        {
          var collider = colliders[c];
          if (collider != null && !collider.isTrigger)
          {
            result.Add(new RailObstacleSnapshot { Bounds = collider.bounds });
          }
        }
      }

      return result;
    }

    public void PushBeamConfigToAllPylons()
    {
      for (var i = 0; i < _autoPylons.Count; i++)
      {
        if (_autoPylons[i] != null) _autoPylons[i].SetBeamConfig(BeamConfig);
      }

      for (var i = 0; i < ManualPylons.Count; i++)
      {
        if (ManualPylons[i] != null) ManualPylons[i].SetBeamConfig(BeamConfig);
      }
    }

    private void InitializeManualPylons()
    {
      for (var i = 0; i < ManualPylons.Count; i++)
      {
        var pylon = ManualPylons[i];
        if (pylon == null) continue;
        pylon.EnsureInitialized(EitrBeamMaterial);
        pylon.SetBeamConfig(BeamConfig);
        if (WaterEnvironment != null)
        {
          var resolved = WaterEnvironment.ResolvePylonPosition(pylon.transform.position, out var groundY, out _);
          pylon.transform.position = resolved;
          pylon.UpdateOceanShaftExtensions(groundY);
        }
      }

      AimPylonChain(ManualPylons);
    }

    private void AimPylonChain(List<RailTestPylonDriver> chain)
    {
      for (var i = 0; i < chain.Count; i++)
      {
        var curr = chain[i];
        if (curr == null) continue;
        Vector3? prev = i > 0 && chain[i - 1] != null ? chain[i - 1].transform.position : null;
        Vector3? next = i + 1 < chain.Count && chain[i + 1] != null ? chain[i + 1].transform.position : null;
        curr.AimTurret(prev, next);
      }
    }

    private void UpdatePylonChainBeams(List<RailTestPylonDriver> chain, bool enabled, float time, float seedBase)
    {
      if (!enabled || chain.Count < 2)
      {
        SetChainBeamsEnabled(chain, false);
        return;
      }

      var primary = UseRouteColors ? new Color(0.18f, 0.92f, 0.52f, 0.85f) : PrimaryBeamColor;
      var secondary = SecondaryBeamColor;

      var vehicleSegmentIndex = -1;
      Vector3 vehicleSide0End0 = Vector3.zero;
      Vector3 vehicleSide0End1 = Vector3.zero;
      Vector3 vehicleSide1End0 = Vector3.zero;
      Vector3 vehicleSide1End1 = Vector3.zero;
      for (var i = 0; i < chain.Count - 1; i++)
      {
        if (chain[i] == null || chain[i + 1] == null) continue;
        if (IsVehicleBetween(
          chain[i].transform.position,
          chain[i + 1].transform.position,
          out vehicleSide0End0,
          out vehicleSide0End1,
          out vehicleSide1End0,
          out vehicleSide1End1))
        {
          vehicleSegmentIndex = i;
          break;
        }
      }

      if (vehicleSegmentIndex >= 0)
      {
        SetChainBeamsEnabled(chain, false);
        var curr = chain[vehicleSegmentIndex];
        var next = chain[vehicleSegmentIndex + 1];
        next.GetEntryAnchors(out var target0, out var target1);
        curr.UpdateVehicleExpandedBeams(
          vehicleSide0End0,
          vehicleSide0End1,
          vehicleSide1End0,
          vehicleSide1End1,
          target0,
          target1,
          primary,
          secondary,
          BeamEffectCount,
          time,
          seedBase + vehicleSegmentIndex * 7.1f);
        return;
      }

      for (var i = 0; i < chain.Count; i++)
      {
        var curr = chain[i];
        if (curr == null) continue;

        if (i + 1 >= chain.Count || chain[i + 1] == null)
        {
          curr.SetBeamsEnabled(false);
          continue;
        }

        var next = chain[i + 1];
        next.GetEntryAnchors(out var target0, out var target1);
        curr.UpdateStaticBeams(
          target0, target1,
          primary, secondary,
          BeamEffectCount,
          time,
          seedBase + i * 7.1f);
      }
    }

    private bool IsVehicleBetween(
      Vector3 a,
      Vector3 b,
      out Vector3 side0End0,
      out Vector3 side0End1,
      out Vector3 side1End0,
      out Vector3 side1End1)
    {
      side0End0 = side0End1 = side1End0 = side1End1 = Vector3.zero;
      if (RailVehicleRoot == null) return false;

      var vehPos = RailVehicleRoot.position;
      var ab = b - a;
      var lenSq = ab.sqrMagnitude;
      if (lenSq < 0.01f) return false;

      var t = Vector3.Dot(vehPos - a, ab) / lenSq;
      if (t < -0.1f || t > 1.1f) return false;

      var closest = a + ab * Mathf.Clamp01(t);
      if ((vehPos - closest).sqrMagnitude > 14f * 14f) return false;

      var right = RailVehicleRoot.right * 1.4f;
      var forward = RailVehicleRoot.forward * 2.2f;
      side0End0 = vehPos - right - forward;
      side0End1 = vehPos - right + forward;
      side1End0 = vehPos + right - forward;
      side1End1 = vehPos + right + forward;
      return true;
    }

    private static void SetChainBeamsEnabled(List<RailTestPylonDriver> chain, bool enabled)
    {
      for (var i = 0; i < chain.Count; i++)
      {
        if (chain[i] != null) chain[i].SetBeamsEnabled(enabled);
      }
    }

    private void RebuildPowerTransferBeams()
    {
      if (_powerBeamContainer == null)
      {
        var go = new GameObject("PowerTransferBeams");
        go.transform.SetParent(transform, false);
        _powerBeamContainer = go.transform;
      }

      for (var i = 0; i < _powerBeams.Count; i++)
      {
        if (_powerBeams[i] != null) Destroy(_powerBeams[i].gameObject);
      }

      _powerBeams.Clear();

      var chargePreset = EitrTransferBeamConfig.CreatePowerChargePreset();
      for (var i = 0; i < PowerObjectAnchors.Count && i < StationAnchors.Count; i++)
      {
        var powerObj = PowerObjectAnchors[i];
        var station = StationAnchors[i];
        if (powerObj == null || station == null) continue;

        var beamGo = new GameObject($"PowerBeam_{i}");
        beamGo.transform.SetParent(_powerBeamContainer, false);
        var ctrl = beamGo.AddComponent<EitrTransferBeamController>();
        ctrl.Config = chargePreset.Clone();
        ctrl.Initialize(EitrBeamMaterial, 2000 + i * 31);
        ctrl.SetPath(powerObj.position + Vector3.up * 2.2f, station.position + Vector3.up * 2.5f);
        _powerBeams.Add(ctrl);
      }
    }

    private void UpdatePowerTransferBeams()
    {
      var active = ShowPowerTransferBeams && HasActivePower;
      for (var i = 0; i < _powerBeams.Count; i++)
      {
        var ctrl = _powerBeams[i];
        if (ctrl == null) continue;
        ctrl.Line.enabled = active;
      }
    }

    private GameObject SpawnPylonObject(string name, Vector3 position, Quaternion rotation, Transform parent)
    {
      GameObject go;
      if (PylonTowerPrefab != null)
      {
        go = Instantiate(PylonTowerPrefab, position, rotation, parent);
        go.name = name;
      }
      else
      {
        go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = name;
        go.transform.SetParent(parent, false);
        // The primitive cylinder is centered on its transform. Place the bottom at
        // the resolved ground/base height rather than burying half the cylinder.
        go.transform.position = position + rotation * Vector3.up * 2f;
        go.transform.rotation = rotation;
        go.transform.localScale = new Vector3(0.6f, 2f, 0.6f);
        Debug.LogWarning(
          $"PylonTowerPrefab is not assigned; spawned fallback cylinder for '{name}'.",
          this);
      }

      return go;
    }

    private void EnsureAutoPylonContainer()
    {
      if (_autoPylonContainer != null) return;
      var go = new GameObject("AutoGeneratedPylons");
      go.transform.SetParent(transform, false);
      _autoPylonContainer = go.transform;
    }

    private void EnsureWaterEnvironment()
    {
      if (WaterEnvironment == null)
      {
        WaterEnvironment = FindObjectOfType<RailTestWaterEnvironment>();
      }

      if (WaterEnvironment == null)
      {
        WaterEnvironment = gameObject.AddComponent<RailTestWaterEnvironment>();
      }
    }

    private void ApplyWaterSettings()
    {
      if (WaterEnvironment == null) return;
      WaterEnvironment.EnableWaterChecks = EnableWaterChecks;
      WaterEnvironment.WaterLevel = WaterLevel;
      WaterEnvironment.MinClearanceAboveWater = MinClearanceAboveWater;
      WaterEnvironment.ApplyWaterPlaneHeight();
    }

    private void DiscoverSceneReferences()
    {
      if (StationAnchors.Count == 0)
      {
        var stationComponents = FindObjectsOfType<RailTestStationComponent>(true);
        for (var i = 0; i < stationComponents.Length; i++)
        {
          var component = stationComponents[i];
          if (component == null) continue;
          var anchor = component.transform;
          if (!StationAnchors.Contains(anchor))
          {
            StationAnchors.Add(anchor);
          }
        }

        foreach (var name in new[] { "Station_Plains", "Station_Mountain", "Station_Island" })
        {
          var found = GameObject.Find(name);
          if (found != null)
          {
            var station = found.GetComponentInChildren<RailTestStationComponent>(true);
            var anchor = station != null ? station.transform : found.transform;
            if (!StationAnchors.Contains(anchor)) StationAnchors.Add(anchor);
          }
        }

        if (StationAnchors.Count < 2)
        {
          var roots = FindObjectsOfType<Transform>(true);
          for (var i = 0; i < roots.Length; i++)
          {
            var root = roots[i];
            if (root == null || root.parent != null) continue;
            if (root.name.IndexOf("Station_", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                root.name.IndexOf("vehicle_station", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
              if (!StationAnchors.Contains(root))
              {
                StationAnchors.Add(root);
                if (root.GetComponent<RailTestStationComponent>() == null)
                {
                  root.gameObject.AddComponent<RailTestStationComponent>();
                }
              }
            }
          }
        }
      }

      StationAnchors.Sort((a, b) =>
      {
        if (a == null) return b == null ? 0 : 1;
        if (b == null) return -1;
        return a.position.x.CompareTo(b.position.x);
      });

      if (RailVehicleRoot == null)
      {
        var veh = GameObject.Find("TestRailVehicle");
        if (veh != null) RailVehicleRoot = veh.transform;
      }

      if (RailVehicleRoot == null)
      {
        foreach (var name in new[] { "vehicle_rail", "RailVehicle", "VehicleRail" })
        {
          var veh = GameObject.Find(name);
          if (veh != null)
          {
            RailVehicleRoot = veh.transform;
            break;
          }
        }
      }

      if (ManualPylons.Count == 0)
      {
        var manualRoot = GameObject.Find("ManualPylons");
        if (manualRoot != null)
        {
          for (var i = 0; i < manualRoot.transform.childCount; i++)
          {
            var child = manualRoot.transform.GetChild(i);
            var driver = child.GetComponent<RailTestPylonDriver>() ?? child.gameObject.AddComponent<RailTestPylonDriver>();
            ManualPylons.Add(driver);
          }
        }
      }

      if (PowerObjectAnchors.Count == 0)
      {
        foreach (var name in new[] { "PowerSource_Plains", "PowerStorage_Mountain", "PowerPylon_Island" })
        {
          var found = GameObject.Find(name);
          if (found != null) PowerObjectAnchors.Add(found.transform);
        }
      }
    }

    private void EnsureRailVehicle()
    {
      if (RailVehicleRoot != null)
      {
        PrepareRailVehiclePhysics(RailVehicleRoot);
        return;
      }

      var spawnPosition = StationAnchors.Count > 0 && StationAnchors[0] != null
        ? StationAnchors[0].position + Vector3.up * 5.8f
        : Vector3.up * 5.8f;

      if (RailVehiclePrefab != null)
      {
        var instance = Instantiate(RailVehiclePrefab, spawnPosition, Quaternion.identity);
        instance.name = "TestRailVehicle";
        RailVehicleRoot = instance.transform;
        PrepareRailVehiclePhysics(RailVehicleRoot);
        return;
      }

      var fallback = GameObject.CreatePrimitive(PrimitiveType.Cube);
      fallback.name = "TestRailVehicle";
      fallback.transform.position = spawnPosition;
      fallback.transform.localScale = new Vector3(3f, 1f, 6f);
      var rigidbody = fallback.AddComponent<Rigidbody>();
      rigidbody.isKinematic = true;
      rigidbody.useGravity = false;
      rigidbody.detectCollisions = false;
      RailVehicleRoot = fallback.transform;
    }

    private static void PrepareRailVehiclePhysics(Transform root)
    {
      var rigidbodies = root.GetComponentsInChildren<Rigidbody>(true);
      for (var i = 0; i < rigidbodies.Length; i++)
      {
        var rigidbody = rigidbodies[i];
        if (rigidbody == null) continue;
        rigidbody.isKinematic = true;
        rigidbody.useGravity = false;
        rigidbody.linearVelocity = Vector3.zero;
        rigidbody.angularVelocity = Vector3.zero;
      }
    }

    private void OnGUI()
    {
      if (!ShowHudOverlay) return;

      GUILayout.BeginArea(new Rect(12, 12, 340, Mathf.Min(Screen.height - 24, 680)), GUI.skin.box);
      _hudScroll = GUILayout.BeginScrollView(_hudScroll);

      GUILayout.Label("<b>Rail & Pylon Test Configurator</b>");
      GUILayout.Label($"Power: {(HasActivePower ? "ONLINE" : "OFFLINE")} | Eitr: {VehicleEitrCharge:F0}/{VehicleEitrCapacity:F0}");

      GUILayout.Space(6);
      GUILayout.Label("<b>Mode & Route</b>");
      if (GUILayout.Button($"Control Mode: {ControlMode}"))
      {
        ControlMode = ControlMode == RailTestControlMode.Automatic
          ? RailTestControlMode.Manual
          : RailTestControlMode.Automatic;
      }

      if (GUILayout.Button($"Route Mode: {RouteMode}"))
      {
        RouteMode = (RailTestRouteMode)(((int)RouteMode + 1) % 3);
      }

      if (ControlMode == RailTestControlMode.Manual)
      {
        GUILayout.Label($"Manual Throttle: {ManualThrottle:F2}");
        ManualThrottle = GUILayout.HorizontalSlider(ManualThrottle, -1f, 1f);
      }

      GUILayout.Label($"Rail Speed: {DefaultRailSpeed:F1} m/s");
      DefaultRailSpeed = GUILayout.HorizontalSlider(DefaultRailSpeed, 1f, 35f);

      GUILayout.Space(6);
      GUILayout.Label("<b>EitrTransferBeam Live Tuning</b>");
      var prevStartW = BeamConfig.StartWidth;
      var prevSoft = BeamConfig.RadialSoftness;
      var prevInt = BeamConfig.Intensity;

      GUILayout.Label($"Start/End Width: {BeamConfig.StartWidth:F2} m");
      BeamConfig.StartWidth = GUILayout.HorizontalSlider(BeamConfig.StartWidth, 0.05f, 2.5f);
      BeamConfig.EndWidth = BeamConfig.StartWidth;

      GUILayout.Label($"Radial Softness: {BeamConfig.RadialSoftness:F2}");
      BeamConfig.RadialSoftness = GUILayout.HorizontalSlider(BeamConfig.RadialSoftness, 0.2f, 3.0f);

      GUILayout.Label($"Intensity: {BeamConfig.Intensity:F2}");
      BeamConfig.Intensity = GUILayout.HorizontalSlider(BeamConfig.Intensity, 0.2f, 5.0f);

      GUILayout.Label($"Effect Count: {BeamEffectCount}");
      BeamEffectCount = Mathf.RoundToInt(GUILayout.HorizontalSlider(BeamEffectCount, 0f, 2f));

      AlwaysShowBeams = GUILayout.Toggle(AlwaysShowBeams, "Always Show Pylon Beams");
      UseRouteColors = GUILayout.Toggle(UseRouteColors, "Use Route Colors");

      if (!Mathf.Approximately(prevStartW, BeamConfig.StartWidth) ||
          !Mathf.Approximately(prevSoft, BeamConfig.RadialSoftness) ||
          !Mathf.Approximately(prevInt, BeamConfig.Intensity))
      {
        PushBeamConfigToAllPylons();
      }

      if (GUILayout.Button("Reset Beam to RailPylonPreset"))
      {
        BeamConfig = EitrTransferBeamConfig.CreateRailPylonPreset();
        PushBeamConfigToAllPylons();
      }

      GUILayout.Space(6);
      GUILayout.Label("<b>Water & Power Checks</b>");
      var prevWater = EnableWaterChecks;
      var prevWaterY = WaterLevel;
      EnableWaterChecks = GUILayout.Toggle(EnableWaterChecks, "Enable Water Pillar Checks");
      GUILayout.Label($"Water Level: {WaterLevel:F1} m");
      WaterLevel = GUILayout.HorizontalSlider(WaterLevel, -5f, 10f);
      if (prevWater != EnableWaterChecks || !Mathf.Approximately(prevWaterY, WaterLevel))
      {
        ApplyWaterSettings();
        _routeDirty = true;
      }

      PowerEnabled = GUILayout.Toggle(PowerEnabled, "Power Enabled");
      SimulatePowerOutage = GUILayout.Toggle(SimulatePowerOutage, "Simulate Power Outage");
      ShowPowerTransferBeams = GUILayout.Toggle(ShowPowerTransferBeams, "Show Power Transfer Beams");

      if (GUILayout.Button("Rebuild Auto Pylons"))
      {
        RebuildAutomaticPylons();
      }

      if (ConvexHullPieceGenerator != null)
      {
        GUILayout.Space(6);
        GUILayout.Label("<b>Live Convex Hull & Piece Sync</b>");
        GUILayout.Label(
          $"Pieces: {ConvexHullPieceGenerator.GeneratedPieceCount}/{ConvexHullPieceGenerator.maxPiecesToAdd} | " +
          $"Hull Regens: {ConvexHullPieceGenerator.HullRegenerationCount}");
        GUILayout.Label($"Bounds Size: {ConvexHullPieceGenerator.LastConvexHullBounds.size:F2}");
        GUILayout.Label(
          $"Δpos: {ConvexHullPieceGenerator.PieceRootPositionDelta:F4}m (max {ConvexHullPieceGenerator.MaxPieceRootPositionDelta:F4}m)");
        GUILayout.Label(
          $"Δrot: {ConvexHullPieceGenerator.PieceRootRotationDeltaDegrees:F3}° (max {ConvexHullPieceGenerator.MaxPieceRootRotationDeltaDegrees:F3}°)");
        GUILayout.Label(
          $"Hull Ctr Offset: {ConvexHullPieceGenerator.HullCenterOffsetFromRoot:F3}m | Jitter Warns: {ConvexHullPieceGenerator.JitterWarningCount}");

        ConvexHullPieceGenerator.HasTestPieceGeneration = GUILayout.Toggle(
          ConvexHullPieceGenerator.HasTestPieceGeneration,
          "Live Piece Generation");
        ConvexHullPieceGenerator.HasResyncFixedUpdate = GUILayout.Toggle(
          ConvexHullPieceGenerator.HasResyncFixedUpdate,
          "Live Hull Resync (FixedUpdate)");
        ConvexHullPieceGenerator.UpdateRailCarBoundsOnRegenerate = GUILayout.Toggle(
          ConvexHullPieceGenerator.UpdateRailCarBoundsOnRegenerate,
          "Update Rail Car Bounds");
        ConvexHullPieceGenerator.SyncPiecesInFixedUpdate = GUILayout.Toggle(
          ConvexHullPieceGenerator.SyncPiecesInFixedUpdate,
          "Sync Pieces In FixedUpdate (vs LateUpdate)");

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Add Batch"))
        {
          ConvexHullPieceGenerator.AddPieceBatch();
        }
        if (GUILayout.Button("Gen Hull"))
        {
          ConvexHullPieceGenerator.Generate();
        }
        if (GUILayout.Button("Reset"))
        {
          ConvexHullPieceGenerator.ClearPiecesAndReset();
        }
        GUILayout.EndHorizontal();
      }

      GUILayout.EndScrollView();
      GUILayout.EndArea();
    }
  }
}
