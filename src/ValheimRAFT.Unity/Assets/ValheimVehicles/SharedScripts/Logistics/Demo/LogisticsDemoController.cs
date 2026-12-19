using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.Logistics
{
  public enum LogisticsDemoScenario
  {
    SimpleSupplyToDemand = 0,
    SupplyBufferDemandChain = 1,
    ComplexMultiCrateNetwork = 2,
    CollectorVacuumToDemand = 3
  }

  /// <summary>
  /// Standalone Unity Editor demo harness for testing:
  /// 1. EitrTransferBeam size, shader properties, animation, and obstacle avoidance.
  /// 2. Singular and complex multi-crate Logistics transfers (Supply, Demand, Buffer, Collector).
  /// 3. Collector crate ground-item vacuuming with AllowAll / AllowList / ExcludeList filters.
  /// </summary>
  [ExcludeFromCodeCoverage]
  public class LogisticsDemoController : MonoBehaviour
  {
    [Header("Beam Material & Live Tuning")]
    public Material? BeamMaterial;
    public EitrTransferBeamConfig BeamConfig = EitrTransferBeamConfig.CreateDefault();
    public bool ContinuousBeamPreview;
    public bool EnableObstacleBetweenAnchors;

    [Header("Scenario & Vacuum Settings")]
    public LogisticsDemoScenario ActiveScenario = LogisticsDemoScenario.ComplexMultiCrateNetwork;
    public float VacuumRadius = 10f;
    public LogisticsPullFilterMode PullFilterMode = LogisticsPullFilterMode.AllowAll;
    public List<string> PullFilterItems = new() { "Wood", "Iron" };
    public float AutoTickInterval = 1.6f;
    public bool AutoTickEnabled = true;

    private sealed class DemoCrateNode
    {
      public string Id = string.Empty;
      public LogisticsContainerSnapshot Snapshot = null!;
      public GameObject Stand = null!;
      public TextMesh Label = null!;
    }

    private sealed class ActiveTransferBeam
    {
      public EitrTransferBeamController Controller = null!;
      public float Elapsed;
      public float Duration;
      public float JitterTimer;
    }

    private sealed class MockGroundItem
    {
      public string Id = string.Empty;
      public string PrefabName = string.Empty;
      public int Stack = 5;
      public GameObject Visual = null!;
      public bool BeingPulled;
      public float PullElapsed;
      public float PullDuration = 0.65f;
      public Vector3 PullStart;
      public Vector3 PullDest;
      public string TargetCollectorId = string.Empty;
      public EitrTransferBeamController? PullBeam;
    }

    private GameObject? _obstacleCube;
    private EitrTransferBeamController? _previewBeam;
    private float _previewJitterTimer;
    private float _tickTimer;
    private int _nextItemId = 1;
    private int _beamSeed = 1000;
    private string _statusLog = "Demo ready. Switch scenarios or tune beam sliders.";

    private readonly LogisticsTransferPlanner _transferPlanner = new();
    private readonly LogisticsSpatialGrid _spatialGrid = new();
    private readonly Dictionary<string, DemoCrateNode> _nodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LogisticsContainerSnapshot> _crates = new(StringComparer.Ordinal);
    private readonly List<LogisticsTransferOrder> _plannedOrders = new();
    private readonly List<VacuumPullOrder> _plannedPulls = new();
    private readonly List<ActiveTransferBeam> _activeTransferBeams = new();
    private readonly List<MockGroundItem> _groundItems = new();
    private readonly RaycastHit[] _rayHits = new RaycastHit[4];
    private readonly StringBuilder _labelSb = new(128);

    private static readonly string[] SampleItemNames = { "Wood", "Stone", "Iron", "CopperOre" };

    private void Start()
    {
      if (BeamConfig == null || BeamConfig.Color.a <= 0.001f || BeamConfig.Intensity <= 0.01f)
      {
        BeamConfig = EitrTransferBeamConfig.CreateDefault();
      }

      var ground = GameObject.Find("GroundPlane");
      if (ground != null)
      {
        var gr = ground.GetComponent<Renderer>();
        if (gr != null) gr.material.color = new Color(0.10f, 0.11f, 0.15f, 1f);
      }

      EnsureObstacle();
      LoadScenario(ActiveScenario);
      RebuildPreviewBeam();
    }

    private void Update()
    {
      var dt = Time.deltaTime;

      if (_obstacleCube != null && _obstacleCube.activeSelf != EnableObstacleBetweenAnchors)
      {
        _obstacleCube.SetActive(EnableObstacleBetweenAnchors);
      }

      UpdatePreviewBeam(dt);
      UpdateActiveTransferBeams(dt);
      UpdateActiveVacuumPulls(dt);
      UpdateCrateLabels();

      if (AutoTickEnabled)
      {
        _tickTimer += dt;
        if (_tickTimer >= Mathf.Max(0.4f, AutoTickInterval))
        {
          _tickTimer = 0f;
          StepVacuumTick();
          StepLogisticsTransferTick();
        }
      }
    }

    private void OnGUI()
    {
      GUILayout.BeginArea(new Rect(14, 14, 360, 740), "Logistics & EitrTransferBeam Demo", GUI.skin.window);

      GUILayout.Label($"Status: {_statusLog}");
      GUILayout.Space(4);

      GUILayout.Label($"--- Scenario: {ActiveScenario} ---");
      GUILayout.BeginHorizontal();
      if (GUILayout.Button("1: Supply->Demand")) LoadScenario(LogisticsDemoScenario.SimpleSupplyToDemand);
      if (GUILayout.Button("2: S->Buffer->D")) LoadScenario(LogisticsDemoScenario.SupplyBufferDemandChain);
      GUILayout.EndHorizontal();
      GUILayout.BeginHorizontal();
      if (GUILayout.Button("3: Complex Multi")) LoadScenario(LogisticsDemoScenario.ComplexMultiCrateNetwork);
      if (GUILayout.Button("4: Collector+Demand")) LoadScenario(LogisticsDemoScenario.CollectorVacuumToDemand);
      GUILayout.EndHorizontal();

      GUILayout.BeginHorizontal();
      if (GUILayout.Button("Restock Supplies")) RestockSupplies();
      if (GUILayout.Button("Scatter 6 Items")) ScatterGroundItems(6);
      GUILayout.EndHorizontal();

      GUILayout.BeginHorizontal();
      if (GUILayout.Button("Step Vacuum")) StepVacuumTick();
      if (GUILayout.Button("Step Transfers")) StepLogisticsTransferTick();
      GUILayout.EndHorizontal();

      GUILayout.Space(6);
      GUILayout.Label("--- Beam Geometry & Shader ---");
      BeamConfig.StartWidth = LabeledSlider("Start Width", BeamConfig.StartWidth, 0.05f, 3.0f);
      BeamConfig.EndWidth = LabeledSlider("End Width", BeamConfig.EndWidth, 0.05f, 3.0f);
      BeamConfig.Intensity = LabeledSlider("Intensity", BeamConfig.Intensity, 0.2f, 5.0f);
      BeamConfig.Contrast = LabeledSlider("Contrast", BeamConfig.Contrast, 0.2f, 4.0f);
      BeamConfig.RadialSoftness = LabeledSlider("Radial Softness", BeamConfig.RadialSoftness, 0.2f, 5.0f);
      BeamConfig.CoreOpacity = LabeledSlider("Core Opacity", BeamConfig.CoreOpacity, 0.05f, 1.0f);
      BeamConfig.PulseSpeed = LabeledSlider("Pulse Speed", BeamConfig.PulseSpeed, 0f, 10f);
      BeamConfig.ScrollSpeed.x = LabeledSlider("Scroll X", BeamConfig.ScrollSpeed.x, -10f, 10f);
      BeamConfig.JitterAmplitude = LabeledSlider("Jitter", BeamConfig.JitterAmplitude, 0f, 0.5f);
      BeamConfig.VerticalOffset = LabeledSlider("Vertical Stem", BeamConfig.VerticalOffset, 0f, 2f);

      GUILayout.BeginHorizontal();
      if (GUILayout.Button("Default")) BeamConfig = EitrTransferBeamConfig.CreateDefault();
      if (GUILayout.Button("Collector")) BeamConfig = EitrTransferBeamConfig.CreateCollectorPullPreset();
      if (GUILayout.Button("Scrapper")) BeamConfig = EitrTransferBeamConfig.CreateScrapperPreset();
      GUILayout.EndHorizontal();

      ContinuousBeamPreview = GUILayout.Toggle(ContinuousBeamPreview, "Continuous Beam Preview (First Pair)");
      EnableObstacleBetweenAnchors = GUILayout.Toggle(EnableObstacleBetweenAnchors, "Obstacle Wall (Test Detours)");
      AutoTickEnabled = GUILayout.Toggle(AutoTickEnabled, "Auto Tick Vacuum + Transfers");

      GUILayout.Space(6);
      GUILayout.Label($"--- Collector Pull Filter: {PullFilterMode} ---");
      GUILayout.BeginHorizontal();
      if (GUILayout.Button("AllowAll")) PullFilterMode = LogisticsPullFilterMode.AllowAll;
      if (GUILayout.Button("AllowList")) PullFilterMode = LogisticsPullFilterMode.AllowList;
      if (GUILayout.Button("ExcludeList")) PullFilterMode = LogisticsPullFilterMode.ExcludeList;
      GUILayout.EndHorizontal();

      if (GUILayout.Button("Log Beam Config to Console"))
      {
        Debug.Log($"[EitrTransferBeamConfig] StartWidth={BeamConfig.StartWidth:F2}, EndWidth={BeamConfig.EndWidth:F2}, " +
                  $"Intensity={BeamConfig.Intensity:F2}, Contrast={BeamConfig.Contrast:F2}, " +
                  $"RadialSoftness={BeamConfig.RadialSoftness:F2}, CoreOpacity={BeamConfig.CoreOpacity:F2}, " +
                  $"PulseSpeed={BeamConfig.PulseSpeed:F2}, ScrollX={BeamConfig.ScrollSpeed.x:F2}, " +
                  $"Jitter={BeamConfig.JitterAmplitude:F2}, VerticalOffset={BeamConfig.VerticalOffset:F2}");
        _statusLog = "Logged current beam config to Unity Console.";
      }

      GUILayout.EndArea();
    }

    public void LoadScenario(LogisticsDemoScenario scenario)
    {
      ActiveScenario = scenario;
      ClearSceneObjects();

      switch (scenario)
      {
        case LogisticsDemoScenario.SimpleSupplyToDemand:
          AddCrate("supply_1", LogisticsCrateRole.Supply, new Vector3(-5f, 0f, 0f),
            new[] { new LogisticsItemRule("Wood", 0), new LogisticsItemRule("Iron", 0) },
            new[] { new LogisticsSlotSnapshot("Wood", 50, 50), new LogisticsSlotSnapshot("Iron", 30, 30) });
          AddCrate("demand_1", LogisticsCrateRole.Demand, new Vector3(5f, 0f, 0f),
            new[] { new LogisticsItemRule("Wood", 200), new LogisticsItemRule("Iron", 200) });
          break;

        case LogisticsDemoScenario.SupplyBufferDemandChain:
          AddCrate("supply_1", LogisticsCrateRole.Supply, new Vector3(-7f, 0f, 0f),
            new[] { new LogisticsItemRule("Wood", 0), new LogisticsItemRule("Iron", 0) },
            new[] { new LogisticsSlotSnapshot("Wood", 50, 50), new LogisticsSlotSnapshot("Iron", 30, 30) });
          AddCrate("buffer_1", LogisticsCrateRole.Buffer, new Vector3(0f, 0f, 0f),
            new[] { new LogisticsItemRule("Wood", 100), new LogisticsItemRule("Iron", 100) });
          AddCrate("demand_1", LogisticsCrateRole.Demand, new Vector3(7f, 0f, 0f),
            new[] { new LogisticsItemRule("Wood", 200), new LogisticsItemRule("Iron", 200) });
          break;

        case LogisticsDemoScenario.ComplexMultiCrateNetwork:
          // 2 Supply + 1 Collector -> 2 Buffer -> 3 Demand (fan-out + fan-in)
          AddCrate("supply_1", LogisticsCrateRole.Supply, new Vector3(-7f, 0f, 4f),
            new[] { new LogisticsItemRule("Wood", 0), new LogisticsItemRule("Stone", 0) },
            new[] { new LogisticsSlotSnapshot("Wood", 50, 50), new LogisticsSlotSnapshot("Stone", 50, 50) });
          AddCrate("supply_2", LogisticsCrateRole.Supply, new Vector3(-7f, 0f, -4f),
            new[] { new LogisticsItemRule("Iron", 0), new LogisticsItemRule("CopperOre", 0) },
            new[] { new LogisticsSlotSnapshot("Iron", 30, 30), new LogisticsSlotSnapshot("CopperOre", 30, 30) });
          AddCrate("collector_1", LogisticsCrateRole.Collector, new Vector3(-2f, 0f, -6f),
            Array.Empty<LogisticsItemRule>());

          AddCrate("buffer_1", LogisticsCrateRole.Buffer, new Vector3(0f, 0f, 3f),
            new[] { new LogisticsItemRule("Wood", 100), new LogisticsItemRule("Iron", 100) });
          AddCrate("buffer_2", LogisticsCrateRole.Buffer, new Vector3(0f, 0f, -2f),
            new[] { new LogisticsItemRule("Stone", 100), new LogisticsItemRule("CopperOre", 100) });

          AddCrate("demand_1", LogisticsCrateRole.Demand, new Vector3(7f, 0f, 5f),
            new[] { new LogisticsItemRule("Wood", 200), new LogisticsItemRule("Iron", 200) });
          AddCrate("demand_2", LogisticsCrateRole.Demand, new Vector3(7f, 0f, 0f),
            new[] { new LogisticsItemRule("Wood", 200), new LogisticsItemRule("Stone", 200) });
          AddCrate("demand_3", LogisticsCrateRole.Demand, new Vector3(7f, 0f, -5f),
            new[] { new LogisticsItemRule("Iron", 200), new LogisticsItemRule("CopperOre", 200) });

          ScatterGroundItems(8);
          break;

        case LogisticsDemoScenario.CollectorVacuumToDemand:
          AddCrate("collector_1", LogisticsCrateRole.Collector, new Vector3(-3f, 0f, -2f),
            Array.Empty<LogisticsItemRule>());
          AddCrate("demand_1", LogisticsCrateRole.Demand, new Vector3(5f, 0f, 2f),
            new[]
            {
              new LogisticsItemRule("Wood", 200),
              new LogisticsItemRule("Stone", 200),
              new LogisticsItemRule("Iron", 200),
              new LogisticsItemRule("CopperOre", 200)
            });
          ScatterGroundItems(10);
          break;
      }

      _statusLog = $"Loaded scenario: {scenario} ({_nodes.Count} crates).";
    }

    public void RestockSupplies()
    {
      foreach (var node in _nodes.Values)
      {
        if (node.Snapshot.Settings.Role != LogisticsCrateRole.Supply) continue;
        node.Snapshot.Slots.Clear();
        for (var i = 0; i < node.Snapshot.Settings.ItemRules.Count; i++)
        {
          var r = node.Snapshot.Settings.ItemRules[i];
          node.Snapshot.Slots.Add(new LogisticsSlotSnapshot(r.ItemPrefabName, 40, 50));
        }
      }

      _statusLog = "Restocked all Supply crates.";
    }

    public void ScatterGroundItems(int count)
    {
      var collector = FindFirstCollector();
      var center = collector != null ? collector.Snapshot.Position : new Vector3(0f, 0f, -4f);

      for (var i = 0; i < count; i++)
      {
        var angle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
        var dist = UnityEngine.Random.Range(2.0f, Mathf.Max(2.5f, VacuumRadius - 1.5f));
        var pos = center + new Vector3(Mathf.Cos(angle) * dist, 0.25f, Mathf.Sin(angle) * dist);
        var itemName = SampleItemNames[UnityEngine.Random.Range(0, SampleItemNames.Length)];

        var visual = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        visual.name = $"MockItem_{itemName}_{_nextItemId}";
        visual.transform.SetParent(transform, false);
        visual.transform.position = pos;
        visual.transform.localScale = Vector3.one * 0.35f;
        var col = visual.GetComponent<Collider>();
        if (col != null) Destroy(col);

        _groundItems.Add(new MockGroundItem
        {
          Id = $"item_{_nextItemId++}",
          PrefabName = itemName,
          Stack = UnityEngine.Random.Range(4, 15),
          Visual = visual
        });
      }

      _statusLog = $"Scattered {count} ground items.";
    }

    public void StepVacuumTick()
    {
      var collectorNode = FindFirstCollector();
      if (collectorNode == null) return;

      var collector = collectorNode.Snapshot;
      collector.Settings.PullFilterMode = PullFilterMode;
      collector.Settings.PullFilterItems = new List<string>(PullFilterItems);
      collector.Settings.TransferRadiusOverride = VacuumRadius;

      var candidates = new List<GroundItemCandidate>(_groundItems.Count);
      for (var i = 0; i < _groundItems.Count; i++)
      {
        var item = _groundItems[i];
        if (item.BeingPulled || item.Visual == null) continue;
        candidates.Add(new GroundItemCandidate(item.Id, item.PrefabName, item.Stack, 50, item.Visual.transform.position));
      }

      LogisticsVacuumPlanner.PlanPulls(collector, candidates, LogisticsGlobalDefaults.CreateDefault(), _plannedPulls);
      if (_plannedPulls.Count == 0) return;

      var destPos = collector.Position + Vector3.up * 0.9f;
      for (var i = 0; i < _plannedPulls.Count; i++)
      {
        var order = _plannedPulls[i];
        var item = _groundItems.Find(x => x.Id == order.ItemId);
        if (item == null) continue;

        item.BeingPulled = true;
        item.PullElapsed = 0f;
        item.PullStart = item.Visual.transform.position;
        item.PullDest = destPos;
        item.TargetCollectorId = collector.CrateId;

        var beamGo = new GameObject($"Demo_PullBeam_{item.Id}");
        beamGo.transform.SetParent(transform, false);
        var beam = beamGo.AddComponent<EitrTransferBeamController>();
        beam.Config = BeamConfig.Clone();
        beam.Initialize(ResolveMaterial(), _beamSeed++);
        item.PullBeam = beam;

        AddItemsToSnapshot(collector, order.ItemPrefabName, order.PullCount, 50);
      }

      _statusLog = $"Collector pulling {_plannedPulls.Count} item(s) ({PullFilterMode}).";
    }

    public void StepLogisticsTransferTick()
    {
      if (_crates.Count < 2) return;

      _spatialGrid.Clear();
      foreach (var c in _crates.Values)
      {
        _spatialGrid.Upsert(c.CrateId, c.Position);
      }

      var defaults = LogisticsGlobalDefaults.CreateDefault();
      defaults.DefaultTransferIntervalSeconds = 0.25f;
      defaults.MinTransferIntervalSeconds = 0.25f;
      defaults.DefaultStacksPerTransfer = 2;

      _transferPlanner.PlanTransfers(
        _crates,
        _spatialGrid,
        defaults,
        Time.timeAsDouble,
        maxTransfersPerTick: 12,
        _plannedOrders);

      if (_plannedOrders.Count == 0) return;

      for (var i = 0; i < _plannedOrders.Count; i++)
      {
        var o = _plannedOrders[i];
        if (!_nodes.TryGetValue(o.SourceCrateId, out var srcNode) ||
            !_nodes.TryGetValue(o.DestCrateId, out var dstNode))
        {
          continue;
        }

        RemoveItemsFromSnapshot(srcNode.Snapshot, o.ItemPrefabName, o.Count);
        AddItemsToSnapshot(dstNode.Snapshot, o.ItemPrefabName, o.Count, o.MaxStackSize);

        SpawnTransferBeam(
          srcNode.Snapshot.Position + Vector3.up * 0.9f,
          dstNode.Snapshot.Position + Vector3.up * 0.9f);
      }

      _statusLog = $"Executed {_plannedOrders.Count} transfer(s) across {_nodes.Count} crates.";
    }

    private void SpawnTransferBeam(Vector3 start, Vector3 end)
    {
      var go = new GameObject($"Demo_TransferBeam_{_beamSeed}");
      go.transform.SetParent(transform, false);
      var controller = go.AddComponent<EitrTransferBeamController>();
      controller.Config = BeamConfig.Clone();
      controller.Initialize(ResolveMaterial(), _beamSeed++);
      controller.SetPath(start, end, IsSegmentBlocked, applyJitter: true);
      controller.ApplyFade(0f);

      _activeTransferBeams.Add(new ActiveTransferBeam
      {
        Controller = controller,
        Elapsed = 0f,
        Duration = controller.Config.Duration,
        JitterTimer = 0f
      });
    }

    private void UpdateActiveTransferBeams(float dt)
    {
      for (var i = _activeTransferBeams.Count - 1; i >= 0; i--)
      {
        var b = _activeTransferBeams[i];
        b.Elapsed += dt;
        var t = Mathf.Clamp01(b.Elapsed / Mathf.Max(0.05f, b.Duration));
        if (t >= 1f)
        {
          if (b.Controller != null) Destroy(b.Controller.gameObject);
          _activeTransferBeams.RemoveAt(i);
          continue;
        }

        b.JitterTimer += dt;
        if (b.JitterTimer >= b.Controller.Config.JitterRefreshInterval)
        {
          b.JitterTimer = 0f;
          b.Controller.RefreshPoints(applyJitter: true);
        }

        b.Controller.ApplyFade(t);
      }
    }

    private void UpdatePreviewBeam(float dt)
    {
      if (_previewBeam == null) return;
      if (!ContinuousBeamPreview || _nodes.Count < 2)
      {
        _previewBeam.gameObject.SetActive(false);
        return;
      }

      DemoCrateNode? first = null;
      DemoCrateNode? last = null;
      foreach (var n in _nodes.Values)
      {
        first ??= n;
        last = n;
      }

      if (first == null || last == null || first == last) return;

      _previewBeam.gameObject.SetActive(true);
      _previewBeam.ApplyConfig(BeamConfig);
      _previewJitterTimer += dt;
      if (_previewJitterTimer >= BeamConfig.JitterRefreshInterval)
      {
        _previewJitterTimer = 0f;
        _previewBeam.SetPath(
          first.Snapshot.Position + Vector3.up * 0.9f,
          last.Snapshot.Position + Vector3.up * 0.9f,
          IsSegmentBlocked,
          applyJitter: true);
      }
    }

    private void UpdateActiveVacuumPulls(float dt)
    {
      for (var i = _groundItems.Count - 1; i >= 0; i--)
      {
        var item = _groundItems[i];
        if (!item.BeingPulled) continue;

        item.PullElapsed += dt;
        var t = Mathf.Clamp01(item.PullElapsed / item.PullDuration);
        var ease = t * t * (3f - 2f * t);
        var pos = Vector3.Lerp(item.PullStart, item.PullDest, ease);
        pos.y += Mathf.Sin(t * Mathf.PI) * 0.9f;

        if (item.Visual != null)
        {
          item.Visual.transform.position = pos;
          item.Visual.transform.localScale = Vector3.one * Mathf.Lerp(0.35f, 0.08f, ease);
        }

        if (item.PullBeam != null)
        {
          item.PullBeam.ApplyConfig(BeamConfig);
          item.PullBeam.SetPath(item.PullDest, pos, isSegmentBlocked: null, applyJitter: true);
          item.PullBeam.ApplyFade(t);
        }

        if (t >= 1f)
        {
          if (item.Visual != null) Destroy(item.Visual);
          if (item.PullBeam != null) Destroy(item.PullBeam.gameObject);
          _groundItems.RemoveAt(i);
        }
      }
    }

    private void AddCrate(
      string id,
      LogisticsCrateRole role,
      Vector3 position,
      IReadOnlyList<LogisticsItemRule> rules,
      IReadOnlyList<LogisticsSlotSnapshot>? initialSlots = null)
    {
      var color = role switch
      {
        LogisticsCrateRole.Supply => new Color(0.95f, 0.62f, 0.15f),
        LogisticsCrateRole.Demand => new Color(0.18f, 0.78f, 0.95f),
        LogisticsCrateRole.Buffer => new Color(0.20f, 0.85f, 0.45f),
        LogisticsCrateRole.Collector => new Color(0.75f, 0.30f, 0.95f),
        _ => Color.white
      };

      var stand = GameObject.CreatePrimitive(PrimitiveType.Cube);
      stand.name = $"Demo_{role}_{id}";
      stand.transform.SetParent(transform, false);
      stand.transform.position = position + Vector3.up * 0.45f;
      stand.transform.localScale = new Vector3(1.25f, 0.9f, 0.9f);
      var r = stand.GetComponent<Renderer>();
      if (r != null) r.material.color = color;

      var labelGo = new GameObject("Label");
      labelGo.transform.SetParent(stand.transform, false);
      labelGo.transform.localPosition = new Vector3(0f, 1.35f, 0f);
      var tm = labelGo.AddComponent<TextMesh>();
      tm.fontSize = 26;
      tm.characterSize = 0.09f;
      tm.anchor = TextAnchor.LowerCenter;
      tm.alignment = TextAlignment.Center;
      tm.color = Color.white;

      var snapshot = new LogisticsContainerSnapshot
      {
        CrateId = id,
        Position = position,
        Width = 6,
        Height = 4,
        Settings = new LogisticsCrateSettings
        {
          Role = role,
          Enabled = true,
          ActAsSupplyCrate = true,
          TransferRadiusOverride = 20f,
          StacksPerTransferOverride = 2,
          ItemRules = new List<LogisticsItemRule>(rules)
        }
      };

      if (initialSlots != null)
      {
        for (var i = 0; i < initialSlots.Count; i++)
        {
          snapshot.Slots.Add(initialSlots[i]);
        }
      }

      var node = new DemoCrateNode
      {
        Id = id,
        Snapshot = snapshot,
        Stand = stand,
        Label = tm
      };
      _nodes[id] = node;
      _crates[id] = snapshot;
    }

    private void UpdateCrateLabels()
    {
      var cam = Camera.main;
      foreach (var node in _nodes.Values)
      {
        if (node.Label == null) continue;
        if (cam != null) node.Label.transform.rotation = cam.transform.rotation;

        _labelSb.Clear();
        _labelSb.Append(node.Snapshot.Settings.Role).Append(" (").Append(node.Id).Append(")\n");
        if (node.Snapshot.Slots.Count == 0)
        {
          _labelSb.Append("[Empty]");
        }
        else
        {
          for (var i = 0; i < node.Snapshot.Slots.Count; i++)
          {
            var s = node.Snapshot.Slots[i];
            if (i > 0) _labelSb.Append(" | ");
            _labelSb.Append(s.ItemPrefabName).Append(':').Append(s.Stack);
          }
        }
        node.Label.text = _labelSb.ToString();
      }
    }

    private void ClearSceneObjects()
    {
      foreach (var n in _nodes.Values)
      {
        if (n.Stand != null) Destroy(n.Stand);
      }
      _nodes.Clear();
      _crates.Clear();

      for (var i = 0; i < _activeTransferBeams.Count; i++)
      {
        if (_activeTransferBeams[i].Controller != null) Destroy(_activeTransferBeams[i].Controller.gameObject);
      }
      _activeTransferBeams.Clear();

      for (var i = 0; i < _groundItems.Count; i++)
      {
        if (_groundItems[i].Visual != null) Destroy(_groundItems[i].Visual);
        if (_groundItems[i].PullBeam != null) Destroy(_groundItems[i].PullBeam.gameObject);
      }
      _groundItems.Clear();
    }

    private DemoCrateNode? FindFirstCollector()
    {
      foreach (var n in _nodes.Values)
      {
        if (n.Snapshot.Settings.Role == LogisticsCrateRole.Collector) return n;
      }
      return null;
    }

    private static void AddItemsToSnapshot(LogisticsContainerSnapshot snapshot, string prefab, int count, int maxStack)
    {
      for (var i = 0; i < snapshot.Slots.Count; i++)
      {
        if (string.Equals(snapshot.Slots[i].ItemPrefabName, prefab, StringComparison.Ordinal))
        {
          var s = snapshot.Slots[i];
          snapshot.Slots[i] = new LogisticsSlotSnapshot(prefab, s.Stack + count, Math.Max(s.MaxStackSize, maxStack));
          return;
        }
      }
      snapshot.Slots.Add(new LogisticsSlotSnapshot(prefab, count, maxStack));
    }

    private static void RemoveItemsFromSnapshot(LogisticsContainerSnapshot snapshot, string prefab, int count)
    {
      var remaining = count;
      for (var i = snapshot.Slots.Count - 1; i >= 0 && remaining > 0; i--)
      {
        if (!string.Equals(snapshot.Slots[i].ItemPrefabName, prefab, StringComparison.Ordinal)) continue;
        var s = snapshot.Slots[i];
        var take = Math.Min(s.Stack, remaining);
        remaining -= take;
        if (s.Stack - take <= 0) snapshot.Slots.RemoveAt(i);
        else snapshot.Slots[i] = new LogisticsSlotSnapshot(prefab, s.Stack - take, s.MaxStackSize);
      }
    }

    private void EnsureObstacle()
    {
      if (_obstacleCube != null) return;
      _obstacleCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
      _obstacleCube.name = "Demo_ObstacleWall";
      _obstacleCube.transform.SetParent(transform, false);
      _obstacleCube.transform.position = new Vector3(0f, 1.5f, 0f);
      _obstacleCube.transform.localScale = new Vector3(0.6f, 3.0f, 3.0f);
      _obstacleCube.SetActive(EnableObstacleBetweenAnchors);
    }

    private void RebuildPreviewBeam()
    {
      var go = new GameObject("Demo_PreviewBeam");
      go.transform.SetParent(transform, false);
      _previewBeam = go.AddComponent<EitrTransferBeamController>();
      _previewBeam.Config = BeamConfig.Clone();
      _previewBeam.Initialize(ResolveMaterial(), 1337);
    }

    private bool IsSegmentBlocked(Vector3 a, Vector3 b)
    {
      if (!EnableObstacleBetweenAnchors || _obstacleCube == null) return false;
      var delta = b - a;
      var dist = delta.magnitude;
      if (dist < 0.01f) return false;
      var hits = Physics.RaycastNonAlloc(a, delta / dist, _rayHits, dist);
      for (var i = 0; i < hits; i++)
      {
        if (_rayHits[i].collider != null && _rayHits[i].collider.gameObject == _obstacleCube) return true;
      }
      return false;
    }

    private Material ResolveMaterial()
    {
      if (BeamMaterial != null) return BeamMaterial;
      var shader = Shader.Find("Custom/EitrTransferBeam") ?? Shader.Find("Sprites/Default");
      BeamMaterial = new Material(shader);
      return BeamMaterial;
    }

    private static float LabeledSlider(string label, float value, float min, float max)
    {
      GUILayout.BeginHorizontal();
      GUILayout.Label($"{label}: {value:F2}", GUILayout.Width(135));
      var next = GUILayout.HorizontalSlider(value, min, max);
      GUILayout.EndHorizontal();
      return next;
    }
  }
}
