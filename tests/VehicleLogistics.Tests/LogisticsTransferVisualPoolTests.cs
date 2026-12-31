using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations.Logistics;
using ValheimVehicles.Prefabs;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.Logistics;
using Zolantris.ModUtils;

namespace VehicleLogistics.Tests;

[TestFixture]
[NonParallelizable]
public class LogisticsTransferVisualPoolTests
{
  private sealed class TextMeshState
  {
    public string Text = string.Empty;
    public Color Color = Color.white;
    public int FontSize;
    public float CharacterSize;
    public TextAnchor Anchor;
    public TextAlignment Alignment;
  }

  private sealed class BeamControllerState
  {
    public EitrTransferBeamConfig? LastConfig;
    public int ApplyConfigCalls;
    public int SetPathCalls;
    public int RefreshPointsCalls;
    public int ApplyFadeCalls;
    public Vector3 LastStart;
    public Vector3 LastEnd;
    public float LastFadeTime = -1f;
    public Func<Vector3, Vector3, bool>? LastBlockedCallback;
  }

  private static readonly FieldInfo PoolInstanceField =
    typeof(LogisticsTransferVisualPool).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ManagerInstanceField =
    typeof(LogisticsManager).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo PlayerLocalField =
    typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo RaycastHitColliderField =
    AccessTools.Field(typeof(RaycastHit), "m_Collider")!;

  private static readonly Dictionary<TextMesh, TextMeshState> TextMeshStates = new();
  private static readonly Dictionary<EitrTransferBeamController, BeamControllerState> BeamStates = new();
  private static readonly Dictionary<int, Collider?> HitCollidersById = new();
  private static readonly List<string> ShaderFindCalls = new();

  private static Camera? _fakeMainCamera;
  private static RaycastHit[] _fakeRaycastHits = Array.Empty<RaycastHit>();
  private static bool _returnNullForCustomBeamShader;
  private static bool _managerResolveResult;
  private static Vector3 _managerSrcPos;
  private static Vector3 _managerDstPos;
  private static Transform? _managerSrcRoot;
  private static Transform? _managerDstRoot;

  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private LogisticsTransferVisualPool _pool = null!;
  private GameObject _poolGo = null!;
  private string _cfgPath = string.Empty;
  private Dictionary<string, ConfigEntryBase?> _prevConfigSnapshot = null!;
  private HashSet<string> _boundKeys = null!;
  private List<string> _prevBoundKeys = null!;
  private object? _prevPoolInstance;
  private object? _prevManagerInstance;
  private object? _prevPlayer;
  private Material? _prevBeamMaterial;
  private LayerMask _prevPhysicalMask;
  private LayerMask _prevRaftMask;

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harness.UseModule(new UnityMathAndHierarchyModule());
    _harness.UseModule(new UnityRenderingHarnessModule());
    _harness.Registry.TimeSeconds = 1f;
    _harness.Registry.DeltaTime = 0.1f;

    _harmony = new Harmony($"test.logisticstransferpool.{Guid.NewGuid():N}");

    TextMeshStates.Clear();
    BeamStates.Clear();
    HitCollidersById.Clear();
    ShaderFindCalls.Clear();
    _fakeMainCamera = null;
    _fakeRaycastHits = Array.Empty<RaycastHit>();
    _returnNullForCustomBeamShader = false;
    _managerResolveResult = false;
    _managerSrcPos = Vector3.zero;
    _managerDstPos = Vector3.zero;
    _managerSrcRoot = null;
    _managerDstRoot = null;

    _prevPoolInstance = PoolInstanceField.GetValue(null);
    _prevManagerInstance = ManagerInstanceField.GetValue(null);
    _prevPlayer = PlayerLocalField.GetValue(null);
    _prevBeamMaterial = LoadValheimVehicleAssets.EitrTransferBeamMaterial;
    _prevPhysicalMask = LayerHelpers.PhysicalLayerMask;
    _prevRaftMask = LayerHelpers.CustomRaftLayerMask;

    PoolInstanceField.SetValue(null, null);
    ManagerInstanceField.SetValue(null, null);
    PlayerLocalField.SetValue(null, null);
    LoadValheimVehicleAssets.EitrTransferBeamMaterial = null;
    LayerHelpers.PhysicalLayerMask = 1 << 10;
    LayerHelpers.CustomRaftLayerMask = 0;

    _prevConfigSnapshot = new Dictionary<string, ConfigEntryBase?>();
    foreach (var field in typeof(LogisticsConfig).GetFields(BindingFlags.Static | BindingFlags.Public))
    {
      if (typeof(ConfigEntryBase).IsAssignableFrom(field.FieldType))
      {
        _prevConfigSnapshot[field.Name] = (ConfigEntryBase?)field.GetValue(null);
      }
    }

