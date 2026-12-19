// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using UnityEngine;
using ValheimVehicles.SharedScripts.Logistics;
using ValheimVehicles.SharedScripts.PowerSystem.Compute;
using ValheimVehicles.SharedScripts.PowerSystem.Enums;

namespace ValheimVehicles.SharedScripts.PowerSystem
{
  public enum PowerDemoScenario
  {
    AllZonesOverview = 0,
    LandVehicleAndPylonTransfer = 1,
    IsolatedNetworksDifferentTags = 2,
    StationToStationRelayAndLocalPylons = 3,
    StandardPowerBaseline = 4
  }

  /// <summary>
  /// Standalone Unity Editor demo harness driven by the production
  /// <see cref="PowerSystemSimulator"/>, <see cref="PowerCrossNetworkTransferSimulator"/>,
  /// <see cref="PowerTransferPathRouter"/>, and <see cref="PowerPylon"/> coil connections.
  /// </summary>
  [ExcludeFromCodeCoverage]
  public class PowerSystemDemoController : MonoBehaviour
  {
    [Header("Beam Material & Live Tuning")]
    public Material? BeamMaterial;
    public EitrTransferBeamConfig BeamConfig = EitrTransferBeamConfig.CreatePowerChargePreset();

    [Header("Scenario & Simulation Settings")]
    public PowerDemoScenario ActiveScenario = PowerDemoScenario.AllZonesOverview;
    public bool SimulationRunning = true;
    public float SimulationTickInterval = 0.5f;

    [Header("Interactive Demo Controls")]
    public bool LandVehicleDriving = true;
    public PowerSharingMode LandVehicleSharingMode = PowerSharingMode.VehicleInternalOnly;
    public string IsolatedNetworkATag = "ALPHA";
    public string IsolatedNetworkBTag = "BETA";

    [Header("Prefabs (assign real mechanism_power_* and rail_relay_spire prefabs; falls back to primitives only if null)")]
    public GameObject? PowerPylonPrefab;
    public GameObject? RailRelaySpirePrefab;
    public GameObject? SourcePrefab;
    public GameObject? StoragePrefab;
    public GameObject? StationPrefab;
    public GameObject? PowerPlatePrefab;
    public GameObject? LandVehiclePrefab;

    private sealed class DemoVisualNode
    {
      public string Id = string.Empty;
      public string Label = string.Empty;
      public PowerDemoNodeRole Role;
      public PowerSystemComputeData Data = null!;
      public GameObject Root = null!;
      public TextMesh LabelMesh = null!;
      public Transform? ConnectorTransform;
      public Vector3 AnchorOffset = Vector3.up * 2.2f;
    }

    private sealed class DemoZoneBanner
    {
      public GameObject Root = null!;
      public TextMesh Label = null!;
    }

    private sealed class ActiveBeamSlot
    {
      public EitrTransferBeamController Controller = null!;
      public float Elapsed;
      public float Duration;
      public float JitterTimer;
      public bool InUse;
    }

    private readonly List<PowerSimulationData> _networks = new();
    private readonly List<PowerTransferVisualEvent> _visualEvents = new();
    private readonly List<PowerTransferVisualEvent> _crossNetworkVisualEvents = new();
    private readonly List<DemoVisualNode> _visualNodes = new();
    private readonly List<DemoZoneBanner> _zoneBanners = new();
    private readonly List<ActiveBeamSlot> _beamPool = new();
    private readonly StringBuilder _labelSb = new(160);

    private DemoVisualNode? _landVehicleNode;
    private PowerStorageData? _landVehicleStorage;
    private MovingTreadComponent? _landVehicleTreads;
    private readonly List<Transform> _landVehicleTrackTargets = new();
    private Vector3 _landVehicleOrigin;
    private float _landVehiclePhase;
    private float _simTimer;
    private int _lastVisualEventCount;
    private int _beamSeed = 2000;
    private EitrTransferBeamConfig _chargePreset = null!;
    private EitrTransferBeamConfig _drainPreset = null!;
    private string _statusLog = "Production PowerSystemSimulator ready. Use the HUD to switch zones or toggle tags.";

    private void Start()
    {
      if (BeamConfig == null || BeamConfig.Color.a <= 0.001f || BeamConfig.Intensity <= 0.01f)
      {
        BeamConfig = EitrTransferBeamConfig.CreateDefault();
      }

      _chargePreset = EitrTransferBeamConfig.CreatePowerChargePreset();
      _drainPreset = EitrTransferBeamConfig.CreatePowerDrainPreset();

      var ground = GameObject.Find("GroundPlane");
      if (ground != null)
      {
        var gr = ground.GetComponent<Renderer>();
        if (gr != null) gr.material.color = new Color(0.10f, 0.11f, 0.15f, 1f);
      }

      LoadScenario(ActiveScenario);
    }

    private void Update()
    {
      var dt = Time.deltaTime;
      if (SimulationRunning)
      {
        UpdateLandVehicleMotion(dt);
        SyncInteractiveOverrides();

        _simTimer += dt;
        var tickInterval = Mathf.Max(0.1f, SimulationTickInterval);
        if (_simTimer >= tickInterval)
        {
          var simDt = _simTimer;
          _simTimer = 0f;
          StepProductionSimulation(simDt);
        }
      }

      UpdateBeamPool(dt);
      UpdateLabelsAndBillboards();
    }

