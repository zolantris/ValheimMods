using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Structs;
using Zolantris.ModUtils;

namespace Cannons.Tests;

[TestFixture]
[NonParallelizable]
public class CannonHandHeldControllerTests
{
  private const string HarmonyId = "com.valheimvehicles.tests.cannonhandheldcontroller";

  private static readonly FieldInfo ZNetViewZdoField = AccessTools.Field(typeof(ZNetView), "m_zdo")!;
  private static readonly FieldInfo AmmoSolidField = AccessTools.Field(typeof(AmmoController), "_solidAmmo")!;
  private static readonly FieldInfo AmmoExplosiveField = AccessTools.Field(typeof(AmmoController), "_explosiveAmmo")!;
  private static readonly FieldInfo ZNetSceneInstanceField =
    AccessTools.Field(typeof(ZNetScene), "s_instance") ?? AccessTools.Field(typeof(ZNetScene), "m_instance")!;
  private static readonly FieldInfo GameCameraInstanceField =
    AccessTools.Field(typeof(GameCamera), "m_instance") ?? AccessTools.Field(typeof(GameCamera), "s_instance")!;
  private static readonly FieldInfo GameCameraCameraField =
    AccessTools.Field(typeof(GameCamera), "m_camera")!;
  private static readonly FieldInfo CannonControllerOnFiredField =
    AccessTools.Field(typeof(CannonController), "OnFired")!;
  private static readonly Type LocalizationType =
    Type.GetType("Localization, assembly_guiutils") ?? AccessTools.TypeByName("Localization")!;
  private static readonly FieldInfo LocalizationInstanceField =
    AccessTools.Field(LocalizationType, "m_instance") ?? AccessTools.Field(LocalizationType, "s_instance")!;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private Action<LogLevel, string>? _previousLogSink;
  private LogLevel _previousActiveLogLevel;
  private LogLevel _previousGlobalLogLevel;
  private static readonly FieldInfo GlobalLogLevelField =
    AccessTools.Field(typeof(LoggerProvider), "GlobalLogLevel")!;

  private Player? _origLocalPlayer;
  private object? _origZNetScene;
  private object? _origGameCamera;
  private object? _origLocalization;
  private RPCEntity? _origRpc;
  private Dictionary<string, RPCEntity>? _origRpcEntities;
  private Dictionary<int, string>? _origRpcHashMap;
  private HashSet<string>? _origRpcNames;
  private float _origMinPitch;
  private float _origMaxPitch;
  private float _origMinYaw;
  private float _origMaxYaw;
  private float _origSqrThreshold;
  private bool _origShouldUpdate;