    _cfgPath = Path.Combine(Path.GetTempPath(), $"vl_vpool_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_cfgPath, false) { SaveOnConfigSet = false };
    var boundKeysField = typeof(BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic)!;
    _boundKeys = (HashSet<string>)boundKeysField.GetValue(null)!;
    _prevBoundKeys = new List<string>(_boundKeys);
    _boundKeys.Clear();
    new LogisticsConfig().OnBindConfig(cfg);

    PatchBoundaries();

    _poolGo = new GameObject("LogisticsTransferVisualPoolHost");
    _pool = _poolGo.AddComponent<LogisticsTransferVisualPool>();
    InvokeLifecycle(_pool, "Awake");
  }

  [TearDown]
  public void TearDown()
  {
    InvokeLifecycle(_pool, "OnDestroy");

    PoolInstanceField.SetValue(null, _prevPoolInstance);
    ManagerInstanceField.SetValue(null, _prevManagerInstance);
    PlayerLocalField.SetValue(null, _prevPlayer);
    LoadValheimVehicleAssets.EitrTransferBeamMaterial = _prevBeamMaterial;
    LayerHelpers.PhysicalLayerMask = _prevPhysicalMask;
    LayerHelpers.CustomRaftLayerMask = _prevRaftMask;

    TextMeshStates.Clear();
    BeamStates.Clear();
    HitCollidersById.Clear();
    ShaderFindCalls.Clear();
    _fakeMainCamera = null;
    _fakeRaycastHits = Array.Empty<RaycastHit>();

    _boundKeys.Clear();
    foreach (var k in _prevBoundKeys) _boundKeys.Add(k);
    foreach (var kvp in _prevConfigSnapshot)
    {
      typeof(LogisticsConfig).GetField(kvp.Key, BindingFlags.Static | BindingFlags.Public)?.SetValue(null, kvp.Value);
    }
    if (!string.IsNullOrEmpty(_cfgPath) && File.Exists(_cfgPath))
    {
      File.Delete(_cfgPath);
    }

    _harmony.UnpatchAll(_harmony.Id);
    _harness.Dispose();
    EitrTransferBeamController.ResetRuntimeBeamRenderQueue();
  }