    private void StepProductionSimulation(float simDt)
    {
      _visualEvents.Clear();

      for (var i = 0; i < _networks.Count; i++)
      {
        var net = _networks[i];
        net.DeltaTime = simDt;

        // Keep demo sources fueled so the simulation runs continuously.
        for (var s = 0; s < net.Sources.Count; s++)
        {
          if (net.Sources[s].Fuel < 5f)
          {
            net.Sources[s].Fuel = 50f;
          }
        }

        PowerSystemSimulator.Simulate(net, _visualEvents);
      }

      if (_networks.Count >= 2)
      {
        PowerCrossNetworkTransferSimulator.SimulateTransfers(_networks, _crossNetworkVisualEvents);
        for (var i = 0; i < _crossNetworkVisualEvents.Count; i++)
        {
          _visualEvents.Add(_crossNetworkVisualEvents[i]);
        }
      }

      _lastVisualEventCount = _visualEvents.Count;
      EnqueueBeamEvents(_visualEvents);
    }

    private void UpdateLandVehicleMotion(float dt)
    {
      if (_landVehicleNode == null || _landVehicleStorage == null) return;

      var config = LandVehiclePowerConfig.Default;
      var canMove = LandVehicleDriving && LandVehiclePowerModel.CanMove(_landVehicleStorage.Energy, 0f, in config);

      if (canMove)
      {
        _landVehiclePhase += dt * 0.7f;
        var offsetX = Mathf.Sin(_landVehiclePhase) * 4.5f;
        var pos = _landVehicleOrigin + new Vector3(offsetX, 0f, 0f);
        _landVehicleStorage.Position = pos;
        _landVehicleNode.Root.transform.position = pos;
        _landVehicleStorage.SetEnergy(Mathf.Max(0f, _landVehicleStorage.Energy - 6f * dt));
        if (_landVehicleTreads != null)
        {
          _landVehicleTreads.SetDirection(Mathf.Cos(_landVehiclePhase) >= 0f);
          _landVehicleTreads.SetSpeed(3.5f);
        }
      }
      else if (_landVehicleTreads != null)
      {
        _landVehicleTreads.SetSpeed(0f);
      }
    }

    private void SyncInteractiveOverrides()
    {
      if (_landVehicleStorage != null)
      {
        _landVehicleStorage.SharingMode = LandVehicleSharingMode;
      }

      for (var i = 0; i < _visualNodes.Count; i++)
      {
        var node = _visualNodes[i];
        if (node.Id.StartsWith("iso_a_", StringComparison.Ordinal))
        {
          node.Data.Channel = IsolatedNetworkATag;
        }
        else if (node.Id.StartsWith("iso_b_", StringComparison.Ordinal))
        {
          node.Data.Channel = IsolatedNetworkBTag;
        }
      }
    }

    public void LoadScenario(PowerDemoScenario scenario)
    {
      ActiveScenario = scenario;
      ClearScene();

      switch (scenario)
      {
        case PowerDemoScenario.AllZonesOverview:
          BuildLandVehicleZone(new Vector3(-18f, 0f, 14f));
          BuildIsolatedNetworksZone(new Vector3(18f, 0f, 14f));
          BuildStationRelayZone(new Vector3(10f, 0f, -14f));
          BuildBaselineZone(new Vector3(-24f, 0f, -14f));
          PositionCamera(new Vector3(0f, 34f, -38f), new Vector3(0f, 0f, 0f));
          _statusLog = "Overview: all 4 power system test zones active simultaneously.";
          break;

        case PowerDemoScenario.LandVehicleAndPylonTransfer:
          BuildLandVehicleZone(Vector3.zero);
          PositionCamera(new Vector3(0f, 12f, -16f), Vector3.zero);
          _statusLog = "Zone A: LandVehicle driving + pylon power transfer with base storage.";
          break;

        case PowerDemoScenario.IsolatedNetworksDifferentTags:
          BuildIsolatedNetworksZone(Vector3.zero);
          PositionCamera(new Vector3(0f, 12f, -16f), Vector3.zero);
          _statusLog = "Zone B: Two networks within range on different ID tags (ALPHA vs BETA) — no transfer.";
          break;

        case PowerDemoScenario.StationToStationRelayAndLocalPylons:
          BuildStationRelayZone(Vector3.zero);
          PositionCamera(new Vector3(0f, 18f, -26f), Vector3.zero);
          _statusLog = "Zone C: Station A relays power to Station B, which feeds local smaller pylons.";
          break;

        case PowerDemoScenario.StandardPowerBaseline:
          BuildBaselineZone(Vector3.zero);
          PositionCamera(new Vector3(0f, 11f, -14f), Vector3.zero);
          _statusLog = "Zone D: Standard Source -> Pylon -> Storage -> Consumer baseline.";
          break;
      }
    }

