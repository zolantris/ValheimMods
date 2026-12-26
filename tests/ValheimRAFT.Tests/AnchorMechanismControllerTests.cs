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
using ValheimVehicles.Components;
using ValheimVehicles.Constants;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Tests.RailSystem;
using ValheimRAFT.Integrations;

namespace ValheimRAFT.Tests;

[TestFixture]
[NonParallelizable]
public class AnchorMechanismControllerTests
{
  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo BaseAnchorRbField =
    typeof(AnchorMechanismController).GetField("anchorRb", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo BaseAnchorStartLocalPosField =
    typeof(AnchorMechanismController).GetField("anchorStartLocalPosition", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo BaseHoverFadeTextField =
    typeof(AnchorMechanismController).GetField("anchorStateFadeText", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo VehicleManagerIsLandField =
    typeof(VehicleManager).GetField("m_isLandVehicle", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo VehicleHasSyncedField =
    typeof(VehicleAnchorMechanismController).GetField("_hasSyncedAnchoredPosition", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly PropertyInfo BaseVehicleInitStateProp =
    typeof(VehiclePiecesController).GetProperty(nameof(VehiclePiecesController.BaseVehicleInitState), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private static readonly MethodInfo OnTransformParentChangedMethod =
    typeof(AnchorMechanismController).GetMethod("OnTransformParentChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly MethodInfo GuardAgainstAnchorSyncIssueMethod =
    typeof(AnchorMechanismController).GetMethod("GuardAgainstAnchorSyncIssue", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly int TerrainLayer = 11;
  private static readonly int UiLayer = 5;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _rbModule = null!;
  private Harmony _harmony = null!;
  private string _tempDir = string.Empty;
  private ConfigFile _tempConfig = null!;

  // Saved global state
  private float _prevHideAnchorTimer;
  private bool _prevHasAnchorTextHud;
  private List<AnchorMechanismController> _prevInstances = new();
  private ConfigEntry<bool>? _prevHudAnchorTextAbove;
  private ConfigEntry<int>? _prevHudAnchorTimerCfg;
  private ConfigEntry<int>? _prevHudAnchorSizeCfg;
  private ConfigEntry<VehiclePhysicsMode>? _prevDefaultPhysicsMode;

  // Per-test Harmony hook state
  private static int _sleepCallCount;
  private static readonly List<(MonoBehaviour Target, string MethodName, float Time, float RepeatRate)> InvokeDelayedCalls = new();
  private static readonly HashSet<KeyCode> PressedKeys = new();
  private static readonly Dictionary<int, bool> LineUseWorldSpace = new();
  private static readonly Dictionary<int, float> LineStartWidth = new();
  private static readonly Dictionary<int, float> LineEndWidth = new();
  private static readonly Dictionary<int, int> LinePositionCount = new();
  private static readonly Dictionary<int, Vector3[]> LinePositions = new();
  private static readonly HashSet<int> ValidNViewIds = new();
  private static readonly HashSet<int> OwnerNViewIds = new();
  private static readonly Dictionary<(ZDOID, int), Vector3> FakeZdoVec3s = new();
  private static readonly Dictionary<int, GameObject> CollisionGameObjects = new();
  private static ZoneSystem? _fakeZoneSystem;
  private static Func<Vector3, float> _groundHeightFunc = _ => 0f;
  private static bool _isVehicleFlying;
  private static readonly List<AnchorState> SentAnchorStates = new();
  private static uint _nextZdoId = 5000;

  private static Harmony? _staticCtorGuard;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    if (_staticCtorGuard != null) return;
    _staticCtorGuard = new Harmony("com.valheimraft.tests.anchor.static_guard");
    var skip = new HarmonyMethod(typeof(AnchorMechanismControllerTests), nameof(SkipNoOp));
    var csType = typeof(ServerSync.ConfigSync);
    var vcType = csType.Assembly.GetType("ServerSync.VersionCheck");
    if (vcType?.TypeInitializer != null)
      _staticCtorGuard.Patch(vcType.TypeInitializer, prefix: skip);
    if (csType.TypeInitializer != null)
      _staticCtorGuard.Patch(csType.TypeInitializer, prefix: skip);
    var csCtor = AccessTools.Constructor(csType, new[] { typeof(string) });
    if (csCtor != null)
      _staticCtorGuard.Patch(csCtor, prefix: skip);
    var isLockedSetter = AccessTools.PropertySetter(csType, nameof(ServerSync.ConfigSync.IsLocked));
    if (isLockedSetter != null)
      _staticCtorGuard.Patch(isLockedSetter, prefix: skip);
  }

  [OneTimeTearDown]
  public void OneTimeTearDown()
  {
    _staticCtorGuard?.UnpatchAll(_staticCtorGuard.Id);
    _staticCtorGuard = null;
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _rbModule = new RigidbodyHarnessModule();
    _unity.UseModule(_rbModule);
    _harmony = new Harmony($"com.valheimraft.tests.anchor.{Guid.NewGuid():N}");

    _tempDir = Path.Combine(Path.GetTempPath(), $"ValheimRaftAnchorTests_{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
    _tempConfig = new ConfigFile(Path.Combine(_tempDir, "anchor.cfg"), saveOnInit: false);

    _prevHideAnchorTimer = AnchorMechanismController.HideAnchorTimer;
    _prevHasAnchorTextHud = AnchorMechanismController.HasAnchorTextHud;
    _prevInstances = new List<AnchorMechanismController>(AnchorMechanismController.Instances);
    _prevHudAnchorTextAbove = HudConfig.HudAnchorTextAboveAnchors;
    _prevHudAnchorTimerCfg = HudConfig.HudAnchorMessageTimer;
    _prevHudAnchorSizeCfg = HudConfig.HudAnchorTextSize;
    _prevDefaultPhysicsMode = PropulsionConfig.DefaultPhysicsMode;

    AnchorMechanismController.Instances.Clear();
    _sleepCallCount = 0;
    InvokeDelayedCalls.Clear();
    PressedKeys.Clear();
    LineUseWorldSpace.Clear();
    LineStartWidth.Clear();
    LineEndWidth.Clear();
    LinePositionCount.Clear();
    LinePositions.Clear();
    ValidNViewIds.Clear();
    OwnerNViewIds.Clear();
    FakeZdoVec3s.Clear();
    CollisionGameObjects.Clear();
    _fakeZoneSystem = null;
    _groundHeightFunc = _ => 0f;
    _isVehicleFlying = false;
    SentAnchorStates.Clear();

    HudConfig.HudAnchorTextAboveAnchors = _tempConfig.Bind("Hud", "HudAnchorTextAboveAnchors", false);
    HudConfig.HudAnchorMessageTimer = _tempConfig.Bind("Hud", "HideAnchorStateMessageTimer", 12);
    HudConfig.HudAnchorTextSize = _tempConfig.Bind("Hud", "HudAnchorTextSize", 15);
    PropulsionConfig.DefaultPhysicsMode = _tempConfig.Bind("Propulsion", "DefaultPhysicsMode", VehiclePhysicsMode.ForceSyncedRigidbody);

    // Patch native Unity / Valheim integration boundaries only
    PatchPrefix(AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.Sleep)), nameof(Rigidbody_Sleep));
    PatchPrefix(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), nameof(Line_SetUseWorldSpace));
    PatchPrefix(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), nameof(Line_GetUseWorldSpace));
    PatchPrefix(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.startWidth)), nameof(Line_SetStartWidth));
    PatchPrefix(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.endWidth)), nameof(Line_SetEndWidth));
    PatchPrefix(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.positionCount)), nameof(Line_SetPositionCount));
    PatchPrefix(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.positionCount)), nameof(Line_GetPositionCount));
    PatchPrefix(AccessTools.Method(typeof(LineRenderer), nameof(LineRenderer.SetPositions), new[] { typeof(Vector3[]) }), nameof(Line_SetPositions));
    PatchPrefix(AccessTools.Method(typeof(HoverFadeText), nameof(HoverFadeText.Awake)), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.NameToLayer)), nameof(LayerMask_NameToLayer));
    var inputAsmPath = Path.Combine(AppContext.BaseDirectory, "UnityEngine.InputLegacyModule.dll");
    var inputAsm = File.Exists(inputAsmPath)
      ? Assembly.LoadFrom(inputAsmPath)
      : Assembly.Load("UnityEngine.InputLegacyModule");
    var inputType = inputAsm.GetType("UnityEngine.Input");
    Assert.That(inputType, Is.Not.Null, "UnityEngine.Input type not found");
    PatchPrefix(AccessTools.Method(inputType, "GetKeyDown", new[] { typeof(KeyCode) }), nameof(Input_GetKeyDown));
    var invokeDelayed = AccessTools.Method(typeof(MonoBehaviour), "InvokeDelayed", new[] { typeof(MonoBehaviour), typeof(string), typeof(float), typeof(float) });
    Assert.That(invokeDelayed, Is.Not.Null, "Harmony target missing for InvokeDelayed");
    _harmony.Patch(invokeDelayed, postfix: new HarmonyMethod(typeof(AnchorMechanismControllerTests), nameof(MonoBehaviour_InvokeDelayed_Postfix)));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.gameObject)), nameof(Collision_GetGameObject));
    PatchPrefix(AccessTools.PropertyGetter(typeof(ZoneSystem), nameof(ZoneSystem.instance)), nameof(ZoneSystem_GetInstance));
    PatchPrefix(AccessTools.Method(typeof(ZoneSystem), nameof(ZoneSystem.GetGroundHeight), new[] { typeof(Vector3) }), nameof(ZoneSystem_GetGroundHeight));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(ZNetView_IsValid));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)), nameof(ZNetView_IsOwner));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(Vector3) }), nameof(Zdo_SetVec3));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetVec3), new[] { typeof(int), typeof(Vector3) }), nameof(Zdo_GetVec3));
    var increaseRev = AccessTools.Method(typeof(ZDO), "IncreaseDataRevision");
    if (increaseRev != null) PatchPrefix(increaseRev, nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.Awake)), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "OnEnable"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.IsFlying)), nameof(VehicleMovement_IsFlying));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.SendSetAnchor)), nameof(VehicleMovement_SendSetAnchor));
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), "Awake"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), "OnEnable"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"), nameof(SkipNoOp));
  }

  [TearDown]
  public void TearDown()
  {
    try
    {
      AnchorMechanismController.HideAnchorTimer = _prevHideAnchorTimer;
      AnchorMechanismController.HasAnchorTextHud = _prevHasAnchorTextHud;
      AnchorMechanismController.Instances.Clear();
      AnchorMechanismController.Instances.AddRange(_prevInstances);
      HudConfig.HudAnchorTextAboveAnchors = _prevHudAnchorTextAbove!;
      HudConfig.HudAnchorMessageTimer = _prevHudAnchorTimerCfg!;
      HudConfig.HudAnchorTextSize = _prevHudAnchorSizeCfg!;
      PropulsionConfig.DefaultPhysicsMode = _prevDefaultPhysicsMode!;

      _sleepCallCount = 0;
      InvokeDelayedCalls.Clear();
      PressedKeys.Clear();
      LineUseWorldSpace.Clear();
      LineStartWidth.Clear();
      LineEndWidth.Clear();
      LinePositionCount.Clear();
      LinePositions.Clear();
      ValidNViewIds.Clear();
      OwnerNViewIds.Clear();
      FakeZdoVec3s.Clear();
      CollisionGameObjects.Clear();
      _fakeZoneSystem = null;
      _groundHeightFunc = _ => 0f;
      _isVehicleFlying = false;
      SentAnchorStates.Clear();
    }
    finally
    {
      _harmony.UnpatchAll(_harmony.Id);
      _unity.Dispose();
      if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
      {
        try { Directory.Delete(_tempDir, recursive: true); } catch { /* best-effort cleanup */ }
      }
    }
  }

  #region Harmony Stubs & Helpers

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Harmony target missing for prefix '{prefixName}'");
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(AnchorMechanismControllerTests), prefixName));
  }

  private static bool SkipNoOp() => false;

  private static bool Rigidbody_Sleep()
  {
    _sleepCallCount++;
    return false;
  }

  private static bool Line_SetUseWorldSpace(LineRenderer __instance, bool value)
  {
    LineUseWorldSpace[RuntimeHelpers.GetHashCode(__instance)] = value;
    return false;
  }

  private static bool Line_GetUseWorldSpace(LineRenderer __instance, ref bool __result)
  {
    __result = LineUseWorldSpace.TryGetValue(RuntimeHelpers.GetHashCode(__instance), out var v) && v;
    return false;
  }

  private static bool Line_SetStartWidth(LineRenderer __instance, float value)
  {
    LineStartWidth[RuntimeHelpers.GetHashCode(__instance)] = value;
    return false;
  }

  private static bool Line_SetEndWidth(LineRenderer __instance, float value)
  {
    LineEndWidth[RuntimeHelpers.GetHashCode(__instance)] = value;
    return false;
  }

  private static bool Line_SetPositionCount(LineRenderer __instance, int value)
  {
    LinePositionCount[RuntimeHelpers.GetHashCode(__instance)] = value;
    return false;
  }

  private static bool Line_GetPositionCount(LineRenderer __instance, ref int __result)
  {
    __result = LinePositionCount.TryGetValue(RuntimeHelpers.GetHashCode(__instance), out var v) ? v : 0;
    return false;
  }

  private static bool Line_SetPositions(LineRenderer __instance, Vector3[] positions)
  {
    LinePositions[RuntimeHelpers.GetHashCode(__instance)] = (Vector3[])positions.Clone();
    return false;
  }

  private static bool LayerMask_NameToLayer(string layerName, ref int __result)
  {
    __result = layerName switch
    {
      "terrain" => TerrainLayer,
      "UI" => UiLayer,
      _ => 0
    };
    return false;
  }

  private static bool Input_GetKeyDown(KeyCode key, ref bool __result)
  {
    __result = PressedKeys.Contains(key);
    return false;
  }

  private static void MonoBehaviour_InvokeDelayed_Postfix(MonoBehaviour self, string methodName, float time, float repeatRate)
  {
    InvokeDelayedCalls.Add((self, methodName, time, repeatRate));
  }

  private static bool Collision_GetGameObject(Collision __instance, ref GameObject __result)
  {
    CollisionGameObjects.TryGetValue(RuntimeHelpers.GetHashCode(__instance), out __result!);
    return false;
  }

  private static bool ZoneSystem_GetInstance(ref ZoneSystem? __result)
  {
    __result = _fakeZoneSystem;
    return false;
  }

  private static bool ZoneSystem_GetGroundHeight(Vector3 p, ref float __result)
  {
    __result = _groundHeightFunc(p);
    return false;
  }

  private static bool ZNetView_IsValid(ZNetView __instance, ref bool __result)
  {
    __result = ValidNViewIds.Contains(RuntimeHelpers.GetHashCode(__instance));
    return false;
  }

  private static bool ZNetView_IsOwner(ZNetView __instance, ref bool __result)
  {
    __result = OwnerNViewIds.Contains(RuntimeHelpers.GetHashCode(__instance));
    return false;
  }

  private static bool Zdo_SetVec3(ZDO __instance, int hash, Vector3 value)
  {
    FakeZdoVec3s[(__instance.m_uid, hash)] = value;
    return false;
  }

  private static bool Zdo_GetVec3(ZDO __instance, int hash, Vector3 defaultValue, ref Vector3 __result)
  {
    __result = FakeZdoVec3s.TryGetValue((__instance.m_uid, hash), out var val) ? val : defaultValue;
    return false;
  }

  private static bool VehicleMovement_IsFlying(ref bool __result)
  {
    __result = _isVehicleFlying;
    return false;
  }

  private static bool VehicleMovement_SendSetAnchor(AnchorState state)
  {
    SentAnchorStates.Add(state);
    return false;
  }

  private static Collision CreateFakeCollision(GameObject hitObject)
  {
    var collision = (Collision)RuntimeHelpers.GetUninitializedObject(typeof(Collision));
    CollisionGameObjects[RuntimeHelpers.GetHashCode(collision)] = hitObject;
    return collision;
  }

  private static ZoneSystem CreateFakeZoneSystem(Func<Vector3, float> groundHeightFunc)
  {
    _groundHeightFunc = groundHeightFunc;
    _fakeZoneSystem = (ZoneSystem)RuntimeHelpers.GetUninitializedObject(typeof(ZoneSystem));
    return _fakeZoneSystem;
  }

  private static ZDO CreateStubZdo()
  {
    var zdo = new ZDO();
    zdo.m_uid = new ZDOID(1, ++_nextZdoId);
    return zdo;
  }

  private static ZNetView AttachFakeZNetView(GameObject go, bool valid, bool owner, ZDO? zdo)
  {
    var nv = go.AddComponent<ZNetView>();
    var id = RuntimeHelpers.GetHashCode(nv);
    if (valid) ValidNViewIds.Add(id);
    if (owner) OwnerNViewIds.Add(id);
    ZNetViewZdoField.SetValue(nv, zdo);
    return nv;
  }

  private sealed class AnchorRig
  {
    public GameObject Root = null!;
    public Transform Anchor = null!;
    public Rigidbody AnchorRb = null!;
    public Transform AnchorRopeAttach = null!;
    public Transform RotationAttach = null!;
    public Transform RopeStart = null!;
    public Transform Reel = null!;
    public Transform ReelCogs = null!;
    public GameObject HoverGo = null!;
    public GameObject CollidersGo = null!;
    public LineRenderer? Line;
  }

  private static AnchorRig BuildRig(
    bool withRootRigidbody = true,
    bool withLineRenderer = true,
    Vector3? anchorStartLocal = null)
  {
    var root = new GameObject("ValheimVehicles_Anchor");
    if (withRootRigidbody) root.AddComponent<Rigidbody>();
    var line = withLineRenderer ? root.AddComponent<LineRenderer>() : null;

    var anchorGo = new GameObject("anchor");
    anchorGo.transform.SetParent(root.transform);
    anchorGo.transform.localPosition = anchorStartLocal ?? new Vector3(0f, -0.5f, 0f);
    var anchorRb = anchorGo.AddComponent<Rigidbody>();

    var attachAnchorGo = new GameObject("attachpoint_anchor");
    attachAnchorGo.transform.SetParent(anchorGo.transform);
    attachAnchorGo.transform.localPosition = Vector3.zero;

    var scalarGo = new GameObject("scalar");
    scalarGo.transform.SetParent(anchorGo.transform);
    var collidersGo = new GameObject("colliders");
    collidersGo.transform.SetParent(scalarGo.transform);

    var rotAttachGo = new GameObject("attachpoint_rotational");
    rotAttachGo.transform.SetParent(root.transform);
    rotAttachGo.transform.localPosition = new Vector3(0f, 1f, 0f);

    var startGo = new GameObject("attachpoint_anchor_start");
    startGo.transform.SetParent(root.transform);
    startGo.transform.localPosition = Vector3.zero;

    var hoverGo = new GameObject("hover_anchor_state_message");
    hoverGo.transform.SetParent(root.transform);

    var reelGo = new GameObject("anchor_reel");
    reelGo.transform.SetParent(root.transform);
    var cogsGo = new GameObject("cogs");
    cogsGo.transform.SetParent(reelGo.transform);
    cogsGo.transform.localRotation = Quaternion.identity;

    return new AnchorRig
    {
      Root = root,
      Anchor = anchorGo.transform,
      AnchorRb = anchorRb,
      AnchorRopeAttach = attachAnchorGo.transform,
      RotationAttach = rotAttachGo.transform,
      RopeStart = startGo.transform,
      Reel = reelGo.transform,
      ReelCogs = cogsGo.transform,
      HoverGo = hoverGo,
      CollidersGo = collidersGo,
      Line = line
    };
  }

  private static T AttachAndAwake<T>(AnchorRig rig) where T : AnchorMechanismController
  {
    return rig.Root.AddComponent<T>();
  }

  private static (VehicleMovementController vm, VehicleManager manager, VehiclePiecesController pieces) CreateVehicleRig(
    bool isLandVehicle,
    InitializationState initState,
    bool nviewOwner,
    bool attachNView = true)
  {
    var go = new GameObject("VehicleRoot");
    var vm = go.AddComponent<VehicleMovementController>();
    var manager = go.AddComponent<VehicleManager>();
    VehicleManagerIsLandField.SetValue(manager, isLandVehicle);
    var pieces = go.AddComponent<VehiclePiecesController>();
    BaseVehicleInitStateProp.SetValue(pieces, initState);
    pieces.m_anchorMechanismComponents = new List<Component>();

    vm.Manager = manager;
    vm.PiecesController = pieces;
    if (attachNView)
    {
      vm.m_nview = AttachFakeZNetView(go, valid: true, owner: nviewOwner, zdo: CreateStubZdo());
    }
    return (vm, manager, pieces);
  }

  #endregion

  #region AnchorMechanismController Tests

  [Test]
  public void Base_Awake_ResolvesHierarchySleepsRootRbAndAddsHelperComponents()
  {
    var startLocal = new Vector3(0f, -1.25f, 0f);
    var rig = BuildRig(withRootRigidbody: true, withLineRenderer: true, anchorStartLocal: startLocal);

    var ctrl = AttachAndAwake<AnchorMechanismController>(rig);

    Assert.That(_sleepCallCount, Is.EqualTo(1));
    Assert.That(ctrl.prefabRigidbody, Is.Not.Null);
    Assert.That(ctrl.anchorTransform, Is.SameAs(rig.Anchor));
    Assert.That(ctrl.anchorRopeAttachmentPoint, Is.SameAs(rig.AnchorRopeAttach));
    Assert.That(ctrl.rotationAnchorRopeAttachpoint, Is.SameAs(rig.RotationAttach));
    Assert.That(ctrl.anchorRopeAttachStartPoint, Is.SameAs(rig.RopeStart));
    Assert.That(ctrl.anchorReelTransform, Is.SameAs(rig.Reel));
    Assert.That(ctrl.anchorReelCogsTransform, Is.SameAs(rig.ReelCogs));
    Assert.That(ctrl.GetAnchorStartLocalPosition(), Is.EqualTo(startLocal));
    Assert.That(rig.CollidersGo.GetComponent<ChildCollisionDetector>(), Is.Not.Null);
    Assert.That(rig.HoverGo.GetComponent<HoverFadeText>(), Is.Not.Null);
    Assert.That(AnchorMechanismController.Instances, Contains.Item(ctrl));
  }

  [Test]
  public void Base_Awake_WithNoRootRb_AndPreAssignedReferences_SkipsLookupsAndSleep()
  {
    var rig = BuildRig(withRootRigidbody: false, withLineRenderer: false);
    rig.Root.SetActive(false);

    var ctrl = rig.Root.AddComponent<AnchorMechanismController>();
    ctrl.prefabRigidbody = rig.AnchorRb;
    ctrl.anchorTransform = rig.Anchor;
    ctrl.anchorRopeAttachmentPoint = rig.AnchorRopeAttach;
    ctrl.rotationAnchorRopeAttachpoint = rig.RotationAttach;
    ctrl.anchorRopeAttachStartPoint = rig.RopeStart;

    rig.Root.SetActive(true);

    Assert.That(_sleepCallCount, Is.EqualTo(0));
    Assert.That(ctrl.prefabRigidbody, Is.SameAs(rig.AnchorRb));
    Assert.That(ctrl.anchorTransform, Is.SameAs(rig.Anchor));
    Assert.That(ctrl.anchorRopeAttachmentPoint, Is.SameAs(rig.AnchorRopeAttach));
    Assert.That(ctrl.rotationAnchorRopeAttachpoint, Is.SameAs(rig.RotationAttach));
    Assert.That(ctrl.anchorRopeAttachStartPoint, Is.SameAs(rig.RopeStart));
    Assert.That(ctrl.anchorReelTransform, Is.SameAs(rig.Reel));
    Assert.That(ctrl.anchorReelCogsTransform, Is.SameAs(rig.ReelCogs));
  }

  [Test]
  public void Base_Start_InitializesRopeLineWhenNullAndRestoresAnchorStartLocalPosition()
  {
    var startLocal = new Vector3(0f, -0.75f, 0f);
    var rig = BuildRig(withRootRigidbody: true, withLineRenderer: true, anchorStartLocal: startLocal);
    var ctrl = AttachAndAwake<AnchorMechanismController>(rig);
    rig.Anchor.localPosition = new Vector3(5f, 5f, 5f);

    _unity.Lifecycle.FlushPendingStarts();

    Assert.That(ctrl.ropeLine, Is.SameAs(rig.Line));
    var lineId = RuntimeHelpers.GetHashCode(rig.Line!);
    Assert.That(LineUseWorldSpace[lineId], Is.False);
    Assert.That(LineStartWidth[lineId], Is.EqualTo(0.2f));
    Assert.That(LineEndWidth[lineId], Is.EqualTo(0.2f));
    // Start() runs UpdateRopeVisual() before resetting anchor localPosition to startLocal.
    // Distance from (0,0,0) to (5,5,5) is ~8.66 -> RoundToInt(8.66/2)=4 -> lerpedCount=5 -> 1+1+4+1 = 7 total points.
    Assert.That(LinePositionCount[lineId], Is.EqualTo(7));
    Assert.That(LinePositions[lineId].Length, Is.EqualTo(7));
    Assert.That(rig.Anchor.localPosition, Is.EqualTo(startLocal));
  }

  [Test]
  public void Base_Start_WithShortRope_ClampsPointsToMin()
  {
    var rig = BuildRig(withRootRigidbody: true, withLineRenderer: true, anchorStartLocal: new Vector3(0f, -0.5f, 0f));
    var ctrl = AttachAndAwake<AnchorMechanismController>(rig);

    _unity.Lifecycle.FlushPendingStarts();

    var lineId = RuntimeHelpers.GetHashCode(rig.Line!);
    // lerpedPositionCount clamped to 3 -> rot + start + 2 loop items + end = 5 total points
    Assert.That(LinePositionCount[lineId], Is.EqualTo(5));
    Assert.That(LinePositions[lineId].Length, Is.EqualTo(5));
  }

  [Test]
  public void Base_Start_WithPreAssignedLineRendererAndLongRope_ClampsPointsToMax()
  {
    var rig = BuildRig(withRootRigidbody: true, withLineRenderer: true, anchorStartLocal: new Vector3(0f, -200f, 0f));
    var ctrl = AttachAndAwake<AnchorMechanismController>(rig);
    ctrl.ropeLine = rig.Line!;

    _unity.Lifecycle.FlushPendingStarts();

    var lineId = RuntimeHelpers.GetHashCode(rig.Line!);
    // lerpedPositionCount clamped to 40 -> rot + start + 39 loop items + end = 42
    Assert.That(LinePositionCount[lineId], Is.EqualTo(42));
    Assert.That(LinePositions[lineId].Length, Is.EqualTo(42));
  }

  [Test]
  public void Base_Start_WithoutLineRenderer_SkipsRopeUpdateSafely()
  {
    var rig = BuildRig(withRootRigidbody: true, withLineRenderer: false);
    var ctrl = AttachAndAwake<AnchorMechanismController>(rig);

    Assert.DoesNotThrow(() => _unity.Lifecycle.FlushPendingStarts());
    Assert.That(ctrl.ropeLine, Is.Null);
    Assert.That(LinePositionCount.Count, Is.EqualTo(0));
  }

  [Test]
  public void Base_OnEnableAndOnDisable_TracksInstancesList()
  {
    var rig = BuildRig();
    var ctrl = AttachAndAwake<AnchorMechanismController>(rig);
    Assert.That(AnchorMechanismController.Instances, Contains.Item(ctrl));

    rig.Root.SetActive(false);
    Assert.That(AnchorMechanismController.Instances, Does.Not.Contain(ctrl));

    rig.Root.SetActive(true);
    Assert.That(AnchorMechanismController.Instances, Contains.Item(ctrl));
  }

  [Test]
  public void Base_OnTransformParentChanged_SchedulesGuardAndResetsDriftedAnchor()
  {
    var startLocal = new Vector3(0f, -0.5f, 0f);
    var rig = BuildRig(anchorStartLocal: startLocal);
    var ctrl = AttachAndAwake<AnchorMechanismController>(rig);
    _unity.Lifecycle.FlushPendingStarts();
    rig.Root.transform.position = new Vector3(10f, 0f, 0f);
    rig.Anchor.position = Vector3.zero;

    OnTransformParentChangedMethod.Invoke(ctrl, null);
    Assert.That(InvokeDelayedCalls.Count, Is.EqualTo(1));
    Assert.That(InvokeDelayedCalls[0].Target, Is.SameAs(ctrl));
    Assert.That(InvokeDelayedCalls[0].MethodName, Is.EqualTo("GuardAgainstAnchorSyncIssue"));
    Assert.That(InvokeDelayedCalls[0].Time, Is.EqualTo(0.1f).Within(0.001f));

    // When the delayed guard fires, the drifted anchor resets back to startLocal
    GuardAgainstAnchorSyncIssueMethod.Invoke(ctrl, null);
    Assert.That(rig.Anchor.localPosition, Is.EqualTo(startLocal));
  }

  [Test]
  public void Base_GuardAgainstAnchorSyncIssue_RespectsGuardsAndThreshold()
  {
    var startLocal = new Vector3(0f, -0.5f, 0f);
    var rig = BuildRig(anchorStartLocal: startLocal);
    var ctrl = AttachAndAwake<AnchorMechanismController>(rig);

    // 1. Aligned anchor -> not reset
    rig.Root.transform.position = new Vector3(5f, 0f, 0f);
    var customLocal = new Vector3(0.1f, -0.4f, 0f);
    rig.Anchor.localPosition = customLocal;
    GuardAgainstAnchorSyncIssueMethod.Invoke(ctrl, null);
    Assert.That(rig.Anchor.localPosition, Is.EqualTo(customLocal));

    // 2. Inactive -> early return
    rig.Root.SetActive(false);
    rig.Anchor.position = Vector3.zero;
    GuardAgainstAnchorSyncIssueMethod.Invoke(ctrl, null);
    Assert.That(rig.Anchor.position, Is.EqualTo(Vector3.zero));
    rig.Root.SetActive(true);

    // 3. Null anchorRb -> early return
    BaseAnchorRbField.SetValue(ctrl, null);
    rig.Anchor.position = Vector3.zero;
    GuardAgainstAnchorSyncIssueMethod.Invoke(ctrl, null);
    Assert.That(rig.Anchor.position, Is.EqualTo(Vector3.zero));
  }

  [Test]
  public void Base_Update_HandlesHotkeysOnlyWhenEnabledAndAnchorRbExists()
  {
    var rig = BuildRig();
    var ctrl = AttachAndAwake<AnchorMechanismController>(rig);
    ctrl.CanUseHotkeys = false;

    // Hotkeys disabled: D/R ignored
    PressedKeys.Add(KeyCode.D);
    _unity.StepUpdate(0.02f);
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Recovered));

    // Enable hotkeys: D toggles Lowering -> Anchored
    ctrl.CanUseHotkeys = true;
    _unity.StepUpdate(0.02f);
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Lowering));

    _unity.StepUpdate(0.02f);
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Anchored));

    // R toggles Reeling -> Recovered
    PressedKeys.Clear();
    PressedKeys.Add(KeyCode.R);
    _unity.StepUpdate(0.02f);
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Reeling));

    _unity.StepUpdate(0.02f);
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Recovered));

    // Null anchorRb short-circuits key handling
    BaseAnchorRbField.SetValue(ctrl, null);
    PressedKeys.Clear();
    PressedKeys.Add(KeyCode.D);
    _unity.StepUpdate(0.02f);
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Recovered));
  }

  [Test]
  public void Base_FixedUpdate_CoversAllStatesAndNullAnchorRbGuard()
  {
    var startLocal = new Vector3(0f, -0.5f, 0f);
    var rig = BuildRig(anchorStartLocal: startLocal);
    var ctrl = AttachAndAwake<AnchorMechanismController>(rig);
    ctrl.anchorDropDistance = 10f;
    ctrl.reelSpeed = 4f;
    ctrl.reelCogAngleMult = 50f;
    _unity.Lifecycle.FlushPendingStarts();

    // Lowering above max drop -> moves down and rotates cogs
    ctrl.StartDropping();
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Lowering));
    var initialAnchorPos = rig.AnchorRb.position;
    _unity.StepFixedUpdate(0.1f);
    var rbState = _rbModule.GetOrCreateState(rig.AnchorRb);
    Assert.That(rbState.MovePositionCalls, Is.EqualTo(1));
    Assert.That(rbState.PendingPosition.y, Is.LessThan(initialAnchorPos.y));
    Assert.That(Quaternion.Angle(rig.ReelCogs.localRotation, Quaternion.identity), Is.GreaterThan(0.1f));

    // Lowering at/below max drop -> stops dropping (Anchored)
    rig.Anchor.position = new Vector3(0f, rig.RotationAttach.position.y - ctrl.anchorDropDistance - 1f, 0f);
    _unity.StepFixedUpdate(0.02f);
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Anchored));

    // Anchored state leaves anchor where it is
    var anchoredPos = rig.Anchor.localPosition;
    _unity.StepFixedUpdate(0.02f);
    Assert.That(rig.Anchor.localPosition, Is.EqualTo(anchoredPos));

    // Reeling below attach start -> moves up and rotates cogs
    ctrl.StartReeling();
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Reeling));
    rig.Anchor.position = new Vector3(0f, -5f, 0f);
    rig.AnchorRb.position = new Vector3(0f, -5f, 0f);
    _rbModule.ResetCounters();
    var cogsBeforeReel = rig.ReelCogs.localRotation;
    _unity.StepFixedUpdate(0.1f);
    Assert.That(rbState.MovePositionCalls, Is.EqualTo(1));
    Assert.That(rbState.PendingPosition.y, Is.GreaterThan(-5f));
    Assert.That(Quaternion.Angle(rig.ReelCogs.localRotation, cogsBeforeReel), Is.GreaterThan(0.1f));

    // Reeling at/above attach start -> stops reeling (Recovered)
    rig.Anchor.position = new Vector3(0f, rig.RopeStart.position.y + 1f, 0f);
    _unity.StepFixedUpdate(0.02f);
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Recovered));

    // Recovered resets local pose
    rig.Anchor.localPosition = new Vector3(2f, 2f, 2f);
    rig.Anchor.localRotation = Quaternion.Euler(30f, 45f, 0f);
    _unity.StepFixedUpdate(0.02f);
    Assert.That(rig.Anchor.localPosition, Is.EqualTo(startLocal));
    Assert.That(Quaternion.Angle(rig.Anchor.localRotation, Quaternion.identity), Is.LessThan(0.01f));

    // Idle resets local pose
    ctrl.UpdateAnchorState(AnchorState.Idle, "Idle");
    rig.Anchor.localPosition = new Vector3(3f, 3f, 3f);
    rig.Anchor.localRotation = Quaternion.Euler(15f, 0f, 0f);
    _unity.StepFixedUpdate(0.02f);
    Assert.That(rig.Anchor.localPosition, Is.EqualTo(startLocal));
    Assert.That(Quaternion.Angle(rig.Anchor.localRotation, Quaternion.identity), Is.LessThan(0.01f));

    // Null anchorRb early returns cleanly
    BaseAnchorRbField.SetValue(ctrl, null);
    _rbModule.ResetCounters();
    Assert.DoesNotThrow(() => ctrl.FixedUpdate());
    Assert.That(rbState.MovePositionCalls, Is.EqualTo(0));
  }

  [Test]
  public void Base_OnChildCollisionEnter_AnchorsOnlyWhenLoweringAndTerrainLayer()
  {
    var rig = BuildRig();
    var ctrl = AttachAndAwake<AnchorMechanismController>(rig);

    var terrainGo = new GameObject("Terrain") { layer = TerrainLayer };
    var waterGo = new GameObject("Water") { layer = 4 };
    var terrainHit = CreateFakeCollision(terrainGo);
    var waterHit = CreateFakeCollision(waterGo);

    // Not lowering -> ignores terrain collision
    ctrl.OnChildCollisionEnter(terrainHit);
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Recovered));

    // Lowering + non-terrain -> stays lowering
    ctrl.StartDropping();
    ctrl.OnChildCollisionEnter(waterHit);
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Lowering));

    // Lowering + terrain -> becomes Anchored
    ctrl.OnChildCollisionEnter(terrainHit);
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Anchored));
  }

  [Test]
  public void Base_UpdateHoverText_And_UpdateAnchorState_CoversAllBranches()
  {
    var rig = BuildRig();
    var ctrl = AttachAndAwake<AnchorMechanismController>(rig);
    var fade = (HoverFadeText)BaseHoverFadeTextField.GetValue(ctrl)!;
    fade.timePassedSinceStateUpdate = 2.5f;

    // Empty text uses GetCurrentStateText()
    ctrl.UpdateHoverText("");
    Assert.That(fade.currentText, Is.EqualTo(AnchorState.Recovered.ToString()));
    Assert.That(fade.timePassedSinceStateUpdate, Is.EqualTo(0f));

    // Explicit text overrides default
    fade.timePassedSinceStateUpdate = 1.5f;
    ctrl.UpdateHoverText("Custom Label");
    Assert.That(fade.currentText, Is.EqualTo("Custom Label"));
    Assert.That(fade.timePassedSinceStateUpdate, Is.EqualTo(0f));

    // Equivalent state is a no-op
    fade.currentText = "Unchanged";
    ctrl.UpdateAnchorState(AnchorState.Recovered, "ShouldNotApply");
    Assert.That(fade.currentText, Is.EqualTo("Unchanged"));

    // Idle -> Anchored branch executes StartDropping then ends at Anchored
    // (Note: pre-existing quirk — StartDropping fires OnAnchorStateChange(Lowering)
    // before outer assignment overwrites currentState to Anchored.)
    ctrl.UpdateAnchorState(AnchorState.Idle, "IdleText");
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Idle));
    Assert.That(rig.AnchorRb.isKinematic, Is.True);

    ctrl.UpdateAnchorState(AnchorState.Anchored, "AnchoredText");
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Anchored));
    Assert.That(fade.currentText, Is.EqualTo("AnchoredText"));

    // Null hover text safely returns
    BaseHoverFadeTextField.SetValue(ctrl, null);
    Assert.DoesNotThrow(() => ctrl.UpdateHoverText("Ignored"));

    // Null anchorRb guards on Start/Stop methods and UpdateAnchorState
    BaseAnchorRbField.SetValue(ctrl, null);
    ctrl.UpdateAnchorState(AnchorState.Idle, "NoRbIdle");
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Idle));
    ctrl.StartDropping();
    ctrl.StopDropping();
    ctrl.StartReeling();
    ctrl.StopReeling();
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Idle));
  }

  [Test]
  public void Base_StartStopMethods_IgnoreInvalidTransitions()
  {
    var rig = BuildRig();
    var ctrl = AttachAndAwake<AnchorMechanismController>(rig);

    // StopDropping while Recovered does nothing
    ctrl.StopDropping();
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Recovered));

    // StopReeling while Recovered does nothing
    ctrl.StopReeling();
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Recovered));

    // StartDropping twice keeps Lowering
    ctrl.StartDropping();
    ctrl.StartDropping();
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Lowering));

    // StartReeling twice keeps Reeling
    ctrl.StartReeling();
    ctrl.StartReeling();
    Assert.That(ctrl.currentState, Is.EqualTo(AnchorState.Reeling));
  }

  [TestCase(AnchorState.Idle, true)]
  [TestCase(AnchorState.Lowering, true)]
  [TestCase(AnchorState.Anchored, true)]
  [TestCase(AnchorState.Reeling, true)]
  [TestCase(AnchorState.Recovered, true)]
  [TestCase((AnchorState)99, false)]
  [TestCase((AnchorState)(-1), false)]
  public void Base_IsAnchorStateValid_ValidatesExpectedValues(AnchorState state, bool expected)
  {
    Assert.That(AnchorMechanismController.IsAnchorStateValid(state), Is.EqualTo(expected));
  }

  [TestCase((int)AnchorState.Idle, AnchorState.Idle)]
  [TestCase((int)AnchorState.Lowering, AnchorState.Lowering)]
  [TestCase((int)AnchorState.Anchored, AnchorState.Anchored)]
  [TestCase((int)AnchorState.Reeling, AnchorState.Reeling)]
  [TestCase((int)AnchorState.Recovered, AnchorState.Recovered)]
  [TestCase(99, AnchorState.Recovered)]
  [TestCase(-42, AnchorState.Recovered)]
  public void Base_GetSafeAnchorState_ClampsInvalidToRecovered(int raw, AnchorState expected)
  {
    Assert.That(AnchorMechanismController.GetSafeAnchorState(raw), Is.EqualTo(expected));
  }

  #endregion

  #region VehicleAnchorMechanismController Tests

  [Test]
  public void Vehicle_Awake_DisablesHotkeysAndCachesReferences()
  {
    var rig = BuildRig();
    AttachFakeZNetView(rig.Root, valid: true, owner: true, zdo: CreateStubZdo());

    var ctrl = AttachAndAwake<VehicleAnchorMechanismController>(rig);

    Assert.That(ctrl.CanUseHotkeys, Is.False);
    Assert.That(ctrl.anchorTransform, Is.SameAs(rig.Anchor));
  }

  [Test]
  public void Vehicle_SyncHudAnchorValues_UpdatesStaticsAndInstances()
  {
    var rig1 = BuildRig();
    var rig2 = BuildRig();
    var c1 = AttachAndAwake<VehicleAnchorMechanismController>(rig1);
    var c2 = AttachAndAwake<VehicleAnchorMechanismController>(rig2);

    VehicleAnchorMechanismController.SyncHudAnchorValues();

    Assert.That(AnchorMechanismController.HideAnchorTimer, Is.EqualTo(12f));
    Assert.That(AnchorMechanismController.HasAnchorTextHud, Is.False);
    Assert.That(c1.anchorTextSize, Is.EqualTo(15));
    Assert.That(c2.anchorTextSize, Is.EqualTo(15));
  }

  [Test]
  public void Vehicle_GetHolderWorldPosition_CoversParentedValidZdoAndNullZdoBranches()
  {
    var rig = BuildRig();
    var zdo = CreateStubZdo();
    var mbLocal = new Vector3(1f, 2f, 3f);
    zdo.Set(VehicleZdoVars.MBPositionHash, mbLocal);
    AttachFakeZNetView(rig.Root, valid: true, owner: true, zdo: zdo);
    var ctrl = AttachAndAwake<VehicleAnchorMechanismController>(rig);

    var (vm, _, _) = CreateVehicleRig(isLandVehicle: false, InitializationState.Complete, nviewOwner: true);
    vm.transform.position = new Vector3(10f, 5f, 0f);
    vm.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
    ctrl.MovementController = vm;
    rig.Root.transform.position = new Vector3(99f, 99f, 99f);

    // Unparented + valid nview + valid ZDO -> uses vehicle pose + MBPosition offset
    var expected = vm.transform.position + vm.transform.rotation * mbLocal;
    var actual = ctrl.GetHolderWorldPosition();
    Assert.That(Vector3.Distance(actual, expected), Is.LessThan(0.001f));

    // Parented -> falls back to live transform position
    var parentGo = new GameObject("Parent");
    rig.Root.transform.SetParent(parentGo.transform);
    rig.Root.transform.position = new Vector3(7f, 8f, 9f);
    Assert.That(ctrl.GetHolderWorldPosition(), Is.EqualTo(new Vector3(7f, 8f, 9f)));

    // Unparented + valid nview + null ZDO -> falls back to transform position
    rig.Root.transform.SetParent(null);
    ZNetViewZdoField.SetValue(rig.Root.GetComponent<ZNetView>(), null);
    rig.Root.transform.position = new Vector3(4f, 5f, 6f);
    Assert.That(ctrl.GetHolderWorldPosition(), Is.EqualTo(new Vector3(4f, 5f, 6f)));
  }

  [Test]
  public void Vehicle_GetDistanceToGround_And_UpdateDistanceToGround_HandleZoneSystemPresence()
  {
    var rig = BuildRig(anchorStartLocal: new Vector3(0f, -2f, 0f));
    rig.Root.transform.position = new Vector3(0f, 15f, 0f);
    var ctrl = AttachAndAwake<VehicleAnchorMechanismController>(rig);
    ctrl.anchorDropDistance = 7f;

    // ZoneSystem.instance == null
    _fakeZoneSystem = null;
    Assert.That(ctrl.GetDistanceToGround(), Is.EqualTo(0f));
    ctrl.UpdateDistanceToGround();
    Assert.That(ctrl.anchorDropDistance, Is.EqualTo(7f));

    // ZoneSystem.instance != null
    CreateFakeZoneSystem(_ => 3f);
    // anchorStartWorldPos.y = 15 - 2 = 13; ground = 3 -> distance = 10
    Assert.That(ctrl.GetDistanceToGround(), Is.EqualTo(10f).Within(0.001f));
    ctrl.UpdateDistanceToGround();
    Assert.That(ctrl.anchorDropDistance, Is.EqualTo(10f).Within(0.001f));

    // Deep water clamped to maxAnchorDistance (40)
    CreateFakeZoneSystem(_ => -100f);
    ctrl.UpdateDistanceToGround();
    Assert.That(ctrl.anchorDropDistance, Is.EqualTo(VehicleAnchorMechanismController.maxAnchorDistance));

    // Shallow ground clamped to min (1)
    CreateFakeZoneSystem(_ => 50f);
    ctrl.UpdateDistanceToGround();
    Assert.That(ctrl.anchorDropDistance, Is.EqualTo(1f));
  }

  [Test]
  public void Vehicle_SyncAnchoredPositionToGround_CoversForceShiftDriftAndNullBranches()
  {
    var startLocal = new Vector3(0f, -1f, 0f);
    var rig = BuildRig(anchorStartLocal: startLocal);
    rig.Root.transform.position = new Vector3(0f, 10f, 0f);
    var ctrl = AttachAndAwake<VehicleAnchorMechanismController>(rig);
    CreateFakeZoneSystem(_ => 2f); // anchor start Y=9, ground=2 -> drop 7 -> local Y=-8

    // First sync with ZoneSystem updates transform & Rigidbody pose
    ctrl.SyncAnchoredPositionToGround();
    Assert.That(rig.Anchor.localPosition.y, Is.EqualTo(-8f).Within(0.001f));
    Assert.That(rig.AnchorRb.position.y, Is.EqualTo(2f).Within(0.001f));

    // Second sync without shift or drift is a no-op
    var rbState = _rbModule.GetOrCreateState(rig.AnchorRb);
    rbState.DirectPositionSetCalls = 0;
    ctrl.SyncAnchoredPositionToGround();
    Assert.That(rbState.DirectPositionSetCalls, Is.EqualTo(0));

    // Anchor drift triggers SetAnchorLocalPose without recomputing target
    rig.Anchor.localPosition = new Vector3(2f, -8f, 0f);
    ctrl.SyncAnchoredPositionToGround();
    Assert.That(rig.Anchor.localPosition.x, Is.EqualTo(0f).Within(0.001f));
    Assert.That(rbState.DirectPositionSetCalls, Is.EqualTo(1));

    // Without ZoneSystem + force -> aligns below holder
    _fakeZoneSystem = null;
    rig.Anchor.localPosition = new Vector3(3f, -6f, 0f);
    ctrl.SyncAnchoredPositionToGround(force: true);
    Assert.That(rig.Anchor.localPosition.x, Is.EqualTo(0f).Within(0.001f));
    Assert.That(rig.Anchor.localPosition.y, Is.EqualTo(-6f).Within(0.001f));

    // Null anchorTransform returns cleanly
    ctrl.anchorTransform = null!;
    Assert.DoesNotThrow(() => ctrl.SyncAnchoredPositionToGround(force: true));
  }

  [Test]
  public void Vehicle_FixedUpdate_SyncsAnchoredAndUpdatesDistanceWhenLowering()
  {
    var rig = BuildRig(anchorStartLocal: new Vector3(0f, -1f, 0f));
    rig.Root.transform.position = new Vector3(0f, 12f, 0f);
    var ctrl = AttachAndAwake<VehicleAnchorMechanismController>(rig);
    CreateFakeZoneSystem(_ => 1f); // start Y=11, ground=1 -> drop 10 -> local Y=-11

    // Lowering updates distance to ground
    ctrl.StartDropping();
    ctrl.FixedUpdate();
    Assert.That(ctrl.anchorDropDistance, Is.EqualTo(10f).Within(0.001f));

    // Anchored syncs position to ground
    ctrl.StopDropping();
    ctrl.FixedUpdate();
    Assert.That(rig.Anchor.localPosition.y, Is.EqualTo(-11f).Within(0.001f));

    // Reeling calls base path cleanly
    ctrl.StartReeling();
    Assert.DoesNotThrow(() => ctrl.FixedUpdate());
  }

  [Test]
  public void Vehicle_GetCurrentStateTextStatic_And_IsLandVehicle()
  {
    // Land vehicle text
    Assert.That(VehicleAnchorMechanismController.GetCurrentStateTextStatic(AnchorState.Anchored, true),
      Is.EqualTo(RaftTranslations.AnchorPrefab_breakingText));
    Assert.That(VehicleAnchorMechanismController.GetCurrentStateTextStatic(AnchorState.Recovered, true),
      Is.EqualTo(RaftTranslations.AnchorPrefab_idleText));

    // Water vehicle text
    Assert.That(VehicleAnchorMechanismController.GetCurrentStateTextStatic(AnchorState.Idle, false),
      Is.EqualTo("Idle"));
    Assert.That(VehicleAnchorMechanismController.GetCurrentStateTextStatic(AnchorState.Lowering, false),
      Is.EqualTo(RaftTranslations.AnchorPrefab_loweringText));
    Assert.That(VehicleAnchorMechanismController.GetCurrentStateTextStatic(AnchorState.Anchored, false),
      Is.EqualTo(ModTranslations.AnchorPrefab_anchoredText));
    Assert.That(VehicleAnchorMechanismController.GetCurrentStateTextStatic(AnchorState.Reeling, false),
      Is.EqualTo(RaftTranslations.AnchorPrefab_reelingText));
    Assert.That(VehicleAnchorMechanismController.GetCurrentStateTextStatic(AnchorState.Recovered, false),
      Is.EqualTo(RaftTranslations.AnchorPrefab_RecoveredAnchorText));
    Assert.Throws<ArgumentOutOfRangeException>(() =>
      VehicleAnchorMechanismController.GetCurrentStateTextStatic((AnchorState)999, false));

    // IsLandVehicle checks
    var rig = BuildRig();
    var ctrl = AttachAndAwake<VehicleAnchorMechanismController>(rig);
    Assert.That(ctrl.IsLandVehicle(), Is.False);

    var (vmNullMgr, _, _) = CreateVehicleRig(isLandVehicle: true, InitializationState.Complete, nviewOwner: true);
    vmNullMgr.Manager = null!;
    ctrl.MovementController = vmNullMgr;
    Assert.That(ctrl.IsLandVehicle(), Is.False);

    var (vmLand, _, _) = CreateVehicleRig(isLandVehicle: true, InitializationState.Complete, nviewOwner: true);
    ctrl.MovementController = vmLand;
    Assert.That(ctrl.IsLandVehicle(), Is.True);
    ctrl.currentState = AnchorState.Anchored;
    Assert.That(ctrl.GetCurrentStateText(), Is.EqualTo(RaftTranslations.AnchorPrefab_breakingText));
  }

  [Test]
  public void Vehicle_OnAnchorStateChange_CoversFlyingInitPendingOtherReelingBroadcastAndInvalidEnum()
  {
    var rig = BuildRig(anchorStartLocal: new Vector3(0f, -1f, 0f));
    rig.Root.transform.position = new Vector3(0f, 10f, 0f);
    var ctrl = AttachAndAwake<VehicleAnchorMechanismController>(rig);
    var fade = (HoverFadeText)BaseHoverFadeTextField.GetValue(ctrl)!;
    CreateFakeZoneSystem(_ => 2f);

    var (vm, _, pieces) = CreateVehicleRig(isLandVehicle: false, InitializationState.Complete, nviewOwner: true);
    ctrl.MovementController = vm;

    // 1. Flying suppresses callbacks and SendSetAnchor
    _isVehicleFlying = true;
    ctrl.currentState = AnchorState.Anchored;
    ctrl.OnAnchorStateChange(AnchorState.Anchored);
    Assert.That(fade.currentText, Is.EqualTo(ModTranslations.AnchorPrefab_anchoredText));
    Assert.That(SentAnchorStates, Is.Empty);
    _isVehicleFlying = false;

    // 2. Non-Anchored resets _hasSyncedAnchoredPosition; Anchored forces ground sync and broadcasts
    VehicleHasSyncedField.SetValue(ctrl, true);
    ctrl.OnAnchorStateChange(AnchorState.Idle);
    Assert.That((bool)VehicleHasSyncedField.GetValue(ctrl)!, Is.False);
    Assert.That(SentAnchorStates, Is.EqualTo(new[] { AnchorState.Idle }));

    SentAnchorStates.Clear();
    ctrl.OnAnchorStateChange(AnchorState.Lowering);
    ctrl.OnAnchorStateChange(AnchorState.Reeling);
    ctrl.OnAnchorStateChange(AnchorState.Anchored);
    Assert.That((bool)VehicleHasSyncedField.GetValue(ctrl)!, Is.True);
    Assert.That(rig.Anchor.localPosition.y, Is.EqualTo(-8f).Within(0.001f));
    Assert.That(SentAnchorStates, Is.EqualTo(new[] { AnchorState.Lowering, AnchorState.Reeling, AnchorState.Anchored }));

    // 3. Invalid enum throws ArgumentOutOfRangeException
    Assert.Throws<ArgumentOutOfRangeException>(() => ctrl.OnAnchorStateChange((AnchorState)77));

    // 4. Recovered suppressed while another anchor is still reeling
    SentAnchorStates.Clear();
    var otherRig = BuildRig();
    var otherCtrl = AttachAndAwake<VehicleAnchorMechanismController>(otherRig);
    otherCtrl.currentState = AnchorState.Reeling;
    pieces.m_anchorMechanismComponents.Add(ctrl);
    pieces.m_anchorMechanismComponents.Add(otherCtrl);
    ctrl.OnAnchorStateChange(AnchorState.Recovered);
    Assert.That(SentAnchorStates, Is.Empty);

    // 5. Recovered broadcasts once no other anchor is reeling
    otherCtrl.currentState = AnchorState.Recovered;
    ctrl.OnAnchorStateChange(AnchorState.Recovered);
    Assert.That(SentAnchorStates, Is.EqualTo(new[] { AnchorState.Recovered }));

    // 6. PiecesController init Pending suppresses broadcast
    SentAnchorStates.Clear();
    BaseVehicleInitStateProp.SetValue(pieces, InitializationState.Pending);
    ctrl.OnAnchorStateChange(AnchorState.Anchored);
    Assert.That(SentAnchorStates, Is.Empty);

    // 7. PiecesController == null allows broadcast
    vm.PiecesController = null;
    ctrl.OnAnchorStateChange(AnchorState.Recovered);
    Assert.That(SentAnchorStates, Is.EqualTo(new[] { AnchorState.Recovered }));

    // 8. Non-owner ZNetView suppresses broadcast
    SentAnchorStates.Clear();
    var (vmNonOwner, _, _) = CreateVehicleRig(isLandVehicle: false, InitializationState.Complete, nviewOwner: false);
    ctrl.MovementController = vmNonOwner;
    ctrl.OnAnchorStateChange(AnchorState.Anchored);
    Assert.That(SentAnchorStates, Is.Empty);
  }

  #endregion
}