  private void PatchBoundaries()
  {
    TryPatch(
      AccessTools.PropertyGetter(typeof(Camera), nameof(Camera.main)),
      new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(Camera_GetMain)));
    TryPatch(
      AccessTools.Method(typeof(Shader), nameof(Shader.Find), new[] { typeof(string) }),
      new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(Shader_Find_Filter)));
    TryPatch(
      AccessTools.Method(typeof(Physics), nameof(Physics.RaycastNonAlloc),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit[]), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }),
      new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(Physics_RaycastNonAlloc)));
    TryPatch(
      AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.collider)),
      new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(RaycastHit_GetCollider)));

    TryPatch(
      AccessTools.Method(typeof(LogisticsManager), nameof(LogisticsManager.TryResolveConnectionPoint)),
      new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(Manager_TryResolveConnectionPoint)));

    // TextMesh properties
    TryPatch(AccessTools.PropertyGetter(typeof(TextMesh), nameof(TextMesh.text)), new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(TM_GetText)));
    TryPatch(AccessTools.PropertySetter(typeof(TextMesh), nameof(TextMesh.text)), new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(TM_SetText)));
    TryPatch(AccessTools.PropertyGetter(typeof(TextMesh), nameof(TextMesh.color)), new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(TM_GetColor)));
    TryPatch(AccessTools.PropertySetter(typeof(TextMesh), nameof(TextMesh.color)), new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(TM_SetColor)));
    TryPatch(AccessTools.PropertySetter(typeof(TextMesh), nameof(TextMesh.fontSize)), new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(TM_SetFontSize)));
    TryPatch(AccessTools.PropertySetter(typeof(TextMesh), nameof(TextMesh.characterSize)), new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(TM_SetCharacterSize)));
    TryPatch(AccessTools.PropertySetter(typeof(TextMesh), nameof(TextMesh.anchor)), new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(TM_SetAnchor)));
    TryPatch(AccessTools.PropertySetter(typeof(TextMesh), nameof(TextMesh.alignment)), new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(TM_SetAlignment)));

    // EitrTransferBeamController boundary (its own class carries [ExcludeFromCodeCoverage])
    TryPatch(
      AccessTools.Method(typeof(EitrTransferBeamController), nameof(EitrTransferBeamController.Initialize)),
      new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(Beam_Initialize)));
    TryPatch(
      AccessTools.Method(typeof(EitrTransferBeamController), nameof(EitrTransferBeamController.ApplyConfig)),
      new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(Beam_ApplyConfig)));
    TryPatch(
      AccessTools.Method(typeof(EitrTransferBeamController), nameof(EitrTransferBeamController.SetPath)),
      new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(Beam_SetPath)));
    TryPatch(
      AccessTools.Method(typeof(EitrTransferBeamController), nameof(EitrTransferBeamController.RefreshPoints)),
      new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(Beam_RefreshPoints)));
    TryPatch(
      AccessTools.Method(typeof(EitrTransferBeamController), nameof(EitrTransferBeamController.ApplyFade)),
      new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(Beam_ApplyFade)));
    TryPatch(
      AccessTools.Method(typeof(EitrTransferBeamController), nameof(EitrTransferBeamController.GetMidpoint)),
      new HarmonyMethod(typeof(LogisticsTransferVisualPoolTests), nameof(Beam_GetMidpoint)));
  }

  private void TryPatch(MethodBase? target, HarmonyMethod prefix)
  {
    if (target != null)
    {
      _harmony.Patch(target, prefix: prefix);
    }
  }

  private static TextMeshState GetTm(TextMesh tm)
  {
    if (!TextMeshStates.TryGetValue(tm, out var state))
    {
      state = new TextMeshState();
      TextMeshStates[tm] = state;
    }
    return state;
  }

  private static BeamControllerState GetBeam(EitrTransferBeamController ctrl)
  {
    if (!BeamStates.TryGetValue(ctrl, out var state))
    {
      state = new BeamControllerState();
      BeamStates[ctrl] = state;
    }
    return state;
  }

  private static bool Camera_GetMain(ref Camera? __result) { __result = _fakeMainCamera; return false; }

  [HarmonyPriority(Priority.First)]
  private static bool Shader_Find_Filter(string name, ref Shader? __result)
  {
    ShaderFindCalls.Add(name);
    if (_returnNullForCustomBeamShader && name == "Custom/EitrTransferBeam")
    {
      __result = null;
      return false;
    }
    return true;
  }

  private static bool Physics_RaycastNonAlloc(RaycastHit[] results, ref int __result)
  {
    var count = Math.Min(_fakeRaycastHits.Length, results.Length);
    for (var i = 0; i < count; i++)
    {
      results[i] = _fakeRaycastHits[i];
    }
    __result = count;
    return false;
  }

  private static bool RaycastHit_GetCollider(ref RaycastHit __instance, ref Collider? __result)
  {
    var id = (int)RaycastHitColliderField.GetValue(__instance)!;
    HitCollidersById.TryGetValue(id, out __result);
    return false;
  }

  private static bool Manager_TryResolveConnectionPoint(
    Vector3 approxWorldPos,
    out Vector3 connectionPointPos,
    out Transform? crateRoot,
    ref bool __result)
  {
    if (_managerResolveResult)
    {
      var isFirst = approxWorldPos.sqrMagnitude < 1f;
      connectionPointPos = isFirst ? _managerSrcPos : _managerDstPos;
      crateRoot = isFirst ? _managerSrcRoot : _managerDstRoot;
      __result = true;
      return false;
    }

    connectionPointPos = approxWorldPos + Vector3.up * 0.9f;
    crateRoot = null;
    __result = false;
    return false;
  }

  private static bool TM_GetText(TextMesh __instance, ref string __result) { __result = GetTm(__instance).Text; return false; }
  private static bool TM_SetText(TextMesh __instance, string value) { GetTm(__instance).Text = value; return false; }
  private static bool TM_GetColor(TextMesh __instance, ref Color __result) { __result = GetTm(__instance).Color; return false; }
  private static bool TM_SetColor(TextMesh __instance, Color value) { GetTm(__instance).Color = value; return false; }
  private static bool TM_SetFontSize(TextMesh __instance, int value) { GetTm(__instance).FontSize = value; return false; }
  private static bool TM_SetCharacterSize(TextMesh __instance, float value) { GetTm(__instance).CharacterSize = value; return false; }
  private static bool TM_SetAnchor(TextMesh __instance, TextAnchor value) { GetTm(__instance).Anchor = value; return false; }
  private static bool TM_SetAlignment(TextMesh __instance, TextAlignment value) { GetTm(__instance).Alignment = value; return false; }

  private static bool Beam_Initialize(EitrTransferBeamController __instance)
  {
    GetBeam(__instance);
    return false;
  }

  private static bool Beam_ApplyConfig(EitrTransferBeamController __instance, EitrTransferBeamConfig? config)
  {
    var state = GetBeam(__instance);
    state.ApplyConfigCalls++;
    state.LastConfig = config != null ? config.Clone() : EitrTransferBeamConfig.CreateDefault();
    __instance.Config = state.LastConfig;
    return false;
  }

  private static bool Beam_SetPath(
    EitrTransferBeamController __instance,
    Vector3 start,
    Vector3 end,
    Func<Vector3, Vector3, bool>? isSegmentBlocked)
  {
    var state = GetBeam(__instance);
    state.SetPathCalls++;
    state.LastStart = start;
    state.LastEnd = end;
    state.LastBlockedCallback = isSegmentBlocked;
    return false;
  }

  private static bool Beam_RefreshPoints(EitrTransferBeamController __instance)
  {
    GetBeam(__instance).RefreshPointsCalls++;
    return false;
  }

  private static bool Beam_ApplyFade(EitrTransferBeamController __instance, float normalizedTime)
  {
    var state = GetBeam(__instance);
    state.ApplyFadeCalls++;
    state.LastFadeTime = normalizedTime;
    return false;
  }

  private static bool Beam_GetMidpoint(EitrTransferBeamController __instance, ref Vector3 __result)
  {
    var state = GetBeam(__instance);
    __result = (state.LastStart + state.LastEnd) * 0.5f;
    return false;
  }

  private static void InvokeLifecycle(object component, string methodName)
  {
    component.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(component, null);
  }

  private Player PlaceLocalPlayer(Vector3 position)
  {
    var pGo = new GameObject("LocalPlayer");
    pGo.transform.position = position;
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(pGo, player);
    PlayerLocalField.SetValue(null, player);
    return player;
  }

  private static RaycastHit MakeHit(int colliderId, Collider? collider)
  {
    object boxed = default(RaycastHit);
    RaycastHitColliderField.SetValue(boxed, colliderId);
    HitCollidersById[colliderId] = collider;
    return (RaycastHit)boxed;
  }

  private static LogisticsTransferVisualEvent MakeEvent(Vector3 from, Vector3 to, string item = "Wood", int count = 10)
  {
    return new LogisticsTransferVisualEvent(from, to, item, count, LogisticsCrateRole.Supply, LogisticsCrateRole.Demand);
  }

  [Test]
  public void AwakeAndOnDestroy_EnforcesSingletonAndCleansUpPooledBeams()
  {
    Assert.That(LogisticsTransferVisualPool.Instance, Is.SameAs(_pool));

    var dupGo = new GameObject("DuplicatePool");
    var dup = dupGo.AddComponent<LogisticsTransferVisualPool>();
    InvokeLifecycle(dup, "Awake");
    Assert.That(LogisticsTransferVisualPool.Instance, Is.SameAs(_pool));

    // Destroying duplicate does not clear primary singleton
    InvokeLifecycle(dup, "OnDestroy");
    Assert.That(LogisticsTransferVisualPool.Instance, Is.SameAs(_pool));

    // Spawn a beam, then destroy primary -> clears Instance and destroys pooled root
    PlaceLocalPlayer(Vector3.zero);
    _pool.EnqueueVisualEvents(new[] { MakeEvent(Vector3.zero, new Vector3(4f, 0f, 0f)) });
    Assert.That(_poolGo.transform.childCount, Is.EqualTo(1));
    var beamRoot = _poolGo.transform.GetChild(0).gameObject;

    InvokeLifecycle(_pool, "OnDestroy");
    Assert.Multiple(() =>
    {
      Assert.That(LogisticsTransferVisualPool.Instance, Is.Null);
      Assert.That(beamRoot == null, Is.True);
    });
  }

  [Test]
  public void EnqueueVisualEvents_GuardsNullEmptyDisabledMissingPlayerAndRadius()
  {
    _pool.EnqueueVisualEvents(null!);
    _pool.EnqueueVisualEvents(Array.Empty<LogisticsTransferVisualEvent>());
    Assert.That(_poolGo.transform.childCount, Is.EqualTo(0));

    PlaceLocalPlayer(Vector3.zero);
    LogisticsConfig.EnableTransferVisuals.Value = false;
    _pool.EnqueueVisualEvents(new[] { MakeEvent(Vector3.zero, Vector3.right * 4f) });
    Assert.That(_poolGo.transform.childCount, Is.EqualTo(0));

    LogisticsConfig.EnableTransferVisuals.Value = true;
    LogisticsConfig.EnableEitrTransferBeams.Value = false;
    _pool.EnqueueVisualEvents(new[] { MakeEvent(Vector3.zero, Vector3.right * 4f) });
    Assert.That(_poolGo.transform.childCount, Is.EqualTo(0));

    LogisticsConfig.EnableEitrTransferBeams.Value = true;
    PlayerLocalField.SetValue(null, null);
    _pool.EnqueueVisualEvents(new[] { MakeEvent(Vector3.zero, Vector3.right * 4f) });
    Assert.That(_poolGo.transform.childCount, Is.EqualTo(0));

    PlaceLocalPlayer(Vector3.zero);
    LogisticsConfig.VisualRenderRadius.Value = 10f;
    _pool.EnqueueVisualEvents(new[] { MakeEvent(new Vector3(50f, 0f, 0f), new Vector3(52f, 0f, 0f)) });
    Assert.That(_poolGo.transform.childCount, Is.EqualTo(0));
  }

  [Test]
  public void EnqueueVisualEvents_WithoutManager_AppliesConfigFallbackOffsetAndDebugLabel()
  {
    PlaceLocalPlayer(Vector3.zero);
    LogisticsConfig.EnableTransferDebugLabels.Value = true;
    LogisticsConfig.EitrTransferBeamWidthScale.Value = 2.0f;
    LogisticsConfig.EitrTransferBeamOpacity.Value = 0.6f;
    LogisticsConfig.EitrTransferBeamIntensity.Value = 2.5f;
    LogisticsConfig.EitrTransferBeamVerticalOffset.Value = 1.25f;
    var customColor = new Color(0.1f, 0.9f, 0.4f, 0.8f);
    LogisticsConfig.EitrTransferBeamColor.Value = customColor;

    var defaultCfg = EitrTransferBeamConfig.CreateDefault();
    _pool.EnqueueVisualEvents(new[] { MakeEvent(new Vector3(0f, 0f, 0f), new Vector3(4f, 0f, 0f), "Iron", 15) });

    Assert.That(_poolGo.transform.childCount, Is.EqualTo(1));
    var beamRoot = _poolGo.transform.GetChild(0).gameObject;
    var ctrl = beamRoot.GetComponent<EitrTransferBeamController>();
    var state = GetBeam(ctrl);
    var labelGo = beamRoot.transform.Find("DebugLabel")!.gameObject;
    var tmState = GetTm(labelGo.GetComponent<TextMesh>());

    Assert.Multiple(() =>
    {
      Assert.That(beamRoot.activeSelf, Is.True);
      Assert.That(state.LastStart, Is.EqualTo(new Vector3(0f, 0.9f, 0f)));
      Assert.That(state.LastEnd, Is.EqualTo(new Vector3(4f, 0.9f, 0f)));
      Assert.That(state.LastConfig!.StartWidth, Is.EqualTo(defaultCfg.StartWidth * 2.0f).Within(1e-4f));
      Assert.That(state.LastConfig.EndWidth, Is.EqualTo(defaultCfg.EndWidth * 2.0f).Within(1e-4f));
      Assert.That(state.LastConfig.CoreOpacity, Is.EqualTo(0.6f).Within(1e-4f));
      Assert.That(state.LastConfig.Intensity, Is.EqualTo(2.5f).Within(1e-4f));
      Assert.That(state.LastConfig.VerticalOffset, Is.EqualTo(1.25f).Within(1e-4f));
      Assert.That(state.LastConfig.Color, Is.EqualTo(customColor));
      Assert.That(state.LastFadeTime, Is.EqualTo(0f));
      Assert.That(labelGo.activeSelf, Is.True);
      Assert.That(tmState.Text, Is.EqualTo("+15 Iron"));
      Assert.That(tmState.Color, Is.EqualTo(customColor));
      Assert.That(labelGo.transform.position, Is.EqualTo(new Vector3(2f, 1.25f, 0f)));
    });
  }

  [Test]
  public void EnqueueVisualEvents_WithManagerAndObstacleCallback_IgnoresSelfAndDetectsBlockers()
  {
    PlaceLocalPlayer(Vector3.zero);
    var manager = (LogisticsManager)RuntimeHelpers.GetUninitializedObject(typeof(LogisticsManager));
    ManagerInstanceField.SetValue(null, manager);

    var srcRoot = new GameObject("SrcCrate");
    var srcChild = new GameObject("SrcChild");
    srcChild.transform.SetParent(srcRoot.transform, false);
    var srcCol = srcChild.AddComponent<BoxCollider>();

    var dstRoot = new GameObject("DstCrate");
    var dstChild = new GameObject("DstChild");
    dstChild.transform.SetParent(dstRoot.transform, false);
    var dstCol = dstChild.AddComponent<BoxCollider>();

    var wallGo = new GameObject("Wall");
    var wallCol = wallGo.AddComponent<BoxCollider>();

    _managerResolveResult = true;
    _managerSrcPos = new Vector3(0f, 2f, 0f);
    _managerDstPos = new Vector3(6f, 2f, 0f);
    _managerSrcRoot = srcRoot.transform;
    _managerDstRoot = dstRoot.transform;

    _pool.EnqueueVisualEvents(new[] { MakeEvent(Vector3.zero, new Vector3(6f, 0f, 0f)) });
    var ctrl = _poolGo.transform.GetChild(0).GetComponent<EitrTransferBeamController>();
    var state = GetBeam(ctrl);
    Assert.That(state.LastStart, Is.EqualTo(_managerSrcPos));
    Assert.That(state.LastEnd, Is.EqualTo(_managerDstPos));

    // Call the private obstacle callback directly via the captured delegate
    var isBlocked = state.LastBlockedCallback!;
    Assert.That(isBlocked, Is.Not.Null);

    // Distance < 0.01f -> false
    Assert.That(isBlocked(Vector3.zero, new Vector3(0.005f, 0f, 0f)), Is.False);

    // Restore ignored roots temporarily by re-testing via reflection field set
    var srcField = typeof(LogisticsTransferVisualPool).GetField("_currentIgnoredSrcRoot", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var dstField = typeof(LogisticsTransferVisualPool).GetField("_currentIgnoredDstRoot", BindingFlags.Instance | BindingFlags.NonPublic)!;
    srcField.SetValue(_pool, srcRoot.transform);
    dstField.SetValue(_pool, dstRoot.transform);

    // Null collider, src child, dst child -> all ignored
    _fakeRaycastHits = new[] { MakeHit(1, null), MakeHit(2, srcCol), MakeHit(3, dstCol) };
    Assert.That(isBlocked(Vector3.zero, Vector3.right * 6f), Is.False);

    // Unrelated wall collider -> blocked
    _fakeRaycastHits = new[] { MakeHit(4, wallCol) };
    Assert.That(isBlocked(Vector3.zero, Vector3.right * 6f), Is.True);

    // Zero obstacle mask -> false
    var maskField = typeof(LogisticsTransferVisualPool).GetField("_currentObstacleMask", BindingFlags.Instance | BindingFlags.NonPublic)!;
    maskField.SetValue(_pool, 0);
    Assert.That(isBlocked(Vector3.zero, Vector3.right * 6f), Is.False);
  }

  [Test]
  public void EnqueueVisualEvents_EnforcesMaxPoolAndReusesDeactivatedSlots()
  {
    PlaceLocalPlayer(Vector3.zero);
    LogisticsConfig.MaxConcurrentTransferVisuals.Value = 4;

    var events = new[]
    {
      MakeEvent(Vector3.zero, Vector3.right * 2f),
      MakeEvent(Vector3.zero, Vector3.right * 3f),
      MakeEvent(Vector3.zero, Vector3.right * 4f),
      MakeEvent(Vector3.zero, Vector3.right * 5f),
      MakeEvent(Vector3.zero, Vector3.right * 6f),
      MakeEvent(Vector3.zero, Vector3.right * 7f)
    };
    _pool.EnqueueVisualEvents(events);
    Assert.That(_poolGo.transform.childCount, Is.EqualTo(4));

    // Expire all active beams via Update
    _harness.Registry.DeltaTime = 100f;
    InvokeLifecycle(_pool, "Update");
    for (var i = 0; i < 4; i++)
    {
      Assert.That(_poolGo.transform.GetChild(i).gameObject.activeSelf, Is.False);
    }

    // Re-enqueue reuses existing pooled slots without allocating new children
    _pool.EnqueueVisualEvents(new[] { MakeEvent(Vector3.zero, Vector3.right * 2f) });
    Assert.Multiple(() =>
    {
      Assert.That(_poolGo.transform.childCount, Is.EqualTo(4));
      Assert.That(_poolGo.transform.GetChild(0).gameObject.activeSelf, Is.True);
    });
  }

  [Test]
  public void SpawnCollectorPullBeam_GuardsConfigRadiusPoolAndClampsDurationAndLabel()
  {
    // Disabled / missing player / out of radius guards
    PlaceLocalPlayer(Vector3.zero);
    LogisticsConfig.EnableTransferVisuals.Value = false;
    _pool.SpawnCollectorPullBeam(Vector3.zero, Vector3.right * 2f, "+5 Wood", 0.5f);
    Assert.That(_poolGo.transform.childCount, Is.EqualTo(0));

    LogisticsConfig.EnableTransferVisuals.Value = true;
    LogisticsConfig.EnableEitrTransferBeams.Value = false;
    _pool.SpawnCollectorPullBeam(Vector3.zero, Vector3.right * 2f, "+5 Wood", 0.5f);
    Assert.That(_poolGo.transform.childCount, Is.EqualTo(0));

    LogisticsConfig.EnableEitrTransferBeams.Value = true;
    PlayerLocalField.SetValue(null, null);
    _pool.SpawnCollectorPullBeam(Vector3.zero, Vector3.right * 2f, "+5 Wood", 0.5f);
    Assert.That(_poolGo.transform.childCount, Is.EqualTo(0));

    PlaceLocalPlayer(Vector3.zero);
    LogisticsConfig.VisualRenderRadius.Value = 10f;
    _pool.SpawnCollectorPullBeam(new Vector3(20f, 0f, 0f), new Vector3(22f, 0f, 0f), "+5 Wood", 0.5f);
    Assert.That(_poolGo.transform.childCount, Is.EqualTo(0));

    // Valid spawn with debug labels enabled & clamped very short duration
    LogisticsConfig.EnableTransferDebugLabels.Value = true;
    _pool.SpawnCollectorPullBeam(new Vector3(0f, 1f, 0f), new Vector3(4f, 1f, 0f), "+5 Wood", 0.01f);
    var root0 = _poolGo.transform.GetChild(0).gameObject;
    var state0 = GetBeam(root0.GetComponent<EitrTransferBeamController>());
    var label0 = root0.transform.Find("DebugLabel")!.gameObject;
    Assert.Multiple(() =>
    {
      Assert.That(state0.LastConfig!.Duration, Is.EqualTo(LogisticsVacuumPlanner.MinPullDurationSeconds).Within(1e-4f));
      Assert.That(label0.activeSelf, Is.True);
      Assert.That(GetTm(label0.GetComponent<TextMesh>()).Text, Is.EqualTo("+5 Wood"));
    });

    // Empty label keeps DebugLabel hidden even when EnableTransferDebugLabels is true
    _pool.SpawnCollectorPullBeam(new Vector3(0f, 1f, 0f), new Vector3(3f, 1f, 0f), string.Empty, 99f);
    var root1 = _poolGo.transform.GetChild(1).gameObject;
    var state1 = GetBeam(root1.GetComponent<EitrTransferBeamController>());
    var label1 = root1.transform.Find("DebugLabel")!.gameObject;
    Assert.Multiple(() =>
    {
      Assert.That(state1.LastConfig!.Duration, Is.EqualTo(LogisticsVacuumPlanner.MaxPullDurationSeconds).Within(1e-4f));
      Assert.That(label1.activeSelf, Is.False);
    });

    // Pool full returns early without creating beyond maxPool
    LogisticsConfig.MaxConcurrentTransferVisuals.Value = 4;
    _pool.SpawnCollectorPullBeam(Vector3.zero, Vector3.right, "+1 Wood", 1f);
    _pool.SpawnCollectorPullBeam(Vector3.zero, Vector3.right, "+1 Wood", 1f);
    _pool.SpawnCollectorPullBeam(Vector3.zero, Vector3.right, "+1 Wood", 1f);
    Assert.That(_poolGo.transform.childCount, Is.EqualTo(4));
  }

  [Test]
  public void Update_AdvancesStaticAndDynamicBeamsBillboardsLabelsAndDeactivatesWhenDisabled()
  {
    // Empty pool early return
    Assert.DoesNotThrow(() => InvokeLifecycle(_pool, "Update"));

    PlaceLocalPlayer(Vector3.zero);
    LogisticsConfig.EnableTransferDebugLabels.Value = true;

    var camGo = new GameObject("MainCamera");
    camGo.transform.rotation = Quaternion.Euler(10f, 45f, 0f);
    _fakeMainCamera = camGo.AddComponent<Camera>();

    // Static beam (slot 0) and dynamic pull beam (slot 1)
    _pool.EnqueueVisualEvents(new[] { MakeEvent(Vector3.zero, new Vector3(4f, 0f, 0f), "Wood", 5) });
    _pool.SpawnCollectorPullBeam(new Vector3(0f, 1f, 0f), new Vector3(4f, 1f, 0f), "+3 Iron", 1.0f);

    var staticRoot = _poolGo.transform.GetChild(0).gameObject;
    var staticState = GetBeam(staticRoot.GetComponent<EitrTransferBeamController>());
    var staticLabel = staticRoot.transform.Find("DebugLabel")!.gameObject;

    var dynRoot = _poolGo.transform.GetChild(1).gameObject;
    var dynState = GetBeam(dynRoot.GetComponent<EitrTransferBeamController>());
    var initialSetPathCalls = dynState.SetPathCalls;

    // Advance mid-way (exceeds default jitter refresh interval)
    _harness.Registry.DeltaTime = 0.25f;
    InvokeLifecycle(_pool, "Update");

    Assert.Multiple(() =>
    {
      Assert.That(staticState.RefreshPointsCalls, Is.GreaterThanOrEqualTo(1));
      Assert.That(staticState.ApplyFadeCalls, Is.GreaterThanOrEqualTo(2));
      Assert.That(staticLabel.transform.rotation, Is.EqualTo(camGo.transform.rotation));
      Assert.That(dynState.SetPathCalls, Is.EqualTo(initialSetPathCalls + 1));
      Assert.That(dynState.LastEnd.y, Is.GreaterThan(1f)); // sinusoidal arc lift
    });

    // Disabling beams mid-flight immediately deactivates active slots
    LogisticsConfig.EnableEitrTransferBeams.Value = false;
    InvokeLifecycle(_pool, "Update");
    Assert.Multiple(() =>
    {
      Assert.That(staticRoot.activeSelf, Is.False);
      Assert.That(dynRoot.activeSelf, Is.False);
    });
  }

  [Test]
  public void GetOrCreateBeamMaterial_UsesAssetMaterialCachesAndFallsBackToSpritesDefault()
  {
    PlaceLocalPlayer(Vector3.zero);

    // Asset material already at DefaultBeamRenderQueue (3001) is reused directly and cached
    var assetMat = new Material(Shader.Find("Sprites/Default"))
    {
      renderQueue = EitrTransferBeamController.DefaultBeamRenderQueue
    };
    LoadValheimVehicleAssets.EitrTransferBeamMaterial = assetMat;
    _pool.EnqueueVisualEvents(new[] { MakeEvent(Vector3.zero, Vector3.right * 2f) });
    var sharedField = typeof(LogisticsTransferVisualPool).GetField("_sharedBeamMaterial", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var ownedField = typeof(LogisticsTransferVisualPool).GetField("_ownedBeamMaterial", BindingFlags.Instance | BindingFlags.NonPublic)!;
    Assert.Multiple(() =>
    {
      Assert.That(sharedField.GetValue(_pool), Is.SameAs(assetMat));
      Assert.That(((Material)sharedField.GetValue(_pool)!).renderQueue, Is.EqualTo(3001));
      Assert.That(ownedField.GetValue(_pool), Is.Null);
    });

    // Live runtime queue update propagates immediately to reused shared material
    EitrTransferBeamController.SetRuntimeBeamRenderQueue(3001);
    Assert.That(assetMat.renderQueue, Is.EqualTo(3001));
    EitrTransferBeamController.ResetRuntimeBeamRenderQueue();
    Assert.That(assetMat.renderQueue, Is.EqualTo(3001));

    // Asset material at stale queue (3500) is cloned and clamped to 3001, updates live, then destroyed on OnDestroy
    sharedField.SetValue(_pool, null);
    var staleMat = new Material(Shader.Find("Sprites/Default"))
    {
      renderQueue = 3500
    };
    LoadValheimVehicleAssets.EitrTransferBeamMaterial = staleMat;
    _pool.EnqueueVisualEvents(new[] { MakeEvent(Vector3.zero, Vector3.right * 2.5f) });
    var clonedMat = (Material)sharedField.GetValue(_pool)!;
    Assert.Multiple(() =>
    {
      Assert.That(clonedMat, Is.Not.Null);
      Assert.That(clonedMat, Is.Not.SameAs(staleMat));
      Assert.That(clonedMat.renderQueue, Is.EqualTo(3001));
      Assert.That(ownedField.GetValue(_pool), Is.SameAs(clonedMat));
    });

    EitrTransferBeamController.SetRuntimeBeamRenderQueue(3005);
    Assert.That(clonedMat.renderQueue, Is.EqualTo(3005));
    EitrTransferBeamController.ResetRuntimeBeamRenderQueue();
    Assert.That(clonedMat.renderQueue, Is.EqualTo(3001));

    InvokeLifecycle(_pool, "OnDestroy");
    Assert.Multiple(() =>
    {
      Assert.That(clonedMat == null, Is.True);
      Assert.That(ownedField.GetValue(_pool), Is.Null);
      Assert.That(sharedField.GetValue(_pool), Is.Null);
    });

    // Clear cache and force Custom/EitrTransferBeam shader lookup to return null -> falls back to Sprites/Default at 3001
    LoadValheimVehicleAssets.EitrTransferBeamMaterial = null;
    _returnNullForCustomBeamShader = true;
    ShaderFindCalls.Clear();

    _pool.EnqueueVisualEvents(new[] { MakeEvent(Vector3.zero, Vector3.right * 3f) });
    var fallbackMat = (Material)sharedField.GetValue(_pool)!;
    Assert.Multiple(() =>
    {
      Assert.That(ShaderFindCalls, Does.Contain("Custom/EitrTransferBeam"));
      Assert.That(ShaderFindCalls, Does.Contain("Sprites/Default"));
      Assert.That(fallbackMat, Is.Not.Null);
      Assert.That(fallbackMat.renderQueue, Is.EqualTo(3001));
    });
  }
}