    private void BuildLandVehicleZone(Vector3 origin)
    {
      CreateZoneBanner(
        "ZONE A: LANDVEHICLE + PYLON <-> STORAGE TRANSFER",
        "Production PowerSystemSimulator + CrossNetworkTransferSimulator (Shared vs VehicleInternalOnly).",
        origin + new Vector3(0f, 6.2f, 5.5f),
        new Color(0.45f, 0.9f, 1f));

      var baseNet = new PowerSimulationData { NetworkId = "demo_zone_a_base" };
      var source = new PowerSourceData
      {
        Position = origin + new Vector3(-7f, 0f, 2f),
        Channel = "BASE",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 12f,
        Fuel = 50f,
        FuelEnergyYield = 15f,
        FuelEfficiency = 1f,
        FuelConsumptionRate = 1f
      };
      var storage = new PowerStorageData
      {
        Position = origin + new Vector3(-3.5f, 0f, 2f),
        Channel = "BASE",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 12f,
        EnergyCapacity = 200f
      };
      storage.SetEnergy(120f);
      var pylon = new PowerPylonData
      {
        Position = origin + new Vector3(0f, 0f, 2f),
        Channel = "BASE",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 12f
      };

      baseNet.Sources.Add(source);
      baseNet.Storages.Add(storage);
      baseNet.Pylons.Add(pylon);
      _networks.Add(baseNet);

      AddVisualNode("lv_source", "Base Eitr Source", PowerDemoNodeRole.Source, source);
      AddVisualNode("lv_storage", "Base Storage", PowerDemoNodeRole.Storage, storage);
      AddVisualNode("lv_pylon", "Charging Pylon", PowerDemoNodeRole.Pylon, pylon);

      _landVehicleOrigin = origin + new Vector3(2f, 0f, -2.5f);
      _landVehiclePhase = 0f;
      var vehicleNet = new PowerSimulationData { NetworkId = "demo_zone_a_vehicle" };
      _landVehicleStorage = new PowerStorageData
      {
        Position = _landVehicleOrigin,
        Channel = "BASE",
        SharingMode = LandVehicleSharingMode,
        VehicleId = 101,
        ConnectionRange = 10f,
        EnergyCapacity = 100f
      };
      _landVehicleStorage.SetEnergy(40f);
      vehicleNet.Storages.Add(_landVehicleStorage);
      _networks.Add(vehicleNet);

      _landVehicleNode = AddVisualNode("lv_vehicle", "LandVehicle", PowerDemoNodeRole.LandVehicle, _landVehicleStorage);
      BuildRuntimeLandVehicleHullAndTracks(_landVehicleNode.Root);
    }

    private void BuildRuntimeLandVehicleHullAndTracks(GameObject vehicleRoot)
    {
      _landVehicleTrackTargets.Clear();
      _landVehicleTreads = null;

      var piecesContainer = new GameObject("pieces");
      piecesContainer.transform.SetParent(vehicleRoot.transform, false);

      // Build deck pieces so ConvexHullAPI generates a real runtime convex hull.
      var deckPositions = new[]
      {
        new Vector3(-1.2f, 0.8f, -0.8f),
        new Vector3(1.2f, 0.8f, -0.8f),
        new Vector3(-1.2f, 0.8f, 0.8f),
        new Vector3(1.2f, 0.8f, 0.8f)
      };

      var pieceObjects = new List<GameObject>(deckPositions.Length + 1);
      for (var i = 0; i < deckPositions.Length; i++)
      {
        var deckPiece = GameObject.CreatePrimitive(PrimitiveType.Cube);
        deckPiece.name = $"HullDeckPiece_{i}";
        deckPiece.transform.SetParent(piecesContainer.transform, false);
        deckPiece.transform.localPosition = deckPositions[i];
        deckPiece.transform.localScale = new Vector3(2.2f, 0.35f, 1.4f);
        var rend = deckPiece.GetComponent<Renderer>();
        if (rend != null) rend.material.color = new Color(0.45f, 0.32f, 0.20f);
        pieceObjects.Add(deckPiece);
      }

      if (StoragePrefab != null)
      {
        var onboardStorage = Instantiate(StoragePrefab, piecesContainer.transform);
        onboardStorage.name = "OnboardEitrStorage";
        onboardStorage.transform.localPosition = new Vector3(0f, 1.0f, 0f);
        pieceObjects.Add(onboardStorage);
      }

      var hullContainer = new GameObject("convex_hull");
      hullContainer.transform.SetParent(vehicleRoot.transform, false);
      var hullApi = vehicleRoot.AddComponent<ConvexHullAPI>();
      hullApi.InitializeConvexMeshGeneratorApi(
        ConvexHullAPI.PreviewModes.Bubble,
        null,
        null,
        ConvexHullAPI.DebugMaterialColor,
        ConvexHullAPI.BubbleMaterialColor,
        ConvexHullAPI.MeshNamePrefix,
        Debug.Log);
      hullApi.GenerateMeshesFromChildColliders(
        hullContainer,
        Vector3.one,
        6f,
        pieceObjects,
        vehicleRoot.transform);

      var treadsGo = new GameObject("MovingTreads");
      treadsGo.transform.SetParent(vehicleRoot.transform, false);
      _landVehicleTreads = treadsGo.AddComponent<MovingTreadComponent>();
      var bounds = new Bounds(new Vector3(0f, 0.8f, 0f), new Vector3(4.6f, 1.4f, 3.2f));
      _landVehicleTreads.GenerateTreads(bounds);

      for (var i = 0; i < treadsGo.transform.childCount; i++)
      {
        _landVehicleTrackTargets.Add(treadsGo.transform.GetChild(i));
      }
    }