  private static readonly Dictionary<ZNetView, bool> NetViewValidMap = new();
  private static readonly Dictionary<ZNetView, bool> NetViewOwnerMap = new();
  private static readonly Dictionary<ZDOID, GameObject?> SceneInstances = new();
  private static readonly List<(Player Player, Vector3 Dir, float Force)> PushbackCalls = new();
  private static readonly List<Player> ResetLoadedWeaponCalls = new();
  private static readonly List<(long PeerId, ZPackage Pkg)> RpcSendCalls = new();
  private static readonly List<(AmmoController Ammo, CannonballVariant Variant, int Amount)> AmmoConsumedCalls = new();
  private static readonly List<(CannonHandHeldController Controller, CannonFireData Data, int Remaining, bool IsManual, bool IsHost)> FireCalls = new();
  private static readonly List<(Vector3 Start, Vector3 End)> DebugLines = new();
  private static readonly List<(LogLevel Level, string Message)> Logged = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityRenderingHarnessModule());

    _previousLogSink = LoggerProvider.FallbackLogSink;
    _previousActiveLogLevel = LoggerProvider.ActiveLogLevel;
    _previousGlobalLogLevel = (LogLevel)(GlobalLogLevelField.GetValue(null) ?? LogLevel.All);
    LoggerProvider.ActiveLogLevel = LogLevel.All;
    GlobalLogLevelField.SetValue(null, LogLevel.All);
    Logged.Clear();
    LoggerProvider.FallbackLogSink = (lvl, msg) => Logged.Add((lvl, msg));

    _origLocalPlayer = Player.m_localPlayer;
    _origZNetScene = ZNetSceneInstanceField.GetValue(null);
    _origGameCamera = GameCameraInstanceField.GetValue(null);
    _origLocalization = LocalizationInstanceField.GetValue(null);
    _origRpc = CannonHandHeldController.FireHandHeldCannon_RPC;
    _origRpcEntities = new Dictionary<string, RPCEntity>(RPCManager.rpcEntities);
    _origRpcHashMap = new Dictionary<int, string>(RPCManager.RPCHashIdsToHashNames);
    _origRpcNames = new HashSet<string>(RPCManager.registeredRpcNames);
    _origMinPitch = CannonHandHeldController.minPitch;
    _origMaxPitch = CannonHandHeldController.maxPitch;
    _origMinYaw = CannonHandHeldController.minYaw;
    _origMaxYaw = CannonHandHeldController.maxYaw;
    _origSqrThreshold = CannonHandHeldController.SquareMagnitudeThreshold;
    _origShouldUpdate = CannonHandHeldController.ShouldUpdate;

    CannonHandHeldController.minPitch = -70f;
    CannonHandHeldController.maxPitch = 70f;
    CannonHandHeldController.minYaw = -30f;
    CannonHandHeldController.maxYaw = 50f;
    CannonHandHeldController.SquareMagnitudeThreshold = 1e-6f;
    CannonHandHeldController.ShouldUpdate = true;

    Player.m_localPlayer = null;
    ZNetSceneInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene)));
    GameCameraInstanceField.SetValue(null, null);
    LocalizationInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(LocalizationType));

    NetViewValidMap.Clear();
    NetViewOwnerMap.Clear();
    SceneInstances.Clear();
    PushbackCalls.Clear();
    ResetLoadedWeaponCalls.Clear();
    RpcSendCalls.Clear();
    AmmoConsumedCalls.Clear();
    FireCalls.Clear();
    DebugLines.Clear();

    _harmony = new Harmony(HarmonyId);
    PatchAll();

    CannonHandHeldController.FireHandHeldCannon_RPC =
      new RPCEntity(nameof(CannonHandHeldController.RPC_FireHandHeldCannon), CannonHandHeldController.RPC_FireHandHeldCannon);
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(HarmonyId);

    Player.m_localPlayer = _origLocalPlayer;
    ZNetSceneInstanceField.SetValue(null, _origZNetScene);
    GameCameraInstanceField.SetValue(null, _origGameCamera);
    LocalizationInstanceField.SetValue(null, _origLocalization);
    CannonHandHeldController.FireHandHeldCannon_RPC = _origRpc!;
    CannonHandHeldController.minPitch = _origMinPitch;
    CannonHandHeldController.maxPitch = _origMaxPitch;
    CannonHandHeldController.minYaw = _origMinYaw;
    CannonHandHeldController.maxYaw = _origMaxYaw;
    CannonHandHeldController.SquareMagnitudeThreshold = _origSqrThreshold;
    CannonHandHeldController.ShouldUpdate = _origShouldUpdate;

    RPCManager.rpcEntities.Clear();
    foreach (var kv in _origRpcEntities!) RPCManager.rpcEntities[kv.Key] = kv.Value;
    RPCManager.RPCHashIdsToHashNames.Clear();
    foreach (var kv in _origRpcHashMap!) RPCManager.RPCHashIdsToHashNames[kv.Key] = kv.Value;
    RPCManager.registeredRpcNames.Clear();
    foreach (var n in _origRpcNames!) RPCManager.registeredRpcNames.Add(n);

    LoggerProvider.ActiveLogLevel = _previousActiveLogLevel;
    GlobalLogLevelField.SetValue(null, _previousGlobalLogLevel);
    LoggerProvider.FallbackLogSink = _previousLogSink;
    _unity.Dispose();
  }

  private void PatchAll()
  {
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.Awake)), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.Start)), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.FixedUpdate)), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.OnEnable)), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.OnDisable)), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.OnDestroy)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.Fire)), nameof(CannonController_Fire));

    TryPatchPrefix(AccessTools.Method(typeof(AmmoController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(AmmoController), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(AmmoController), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(AmmoController), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(AmmoController), nameof(AmmoController.OnAmmoChangedFromVariant)), nameof(AmmoController_OnAmmoChangedFromVariant));

    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(ZNetView_IsValid));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)), nameof(ZNetView_IsOwner));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)), nameof(ZNetView_GetZDO));

    TryPatchPrefix(AccessTools.Method(typeof(Player), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "Start"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Character), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Character), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Humanoid), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Humanoid), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(GameCamera), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(GameCamera), "OnDestroy"), nameof(SkipMethod));

    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.ApplyPushback), new[] { typeof(Vector3), typeof(float) }), nameof(Player_ApplyPushback));
    PatchPrefix(AccessTools.Method(typeof(Humanoid), nameof(Humanoid.ResetLoadedWeapon)), nameof(Player_ResetLoadedWeapon));
    TryPatchPrefix(AccessTools.DeclaredMethod(typeof(Player), nameof(Humanoid.ResetLoadedWeapon)), nameof(Player_ResetLoadedWeapon));
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.FindInstance), new[] { typeof(ZDOID) }), nameof(ZNetScene_FindInstance));
    PatchPrefix(AccessTools.Method(typeof(RPCEntity), nameof(RPCEntity.Send), new[] { typeof(long), typeof(ZPackage), typeof(bool) }), nameof(RPCEntity_Send));
    PatchPrefix(AccessTools.Method(typeof(RuntimeDebugLineDrawer), nameof(RuntimeDebugLineDrawer.DrawLine)), nameof(DebugLine_Draw));
    PatchPrefix(AccessTools.Method(LocalizationType, "Localize", new[] { typeof(string) }), nameof(Localization_Localize));
  }

  private void TryPatchPrefix(MethodBase? target, string prefixName)
  {
    if (target != null) PatchPrefix(target, prefixName);
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} not found.");
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(CannonHandHeldControllerTests), prefixName));
  }

  private static bool SkipMethod() => false;

  private static bool ZNetView_IsValid(ZNetView __instance, ref bool __result)
  {
    __result = NetViewValidMap.TryGetValue(__instance, out var v) && v;
    return false;
  }

  private static bool ZNetView_IsOwner(ZNetView __instance, ref bool __result)
  {
    __result = NetViewOwnerMap.TryGetValue(__instance, out var v) && v;
    return false;
  }

  private static bool ZNetView_GetZDO(ZNetView __instance, ref ZDO? __result)
  {
    __result = (ZDO?)ZNetViewZdoField.GetValue(__instance);
    return false;
  }

  private static bool Player_ApplyPushback(Character __instance, Vector3 dir, float pushForce)
  {
    if (__instance is Player p) PushbackCalls.Add((p, dir, pushForce));
    return false;
  }

  private static bool Player_ResetLoadedWeapon(Humanoid __instance)
  {
    if (__instance is Player p) ResetLoadedWeaponCalls.Add(p);
    return false;
  }

  private static bool ZNetScene_FindInstance(ZDOID id, ref GameObject? __result)
  {
    SceneInstances.TryGetValue(id, out __result);
    return false;
  }

  private static bool RPCEntity_Send(long peerId, ZPackage pkg)
  {
    RpcSendCalls.Add((peerId, pkg));
    return false;
  }

  private static bool AmmoController_OnAmmoChangedFromVariant(AmmoController __instance, CannonballVariant variant, int delta)
  {
    AmmoConsumedCalls.Add((__instance, variant, delta));
    return false;
  }

  private static bool CannonController_Fire(CannonController __instance, CannonFireData data, int remainingAmmo, bool isManualFiring, bool isHost, ref bool __result)
  {
    FireCalls.Add(((CannonHandHeldController)__instance, data, remainingAmmo, isManualFiring, isHost));
    __result = remainingAmmo > 0;
    return false;
  }

  private static bool DebugLine_Draw(Vector3 start, Vector3 end)
  {
    DebugLines.Add((start, end));
    return false;
  }

  private static bool Localization_Localize(string text, ref string __result)
  {
    __result = $"LOC:{text}";
    return false;
  }

  private static ZNetView AttachZNetView(GameObject go, ulong id, bool valid = true, bool owner = true)
  {
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    UnityTestHarness.Current!.Registry.RegisterComponent(go, nv);
    var zdo = new ZDO { m_uid = new ZDOID(77L, (uint)id) };
    ZNetViewZdoField.SetValue(nv, zdo);
    NetViewValidMap[nv] = valid;
    NetViewOwnerMap[nv] = owner;
    SceneInstances[zdo.m_uid] = go;
    return nv;
  }

  private sealed class HandHeldRig
  {
    public GameObject PlayerGo = null!;
    public Player Player = null!;
    public ZNetView NetView = null!;
    public GameObject ItemGo = null!;
    public CannonHandHeldController Controller = null!;
    public AmmoController Ammo = null!;
    public Transform RotParent = null!;
    public Transform Rotational = null!;
    public Transform Shooter = null!;
  }

  private static HandHeldRig CreateRig(bool withPlayer = true, bool withNetView = true, bool owner = true, int solidAmmo = 5, int explosiveAmmo = 3)
  {
    var playerGo = new GameObject("PlayerRoot");
    Player? player = null;
    ZNetView? nv = null;

    if (withPlayer)
    {
      player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
      UnityTestHarness.Current!.Registry.RegisterComponent(playerGo, player);
    }

    if (withNetView)
    {
      nv = AttachZNetView(playerGo, 10u, valid: true, owner: owner);
    }

    var itemGo = new GameObject("HandCannon");
    itemGo.transform.SetParent(playerGo.transform, false);

    var rotParent = new GameObject("RotParent");
    rotParent.transform.SetParent(itemGo.transform, false);

    var rotational = new GameObject("Rotational");
    rotational.transform.SetParent(rotParent.transform, false);

    var shooter = new GameObject("Shooter");
    shooter.transform.SetParent(rotational.transform, false);

    var aimPoint = new GameObject("AimPoint");
    aimPoint.transform.SetParent(shooter.transform, false);

    var loader = new GameObject("Loader");
    loader.transform.SetParent(shooter.transform, false);

    var ammo = itemGo.AddComponent<AmmoController>();
    AmmoSolidField.SetValue(ammo, solidAmmo);
    AmmoExplosiveField.SetValue(ammo, explosiveAmmo);

    var controller = itemGo.AddComponent<CannonHandHeldController>();
    controller.ammoController = ammo;
    controller.cannonRotationalTransform = rotational.transform;
    controller.cannonShooterTransform = shooter.transform;
    controller.cannonShooterAimPoint = aimPoint.transform;
    controller.shootingBarrelParts.Add(new CannonController.BarrelPart { projectileLoader = loader.transform });
    controller.AmmoVariant = CannonballVariant.Solid;

    return new HandHeldRig
    {
      PlayerGo = playerGo,
      Player = player!,
      NetView = nv!,
      ItemGo = itemGo,
      Controller = controller,
      Ammo = ammo,
      RotParent = rotParent.transform,
      Rotational = rotational.transform,
      Shooter = shooter.transform
    };
  }

  [Test]
  public void Lifecycle_OnCannonFire_AndHoverMethods_BehaveAsExpected()
  {
    var rig = CreateRig(withPlayer: true, withNetView: true);
    rig.Controller.Start();

    Assert.That(rig.Controller.m_nview, Is.SameAs(rig.NetView));
    Assert.That(rig.Controller.ammoController, Is.SameAs(rig.Ammo));

    // OnEnable wires OnFired -> OnCannonFire
    (CannonControllerOnFiredField.GetValue(rig.Controller) as Action)?.Invoke();
    Assert.That(PushbackCalls, Has.Count.EqualTo(1));
    Assert.That(PushbackCalls[0].Player, Is.SameAs(rig.Player));
    Assert.That(PushbackCalls[0].Force, Is.EqualTo(0.2f).Within(1e-5f));
    Assert.That(ResetLoadedWeaponCalls, Is.EqualTo(new[] { rig.Player }));

    // OnDisable detaches OnCannonFire
    rig.ItemGo.SetActive(false);
    (CannonControllerOnFiredField.GetValue(rig.Controller) as Action)?.Invoke();
    Assert.That(PushbackCalls, Has.Count.EqualTo(1));

    // Hover methods
    Assert.That(rig.Controller.GetHoverText(), Is.EqualTo("LOC:$valheim_vehicles_cannon_handheld_item (H)"));
    Assert.That(rig.Controller.GetHoverName(), Is.EqualTo("LOC:$valheim_vehicles_cannon_handheld_item"));
    Assert.That(rig.Controller.GetHoverOffset(), Is.EqualTo(0f));

    // OnCannonFire without parent Player safely returns
    var orphan = CreateRig(withPlayer: false, withNetView: false);
    Assert.DoesNotThrow(() => orphan.Controller.OnCannonFire());
  }

  [Test]
  public void FixedUpdate_GuardsShouldUpdate_PlayerParent_Camera_AndAimsWithClampingAndDebugDraw()
  {
    var rig = CreateRig(withPlayer: true, withNetView: true);
    rig.Controller.debugDraw = true;
    rig.Controller.defaultElevationDegrees = 5f;

    // ShouldUpdate = false -> early return
    CannonHandHeldController.ShouldUpdate = false;
    rig.Controller.FixedUpdate();
    Assert.That(rig.Controller.playerParentTransform, Is.Null);

    // TryInitController lazily resolves ammoController when field is null, and returns false if missing
    CannonHandHeldController.ShouldUpdate = true;
    rig.Controller.ammoController = null!;
    var noAmmoRig = CreateRig(withPlayer: true, withNetView: false);
    UnityEngine.Object.DestroyImmediate(noAmmoRig.Ammo);
    noAmmoRig.Controller.ammoController = null!;
    noAmmoRig.Controller.FixedUpdate();
    Assert.That(noAmmoRig.Controller.playerParentTransform, Is.Null);

    // No Player parent -> clears parent refs and returns
    var orphan = CreateRig(withPlayer: false, withNetView: false);
    orphan.Controller.FixedUpdate();
    Assert.That(orphan.Controller.playerParentTransform, Is.Null);
    Assert.That(orphan.Controller.playerParentComponent, Is.Null);

    // Non-local player uses playerParentTransform.forward relative to rotational parent
    rig.PlayerGo.transform.rotation = Quaternion.Euler(0f, 80f, 0f);
    rig.RotParent.localRotation = Quaternion.Euler(0f, -80f, 0f); // relative yaw = +80f -> clamped to maxYaw (50f)
    rig.Controller.FixedUpdate();
    Assert.That(rig.Controller.playerParentTransform, Is.SameAs(rig.PlayerGo.transform));
    var nonLocalAngles = rig.Rotational.localRotation.eulerAngles;
    var yaw = nonLocalAngles.y > 180f ? nonLocalAngles.y - 360f : nonLocalAngles.y;
    var pitch = nonLocalAngles.x > 180f ? nonLocalAngles.x - 360f : nonLocalAngles.x;
    Assert.That(yaw, Is.EqualTo(50f).Within(0.1f));
    Assert.That(pitch, Is.EqualTo(-5f).Within(0.1f));
    Assert.That(DebugLines, Has.Count.EqualTo(1));

    // Calling again with same direction skips transform rewrite
    rig.Rotational.localRotation = Quaternion.identity;
    rig.Controller.FixedUpdate();
    Assert.That(rig.Rotational.localRotation, Is.EqualTo(Quaternion.identity));

    // Local player with null GameCamera returns early
    Player.m_localPlayer = rig.Player;
    GameCameraInstanceField.SetValue(null, null);
    rig.RotParent.localRotation = Quaternion.identity;
    rig.PlayerGo.transform.rotation = Quaternion.Euler(0f, -20f, 0f);
    rig.Controller.FixedUpdate();
    Assert.That(rig.Rotational.localRotation, Is.EqualTo(Quaternion.identity));

    // Local player with GameCamera but null m_camera returns early
    var gameCam = (GameCamera)RuntimeHelpers.GetUninitializedObject(typeof(GameCamera));
    GameCameraInstanceField.SetValue(null, gameCam);
    GameCameraCameraField.SetValue(gameCam, null);
    rig.Controller.FixedUpdate();
    Assert.That(rig.Rotational.localRotation, Is.EqualTo(Quaternion.identity));

    // Local player with valid camera aims using camera forward
    var camGo = new GameObject("MainCam");
    camGo.transform.rotation = Quaternion.Euler(-20f, -80f, 0f); // relative yaw = -60f -> clamped to -30f
    var cam = (Camera)RuntimeHelpers.GetUninitializedObject(typeof(Camera));
    UnityTestHarness.Current!.Registry.RegisterComponent(camGo, cam);
    GameCameraCameraField.SetValue(gameCam, cam);
    rig.Controller.FixedUpdate();

    var localAngles = rig.Rotational.localRotation.eulerAngles;
    var localYaw = localAngles.y > 180f ? localAngles.y - 360f : localAngles.y;
    Assert.That(localYaw, Is.EqualTo(-30f).Within(0.5f));
  }

  [Test]
  public void Request_FireHandHeld_HandlesAmmo_MissingNetView_OwnerAndNonOwner()
  {
    // 0 ammo -> early return
    var emptyRig = CreateRig(withPlayer: true, withNetView: true, solidAmmo: 0, explosiveAmmo: 0);
    emptyRig.Controller.Request_FireHandHeld();
    Assert.That(RpcSendCalls, Is.Empty);

    // Missing ZNetView -> warns and returns
    var noNvRig = CreateRig(withPlayer: true, withNetView: false, solidAmmo: 5);
    noNvRig.Controller.Request_FireHandHeld();
    Assert.That(RpcSendCalls, Is.Empty);
    Assert.That(Logged.Exists(l => l.Level == LogLevel.Warning), Is.True);

    // No barrels -> CreateCannonFireDataFromHandHeld returns null
    var noBarrelRig = CreateRig(withPlayer: true, withNetView: true, solidAmmo: 5);
    noBarrelRig.Controller.shootingBarrelParts.Clear();
    noBarrelRig.Controller.Request_FireHandHeld();
    Assert.That(RpcSendCalls, Is.Empty);

    // Owner sends RPC and decrements ammo
    var ownerRig = CreateRig(withPlayer: true, withNetView: true, owner: true, solidAmmo: 5);
    ownerRig.Controller.Request_FireHandHeld();
    Assert.That(RpcSendCalls, Has.Count.EqualTo(1));
    Assert.That(RpcSendCalls[0].PeerId, Is.EqualTo(ZNetView.Everybody));
    Assert.That(AmmoConsumedCalls, Has.Count.EqualTo(1));
    Assert.That(AmmoConsumedCalls[0].Variant, Is.EqualTo(CannonballVariant.Solid));
    Assert.That(AmmoConsumedCalls[0].Amount, Is.EqualTo(1));

    // Non-owner sends RPC but does NOT decrement ammo (warns)
    Logged.Clear();
    var nonOwnerRig = CreateRig(withPlayer: true, withNetView: true, owner: false, solidAmmo: 5);
    nonOwnerRig.Controller.Request_FireHandHeld();
    Assert.That(RpcSendCalls, Has.Count.EqualTo(2));
    Assert.That(AmmoConsumedCalls, Has.Count.EqualTo(1));
    Assert.That(Logged.Exists(l => l.Level == LogLevel.Warning), Is.True);
  }

  [Test]
  public void RegisterRPCs_RPC_FireHandHeldCannon_AndFireHandHeldCannon_CoverAllPaths()
  {
    CannonHandHeldController.RegisterCannonControllerRPCs();
    Assert.That(CannonHandHeldController.FireHandHeldCannon_RPC, Is.Not.Null);

    var rig = CreateRig(withPlayer: true, withNetView: true, owner: true, solidAmmo: 4);
    rig.Controller.m_nview = rig.NetView;
    var validZdoid = rig.NetView.GetZDO()!.m_uid;

    // Missing scene instance
    var missingData = new CannonFireData
    {
      cannonControllerZDOID = new ZDOID(999L, 999u),
      cannonShootingPositions = new List<Vector3> { Vector3.zero }
    };
    var missingPkg = CannonFireData.WriteToPackage(missingData);
    var missingEnum = CannonHandHeldController.RPC_FireHandHeldCannon(1L, missingPkg);
    Assert.That(missingEnum.MoveNext(), Is.False);
    Assert.That(FireCalls, Is.Empty);

    // Instance exists but no CannonHandHeldController child
    var emptyObj = new GameObject("NoController");
    var emptyId = new ZDOID(88L, 88u);
    SceneInstances[emptyId] = emptyObj;
    var noCtrlPkg = CannonFireData.WriteToPackage(new CannonFireData
    {
      cannonControllerZDOID = emptyId,
      cannonShootingPositions = new List<Vector3> { Vector3.zero }
    });
    var noCtrlEnum = CannonHandHeldController.RPC_FireHandHeldCannon(1L, noCtrlPkg);
    Assert.That(noCtrlEnum.MoveNext(), Is.False);
    Assert.That(FireCalls, Is.Empty);

    // Valid instance dispatches FireHandHeldCannon with owner flag
    var validPkg = CannonFireData.WriteToPackage(new CannonFireData
    {
      cannonControllerZDOID = validZdoid,
      allocatedAmmo = 1,
      ammoVariant = CannonballVariant.Solid,
      shootingDirection = Vector3.forward,
      cannonLocalRotation = Quaternion.identity,
      cannonShootingPositions = new List<Vector3> { Vector3.zero }
    });
    var validEnum = CannonHandHeldController.RPC_FireHandHeldCannon(1L, validPkg);
    Assert.That(validEnum.MoveNext(), Is.False);
    Assert.That(FireCalls, Has.Count.EqualTo(1));
    Assert.That(FireCalls[0].Controller, Is.SameAs(rig.Controller));
    Assert.That(FireCalls[0].IsHost, Is.True);

    // FireHandHeldCannon returns false when ammo is 0
    AmmoSolidField.SetValue(rig.Ammo, 0);
    Assert.That(rig.Controller.FireHandHeldCannon(missingData, isHost: false), Is.False);
  }
}
