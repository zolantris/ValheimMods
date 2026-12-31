using PowerSystem.RPC;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Prefabs;
using ValheimVehicles.RPC;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using PowerSystem.SharedScripts;
using PowerSystem.Compute;
using ZdoWatcher;
using ZdoWatcher.ZdoWatcher.Utils;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Integrations;

[TestFixture]
[NonParallelizable]
public class SwivelComponentBridgeCoverageTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private Action<BepInEx.Logging.LogLevel, string>? _prevLogSink;

  private ZNet? _origZNet;
  private ZDOMan? _origZdoMan;
  private ZNetScene? _origZNetScene;
  private Game? _origGame;
  private EnvMan? _origEnvMan;
  private bool _origCanAllClientsSync;
  private bool _origShouldSyncClientOnlyUpdate;
  private bool _origForceDisableInit;

  private static readonly FieldInfo? ZNetInstanceField = AccessTools.Field(typeof(ZNet), "m_instance");
  private static readonly FieldInfo? ZdoManInstanceField = AccessTools.Field(typeof(ZDOMan), "m_instance") ?? AccessTools.Field(typeof(ZDOMan), "s_instance");
  private static readonly FieldInfo? ZNetSceneInstanceField = AccessTools.Field(typeof(ZNetScene), "m_instance") ?? AccessTools.Field(typeof(ZNetScene), "s_instance");
  private static readonly FieldInfo? GameInstanceField = AccessTools.Field(typeof(Game), "m_instance") ?? AccessTools.Field(typeof(Game), "s_instance") ?? AccessTools.Field(typeof(Game), "<instance>k__BackingField");
  private static readonly FieldInfo? EnvManInstanceField = AccessTools.Field(typeof(EnvMan), "m_instance") ?? AccessTools.Field(typeof(EnvMan), "s_instance");
  private static readonly FieldInfo ZNetViewZdoField = AccessTools.Field(typeof(ZNetView), "m_zdo")!;
  private static readonly FieldInfo ZNetViewBodyField = AccessTools.Field(typeof(ZNetView), "m_body")!;

  private static readonly Dictionary<ZDOID, ZDO> FakeZdos = new();
  private static readonly Dictionary<ZNetView, bool> FakeIsOwnerMap = new();
  private static readonly Dictionary<ZDO, ZNetView> FakeZNetSceneInstances = new();
  private static readonly Dictionary<ZDO, bool> FakeIsPlayerOwnerMap = new();
  private static readonly Dictionary<Rigidbody, Vector3> FakeRbPositions = new();
  private static readonly Dictionary<Collider, Bounds> FakeColliderBounds = new();
  private static bool _fakeIsServer;
  private static bool _fakeIsDedicated;
  private static double _fakeNetTime = 123.45;
  private static Vector3 _fakeWindDir = Vector3.forward;
  private static int _nextMotionRpcCalls;
  private static int _setMotionRpcCalls;
  private static int _powerUpdateRpcCalls;
  private static int _fixPieceMeshesCalls;
  private static readonly List<ZNetView> VehicleAddedPieces = new();
  private static readonly List<ZNetView> VehicleRemovedPieces = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };

    _origZNet = (ZNet?)ZNetInstanceField?.GetValue(null);
    _origZdoMan = (ZDOMan?)ZdoManInstanceField?.GetValue(null);
    _origZNetScene = (ZNetScene?)ZNetSceneInstanceField?.GetValue(null);
    _origGame = (Game?)GameInstanceField?.GetValue(null);
    _origEnvMan = (EnvMan?)EnvManInstanceField?.GetValue(null);
    _origCanAllClientsSync = SwivelComponent.CanAllClientsSync;
    _origShouldSyncClientOnlyUpdate = SwivelComponent.ShouldSyncClientOnlyUpdate;
    _origForceDisableInit = ZNetView.m_forceDisableInit;
    ZNetView.m_forceDisableInit = false;

    if (PropulsionConfig.DefaultPhysicsMode == null)
    {
      var cfg = new ConfigFile(Path.Combine(Path.GetTempPath(), $"vv_swivel_cfg_{Guid.NewGuid():N}.cfg"), false) { SaveOnConfigSet = false };
      new PropulsionConfig().OnBindConfig(cfg);
    }

    ZNetInstanceField?.SetValue(null, null);
    var minimalZdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    AccessTools.Field(typeof(ZDOMan), "m_objectsByID")?.SetValue(minimalZdoMan, new Dictionary<ZDOID, ZDO>());
    ZdoManInstanceField?.SetValue(null, minimalZdoMan);
    ZNetSceneInstanceField?.SetValue(null, null);
    GameInstanceField?.SetValue(null, null);
    EnvManInstanceField?.SetValue(null, null);

    ResetState();

    _harmony = new Harmony($"com.valheimvehicles.tests.swivelbridgecov.{Guid.NewGuid():N}");
    InstallPatches(_harmony);
    global::PowerSystem.Services.PowerNetworkService.RegisterZdoHooks();
    var fakePower = NSubstitute.Substitute.For<global::Zolantris.ModUtils.Power.IPowerService>();
    fakePower.IsPowerSystemActive.Returns(true);
    fakePower.DoSwivelsRequirePower.Returns(true);
    global::Zolantris.ModUtils.Power.PowerServiceRegistry.Register(fakePower);
    SwivelComponent.IsPoweredSwivel = true;
  }

  [TearDown]
  public void TearDown()
  {
    global::Zolantris.ModUtils.Power.PowerServiceRegistry.Reset();
    SwivelComponent.IsPoweredSwivel = false;
    global::PowerSystem.Services.PowerNetworkService.UnregisterZdoHooks();
    ResetState();
    ZNetInstanceField?.SetValue(null, _origZNet);
    ZdoManInstanceField?.SetValue(null, _origZdoMan);
    ZNetSceneInstanceField?.SetValue(null, _origZNetScene);
    GameInstanceField?.SetValue(null, _origGame);
    EnvManInstanceField?.SetValue(null, _origEnvMan);
    SwivelComponent.CanAllClientsSync = _origCanAllClientsSync;
    SwivelComponent.ShouldSyncClientOnlyUpdate = _origShouldSyncClientOnlyUpdate;
    ZNetView.m_forceDisableInit = _origForceDisableInit;

    _harmony?.UnpatchAll(_harmony.Id);
    LoggerProvider.FallbackLogSink = _prevLogSink;
    _unity?.Dispose();
  }

  private static void ResetState()
  {
    FakeZdos.Clear();
    FakeIsOwnerMap.Clear();
    FakeZNetSceneInstances.Clear();
    FakeIsPlayerOwnerMap.Clear();
    FakeRbPositions.Clear();
    FakeColliderBounds.Clear();
    _fakeIsServer = false;
    _fakeIsDedicated = false;
    _fakeNetTime = 123.45;
    _fakeWindDir = Vector3.forward;
    _nextMotionRpcCalls = 0;
    _setMotionRpcCalls = 0;
    _powerUpdateRpcCalls = 0;
    _fixPieceMeshesCalls = 0;
    VehicleAddedPieces.Clear();
    VehicleRemovedPieces.Clear();

    SwivelComponentBridge.ActiveInstances.Clear();
    SwivelComponentBridge.ZdoToComponent.Clear();
    SwivelComponentBridge.AllSwivelPieces.Clear();
    SwivelComponent.Instances.Clear();
    BasePieceActivatorComponent.m_pendingPieces.Clear();
  }

  private static void InstallPatches(Harmony harmony)
  {
    void SkipIfFound(Type t, string methodName)
    {
      var m = AccessTools.Method(t, methodName);
      if (m != null) harmony.Patch(m, prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(SkipPrefix)));
    }

    SkipIfFound(typeof(ZNet), "Awake");
    SkipIfFound(typeof(ZNetView), "Awake");
    SkipIfFound(typeof(ZNetScene), "Awake");
    SkipIfFound(typeof(Game), "Awake");
    SkipIfFound(typeof(EnvMan), "Awake");
    SkipIfFound(typeof(WearNTear), "Awake");
    SkipIfFound(typeof(VehiclePiecesController), "Awake");
    SkipIfFound(typeof(VehiclePiecesController), "OnEnable");
    SkipIfFound(typeof(VehicleMovementController), "Awake");
    SkipIfFound(typeof(VehicleMovementController), "OnEnable");
    SkipIfFound(typeof(VehicleManager), "Awake");
    SkipIfFound(typeof(VehicleManager), "OnEnable");
    SkipIfFound(typeof(HoverFadeText), "Awake");
    SkipIfFound(typeof(ZDO), "SetSector");
    harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(ZdoIsValidPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(ZdoSetStringIntPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(int), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(ZdoSetIntPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(Vector3) }),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(ZdoSetVec3Prefix)));
    SkipIfFound(typeof(Rigidbody), "set_isKinematic");
    SkipIfFound(typeof(Rigidbody), "set_useGravity");
    SkipIfFound(typeof(Rigidbody), "set_constraints");
    SkipIfFound(typeof(Rigidbody), "set_interpolation");
    SkipIfFound(typeof(Rigidbody), "set_collisionDetectionMode");
    SkipIfFound(typeof(Rigidbody), "set_detectCollisions");

    harmony.Patch(
      AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetZDO)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(GetZdoPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(IsValidPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(IsOwnerPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(GetNetViewZdoPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.FindInstance), new[] { typeof(ZDO) }),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(FindInstancePrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZdoUtils), nameof(ZdoUtils.IsPlayerOwner)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(IsPlayerOwnerPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(IsServerPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(IsDedicatedPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.GetTimeSeconds)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(GetTimeSecondsPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.GetTime)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(GetTimePrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(EnvMan), nameof(EnvMan.GetWindDir)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(GetWindDirPrefix)));
    harmony.Patch(
      AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.position)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(RbPositionPrefix)));
    harmony.Patch(
      AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(ColliderBoundsPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(HoverFadeText), nameof(HoverFadeText.CreateHoverFadeText)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(CreateHoverFadeTextPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(HoverFadeText), nameof(HoverFadeText.Show)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(SkipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(HoverFadeText), nameof(HoverFadeText.Hide)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(SkipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(SwivelPrefabConfigRPC), nameof(SwivelPrefabConfigRPC.Request_NextMotion)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(RequestNextMotionPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(SwivelPrefabConfigRPC), nameof(SwivelPrefabConfigRPC.Request_SetMotionState)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(RequestSetMotionPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(PowerSystemRPC), nameof(PowerSystemRPC.Request_UpdatePowerConsumer)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(RequestUpdatePowerPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(PieceActivatorHelpers), nameof(PieceActivatorHelpers.FixPieceMeshes)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(FixPieceMeshesPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.AddPiece), new[] { typeof(ZNetView), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(VehicleAddPiecePrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.RemovePiece), new[] { typeof(ZNetView) }),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(VehicleRemovePiecePrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(BasePieceActivatorComponent), nameof(BasePieceActivatorComponent.StartActivatePendingPieces)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(SkipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(BasePieceActivatorComponent), nameof(BasePieceActivatorComponent.StartInitPersistentId)),
      prefix: new HarmonyMethod(typeof(SwivelComponentBridgeCoverageTests), nameof(SkipPrefix)));
  }

  private static bool SkipPrefix() => false;

  private static bool ZdoIsValidPrefix(ZDO __instance, ref bool __result)
  {
    __result = __instance.m_uid != ZDOID.None;
    return false;
  }

  private static bool ZdoSetStringIntPrefix(ZDO __instance, string __0, int __1)
  {
    var getStableHash = AccessTools.Method(AccessTools.TypeByName("StringExtensionMethods"), "GetStableHashCode", new[] { typeof(string) })!;
    var hash = (int)getStableHash.Invoke(null, new object[] { __0 })!;
    ZDOExtraData.Set(__instance.m_uid, hash, __1);
    return false;
  }

  private static bool ZdoSetIntPrefix(ZDO __instance, int __0, int __1)
  {
    ZDOExtraData.Set(__instance.m_uid, __0, __1);
    return false;
  }

  private static bool ZdoSetVec3Prefix(ZDO __instance, int __0, Vector3 __1)
  {
    ZDOExtraData.Set(__instance.m_uid, __0, __1);
    return false;
  }

  private static bool GetZdoPrefix(ZDOID id, ref ZDO? __result)
  {
    FakeZdos.TryGetValue(id, out __result);
    return false;
  }

  private static bool IsValidPrefix(ZNetView __instance, ref bool __result)
  {
    var zdo = (ZDO?)ZNetViewZdoField.GetValue(__instance);
    __result = zdo != null && zdo.IsValid();
    return false;
  }

  private static bool IsOwnerPrefix(ZNetView __instance, ref bool __result)
  {
    __result = FakeIsOwnerMap.TryGetValue(__instance, out var owner) && owner;
    return false;
  }

  private static bool GetNetViewZdoPrefix(ZNetView __instance, ref ZDO? __result)
  {
    __result = (ZDO?)ZNetViewZdoField.GetValue(__instance);
    return false;
  }

  private static bool FindInstancePrefix(ZDO zdo, ref ZNetView? __result)
  {
    FakeZNetSceneInstances.TryGetValue(zdo, out __result);
    return false;
  }

  private static bool IsPlayerOwnerPrefix(ZDO zdo, ref bool __result)
  {
    __result = FakeIsPlayerOwnerMap.TryGetValue(zdo, out var own) && own;
    return false;
  }

  private static bool IsServerPrefix(ref bool __result)
  {
    __result = _fakeIsServer;
    return false;
  }

  private static bool IsDedicatedPrefix(ref bool __result)
  {
    __result = _fakeIsDedicated;
    return false;
  }

  private static bool GetTimeSecondsPrefix(ref double __result)
  {
    __result = _fakeNetTime;
    return false;
  }

  private static bool GetTimePrefix(ref DateTime __result)
  {
    __result = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    return false;
  }

  private static bool GetWindDirPrefix(ref Vector3 __result)
  {
    __result = _fakeWindDir;
    return false;
  }

  private static bool RbPositionPrefix(Rigidbody __instance, ref Vector3 __result)
  {
    FakeRbPositions.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool ColliderBoundsPrefix(Collider __instance, ref Bounds __result)
  {
    __result = FakeColliderBounds.TryGetValue(__instance, out var b) ? b : new Bounds(Vector3.zero, Vector3.one);
    return false;
  }

  private static bool CreateHoverFadeTextPrefix(Transform parent, ref HoverFadeText __result)
  {
    var go = new GameObject("FakeHoverFadeText");
    go.transform.SetParent(parent);
    __result = go.AddComponent<HoverFadeText>();
    return false;
  }

  private static bool RequestNextMotionPrefix()
  {
    _nextMotionRpcCalls++;
    return false;
  }

  private static bool RequestSetMotionPrefix()
  {
    _setMotionRpcCalls++;
    return false;
  }

  private static bool RequestUpdatePowerPrefix()
  {
    _powerUpdateRpcCalls++;
    return false;
  }

  private static bool FixPieceMeshesPrefix()
  {
    _fixPieceMeshesCalls++;
    return false;
  }

  private static bool VehicleAddPiecePrefix(ZNetView __0)
  {
    VehicleAddedPieces.Add(__0);
    return false;
  }

  private static bool VehicleRemovePiecePrefix(ZNetView __0)
  {
    VehicleRemovedPieces.Add(__0);
    return false;
  }

  private static ZDO CreateZdo(long userId, uint id)
  {
    var zdo = new ZDO { m_uid = new ZDOID(userId, id) };
    FakeZdos[zdo.m_uid] = zdo;
    return zdo;
  }

  private (GameObject Go, SwivelComponentBridge Bridge, ZNetView Nv, ZDO Zdo) CreateSwivelBridge(int persistentId = 777, bool isOwner = true)
  {
    if (ZNetScene.instance == null)
    {
      ZNetSceneInstanceField?.SetValue(null, new GameObject("TestZNetScene").AddComponent<ZNetScene>());
    }
    if (Game.instance == null)
    {
      GameInstanceField?.SetValue(null, new GameObject("TestGame").AddComponent<Game>());
    }
    if (ZNet.instance == null)
    {
      ZNetInstanceField?.SetValue(null, new GameObject("TestZNet").AddComponent<ZNet>());
    }

    var go = new GameObject("SwivelRoot");
    var animated = new GameObject(SwivelComponent.AnimatedContainerName);
    animated.transform.SetParent(go.transform);
    var piecesContainer = new GameObject("pieces");
    piecesContainer.transform.SetParent(animated.transform);
    var connector = new GameObject("connector");
    connector.transform.SetParent(animated.transform);
    var arrow = new GameObject("arrow");
    arrow.transform.SetParent(animated.transform);

    var nv = go.AddComponent<ZNetView>();
    var zdo = CreateZdo(1, (uint)persistentId);
    ZNetViewZdoField.SetValue(nv, zdo);
    FakeIsOwnerMap[nv] = isOwner;

    var sync = go.AddComponent<SwivelConfigSync>();
    _ = sync.Config;

    var bridge = go.AddComponent<SwivelComponentBridge>();
    bridge.animatedTransform = animated.transform;
    bridge.piecesContainer = piecesContainer.transform;
    bridge.connectorContainer = connector.transform;
    bridge.directionDebuggerArrow = arrow.transform;
    bridge.prefabConfigSync = sync;
    bridge.m_nview = nv;
    bridge.m_zdo = zdo;
    typeof(SwivelComponentBridge)
      .GetField("_persistentZdoId", BindingFlags.Instance | BindingFlags.NonPublic)!
      .SetValue(bridge, persistentId);

    return (go, bridge, nv, zdo);
  }

  [Test]
  public void StaticZdoRegistry_InitRemoveAndSyncAllPrefabsToSwivelPosition_FiltersForeignZdos()
  {
    var zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    ZdoManInstanceField?.SetValue(null, zdoMan);
    var znetScene = new GameObject("ZNetScene").AddComponent<ZNetScene>();
    ZNetSceneInstanceField?.SetValue(null, znetScene);

    // Null ZDO helpers
    Assert.That(SwivelComponentBridge.TryGetSwivelParentId(null, out _), Is.False);
    Assert.That(SwivelComponentBridge.IsSwivelParent(null), Is.False);

    var swivelZdo = CreateZdo(1, 100);
    swivelZdo.SetPosition(new Vector3(10f, 20f, 30f));

    var getStableHash = AccessTools.Method(AccessTools.TypeByName("StringExtensionMethods"), "GetStableHashCode", new[] { typeof(string) })!;
    var swivelParentHash = (int)getStableHash.Invoke(null, new object[] { VehicleZdoVars.SwivelParentId })!;
    var validPieceZdo = CreateZdo(1, 101);
    ZDOExtraData.Set(validPieceZdo.m_uid, swivelParentHash, 500);
    ZDOExtraData.Set(validPieceZdo.m_uid, VehicleZdoVars.MBPositionHash, new Vector3(1f, 2f, 3f));

    var foreignPieceZdo = CreateZdo(1, 102);
    ZDOExtraData.Set(foreignPieceZdo.m_uid, swivelParentHash, 999);

    var missingZdoId = new ZDOID(1, 999);

    SwivelComponentBridge.InitZdo(validPieceZdo);
    Assert.That(SwivelComponentBridge.IsSwivelParent(validPieceZdo), Is.True);
    Assert.That(SwivelComponentBridge.AllSwivelPieces[500], Contains.Item(validPieceZdo.m_uid));

    // Also include foreign & missing IDs to verify SyncAllPrefabsToSwivelPosition prunes foreign ZDOs
    SwivelComponentBridge.AllSwivelPieces[500].Add(foreignPieceZdo.m_uid);
    SwivelComponentBridge.AllSwivelPieces[500].Add(missingZdoId);

    // Non-owner uses zdo.GetPosition()
    SwivelComponentBridge.SyncAllPrefabsToSwivelPosition(swivelZdo, 500, SwivelComponentBridge.AllSwivelPieces[500]);
    Assert.That(validPieceZdo.GetPosition(), Is.EqualTo(new Vector3(11f, 22f, 33f)));
    Assert.That(SwivelComponentBridge.AllSwivelPieces[500], Does.Not.Contain(foreignPieceZdo.m_uid));

    // Owner with rigidbody uses netView.m_body.position
    var ownerGo = new GameObject("SwivelOwner");
    var ownerNv = ownerGo.AddComponent<ZNetView>();
    var ownerRb = ownerGo.AddComponent<Rigidbody>();
    ZNetViewBodyField.SetValue(ownerNv, ownerRb);
    FakeRbPositions[ownerRb] = new Vector3(50f, 60f, 70f);
    FakeZNetSceneInstances[swivelZdo] = ownerNv;
    FakeIsPlayerOwnerMap[swivelZdo] = true;

    SwivelComponentBridge.SyncAllPrefabsToSwivelPosition(swivelZdo, 500, SwivelComponentBridge.AllSwivelPieces[500]);
    Assert.That(validPieceZdo.GetPosition(), Is.EqualTo(new Vector3(51f, 62f, 73f)));

    // Invalid swivel ZDO is a no-op
    SwivelComponentBridge.SyncAllPrefabsToSwivelPosition(null!, 500, SwivelComponentBridge.AllSwivelPieces[500]);

    // RemoveZdo removes piece
    SwivelComponentBridge.RemoveZdo(validPieceZdo);
    Assert.That(SwivelComponentBridge.AllSwivelPieces[500], Does.Not.Contain(validPieceZdo.m_uid));
    SwivelComponentBridge.RemoveZdo(foreignPieceZdo); // not in dict -> safe no-op
  }

  [Test]
  public void MotionState_RpcRequests_AndSetAuthoritativeMotion_CoverMoveAndRotateModes()
  {
    var (_, bridge, nv, _) = CreateSwivelBridge(801, isOwner: true);
    bridge.mode = SwivelMode.Move;
    bridge.startLocalPosition = Vector3.zero;
    bridge.movementOffset = new Vector3(0f, 4f, 0f);
    bridge.startRotation = Quaternion.identity;

    // Broadcast suppressed -> calls base directly
    bridge.prefabConfigSync._suppressMotionStateBroadcast = true;
    bridge.SetMotionState(MotionState.ToTarget);
    Assert.That(bridge.currentMotionState, Is.EqualTo(MotionState.ToTarget));
    bridge.prefabConfigSync._suppressMotionStateBroadcast = false;

    // Invalid netView -> early return
    var savedNv = bridge.m_nview;
    bridge.m_nview = null;
    bridge.SetMotionState(MotionState.ToStart);
    bridge.Request_NextMotionState();
    bridge.Request_SetMotionState(MotionState.AtTarget);
    bridge.m_nview = savedNv;

    // Same state -> ignored
    bridge.Config.MotionState = MotionState.AtStart;
    bridge.SetMotionState(MotionState.AtStart);

    // Owner transitioning to ToTarget updates motionTracker
    bridge.SetMotionState(MotionState.ToTarget);
    Assert.That(bridge.MotionState, Is.EqualTo(MotionState.AtStart)); // Config.MotionState unchanged by SetMotionState
    bridge.MotionState = MotionState.ToTarget;
    Assert.That(bridge.MotionState, Is.EqualTo(MotionState.ToTarget));

    // Non-owner with ShouldSyncClientOnlyUpdate
    FakeIsOwnerMap[nv] = false;
    SwivelComponent.ShouldSyncClientOnlyUpdate = true;
    bridge.Config.MotionState = MotionState.AtStart;
    bridge.SetMotionState(MotionState.ToStart);

    // RPC requests
    bridge.Request_NextMotionState();
    Assert.That(_nextMotionRpcCalls, Is.EqualTo(1));
    bridge.Request_SetMotionState(MotionState.AtTarget);
    Assert.That(_setMotionRpcCalls, Is.EqualTo(1));

    // SetAuthoritativeMotion: Move mode (authoritative)
    var moveData = new SwivelMotionUpdateData
    {
      MotionState = MotionState.ToTarget,
      StartTime = 10.0,
      Duration = 2f,
      FromProgress = 0.25f,
      ToProgress = 1f
    };
    bridge.SetAuthoritativeMotion(moveData, true);
    Assert.That(bridge.Config.MotionState, Is.EqualTo(MotionState.ToTarget));

    // SetAuthoritativeMotion: Rotate mode (non-authoritative applies rest pose)
    bridge.mode = SwivelMode.Rotate;
    var rotData = new SwivelMotionUpdateData
    {
      MotionState = MotionState.AtStart,
      StartTime = 12.0,
      Duration = 1f,
      FromProgress = 1f,
      ToProgress = 0f
    };
    bridge.SetAuthoritativeMotion(rotData, false);
    Assert.That(bridge.Config.MotionState, Is.EqualTo(MotionState.AtStart));
  }

  [Test]
  public void Lifecycle_UpdateCanRunBaseUpdate_PowerConsumer_AndGuardedMotionCheck()
  {
    var (_, bridge, nv, zdo) = CreateSwivelBridge(802, isOwner: true);
    var znet = new GameObject("ZNet").AddComponent<ZNet>();
    ZNetInstanceField?.SetValue(null, znet);
    _fakeIsDedicated = false;
    _fakeIsServer = true;

    Assert.That(bridge.SwivelPersistentId, Is.EqualTo(802));
    Assert.That(bridge.GetNetView(), Is.SameAs(nv));
    Assert.That(bridge.GetPieceContainer(), Is.SameAs(bridge.piecesContainer));
    Assert.That(bridge.ComponentName, Is.EqualTo(PrefabNames.SwivelPrefabName));
    Assert.That(bridge.CanRaycastHitPiece(), Is.True);
    Assert.That(bridge.CanPlacePiece(nv), Is.True);
    Assert.That(bridge.GetSyncedTime(), Is.EqualTo(123.45));

    // CanRunBaseUpdate branches
    bridge.OnActivationComplete(PendingPieceStateEnum.Complete);
    SwivelComponent.CanAllClientsSync = true;
    Assert.That(bridge.CanRunBaseUpdate(), Is.True);
    bridge.Update();

    SwivelComponent.CanAllClientsSync = false;
    Assert.That(bridge.CanRunBaseUpdate(), Is.True);
    FakeIsOwnerMap[nv] = false;
    Assert.That(bridge.CanRunBaseUpdate(), Is.False);
    var origNv = bridge.m_nview;
    bridge.m_nview = null;
    Assert.That(bridge.CanRunBaseUpdate(), Is.False);
    bridge.m_nview = origNv;

    _fakeIsDedicated = true;
    Assert.That(bridge.CanRunBaseUpdate(), Is.False);
    _fakeIsDedicated = false;

    // OnDisable -> OnEnable (with AllSwivelPieces registered), Start, OnInitComplete
    SwivelComponentBridge.AllSwivelPieces[802] = new HashSet<ZDOID>();
    bridge.OnDisable();
    bridge.OnEnable();
    bridge.Start();
    bridge.OnInitComplete();
    bridge.Register();

    // Call OnDestroy via reflection to cover cleanup teardown path
    typeof(SwivelComponentBridge)
      .GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!
      .Invoke(bridge, null);

    // Power consumer server vs client paths
    bridge.InitPowerConsumer();
    Assert.That(_powerUpdateRpcCalls, Is.GreaterThanOrEqualTo(1));

    _fakeIsServer = false;
    bridge.UpdatePowerConsumer();

    // GuardedMotionCheck coroutine: step with demanding power consumer at rest
    var handle = (global::PowerSystem.Services.PowerNetworkService.PowerConsumerBridgeHandle)bridge.swivelPowerConsumer!;
    handle.Bridge.Data.zdo = zdo;
    handle.Bridge.Data.SetDemandState(true);
    bridge.Config.MotionState = MotionState.AtStart;

    var routine = bridge.GuardedMotionCheck();
    Assert.That(routine.MoveNext(), Is.True); // WaitForFixedUpdate
    Assert.That(routine.MoveNext(), Is.True); // WaitForFixedUpdate after motion loop
    Assert.That(routine.MoveNext(), Is.True); // updates demand state & yields WaitForSeconds(30)
    Assert.That(handle.Bridge.Data.IsDemanding, Is.False);

    bridge.OnDisable();
    Assert.That(SwivelComponentBridge.ActiveInstances.ContainsKey(802), Is.False);
  }

  [Test]
  public void PieceManagement_AddRemoveDestroyCleanupAndCanDestroySwivel_WorkCorrectly()
  {
    var (swivelGo, bridge, swivelNv, _) = CreateSwivelBridge(803, isOwner: true);
    var vehicleGo = new GameObject("VehiclePieces");
    var vehiclePieces = vehicleGo.AddComponent<VehiclePiecesController>();
    bridge.m_vehiclePiecesController = vehiclePieces;
    Assert.That(bridge.m_vehicle, Is.Null);

    SwivelComponentBridge.ActiveInstances[803] = bridge;
    Assert.That(SwivelComponentBridge.TryAddPieceToSwivelContainer(803, swivelNv), Is.True);
    Assert.That(SwivelComponentBridge.TryAddPieceToSwivelContainer(9999, swivelNv), Is.False);

    // Same object bail
    Assert.That(bridge.TryBailOnSameObject(swivelGo), Is.True);
    bridge.AddNewPiece(swivelGo);
    Assert.That(bridge.m_pieces, Is.Empty);

    // Valid piece added via GameObject
    var pieceGo = new GameObject($"{PrefabNames.ValheimVehiclesPrefix}Plank");
    var pieceNv = pieceGo.AddComponent<ZNetView>();
    var pieceZdo = CreateZdo(2, 201);
    ZNetViewZdoField.SetValue(pieceNv, pieceZdo);
    var wnt = pieceGo.AddComponent<WearNTear>();

    bridge.AddNewPiece(pieceGo);
    Assert.That(bridge.m_pieces, Contains.Item(pieceNv));
    Assert.That(pieceGo.transform.parent, Is.SameAs(bridge.piecesContainer));
    Assert.That(VehicleAddedPieces, Contains.Item(pieceNv));
    Assert.That(_fixPieceMeshesCalls, Is.EqualTo(1));
    Assert.That(bridge.connectorContainer.gameObject.activeSelf, Is.False);
    Assert.That(SwivelComponentBridge.TryAddPieceToSwivelContainer(pieceNv, pieceZdo), Is.True);
    var plainZdo = CreateZdo(2, 202);
    Assert.That(SwivelComponentBridge.TryAddPieceToSwivelContainer(pieceNv, plainZdo), Is.False);
    bridge.RemovePiece(null!);
    bridge.AddNewPiece((ZNetView)null!);
    Assert.That(SwivelComponentBridge.CanDestroySwivel(swivelNv), Is.False);
    Assert.That(bridge.CanDestroy(), Is.False);

    // TrySetPieceToParent overloads & AddTempUtilityPiece stubs
    var freeGo = new GameObject("OtherObj");
    bridge.TrySetPieceToParent(freeGo, isForced: false);
    Assert.That(freeGo.transform.parent, Is.Null);
    bridge.TrySetPieceToParent(freeGo, isForced: true);
    Assert.That(freeGo.transform.parent, Is.SameAs(bridge.piecesContainer));
    bridge.TrySetPieceToParent(pieceNv);
    bridge.TrySetPieceToParent((ZNetView)null!);
    bridge.AddTempUtilityPiece(pieceNv);
    bridge.AddTempUtilityPiece(pieceGo);

    // Cleanup unparents pieces when ZNetScene and Game exist
    ZNetSceneInstanceField?.SetValue(null, new GameObject("Scene").AddComponent<ZNetScene>());
    GameInstanceField?.SetValue(null, new GameObject("Game").AddComponent<Game>());
    bridge.Cleanup();
    Assert.That(pieceGo.transform.parent, Is.Null);

    // DestroyPiece removes piece and re-enables connectorContainer
    bridge.DestroyPiece(null!);
    bridge.DestroyPiece(wnt);
    Assert.That(bridge.m_pieces, Is.Empty);
    Assert.That(VehicleRemovedPieces, Contains.Item(pieceNv));
    Assert.That(bridge.connectorContainer.gameObject.activeSelf, Is.True);
    Assert.That(bridge.CanDestroy(), Is.True);
    Assert.That(SwivelComponentBridge.CanDestroySwivel(swivelNv), Is.True);

    // Pending pieces block CanDestroySwivel
    BasePieceActivatorComponent.m_pendingPieces[803] = new List<ZNetView> { pieceNv };
    Assert.That(SwivelComponentBridge.CanDestroySwivel(swivelNv), Is.False);
    BasePieceActivatorComponent.m_pendingPieces.Clear();
    Assert.That(SwivelComponentBridge.CanDestroySwivel(null), Is.False);

    var nonSwivelNv = new GameObject("Plain").AddComponent<ZNetView>();
    Assert.That(SwivelComponentBridge.CanDestroySwivel(nonSwivelNv), Is.False);

    // Null nv in AddPiece queues pending piece
    bridge.AddPiece(null!);
  }

  [Test]
  public void WindDirectionRotation_AndOnTransformParentChanged_CoverBothVehicleAndStandalone()
  {
    var (swivelGo, bridge, _, _) = CreateSwivelBridge(804, isOwner: true);
    var envMan = new GameObject("EnvMan").AddComponent<EnvMan>();
    EnvManInstanceField?.SetValue(null, envMan);
    _fakeWindDir = new Vector3(1f, 0f, 0f);

    // Standalone wind rotation
    var standaloneRot = bridge.CalculateTargetWindDirectionRotation();
    Assert.That(float.IsNaN(standaloneRot.x), Is.False);

    // Attached to a non-land vehicle with mast
    var vehicleRoot = new GameObject("ShipRoot");
    var manager = vehicleRoot.AddComponent<VehicleManager>();
    var pieces = vehicleRoot.AddComponent<VehiclePiecesController>();
    var movement = vehicleRoot.AddComponent<VehicleMovementController>();
    var mast = new GameObject("Mast");
    mast.transform.localRotation = Quaternion.Euler(0f, 200f, 0f);
    movement.m_mastObject = mast;
    manager.MovementController = movement;
    pieces.Manager = manager;

    swivelGo.transform.SetParent(vehicleRoot.transform);
    bridge.OnTransformParentChanged();
    Assert.That(bridge.m_vehiclePiecesController, Is.SameAs(pieces));
    Assert.That(bridge.windDirectionTransform, Is.SameAs(mast.transform));

    bridge.startRotation = Quaternion.Euler(0f, 210f, 0f);
    bridge.maxRotationEuler = new Vector3(0f, 45f, 0f);
    var vehicleRot = bridge.CalculateTargetWindDirectionRotation();
    Assert.That(float.IsNaN(vehicleRot.y), Is.False);

    // AdjustDebuggerArrowLocation with colliders present
    var colGo = new GameObject("PieceCol");
    colGo.transform.SetParent(bridge.piecesContainer);
    var box = colGo.AddComponent<BoxCollider>();
    FakeColliderBounds[box] = new Bounds(new Vector3(1f, 2f, 3f), new Vector3(2f, 2f, 2f));
    typeof(SwivelComponentBridge)
      .GetMethod("AdjustDebuggerArrowLocation", BindingFlags.Instance | BindingFlags.NonPublic)!
      .Invoke(bridge, null);
    Assert.That(bridge.directionDebuggerArrow.position, Is.EqualTo(new Vector3(1f, 2f, 3f)));
  }
}