    private void BuildIsolatedNetworksZone(Vector3 origin)
    {
      CreateZoneBanner(
        "ZONE B: ISOLATED NETWORKS (DIFFERENT ID TAGS NEARBY)",
        "Pylons are 5m apart (< 10m range) but ALPHA != BETA, so zero power crosses.",
        origin + new Vector3(0f, 6.2f, 5.5f),
        new Color(1f, 0.55f, 0.35f));

      var alphaNet = new PowerSimulationData { NetworkId = "demo_zone_b_alpha" };
      var aSource = new PowerSourceData
      {
        Position = origin + new Vector3(-6.5f, 0f, 0f),
        Channel = IsolatedNetworkATag,
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 10f,
        Fuel = 50f,
        FuelEnergyYield = 15f,
        FuelEfficiency = 1f,
        FuelConsumptionRate = 1f
      };
      var aStorage = new PowerStorageData
      {
        Position = origin + new Vector3(-4f, 0f, 2.2f),
        Channel = IsolatedNetworkATag,
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 10f,
        EnergyCapacity = 200f
      };
      aStorage.SetEnergy(180f);
      var aPylon = new PowerPylonData
      {
        Position = origin + new Vector3(-2.5f, 0f, 0f),
        Channel = IsolatedNetworkATag,
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 10f
      };
      alphaNet.Sources.Add(aSource);
      alphaNet.Storages.Add(aStorage);
      alphaNet.Pylons.Add(aPylon);
      _networks.Add(alphaNet);

      AddVisualNode("iso_a_source", "Alpha Source", PowerDemoNodeRole.Source, aSource);
      AddVisualNode("iso_a_storage", "Alpha Storage", PowerDemoNodeRole.Storage, aStorage);
      AddVisualNode("iso_a_pylon", "Alpha Pylon", PowerDemoNodeRole.Pylon, aPylon);

      var betaNet = new PowerSimulationData { NetworkId = "demo_zone_b_beta" };
      var bPylon = new PowerPylonData
      {
        Position = origin + new Vector3(2.5f, 0f, 0f),
        Channel = IsolatedNetworkBTag,
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 10f
      };
      var bStorage = new PowerStorageData
      {
        Position = origin + new Vector3(5.5f, 0f, 2.2f),
        Channel = IsolatedNetworkBTag,
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 10f,
        EnergyCapacity = 200f
      };
      bStorage.SetEnergy(0f);
      var bConsumer = new PowerConsumerData
      {
        Position = origin + new Vector3(6.5f, 0f, -1.5f),
        Channel = IsolatedNetworkBTag,
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 10f,
        IsDemanding = true
      };
      betaNet.Pylons.Add(bPylon);
      betaNet.Storages.Add(bStorage);
      betaNet.Consumers.Add(bConsumer);
      _networks.Add(betaNet);

      AddVisualNode("iso_b_pylon", "Beta Pylon", PowerDemoNodeRole.Pylon, bPylon);
      AddVisualNode("iso_b_storage", "Beta Storage", PowerDemoNodeRole.Storage, bStorage);
      AddVisualNode("iso_b_consumer", "Beta Consumer", PowerDemoNodeRole.Consumer, bConsumer);
    }

    private void BuildStationRelayZone(Vector3 origin)
    {
      CreateZoneBanner(
        "ZONE C: HUB-TO-HUB RAIL RELAY",
        "Hub A Storage -> Power Pylon -> Rail Relay Spires -> Station B -> Power Pylon -> Distant Demand (+ Spire-to-Pylon Tap).",
        origin + new Vector3(0f, 7.2f, 6.5f),
        new Color(0.5f, 1f, 0.55f));

      var net = new PowerSimulationData { NetworkId = "demo_zone_c_rail_grid" };
      var source = new PowerSourceData
      {
        Position = origin + new Vector3(-21f, 0f, 2.5f),
        Channel = "RAIL_GRID",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 8f,
        Fuel = 50f,
        FuelEnergyYield = 20f,
        FuelEfficiency = 1f,
        FuelConsumptionRate = 1f
      };
      var hubStorage = new PowerStorageData
      {
        Position = origin + new Vector3(-16.5f, 0f, -2.5f),
        Channel = "RAIL_GRID",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 8f,
        EnergyCapacity = 200f
      };
      hubStorage.SetEnergy(140f);
      var hubAPylon = new PowerPylonData
      {
        Position = origin + new Vector3(-11f, 0f, 0f),
        Channel = "RAIL_GRID",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 9f
      };
      var relaySpire1 = new PowerPylonData
      {
        Position = origin + new Vector3(-3.5f, 0f, 1.5f),
        Channel = "RAIL_GRID",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 9f
      };
      var relaySpire2 = new PowerPylonData
      {
        Position = origin + new Vector3(4f, 0f, -1.5f),
        Channel = "RAIL_GRID",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 9f
      };
      var midRoutePylon = new PowerPylonData
      {
        Position = origin + new Vector3(4f, 0f, -8.5f),
        Channel = "RAIL_GRID",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 8f
      };
      var midRouteConsumer = new PowerConsumerData
      {
        Position = origin + new Vector3(4f, 0f, -13.5f),
        Channel = "RAIL_GRID",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 7f,
        IsDemanding = true
      };
      var stationB = new PowerPylonData
      {
        Position = origin + new Vector3(11.5f, 0f, 0f),
        Channel = "RAIL_GRID",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 9f
      };
      var pylonS = new PowerPylonData
      {
        Position = origin + new Vector3(17f, 0f, -2.5f),
        Channel = "RAIL_GRID",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 8f
      };
      var outpostConsumer = new PowerConsumerData
      {
        Position = origin + new Vector3(21.5f, 0f, -2.5f),
        Channel = "RAIL_GRID",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 7f,
        IsDemanding = true
      };

      net.Sources.Add(source);
      net.Storages.Add(hubStorage);
      net.Pylons.Add(hubAPylon);
      net.Pylons.Add(relaySpire1);
      net.Pylons.Add(relaySpire2);
      net.Pylons.Add(midRoutePylon);
      net.Pylons.Add(stationB);
      net.Pylons.Add(pylonS);
      net.Consumers.Add(midRouteConsumer);
      net.Consumers.Add(outpostConsumer);
      _networks.Add(net);

      AddVisualNode("st_a_source", "Hub A Source", PowerDemoNodeRole.Source, source);
      AddVisualNode("st_a_storage", "Hub A Storage", PowerDemoNodeRole.Storage, hubStorage);
      AddVisualNode("st_a_pylon", "Hub A Power Pylon", PowerDemoNodeRole.Pylon, hubAPylon);
      AddVisualNode("st_relay_1", "Rail Relay Spire 1", PowerDemoNodeRole.Pylon, relaySpire1, RailRelaySpirePrefab);
      AddVisualNode("st_relay_2", "Rail Relay Spire 2", PowerDemoNodeRole.Pylon, relaySpire2, RailRelaySpirePrefab);
      AddVisualNode("st_mid_pylon", "Spire-Tap Power Pylon", PowerDemoNodeRole.Pylon, midRoutePylon);
      AddVisualNode("st_mid_consumer", "Mid-Route Consumer", PowerDemoNodeRole.Consumer, midRouteConsumer);
      AddVisualNode("st_b_station", "Station B (Hub B)", PowerDemoNodeRole.Station, stationB);
      AddVisualNode("st_b_pylon_south", "Hub B Power Pylon", PowerDemoNodeRole.Pylon, pylonS);
      AddVisualNode("st_b_consumer", "Distant Consumer", PowerDemoNodeRole.Consumer, outpostConsumer);
    }

    private void BuildBaselineZone(Vector3 origin)
    {
      CreateZoneBanner(
        "ZONE D: STANDARD BASELINE",
        "Source -> Pylon -> Storage -> Consumer via production PowerSystemSimulator.",
        origin + new Vector3(0f, 6.2f, 5.5f),
        new Color(0.85f, 0.85f, 1f));

      var net = new PowerSimulationData { NetworkId = "demo_zone_d_baseline" };
      var source = new PowerSourceData
      {
        Position = origin + new Vector3(-6f, 0f, 0f),
        Channel = "DEFAULT",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 10f,
        Fuel = 50f,
        FuelEnergyYield = 10f,
        FuelEfficiency = 1f,
        FuelConsumptionRate = 1f
      };
      var pylon = new PowerPylonData
      {
        Position = origin + new Vector3(-1f, 0f, 0f),
        Channel = "DEFAULT",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 10f
      };
      var storage = new PowerStorageData
      {
        Position = origin + new Vector3(3.5f, 0f, 1.5f),
        Channel = "DEFAULT",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 10f,
        EnergyCapacity = 150f
      };
      storage.SetEnergy(25f);
      var consumer = new PowerConsumerData
      {
        Position = origin + new Vector3(3.5f, 0f, -2f),
        Channel = "DEFAULT",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 10f,
        IsDemanding = true
      };

      var drainPlate = new PowerConduitData
      {
        Position = origin + new Vector3(-5.5f, 0f, -4.5f),
        Channel = "DEFAULT",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 10f,
        Mode = PowerConduitMode.Drain
      };
      var drainPlayer = new PowerConduitData.PlayerEitrData(1001L, 85f, 100f, drainPlate);
      drainPlayer.Request_UseEitr = (_, amt) =>
      {
        drainPlayer.Eitr = Mathf.Max(0f, drainPlayer.Eitr - amt);
        if (drainPlayer.Eitr < 25f) drainPlayer.Eitr = 90f;
      };
      drainPlate.PlayerPeerToData[1001L] = drainPlayer;

      var chargePlate = new PowerConduitData
      {
        Position = origin + new Vector3(3.5f, 0f, -5.5f),
        Channel = "DEFAULT",
        SharingMode = PowerSharingMode.Shared,
        ConnectionRange = 10f,
        Mode = PowerConduitMode.Charge
      };
      var chargePlayer = new PowerConduitData.PlayerEitrData(1002L, 15f, 100f, chargePlate);
      chargePlayer.Request_AddEitr = (_, amt) =>
      {
        chargePlayer.Eitr = Mathf.Min(chargePlayer.EitrCapacity, chargePlayer.Eitr + amt);
        if (chargePlayer.Eitr >= 95f) chargePlayer.Eitr = 15f;
      };
      chargePlate.PlayerPeerToData[1002L] = chargePlayer;

      net.Sources.Add(source);
      net.Pylons.Add(pylon);
      net.Storages.Add(storage);
      net.Consumers.Add(consumer);
      net.Conduits.Add(drainPlate);
      net.Conduits.Add(chargePlate);
      _networks.Add(net);

      AddVisualNode("base_source", "Source", PowerDemoNodeRole.Source, source);
      AddVisualNode("base_pylon", "Pylon", PowerDemoNodeRole.Pylon, pylon);
      AddVisualNode("base_storage", "Storage", PowerDemoNodeRole.Storage, storage);
      AddVisualNode("base_consumer", "Consumer", PowerDemoNodeRole.Consumer, consumer);
      AddVisualNode("base_drain_plate", "Drain Plate (Player -> Grid)", PowerDemoNodeRole.Source, drainPlate, PowerPlatePrefab);
      AddVisualNode("base_charge_plate", "Charge Plate (Grid -> Player)", PowerDemoNodeRole.Consumer, chargePlate, PowerPlatePrefab);
    }

    private DemoVisualNode AddVisualNode(
      string id,
      string label,
      PowerDemoNodeRole role,
      PowerSystemComputeData data,
      GameObject? prefabOverride = null)
    {
      var root = new GameObject($"PowerNode_{id}");
      root.transform.position = data.Position;

      var prefab = prefabOverride != null ? prefabOverride : GetPrefabForRole(role);
      Vector3 anchorOffset;
      Transform? connectorTransform = null;
      if (prefab != null)
      {
        var inst = Instantiate(prefab, root.transform);
        inst.transform.localPosition = Vector3.zero;
        if ((role == PowerDemoNodeRole.Pylon || role == PowerDemoNodeRole.Station) && inst.GetComponent<PowerPylon>() == null)
        {
          inst.AddComponent<PowerPylon>();
        }
        connectorTransform = FindCoilConnectorEnd(inst.transform);
        anchorOffset = role == PowerDemoNodeRole.Station ? Vector3.up * 3.8f : Vector3.up * 2.2f;
      }
      else
      {
        anchorOffset = BuildPrimitiveVisual(root.transform, role);
      }

      var labelObj = new GameObject("Label");
      labelObj.transform.SetParent(root.transform, false);
      labelObj.transform.localPosition = anchorOffset + Vector3.up * 1.15f;

      var tm = labelObj.AddComponent<TextMesh>();
      tm.anchor = TextAnchor.LowerCenter;
      tm.alignment = TextAlignment.Center;
      tm.characterSize = 0.14f;
      tm.fontSize = 32;
      tm.color = Color.white;

      var visual = new DemoVisualNode
      {
        Id = id,
        Label = label,
        Role = role,
        Data = data,
        Root = root,
        LabelMesh = tm,
        ConnectorTransform = connectorTransform,
        AnchorOffset = anchorOffset
      };
      _visualNodes.Add(visual);
      return visual;
    }

    private static Transform? FindCoilConnectorEnd(Transform root)
    {
      var direct = root.Find("coil_connector/end");
      if (direct != null) return direct;

      var platePoint = root.Find("power_connection_point");
      if (platePoint != null) return platePoint;

      var transforms = root.GetComponentsInChildren<Transform>(true);
      for (var i = 0; i < transforms.Length; i++)
      {
        var t = transforms[i];
        if (t == null) continue;
        if (t.name == "coil_connector")
        {
          var end = t.Find("end");
          return end != null ? end : t;
        }
        if (t.name == "power_connection_point")
        {
          return t;
        }
      }

      return null;
    }

    private GameObject? GetPrefabForRole(PowerDemoNodeRole role)
    {
      return role switch
      {
        PowerDemoNodeRole.Pylon => PowerPylonPrefab,
        PowerDemoNodeRole.Source => SourcePrefab,
        PowerDemoNodeRole.Storage => StoragePrefab,
        PowerDemoNodeRole.Station => StationPrefab,
        PowerDemoNodeRole.LandVehicle => LandVehiclePrefab,
        _ => null
      };
    }

    private static Vector3 BuildPrimitiveVisual(Transform parent, PowerDemoNodeRole role)
    {
      GameObject body;
      Color color;
      Vector3 anchor;

      switch (role)
      {
        case PowerDemoNodeRole.Source:
          body = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
          body.transform.localScale = new Vector3(1.4f, 1.1f, 1.4f);
          body.transform.localPosition = new Vector3(0f, 1.1f, 0f);
          color = new Color(0.25f, 0.9f, 0.45f);
          anchor = new Vector3(0f, 2.2f, 0f);
          break;

        case PowerDemoNodeRole.Storage:
          body = GameObject.CreatePrimitive(PrimitiveType.Cube);
          body.transform.localScale = new Vector3(1.6f, 1.6f, 1.6f);
          body.transform.localPosition = new Vector3(0f, 0.8f, 0f);
          color = new Color(0.2f, 0.65f, 1f);
          anchor = new Vector3(0f, 1.8f, 0f);
          break;

        case PowerDemoNodeRole.Pylon:
          body = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
          body.transform.localScale = new Vector3(0.45f, 2.0f, 0.45f);
          body.transform.localPosition = new Vector3(0f, 2.0f, 0f);
          color = new Color(0.75f, 0.45f, 1f);
          anchor = new Vector3(0f, 4.0f, 0f);
          break;

        case PowerDemoNodeRole.Station:
          body = GameObject.CreatePrimitive(PrimitiveType.Cube);
          body.transform.localScale = new Vector3(3.4f, 2.6f, 2.4f);
          body.transform.localPosition = new Vector3(0f, 1.3f, 0f);
          color = new Color(0.95f, 0.72f, 0.2f);
          anchor = new Vector3(0f, 3.2f, 0f);
          break;

        case PowerDemoNodeRole.LandVehicle:
          body = GameObject.CreatePrimitive(PrimitiveType.Cube);
          body.transform.localScale = new Vector3(2.8f, 1.1f, 1.8f);
          body.transform.localPosition = new Vector3(0f, 0.65f, 0f);
          color = new Color(0.95f, 0.45f, 0.2f);
          anchor = new Vector3(0f, 1.5f, 0f);
          break;

        default: // Consumer
          body = GameObject.CreatePrimitive(PrimitiveType.Sphere);
          body.transform.localScale = new Vector3(1.3f, 1.3f, 1.3f);
          body.transform.localPosition = new Vector3(0f, 0.75f, 0f);
          color = new Color(1f, 0.35f, 0.45f);
          anchor = new Vector3(0f, 1.5f, 0f);
          break;
      }

      body.transform.SetParent(parent, false);
      var renderer = body.GetComponent<Renderer>();
      if (renderer != null)
      {
        renderer.material.color = color;
      }

      return anchor;
    }

    private void CreateZoneBanner(string title, string subtitle, Vector3 position, Color color)
    {
      var go = new GameObject($"Banner_{title}");
      go.transform.position = position;
      var tm = go.AddComponent<TextMesh>();
      tm.text = $"{title}\n{subtitle}";
      tm.anchor = TextAnchor.MiddleCenter;
      tm.alignment = TextAlignment.Center;
      tm.characterSize = 0.22f;
      tm.fontSize = 36;
      tm.color = color;

      _zoneBanners.Add(new DemoZoneBanner { Root = go, Label = tm });
    }

    private void EnqueueBeamEvents(IReadOnlyList<PowerTransferVisualEvent> events)
    {
      for (var i = 0; i < events.Count; i++)
      {
        var evt = events[i];
        var slot = AcquireBeamSlot();
        PowerPylon.ResolveVisualPair(evt.FromPosition, evt.ToPosition, out var pairFrom, out var pairTo, out var fromDir, out var toDir);
        var fromPos = (pairFrom - evt.FromPosition).sqrMagnitude > 0.001f
          ? pairFrom
          : ResolveDemoEndpoint(evt.FromPosition, evt.ToPosition);
        var toPos = (pairTo - evt.ToPosition).sqrMagnitude > 0.001f
          ? pairTo
          : ResolveDemoEndpoint(evt.ToPosition, evt.FromPosition);
        var config = BeamConfig ?? EitrTransferBeamConfig.CreatePowerChargePreset();

        slot.Controller.ApplyConfig(config);
        slot.Controller.gameObject.SetActive(true);
        slot.Controller.SetPath(fromPos, toPos, null, applyJitter: true, startDirection: fromDir, endDirection: toDir);
        slot.Controller.ApplyFade(0f);

        slot.Elapsed = 0f;
        slot.Duration = Mathf.Max(0.25f, config.Duration);
        slot.JitterTimer = 0f;
        slot.InUse = true;
      }
    }

    private Vector3 ResolveDemoEndpoint(Vector3 worldPos, Vector3 towardWorldPos)
    {
      var resolved = PowerPylon.ResolveVisualPosition(worldPos, towardWorldPos);
      if ((resolved - worldPos).sqrMagnitude > 0.001f)
      {
        return resolved;
      }

      for (var i = 0; i < _visualNodes.Count; i++)
      {
        var node = _visualNodes[i];
        if ((node.Data.Position - worldPos).sqrMagnitude <= 0.25f)
        {
          if (node == _landVehicleNode && _landVehicleTrackTargets.Count > 0)
          {
            var chosenTrack = _landVehicleTrackTargets[UnityEngine.Random.Range(0, _landVehicleTrackTargets.Count)];
            if (chosenTrack != null)
            {
              return chosenTrack.position;
            }
          }

          if (node.ConnectorTransform != null)
          {
            return node.ConnectorTransform.position;
          }

          return node.Data.Position + node.AnchorOffset;
        }
      }

      return worldPos + Vector3.up * 1.5f;
    }

    private ActiveBeamSlot AcquireBeamSlot()
    {
      for (var i = 0; i < _beamPool.Count; i++)
      {
        if (!_beamPool[i].InUse) return _beamPool[i];
      }

      var go = new GameObject($"DemoPowerBeam_{_beamPool.Count}");
      go.transform.SetParent(transform, false);
      var ctrl = go.AddComponent<EitrTransferBeamController>();
      ctrl.Initialize(BeamMaterial, _beamSeed++);
      var slot = new ActiveBeamSlot { Controller = ctrl };
      _beamPool.Add(slot);
      return slot;
    }

    private void UpdateBeamPool(float dt)
    {
      for (var i = 0; i < _beamPool.Count; i++)
      {
        var slot = _beamPool[i];
        if (!slot.InUse) continue;

        slot.Elapsed += dt;
        var normalized = slot.Elapsed / slot.Duration;
        if (normalized >= 1f)
        {
          slot.InUse = false;
          if (slot.Controller != null)
          {
            slot.Controller.gameObject.SetActive(false);
          }
          continue;
        }

        slot.JitterTimer += dt;
        var refreshInterval = slot.Controller.Config != null
          ? slot.Controller.Config.JitterRefreshInterval
          : 0.05f;
        if (slot.JitterTimer >= refreshInterval)
        {
          slot.JitterTimer = 0f;
          slot.Controller.RefreshPoints(applyJitter: true);
        }

        slot.Controller.ApplyFade(normalized);
      }
    }

    private void UpdateLabelsAndBillboards()
    {
      var cam = Camera.main;
      var camRot = cam != null ? cam.transform.rotation : Quaternion.identity;

      for (var i = 0; i < _zoneBanners.Count; i++)
      {
        if (_zoneBanners[i].Root != null)
        {
          _zoneBanners[i].Root.transform.rotation = camRot;
        }
      }

      for (var i = 0; i < _visualNodes.Count; i++)
      {
        var visual = _visualNodes[i];
        var d = visual.Data;
        _labelSb.Clear();
        _labelSb.Append(visual.Label).Append('\n');
        _labelSb.Append('[').Append(visual.Role).Append(" | Tag: ")
          .Append(string.IsNullOrWhiteSpace(d.Channel) ? "DEFAULT" : d.Channel).Append("]\n");

        if (d is PowerStorageData storage)
        {
          _labelSb.Append("Eitr: ").Append(storage.Energy.ToString("F1")).Append('/')
            .Append(storage.EnergyCapacity.ToString("F0"));
          if (visual.Role == PowerDemoNodeRole.LandVehicle)
          {
            _labelSb.Append("\nMode: ").Append(storage.SharingMode);
          }
        }
        else if (d is PowerSourceData source)
        {
          _labelSb.Append("Fuel: ").Append(source.Fuel.ToString("F1"))
            .Append(source.IsRunning ? " (Running)" : " (Idle)");
        }
        else if (d is PowerConsumerData consumer)
        {
          _labelSb.Append(consumer.IsActive ? "Powered" : "Unpowered");
        }
        else
        {
          _labelSb.Append("Relay Range: ").Append(d.ConnectionRange.ToString("F0")).Append('m');
        }

        visual.LabelMesh.text = _labelSb.ToString();
        visual.LabelMesh.transform.rotation = camRot;
      }
    }

    private void ClearScene()
    {
      for (var i = 0; i < _visualNodes.Count; i++)
      {
        if (_visualNodes[i].Root != null) Destroy(_visualNodes[i].Root);
      }
      _visualNodes.Clear();
      _networks.Clear();
      _visualEvents.Clear();
      _landVehicleNode = null;
      _landVehicleStorage = null;
      _landVehicleTreads = null;
      _landVehicleTrackTargets.Clear();
      _simTimer = 0f;
      _lastVisualEventCount = 0;

      for (var i = 0; i < _zoneBanners.Count; i++)
      {
        if (_zoneBanners[i].Root != null) Destroy(_zoneBanners[i].Root);
      }
      _zoneBanners.Clear();

      for (var i = 0; i < _beamPool.Count; i++)
      {
        var slot = _beamPool[i];
        slot.InUse = false;
        if (slot.Controller != null)
        {
          slot.Controller.gameObject.SetActive(false);
        }
      }
    }

    private static void PositionCamera(Vector3 position, Vector3 lookAt)
    {
      var cam = Camera.main;
      if (cam == null) return;
      cam.transform.position = position;
      cam.transform.LookAt(lookAt);
    }

    private void OnGUI()
    {
      GUILayout.BeginArea(new Rect(14f, 14f, 360f, 380f), GUI.skin.box);
      GUILayout.Label("<b>Power System Demo (Production Simulator)</b>");
      GUILayout.Label(_statusLog);

      GUILayout.Space(6f);
      GUILayout.Label("<b>Scenarios</b>");
      if (GUILayout.Button("0. All Zones Overview")) LoadScenario(PowerDemoScenario.AllZonesOverview);
      if (GUILayout.Button("1. LandVehicle + Pylon <-> Storage")) LoadScenario(PowerDemoScenario.LandVehicleAndPylonTransfer);
      if (GUILayout.Button("2. Isolated Networks (Different ID Tags)")) LoadScenario(PowerDemoScenario.IsolatedNetworksDifferentTags);
      if (GUILayout.Button("3. Station <-> Station Relay + Local Pylons")) LoadScenario(PowerDemoScenario.StationToStationRelayAndLocalPylons);
      if (GUILayout.Button("4. Standard Baseline")) LoadScenario(PowerDemoScenario.StandardPowerBaseline);

      GUILayout.Space(8f);
      SimulationRunning = GUILayout.Toggle(SimulationRunning, "Simulation Running");
      LandVehicleDriving = GUILayout.Toggle(LandVehicleDriving, "LandVehicle Driving (Drains Eitr)");

      if (GUILayout.Button($"LandVehicle SharingMode: {LandVehicleSharingMode}"))
      {
        LandVehicleSharingMode = LandVehicleSharingMode == PowerSharingMode.Shared
          ? PowerSharingMode.VehicleInternalOnly
          : PowerSharingMode.Shared;
      }

      if (GUILayout.Button($"Zone B Tag Toggle (A={IsolatedNetworkATag}, B={IsolatedNetworkBTag})"))
      {
        IsolatedNetworkBTag = string.Equals(IsolatedNetworkBTag, IsolatedNetworkATag, StringComparison.OrdinalIgnoreCase)
          ? "BETA"
          : IsolatedNetworkATag;
      }

      GUILayout.Space(6f);
      GUILayout.Label($"Networks: {_networks.Count} | Last Tick Transfer Beams: {_lastVisualEventCount}");
      GUILayout.EndArea();
    }
  }
}
