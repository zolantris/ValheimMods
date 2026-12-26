using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Helpers;
using ValheimVehicles.SharedScripts.Structs;
using Zolantris.ModUtils;

namespace Cannons.Tests;

[TestFixture]
[NonParallelizable]
public class TargetControllerTests
{
  private const string HarmonyId = "com.valheimvehicles.tests.targetcontroller";
  private const BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private Action<LogLevel, string>? _previousLogSink;
  private ConfigFile _tempConfig = null!;
  private string _tempConfigPath = null!;

  // Saved static state
  private float _origMaxAsyncSearchTime;
  private float _origDefendPlayerSafeRadius;
  private float _origDiscoveryRadius;
  private float _origMaxDefendSearchRadius;
  private Vector3 _origMaxDefendAreaSearch;
  private bool _origCanShootPlayer;
  private float _origFiringCooldown;
  private float _origFiringDelayPerCannon;
  private RPCEntity? _origFireCannonGroupRpc;
  private RPCEntity? _origAutoFireCannonGroupRpc;
  private RPCEntity? _origSyncCannonGroupRpc;
  private Dictionary<string, RPCEntity>? _origRpcEntities;
  private Dictionary<int, string>? _origRpcHashIds;
  private HashSet<string>? _origRegisteredRpcNames;
  private ConfigEntry<float>? _origTiltAdjustSpeedConfig;
  private object? _origZNetInstance;
  private object? _origZNetSceneInstance;
  private object? _origZDOManInstance;
  private object? _origZRoutedRpcInstance;
  private object? _origLocalizationInstance;
  private Player? _origLocalPlayer;
  private float _origCachedCannonTiltLerp;

  // Singleton field lookups
  private static readonly FieldInfo ZNetInstanceField =
    AccessTools.Field(typeof(ZNet), "s_instance") ?? AccessTools.Field(typeof(ZNet), "m_instance")!;
  private static readonly FieldInfo ZNetSceneInstanceField =
    AccessTools.Field(typeof(ZNetScene), "s_instance") ?? AccessTools.Field(typeof(ZNetScene), "m_instance")!;
  private static readonly FieldInfo ZDOManInstanceField =
    AccessTools.Field(typeof(ZDOMan), "s_instance") ?? AccessTools.Field(typeof(ZDOMan), "m_instance")!;
  private static readonly FieldInfo ZRoutedRpcInstanceField =
    AccessTools.Field(typeof(ZRoutedRpc), "s_instance") ?? AccessTools.Field(typeof(ZRoutedRpc), "m_instance")!;
  private static readonly Type LocalizationType =
    Type.GetType("Localization, assembly_guiutils") ?? AccessTools.TypeByName("Localization")!;
  private static readonly FieldInfo LocalizationInstanceField =
    AccessTools.Field(LocalizationType, "m_instance") ?? AccessTools.Field(LocalizationType, "s_instance")!;
  private static readonly MethodInfo ZPkgWriteZdoid = typeof(ZPackage).GetMethod("Write", new[] { typeof(ZDOID) })!;
  private static readonly MethodInfo ZPkgWriteInt = typeof(ZPackage).GetMethod("Write", new[] { typeof(int) })!;
  private static readonly MethodInfo ZPkgWriteFloat = typeof(ZPackage).GetMethod("Write", new[] { typeof(float) })!;
  private static readonly FieldInfo ZNetViewZdoField =
    AccessTools.Field(typeof(ZNetView), "m_zdo")!;
  private static readonly FieldInfo AmmoSolidField =
    AccessTools.Field(typeof(AmmoController), "_solidAmmo")!;
  private static readonly FieldInfo AmmoExplosiveField =
    AccessTools.Field(typeof(AmmoController), "_explosiveAmmo")!;
  private static readonly FieldInfo CachedCannonTiltLerpField =
    AccessTools.Field(typeof(TargetController), "_cachedCannonTiltLerp")!;
  private static readonly FieldInfo PiecesControllerField =
    AccessTools.Field(typeof(TargetController), "_piecesController")!;
  private static readonly FieldInfo PlayerAreaTriggersField =
    AccessTools.Field(typeof(TargetController), "_playerAreaTriggers")!;
  private static readonly FieldInfo SpawnedAreaTriggersField =
    AccessTools.Field(typeof(TargetController), "_spawnedDefenseAreaTriggers")!;
  private static readonly FieldInfo ManualCannonGroupsField =
    AccessTools.Field(typeof(TargetController), "_manualCannonGroups")!;
  private static readonly FieldInfo ManualGroupTiltUnderscoreField =
    AccessTools.Field(typeof(TargetController), "_manualGroupTilt")!;
  private static readonly FieldInfo ManualGroupTiltNoUnderscoreField =
    AccessTools.Field(typeof(TargetController), "manualGroupTilt")!;
  private static readonly FieldInfo ManualFireRoutinesField =
    AccessTools.Field(typeof(TargetController), "_manualFireCannonsRoutines")!;
  private static readonly FieldInfo AcquireTargetsRoutineField =
    AccessTools.Field(typeof(TargetController), "_acquireTargetsRoutine")!;
  private static readonly FieldInfo AutoFireRoutineField =
    AccessTools.Field(typeof(TargetController), "_autoFireCannonsRoutine")!;
  private static readonly FieldInfo SyncSchedulerRoutineField =
    AccessTools.Field(typeof(TargetController), "_cannonGroupSyncScheduler")!;
  private static readonly FieldInfo LastStartBlockTimeField =
    AccessTools.Field(typeof(TargetController), "_lastStartBlockTime")!;
  private static readonly FieldInfo GroupedCannonsField =
    AccessTools.Field(typeof(TargetController), "_groupedCannons")!;
  private static readonly FieldInfo DefenseAreaTriggerEnemiesField =
    AccessTools.Field(typeof(DefenseAreaTrigger), "_currentEnemies")!;

  // Dynamic test hook state
  private static float _deltaTime = 0.05f;
  private static float _fixedDeltaTime = 0.02f;
  private static float _fixedTime = 10f;
  private static Collider[] _overlapSphereResult = Array.Empty<Collider>();
  private static readonly List<(Collider A, Collider B, bool Ignore)> IgnoreCollisionCalls = new();
  private static readonly Dictionary<Collider, LayerMask> ColliderIncludeLayers = new();
  private static readonly Dictionary<Collider, bool> ColliderIsTrigger = new();
  private static readonly Dictionary<SphereCollider, float> SphereRadii = new();
  private static readonly Dictionary<BoxCollider, Vector3> BoxSizes = new();
  private static readonly List<(Vector3 Center, float Radius)> GizmoSpheres = new();
  private static readonly List<(Vector3 Center, Vector3 Size)> GizmoCubes = new();
  private static Color _gizmoColor;

  private static readonly Dictionary<ZDOID, GameObject?> ZNetSceneInstances = new();
  private static Func<ZDOID, GameObject?>? _findInstanceOverride;
  private static readonly List<ZDOID> RequestedZdos = new();
  private static readonly Dictionary<ZNetView, bool> NetViewValidMap = new();
  private static readonly Dictionary<ZNetView, bool> NetViewOwnerMap = new();
  private static readonly Dictionary<ZNetView, ZDO?> NetViewZdoMap = new();
  private static readonly Dictionary<ZNetView, bool> NetViewClaimedMap = new();
  private static bool _znetIsServer = true;
  private static readonly List<(long PeerId, string MethodName, ZPackage Pkg)> SentRoutedRpcs = new();
  private static readonly List<string> PlayerMessages = new();
  private static readonly List<WearNTear> DestroyedWearNTears = new();
  private static readonly List<string> LoggedMessages = new();

  private sealed class FakeCharacterState
  {
    public bool IsPlayer;
    public bool IsTamed;
    public bool IsDead;
  }

  private static readonly Dictionary<Character, FakeCharacterState> CharacterStates = new();
  private static Func<CannonController, Transform, (bool CanHit, Vector3 AimPoint)>? _canHitHandler;
  private static Func<CannonController, CannonFireData, int, bool, bool, bool>? _cannonFireHandler;
  private static readonly List<(CannonController Cannon, float Tilt)> ManualTiltCalls = new();
  private static readonly List<(AmmoController Ammo, int Solid, int Explosive)> AmmoChangedCalls = new();
  private static readonly List<Coroutine> StartedCoroutines = new();
  private static readonly List<TargetController> StopAllCoroutinesCalls = new();
  private static readonly List<(long Sender, string RpcName, ZPackage Pkg)> InvokedNearbyRpcs = new();
  private static readonly List<(long PeerId, ZPackage Pkg)> SyncSendCalls = new();
  private static readonly List<ZPackage> FireGroupSendCalls = new();
  private static readonly List<(ZPackage Pkg, ZDO Zdo, float Distance)> AutoFireSendNearbyCalls = new();

  // Test double for GameObject.Destroy tracking (avoiding breaking NUnity's real Destroy)
  private static readonly List<UnityEngine.Object> DestroyedObjects = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());

    _previousLogSink = LoggerProvider.FallbackLogSink;
    LoggedMessages.Clear();
    LoggerProvider.FallbackLogSink = (_, msg) => LoggedMessages.Add(msg);

    _tempConfigPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"vv_target_ctrl_{Guid.NewGuid():N}.cfg");
    _tempConfig = new ConfigFile(_tempConfigPath, false);

    // Save static state
    _origMaxAsyncSearchTime = TargetController.maxAsyncSearchTimeInSeconds;
    _origDefendPlayerSafeRadius = TargetController.DEFEND_PLAYER_SAFE_RADIUS;
    _origDiscoveryRadius = TargetController.CannonControlCenterDiscoveryRadius;
    _origMaxDefendSearchRadius = TargetController.MAX_DEFEND_SEARCH_RADIUS;
    _origMaxDefendAreaSearch = TargetController.MAX_DEFEND_AREA_SEARCH;
    _origCanShootPlayer = TargetController.canShootPlayer;
    _origFiringCooldown = TargetController.FiringCooldown;
    _origFiringDelayPerCannon = TargetController.FiringDelayPerCannon;
    _origFireCannonGroupRpc = TargetController.FireCannonGroup_RPC;
    _origAutoFireCannonGroupRpc = TargetController.AutoFireCannonGroup_RPC;
    _origSyncCannonGroupRpc = TargetController.SyncCannonGroup_RPC;
    _origRpcEntities = new Dictionary<string, RPCEntity>(RPCManager.rpcEntities);
    _origRpcHashIds = new Dictionary<int, string>(RPCManager.RPCHashIdsToHashNames);
    _origRegisteredRpcNames = new HashSet<string>(RPCManager.registeredRpcNames);
    _origTiltAdjustSpeedConfig = CannonPrefabConfig.CannonControlCenter_CannonTiltAdjustSpeed;
    _origZNetInstance = ZNetInstanceField.GetValue(null);
    _origZNetSceneInstance = ZNetSceneInstanceField.GetValue(null);
    _origZDOManInstance = ZDOManInstanceField.GetValue(null);
    _origZRoutedRpcInstance = ZRoutedRpcInstanceField.GetValue(null);
    _origLocalizationInstance = LocalizationInstanceField.GetValue(null);
    _origLocalPlayer = Player.m_localPlayer;
    _origCachedCannonTiltLerp = (float)CachedCannonTiltLerpField.GetValue(null)!;

    // Reset static state
    CannonController.Instances.Clear();
    TargetController.maxAsyncSearchTimeInSeconds = 2f;
    TargetController.DEFEND_PLAYER_SAFE_RADIUS = 3f;
    TargetController.CannonControlCenterDiscoveryRadius = 30f;
    TargetController.MAX_DEFEND_SEARCH_RADIUS = 30f;
    TargetController.canShootPlayer = true;
    TargetController.FiringCooldown = 0.2f;
    TargetController.FiringDelayPerCannon = 0.05f;
    CannonPrefabConfig.CannonControlCenter_CannonTiltAdjustSpeed =
      _tempConfig.Bind("CannonControlCenter", "CannonTiltAdjustSpeed", 0.5f);
    Player.m_localPlayer = null;
    ZNetInstanceField.SetValue(null, null);
    ZNetSceneInstanceField.SetValue(null, null);
    ZDOManInstanceField.SetValue(null, null);
    ZRoutedRpcInstanceField.SetValue(null, null);
    LocalizationInstanceField.SetValue(null, null);

    // Reset hook state
    _deltaTime = 0.05f;
    _fixedDeltaTime = 0.02f;
    _fixedTime = 10f;
    _overlapSphereResult = Array.Empty<Collider>();
    IgnoreCollisionCalls.Clear();
    ColliderIncludeLayers.Clear();
    ColliderIsTrigger.Clear();
    SphereRadii.Clear();
    BoxSizes.Clear();
    GizmoSpheres.Clear();
    GizmoCubes.Clear();
    _gizmoColor = Color.white;
    ZNetSceneInstances.Clear();
    _findInstanceOverride = null;
    RequestedZdos.Clear();
    NetViewValidMap.Clear();
    NetViewOwnerMap.Clear();
    NetViewZdoMap.Clear();
    NetViewClaimedMap.Clear();
    _znetIsServer = true;
    SentRoutedRpcs.Clear();
    PlayerMessages.Clear();
    DestroyedWearNTears.Clear();
    CharacterStates.Clear();
    _canHitHandler = null;
    _cannonFireHandler = null;
    ManualTiltCalls.Clear();
    AmmoChangedCalls.Clear();
    StartedCoroutines.Clear();
    StopAllCoroutinesCalls.Clear();
    InvokedNearbyRpcs.Clear();
    SyncSendCalls.Clear();
    FireGroupSendCalls.Clear();
    AutoFireSendNearbyCalls.Clear();
    DestroyedObjects.Clear();

    _harmony = new Harmony(HarmonyId);
    PatchAll();

    // Register fresh RPC entities so static RPC fields are never null
    TargetController.FireCannonGroup_RPC = new RPCEntity("RPC_FireAllCannonsInGroup", TargetController.RPC_FireAllCannonsInGroup);
    TargetController.AutoFireCannonGroup_RPC = new RPCEntity("RPC_AutoFireAllCannons", TargetController.RPC_AutoFireAllCannons);
    TargetController.SyncCannonGroup_RPC = new RPCEntity("RPC_SyncCannonGroup", TargetController.RPC_SyncCannonGroup);
  }

  [TearDown]
  public void TearDown()
  {
    _harmony?.UnpatchAll(HarmonyId);

    CannonController.Instances.Clear();
    TargetController.maxAsyncSearchTimeInSeconds = _origMaxAsyncSearchTime;
    TargetController.DEFEND_PLAYER_SAFE_RADIUS = _origDefendPlayerSafeRadius;
    TargetController.CannonControlCenterDiscoveryRadius = _origDiscoveryRadius;
    TargetController.MAX_DEFEND_SEARCH_RADIUS = _origMaxDefendSearchRadius;
    TargetController.MAX_DEFEND_AREA_SEARCH = _origMaxDefendAreaSearch;
    TargetController.canShootPlayer = _origCanShootPlayer;
    TargetController.FiringCooldown = _origFiringCooldown;
    TargetController.FiringDelayPerCannon = _origFiringDelayPerCannon;
    TargetController.FireCannonGroup_RPC = _origFireCannonGroupRpc!;
    TargetController.AutoFireCannonGroup_RPC = _origAutoFireCannonGroupRpc!;
    TargetController.SyncCannonGroup_RPC = _origSyncCannonGroupRpc!;
    CachedCannonTiltLerpField.SetValue(null, _origCachedCannonTiltLerp);

    RPCManager.rpcEntities.Clear();
    foreach (var kv in _origRpcEntities!) RPCManager.rpcEntities[kv.Key] = kv.Value;
    RPCManager.RPCHashIdsToHashNames.Clear();
    foreach (var kv in _origRpcHashIds!) RPCManager.RPCHashIdsToHashNames[kv.Key] = kv.Value;
    RPCManager.registeredRpcNames.Clear();
    foreach (var s in _origRegisteredRpcNames!) RPCManager.registeredRpcNames.Add(s);

    CannonPrefabConfig.CannonControlCenter_CannonTiltAdjustSpeed = _origTiltAdjustSpeedConfig!;
    ZNetInstanceField.SetValue(null, _origZNetInstance);
    ZNetSceneInstanceField.SetValue(null, _origZNetSceneInstance);
    ZDOManInstanceField.SetValue(null, _origZDOManInstance);
    ZRoutedRpcInstanceField.SetValue(null, _origZRoutedRpcInstance);
    LocalizationInstanceField.SetValue(null, _origLocalizationInstance);
    Player.m_localPlayer = _origLocalPlayer;
    LoggerProvider.FallbackLogSink = _previousLogSink;

    _unity.Dispose();

    try
    {
      if (System.IO.File.Exists(_tempConfigPath))
      {
        System.IO.File.Delete(_tempConfigPath);
      }
    }
    catch
    {
      // ignore temp cleanup errors
    }
  }

  #region Harmony Patches

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} was not found.");
    var isUnity = target!.DeclaringType?.Assembly.GetName().Name?.StartsWith("UnityEngine", StringComparison.Ordinal) == true;
    if (isUnity)
    {
      _harmony.Patch(
        target,
        prefix: new HarmonyMethod(typeof(TargetControllerTests), prefixName),
        transpiler: new HarmonyMethod(typeof(TargetControllerTests), nameof(StripOriginalBody)));
    }
    else
    {
      _harmony.Patch(target, prefix: new HarmonyMethod(typeof(TargetControllerTests), prefixName));
    }
  }

  private void TryPatchPrefix(MethodBase? target, string prefixName)
  {
    if (target != null)
    {
      PatchPrefix(target, prefixName);
    }
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
    IEnumerable<CodeInstruction> instructions,
    MethodBase original,
    ILGenerator il)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void))
    {
      if (mi.ReturnType.IsValueType)
      {
        if (mi.ReturnType == typeof(bool) || mi.ReturnType == typeof(int))
        {
          yield return new CodeInstruction(OpCodes.Ldc_I4_0);
        }
        else
        {
          var local = il.DeclareLocal(mi.ReturnType);
          yield return new CodeInstruction(OpCodes.Ldloca, local);
          yield return new CodeInstruction(OpCodes.Initobj, mi.ReturnType);
          yield return new CodeInstruction(OpCodes.Ldloc, local);
        }
      }
      else
      {
        yield return new CodeInstruction(OpCodes.Ldnull);
      }
    }
    yield return new CodeInstruction(OpCodes.Ret);
  }

  private void PatchAll()
  {
    // Unity Time
    PatchPrefix(AccessTools.PropertyGetter(typeof(Time), nameof(Time.deltaTime)), nameof(Time_get_deltaTime));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Time), nameof(Time.fixedDeltaTime)), nameof(Time_get_fixedDeltaTime));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Time), nameof(Time.fixedTime)), nameof(Time_get_fixedTime));

    // Unity Physics & Colliders
    PatchPrefix(
      AccessTools.Method(typeof(Physics), nameof(Physics.OverlapSphere), new[] { typeof(Vector3), typeof(float), typeof(int) }),
      nameof(Physics_OverlapSphere));
    PatchPrefix(
      AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }),
      nameof(Physics_IgnoreCollision));
    PatchPrefix(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(Collider_set_includeLayers));
    PatchPrefix(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.isTrigger)), nameof(Collider_set_isTrigger));
    PatchPrefix(AccessTools.PropertySetter(typeof(SphereCollider), nameof(SphereCollider.radius)), nameof(SphereCollider_set_radius));
    PatchPrefix(AccessTools.PropertySetter(typeof(BoxCollider), nameof(BoxCollider.size)), nameof(BoxCollider_set_size));

    // Unity Gizmos
    PatchPrefix(AccessTools.PropertySetter(typeof(Gizmos), nameof(Gizmos.color)), nameof(Gizmos_set_color));
    PatchPrefix(AccessTools.Method(typeof(Gizmos), nameof(Gizmos.DrawWireSphere), new[] { typeof(Vector3), typeof(float) }), nameof(Gizmos_DrawWireSphere));
    PatchPrefix(AccessTools.Method(typeof(Gizmos), nameof(Gizmos.DrawWireCube), new[] { typeof(Vector3), typeof(Vector3) }), nameof(Gizmos_DrawWireCube));

    // Unity LayerMask / Coroutine / StopAllCoroutines / Quaternion
    TryPatchPrefix(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.GetMask), new[] { typeof(string[]) }), nameof(LayerMask_GetMask));
    PatchPrefix(
      AccessTools.Method(typeof(Quaternion), nameof(Quaternion.Inverse), new[] { typeof(Quaternion) }),
      nameof(Quaternion_Inverse));
    PatchPrefix(
      AccessTools.Method(typeof(Quaternion), nameof(Quaternion.Euler), new[] { typeof(float), typeof(float), typeof(float) }),
      nameof(Quaternion_Euler));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(Quaternion), nameof(Quaternion.eulerAngles)),
      nameof(Quaternion_get_eulerAngles));
    _harmony.Patch(
      AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.StartCoroutine), new[] { typeof(IEnumerator) }),
      prefix: new HarmonyMethod(typeof(TargetControllerTests), nameof(MonoBehaviour_StartCoroutine)) { priority = Priority.First });
    _harmony.Patch(
      AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.StopAllCoroutines)),
      prefix: new HarmonyMethod(typeof(TargetControllerTests), nameof(MonoBehaviour_StopAllCoroutines)) { priority = Priority.First });

    // Valheim component lifecycle guards
    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(ZNetView_IsValid));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)), nameof(ZNetView_IsOwner));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)), nameof(ZNetView_GetZDO));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.ClaimOwnership)), nameof(ZNetView_ClaimOwnership));

    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleManager), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleManager), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "OnDestroy"), nameof(SkipMethod));

    TryPatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Piece), "OnDestroy"), nameof(SkipMethod));

    TryPatchPrefix(AccessTools.Method(typeof(Player), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "Start"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "Update"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "FixedUpdate"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "LateUpdate"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.Message)), nameof(Player_Message));
    TryPatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.Message)), nameof(Player_Message));

    TryPatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(WearNTear), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), nameof(WearNTear.Destroy)), nameof(WearNTear_Destroy));

    TryPatchPrefix(AccessTools.Method(typeof(Character), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Character), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.IsPlayer)), nameof(Character_IsPlayer));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.IsTamed), new[] { typeof(float) }), nameof(Character_IsTamed));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.IsDead)), nameof(Character_IsDead));

    // Valheim networking & localization
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)), nameof(ZNet_IsServer));
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.FindInstance), new[] { typeof(ZDOID) }), nameof(ZNetScene_FindInstance));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.RequestZDO), new[] { typeof(ZDOID) }), nameof(ZDOMan_RequestZDO));
    PatchPrefix(AccessTools.Method(LocalizationType, "Localize", new[] { typeof(string) }), nameof(Localization_Localize));

    // RPCEntity send hooks
    PatchPrefix(AccessTools.Method(typeof(RPCEntity), nameof(RPCEntity.Send), new[] { typeof(ZPackage), typeof(bool) }), nameof(RPCEntity_Send));
    PatchPrefix(AccessTools.Method(typeof(RPCEntity), nameof(RPCEntity.Send), new[] { typeof(long), typeof(ZPackage), typeof(bool) }), nameof(RPCEntity_SendToPeer));
    PatchPrefix(AccessTools.Method(typeof(RPCEntity), nameof(RPCEntity.SendNearby)), nameof(RPCEntity_SendNearby));

    // CannonController boundaries (prevent side-effects in Awake/OnEnable and provide deterministic targeting/firing)
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.CanHitTargetCollider)), nameof(CannonController_CanHitTargetCollider));
    PatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.Fire)), nameof(CannonController_Fire));
    PatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.SetManualTilt)), nameof(CannonController_SetManualTilt));
    PatchPrefix(AccessTools.Method(typeof(CannonController), nameof(CannonController.CanFire)), nameof(CannonController_CanFire));

    // AmmoController OnAmmoChanged spy (still runs real logic? we record & run real logic via postfix or skip container lookup)
    TryPatchPrefix(AccessTools.Method(typeof(AmmoController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(AmmoController), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(AmmoController), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(AmmoController), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(AmmoController), nameof(AmmoController.OnAmmoChanged)), nameof(AmmoController_OnAmmoChanged));
  }

  private static bool SkipMethod() => false;
  private static bool Time_get_deltaTime(ref float __result) { __result = _deltaTime; return false; }
  private static bool Time_get_fixedDeltaTime(ref float __result) { __result = _fixedDeltaTime; return false; }
  private static bool Time_get_fixedTime(ref float __result) { __result = _fixedTime; return false; }
  private static bool Physics_OverlapSphere(ref Collider[] __result) { __result = _overlapSphereResult; return false; }
  private static bool Physics_IgnoreCollision(Collider collider1, Collider collider2, bool ignore)
  {
    IgnoreCollisionCalls.Add((collider1, collider2, ignore));
    return false;
  }
  private static bool Collider_set_includeLayers(Collider __instance, LayerMask value)
  {
    ColliderIncludeLayers[__instance] = value;
    return false;
  }
  private static bool Collider_set_isTrigger(Collider __instance, bool value)
  {
    ColliderIsTrigger[__instance] = value;
    return false;
  }
  private static bool SphereCollider_set_radius(SphereCollider __instance, float value)
  {
    SphereRadii[__instance] = value;
    return false;
  }
  private static bool BoxCollider_set_size(BoxCollider __instance, Vector3 value)
  {
    BoxSizes[__instance] = value;
    return false;
  }
  private static bool Gizmos_set_color(Color value) { _gizmoColor = value; return false; }
  private static bool Gizmos_DrawWireSphere(Vector3 center, float radius)
  {
    GizmoSpheres.Add((center, radius));
    return false;
  }
  private static bool Gizmos_DrawWireCube(Vector3 center, Vector3 size)
  {
    GizmoCubes.Add((center, size));
    return false;
  }
  private static bool LayerMask_GetMask(ref int __result) { __result = 1; return false; }
  private static bool Quaternion_Inverse(Quaternion rotation, ref Quaternion __result)
  {
    var nq = System.Numerics.Quaternion.Inverse(new System.Numerics.Quaternion(rotation.x, rotation.y, rotation.z, rotation.w));
    __result = new Quaternion(nq.X, nq.Y, nq.Z, nq.W);
    return false;
  }
  private static bool Quaternion_Euler(float x, float y, float z, ref Quaternion __result)
  {
    // Unity ZXY intrinsic Euler order
    var hx = x * Mathf.Deg2Rad * 0.5f;
    var hy = y * Mathf.Deg2Rad * 0.5f;
    var hz = z * Mathf.Deg2Rad * 0.5f;
    var qx = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitX, hx * 2f);
    var qy = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitY, hy * 2f);
    var qz = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitZ, hz * 2f);
    var q = qy * qx * qz;
    __result = new Quaternion(q.X, q.Y, q.Z, q.W);
    return false;
  }
  private static bool Quaternion_get_eulerAngles(ref Quaternion __instance, ref Vector3 __result)
  {
    var q = __instance;
    float sqx = q.x * q.x, sqy = q.y * q.y, sqz = q.z * q.z, sqw = q.w * q.w;
    float sinX = 2f * (q.w * q.x - q.y * q.z);
    float pitch, yaw, roll;
    if (Mathf.Abs(sinX) >= 0.9999f)
    {
      pitch = Mathf.Sign(sinX) * 90f;
      yaw = Mathf.Atan2(2f * (q.w * q.y - q.x * q.z), sqw - sqx - sqy + sqz) * Mathf.Rad2Deg;
      roll = 0f;
    }
    else
    {
      pitch = Mathf.Asin(sinX) * Mathf.Rad2Deg;
      yaw = Mathf.Atan2(2f * (q.x * q.z + q.w * q.y), sqw - sqx - sqy + sqz) * Mathf.Rad2Deg;
      roll = Mathf.Atan2(2f * (q.x * q.y + q.w * q.z), sqw - sqx + sqy - sqz) * Mathf.Rad2Deg;
    }
    __result = new Vector3((pitch + 360f) % 360f, (yaw + 360f) % 360f, (roll + 360f) % 360f);
    return false;
  }
  private static bool MonoBehaviour_StartCoroutine(MonoBehaviour __instance, IEnumerator routine, ref Coroutine __result)
  {
    var c = (Coroutine)RuntimeHelpers.GetUninitializedObject(typeof(Coroutine));
    StartedCoroutines.Add(c);
    __result = c;
    return false;
  }
  private static bool MonoBehaviour_StopAllCoroutines(MonoBehaviour __instance)
  {
    if (__instance is TargetController tc) StopAllCoroutinesCalls.Add(tc);
    return false;
  }

  private static bool ZNetView_IsValid(ZNetView __instance, ref bool __result)
  {
    __result = NetViewValidMap.TryGetValue(__instance, out var v) ? v : true;
    return false;
  }
  private static bool ZNetView_IsOwner(ZNetView __instance, ref bool __result)
  {
    __result = NetViewOwnerMap.TryGetValue(__instance, out var v) ? v : true;
    return false;
  }
  private static bool ZNetView_GetZDO(ZNetView __instance, ref ZDO? __result)
  {
    __result = NetViewZdoMap.TryGetValue(__instance, out var zdo) ? zdo : (ZDO?)ZNetViewZdoField.GetValue(__instance);
    return false;
  }
  private static bool ZNetView_ClaimOwnership(ZNetView __instance)
  {
    NetViewClaimedMap[__instance] = true;
    return false;
  }
  private static bool Player_Message(Character __instance, MessageHud.MessageType type, string msg)
  {
    PlayerMessages.Add(msg);
    return false;
  }
  private static bool WearNTear_Destroy(WearNTear __instance)
  {
    DestroyedWearNTears.Add(__instance);
    return false;
  }
  private static bool Character_IsPlayer(Character __instance, ref bool __result)
  {
    __result = CharacterStates.TryGetValue(__instance, out var s) && s.IsPlayer;
    return false;
  }
  private static bool Character_IsTamed(Character __instance, ref bool __result)
  {
    __result = CharacterStates.TryGetValue(__instance, out var s) && s.IsTamed;
    return false;
  }
  private static bool Character_IsDead(Character __instance, ref bool __result)
  {
    __result = CharacterStates.TryGetValue(__instance, out var s) && s.IsDead;
    return false;
  }
  private static bool ZNet_IsServer(ref bool __result) { __result = _znetIsServer; return false; }
  private static bool ZNetScene_FindInstance(ZDOID id, ref GameObject? __result)
  {
    if (_findInstanceOverride != null)
    {
      __result = _findInstanceOverride(id);
      return false;
    }
    __result = ZNetSceneInstances.TryGetValue(id, out var go) ? go : null;
    return false;
  }
  private static bool ZDOMan_RequestZDO(ZDOID id)
  {
    RequestedZdos.Add(id);
    return false;
  }
  private static bool Localization_Localize(string text, ref string __result)
  {
    __result = $"LOCALIZED:{text}";
    return false;
  }
  private static bool RPCEntity_Send(RPCEntity __instance, ZPackage pkg, bool canRunOnClient)
  {
    FireGroupSendCalls.Add(pkg);
    return false;
  }
  private static bool RPCEntity_SendToPeer(RPCEntity __instance, long peerId, ZPackage pkg, bool canRunOnClient)
  {
    SyncSendCalls.Add((peerId, pkg));
    return false;
  }
  private static bool RPCEntity_SendNearby(RPCEntity __instance, ZPackage pkg, ZDO zdo, float distance, bool canRunOnClient)
  {
    AutoFireSendNearbyCalls.Add((pkg, zdo, distance));
    return false;
  }
  private static bool CannonController_CanHitTargetCollider(CannonController __instance, Transform target, out Vector3 aimPoint, ref bool __result)
  {
    if (_canHitHandler != null)
    {
      var res = _canHitHandler(__instance, target);
      aimPoint = res.AimPoint;
      __result = res.CanHit;
      return false;
    }
    aimPoint = target != null ? target.position : Vector3.zero;
    __result = target != null;
    return false;
  }
  private static bool CannonController_Fire(CannonController __instance, CannonFireData data, int remainingAmmo, bool isManualFiring, bool isHost, ref bool __result)
  {
    if (_cannonFireHandler != null)
    {
      __result = _cannonFireHandler(__instance, data, remainingAmmo, isManualFiring, isHost);
      return false;
    }
    __result = true;
    return false;
  }
  private static bool CannonController_SetManualTilt(CannonController __instance, float yaw)
  {
    ManualTiltCalls.Add((__instance, yaw));
    return false;
  }
  private static bool CannonController_CanFire(CannonController __instance, bool isManualFiring, int remainingAmmo, ref bool __result)
  {
    __result = remainingAmmo > 0;
    return false;
  }
  private static bool AmmoController_OnAmmoChanged(AmmoController __instance, int ammoToRemoveSolid, int ammoToRemoveExplosive)
  {
    AmmoChangedCalls.Add((__instance, ammoToRemoveSolid, ammoToRemoveExplosive));
    return false;
  }

  #endregion

  #region Helpers

  private static TargetController CreateTargetController(string name = "TestTargetController", Vector3? pos = null)
  {
    var go = new GameObject(name);
    if (pos.HasValue) go.transform.position = pos.Value;
    var tc = go.AddComponent<TargetController>();
    // Ensure Awake/OnEnable ran (in case NUnity doesn't auto-invoke)
    InvokeMethod(tc, "Awake");
    tc.OnEnable();
    return tc;
  }

  private static ZNetView AttachZNetView(GameObject go, ulong id = 1u, bool valid = true, bool owner = true, bool withZdo = true)
  {
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    UnityTestHarness.Current!.Registry.RegisterComponent(go, nv);
    ZDO? zdo = null;
    if (withZdo)
    {
      zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
      zdo.m_uid = new ZDOID(42L, (uint)id);
      ZNetViewZdoField.SetValue(nv, zdo);
    }
    NetViewValidMap[nv] = valid;
    NetViewOwnerMap[nv] = owner;
    NetViewZdoMap[nv] = zdo;
    return nv;
  }

  private static void SetAmmo(AmmoController ammo, int solid, int explosive)
  {
    AmmoSolidField.SetValue(ammo, solid);
    AmmoExplosiveField.SetValue(ammo, explosive);
  }

  private static CannonController CreateCannon(
    string name = "Cannon",
    CannonFiringMode mode = CannonFiringMode.Auto,
    Vector3? position = null,
    float yaw = 0f,
    bool withBarrel = true,
    bool withNetView = true,
    ulong zdoId = 10u,
    CannonballVariant variant = CannonballVariant.Solid)
  {
    var go = new GameObject(name);
    if (position.HasValue) go.transform.position = position.Value;
    go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

    var cannon = go.AddComponent<CannonController>();
    cannon.cannonFiringMode = mode;
    cannon.AmmoVariant = variant;
    cannon.maxFiringRange = 100f;

    var aimGo = new GameObject($"{name}_Aim");
    aimGo.transform.SetParent(go.transform, false);
    cannon.cannonShooterAimPoint = aimGo.transform;

    var rotGo = new GameObject($"{name}_Rot");
    rotGo.transform.SetParent(go.transform, false);
    cannon.cannonRotationalTransform = rotGo.transform;

    if (withBarrel)
    {
      var loaderGo = new GameObject($"{name}_Loader");
      loaderGo.transform.SetParent(go.transform, false);
      cannon.shootingBarrelParts.Add(new CannonController.BarrelPart { projectileLoader = loaderGo.transform });
    }

    if (withNetView)
    {
      var nv = AttachZNetView(go, zdoId, valid: true, owner: true, withZdo: true);
      cannon.m_nview = nv;
      ZNetSceneInstances[nv.GetZDO()!.m_uid] = go;
    }

    return cannon;
  }

  private static CannonFireData CreateFireData(ZDOID zdoid, CannonballVariant variant = CannonballVariant.Solid, int allocatedAmmo = 1)
  {
    return new CannonFireData
    {
      cannonControllerZDOID = zdoid,
      randomVelocityValue = 1f,
      randomArcValue = 0f,
      ammoVariant = variant,
      allocatedAmmo = allocatedAmmo,
      canApplyDamage = true,
      shootingDirection = Vector3.forward,
      cannonLocalRotation = Quaternion.identity,
      cannonShootingPositions = new List<Vector3> { Vector3.zero }
    };
  }

  private static void SeedSingletons()
  {
    ZNetInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNet)));
    ZNetSceneInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene)));
    ZDOManInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan)));
    ZRoutedRpcInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc)));
    LocalizationInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(LocalizationType));
  }

  private static Character AttachCharacter(GameObject go, bool isPlayer, bool isTamed, bool isDead)
  {
    var ch = (Character)RuntimeHelpers.GetUninitializedObject(typeof(Character));
    UnityTestHarness.Current!.Registry.RegisterComponent(go, ch);
    CharacterStates[ch] = new FakeCharacterState { IsPlayer = isPlayer, IsTamed = isTamed, IsDead = isDead };
    return ch;
  }

  private static object? InvokeMethod(object target, string name, params object?[] args)
  {
    var mi = target.GetType().GetMethod(name, AnyMember);
    Assert.That(mi, Is.Not.Null, $"Method '{name}' not found on {target.GetType().Name}");
    return mi!.Invoke(target, args);
  }

  private static void DrainEnumerator(IEnumerator enumerator, int maxSteps = 500)
  {
    var stack = new Stack<IEnumerator>();
    stack.Push(enumerator);
    var steps = 0;
    while (stack.Count > 0 && steps++ < maxSteps)
    {
      var current = stack.Peek();
      if (!current.MoveNext())
      {
        stack.Pop();
        continue;
      }
      if (current.Current is IEnumerator nested)
      {
        stack.Push(nested);
      }
    }
    Assert.That(steps, Is.LessThan(maxSteps), "Enumerator exceeded max steps.");
  }

  #endregion

  #region Lifecycle, DetectionMode & Transform Setup

  [Test]
  public void Awake_And_OnEnable_InitializeComponentsAndGroups()
  {
    var tc = CreateTargetController(PrefabNames.CannonControlCenter);
    Assert.That(tc.ammoController, Is.Not.Null);
    Assert.That(tc._forwardTransform, Is.EqualTo(tc.transform));
    Assert.That(tc.cannonDetectionMode, Is.EqualTo(TargetController.CannonDetectionMode.Cast));
    Assert.That(tc.GroupedCannons, Is.Not.Null);
    Assert.That(tc.ManualCannonGroups.Count, Is.EqualTo(4));
    Assert.That(tc.ManualGroupTilt.Count, Is.EqualTo(4));
  }

  [Test]
  public void InitCoroutineHandlers_IsIdempotent()
  {
    var tc = CreateTargetController();
    var h1 = AcquireTargetsRoutineField.GetValue(tc);
    var h2 = AutoFireRoutineField.GetValue(tc);
    var h3 = SyncSchedulerRoutineField.GetValue(tc);

    tc.InitCoroutineHandlers();

    Assert.That(AcquireTargetsRoutineField.GetValue(tc), Is.SameAs(h1));
    Assert.That(AutoFireRoutineField.GetValue(tc), Is.SameAs(h2));
    Assert.That(SyncSchedulerRoutineField.GetValue(tc), Is.SameAs(h3));
  }

  [Test]
  public void SetupForwardTransform_UsesShipDirectionWhenPiecesAndMovementExist()
  {
    var go = new GameObject("VehiclePieces");
    var pieces = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    UnityTestHarness.Current!.Registry.RegisterComponent(go, pieces);
    var tc = go.AddComponent<TargetController>();

    // MovementController null -> fallback to transform
    tc.SetupForwardTransform();
    Assert.That(tc._forwardTransform, Is.EqualTo(go.transform));

    // MovementController with ShipDirection
    var shipDirGo = new GameObject("ShipDir");
    var movement = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    movement.ShipDirection = shipDirGo.transform;
    pieces.MovementController = movement;

    tc.SetupForwardTransform();
    Assert.That(tc._forwardTransform, Is.EqualTo(shipDirGo.transform));
  }

  [Test]
  public void UpdateCannonDetectionModeFromPrefabName_SwitchesBetweenCastAndParent()
  {
    var tc = CreateTargetController(PrefabNames.CannonControlCenter);
    Assert.That(tc.cannonDetectionMode, Is.EqualTo(TargetController.CannonDetectionMode.Cast));

    var detectionArea = new GameObject("DetectionArea");
    tc.detectionAreaObj = detectionArea;
    tc.gameObject.name = "PlainObject";
    tc.UpdateCannonDetectionModeFromPrefabName();
    Assert.That(tc.cannonDetectionMode, Is.EqualTo(TargetController.CannonDetectionMode.Parent));
  }

  [Test]
  public void OnDetectionModeChange_Cast_FindsNearbyInstancesWhenCountAtMost1000()
  {
    var tc = CreateTargetController(PrefabNames.CannonControlCenter, Vector3.zero);
    TargetController.CannonControlCenterDiscoveryRadius = 20f;

    var nearCannon = CreateCannon("Near", CannonFiringMode.Auto, new Vector3(5f, 0f, 0f));
    var farCannon = CreateCannon("Far", CannonFiringMode.Auto, new Vector3(50f, 0f, 0f));
    CannonController.Instances.Add(null!);
    CannonController.Instances.Add(nearCannon);
    CannonController.Instances.Add(farCannon);

    tc.cannonDetectionMode = TargetController.CannonDetectionMode.Cast;
    tc.OnDetectionModeChange();

    Assert.That(tc.allCannonControllers, Contains.Item(nearCannon));
    Assert.That(tc.allCannonControllers, Does.Not.Contain(farCannon));
  }

  [Test]
  public void OnDetectionModeChange_Cast_UsesOverlapSphereWhenInstancesExceed1000()
  {
    var tc = CreateTargetController(PrefabNames.CannonControlCenter, Vector3.zero);
    tc.cannonDetectionMode = TargetController.CannonDetectionMode.Cast;

    // Seed > 1000 distinct entries to trigger the OverlapSphere branch (HashSet deduplicates nulls)
    for (var i = 0; i < 1001; i++)
    {
      CannonController.Instances.Add((CannonController)RuntimeHelpers.GetUninitializedObject(typeof(CannonController)));
    }

    var noPieceGo = new GameObject("NoPiece");
    var noPieceCol = noPieceGo.AddComponent<BoxCollider>();

    var wrongPieceGo = new GameObject("WoodWall");
    wrongPieceGo.AddComponent<Piece>();
    var wrongPieceCol = wrongPieceGo.AddComponent<BoxCollider>();

    var turretNoCtrlGo = new GameObject(PrefabNames.CannonTurretTier1);
    turretNoCtrlGo.AddComponent<Piece>();
    var turretNoCtrlCol = turretNoCtrlGo.AddComponent<BoxCollider>();

    var turretParent = new GameObject(PrefabNames.CannonTurretTier1);
    var turretCannon = CreateCannon(PrefabNames.CannonTurretTier1, CannonFiringMode.Auto, Vector3.zero);
    turretCannon.transform.SetParent(turretParent.transform, false);
    turretCannon.gameObject.AddComponent<Piece>();
    var turretChildGo = new GameObject("ChildCol");
    turretChildGo.transform.SetParent(turretCannon.transform, false);
    var turretCol = turretChildGo.AddComponent<BoxCollider>();

    var fixedCannon = CreateCannon(PrefabNames.CannonFixedTier1, CannonFiringMode.Manual, Vector3.zero);
    fixedCannon.gameObject.AddComponent<Piece>();
    var fixedCol = fixedCannon.gameObject.AddComponent<BoxCollider>();

    _overlapSphereResult = new Collider[] { noPieceCol, wrongPieceCol, turretNoCtrlCol, turretCol, fixedCol };
    tc.OnDetectionModeChange();

    Assert.That(tc.allCannonControllers, Contains.Item(turretCannon));
    Assert.That(tc.allCannonControllers, Contains.Item(fixedCannon));
    Assert.That(tc.allCannonControllers.Count, Is.EqualTo(2));
  }

  [Test]
  public void OnDetectionModeChange_Parent_RemoveOwnedCannonRigidbody_AllGuards()
  {
    // 1. VehiclePiecesController present -> early return
    var vpGo = new GameObject(PrefabNames.CannonFixedTier1);
    var vp = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    UnityTestHarness.Current!.Registry.RegisterComponent(vpGo, vp);
    vpGo.AddComponent<CannonController>();
    vpGo.AddComponent<Rigidbody>();
    var vpTc = vpGo.AddComponent<TargetController>();
    vpTc.cannonDetectionMode = TargetController.CannonDetectionMode.Parent;
    vpTc.OnDetectionModeChange();
    Assert.That(vpGo.GetComponent<Rigidbody>() != null, Is.True);

    // 2. No CannonController -> early return
    var noCannonGo = new GameObject(PrefabNames.CannonFixedTier1);
    noCannonGo.AddComponent<Rigidbody>();
    var noCannonTc = noCannonGo.AddComponent<TargetController>();
    noCannonTc.cannonDetectionMode = TargetController.CannonDetectionMode.Parent;
    noCannonTc.OnDetectionModeChange();
    Assert.That(noCannonGo.GetComponent<Rigidbody>() != null, Is.True);

    // 3. Name doesn't match CannonControlCenter or CannonFixedTier1 -> early return
    var otherGo = new GameObject("SomeOtherCannon");
    otherGo.AddComponent<CannonController>();
    otherGo.AddComponent<Rigidbody>();
    var otherTc = otherGo.AddComponent<TargetController>();
    otherTc.cannonDetectionMode = TargetController.CannonDetectionMode.Parent;
    otherTc.OnDetectionModeChange();
    Assert.That(otherGo.GetComponent<Rigidbody>() != null, Is.True);

    // 4. Matching name, no Rigidbody -> early return without throwing
    var noRbGo = new GameObject(PrefabNames.CannonFixedTier1);
    noRbGo.AddComponent<CannonController>();
    var noRbTc = noRbGo.AddComponent<TargetController>();
    noRbTc.cannonDetectionMode = TargetController.CannonDetectionMode.Parent;
    Assert.DoesNotThrow(() => noRbTc.OnDetectionModeChange());

    // 5. Matching name, has Rigidbody -> destroys Rigidbody
    var fixedGo = new GameObject(PrefabNames.CannonFixedTier1);
    fixedGo.AddComponent<CannonController>();
    fixedGo.AddComponent<Rigidbody>();
    var fixedTc = fixedGo.AddComponent<TargetController>();
    fixedTc.cannonDetectionMode = TargetController.CannonDetectionMode.Parent;
    fixedTc.OnDetectionModeChange();
    Assert.That(fixedGo.GetComponent<Rigidbody>() == null, Is.True);
  }

  [Test]
  public void OnTransformParentChanged_AllBranches()
  {
    SeedSingletons();

    // Not CannonControlCenter -> returns
    var plain = CreateTargetController("Plain");
    var parent = new GameObject("Parent");
    plain.transform.SetParent(parent.transform);
    plain.OnTransformParentChanged();
    Assert.That(plain != null, Is.True);

    // Root == transform -> returns
    var unparented = CreateTargetController(PrefabNames.CannonControlCenter);
    unparented.OnTransformParentChanged();
    Assert.That(unparented != null, Is.True);

    // Parented, no m_nview -> destroys TargetController component
    var noNv = CreateTargetController(PrefabNames.CannonControlCenter);
    noNv.transform.SetParent(parent.transform);
    noNv.OnTransformParentChanged();
    Assert.That(noNv == null, Is.True);

    // Parented, has m_nview + WearNTear + localPlayer -> message + WearNTear.Destroy
    var playerGo = new GameObject("LocalPlayer");
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    UnityTestHarness.Current!.Registry.RegisterComponent(playerGo, player);
    Player.m_localPlayer = player;

    var withWnt = CreateTargetController(PrefabNames.CannonControlCenter);
    withWnt.m_nview = AttachZNetView(withWnt.gameObject, 5u);
    var wnt = (WearNTear)RuntimeHelpers.GetUninitializedObject(typeof(WearNTear));
    UnityTestHarness.Current!.Registry.RegisterComponent(withWnt.gameObject, wnt);
    withWnt.transform.SetParent(parent.transform);
    withWnt.OnTransformParentChanged();
    Assert.That(PlayerMessages, Is.Not.Empty);
    Assert.That(DestroyedWearNTears, Contains.Item(wnt));

    // Parented, has m_nview, no WearNTear, no localPlayer -> Destroy(gameObject)
    Player.m_localPlayer = null;
    var noWnt = CreateTargetController(PrefabNames.CannonControlCenter);
    noWnt.m_nview = AttachZNetView(noWnt.gameObject, 6u);
    var noWntGo = noWnt.gameObject;
    noWnt.transform.SetParent(parent.transform);
    noWnt.OnTransformParentChanged();
    Assert.That(noWntGo == null, Is.True);
  }

  [Test]
  public void OnDestroy_CleansUpAmmoControllerAndHotkeys()
  {
    var tc = CreateTargetController();
    var hotkeys = tc.gameObject.AddComponent<CannonFiringHotkeys>();
    tc._cannonFiringHotkeys = hotkeys;
    var ammo = tc.ammoController;

    tc.OnDestroy();

    Assert.That(ammo == null, Is.True);
    Assert.That(hotkeys == null, Is.True);
    Assert.That(StopAllCoroutinesCalls, Contains.Item(tc));

    // Calling again with both null/destroyed should be safe
    tc.ammoController = null!;
    tc._cannonFiringHotkeys = null!;
    Assert.DoesNotThrow(() => tc.OnDestroy());
  }

  [Test]
  public void OnDrawGizmos_And_OnDrawGizmosSelected_DrawPlayersAndAreas()
  {
    var tc = CreateTargetController();
    var playerGo = new GameObject("Player1");
    playerGo.transform.position = new Vector3(1f, 2f, 3f);
    tc.defendPlayers.Add(playerGo.transform);
    tc.defendAreas.Add(new TargetController.DefenseArea
    {
      center = new Vector3(4f, 5f, 6f),
      size = new Vector3(10f, 11f, 12f)
    });

    InvokeMethod(tc, "OnDrawGizmos");

    Assert.That(_gizmoColor, Is.EqualTo(Color.cyan));
    Assert.That(GizmoSpheres, Has.Count.EqualTo(1));
    Assert.That(GizmoSpheres[0].Center, Is.EqualTo(new Vector3(1f, 2f, 3f)));
    Assert.That(GizmoSpheres[0].Radius, Is.EqualTo(tc.MaxDefendSearchRadius));
    Assert.That(GizmoCubes, Has.Count.EqualTo(1));
    Assert.That(GizmoCubes[0].Center, Is.EqualTo(new Vector3(4f, 5f, 6f)));
    Assert.That(GizmoCubes[0].Size, Is.EqualTo(new Vector3(10f, 11f, 12f)));
  }

  [Test]
  public void FixedUpdate_StartsTargetUpdatesAndAutoFiresWhenOwner()
  {
    var tc = CreateTargetController();
    var cannon = CreateCannon("AutoCannon", CannonFiringMode.Auto);
    tc.AddCannon(cannon);
    tc.autoFire = true;
    tc.m_nview = AttachZNetView(tc.gameObject, 2u, valid: true, owner: true);
    SetAmmo(tc.ammoController, 5, 0);

    InvokeMethod(tc, "FixedUpdate");

    Assert.That(StartedCoroutines.Count, Is.EqualTo(1));
    Assert.That(AutoFireSendNearbyCalls.Count, Is.EqualTo(1));

    // Not owner -> does not call Request_AutoFireCannons
    AutoFireSendNearbyCalls.Clear();
    NetViewOwnerMap[tc.m_nview] = false;
    InvokeMethod(tc, "FixedUpdate");
    Assert.That(AutoFireSendNearbyCalls, Is.Empty);
  }

  #endregion

  #region Hostility & Defense Areas / Players

  [Test]
  public void IsHostileCharacter_CoversAllBranches()
  {
    var tc = CreateTargetController();

    var nonChar = new GameObject("Rock");
    Assert.That(tc.IsHostileCharacter(nonChar.transform), Is.False);

    var alivePlayerGo = new GameObject("AlivePlayer");
    AttachCharacter(alivePlayerGo, isPlayer: true, isTamed: false, isDead: false);
    TargetController.canShootPlayer = true;
    Assert.That(tc.IsHostileCharacter(alivePlayerGo.transform), Is.True);
    TargetController.canShootPlayer = false;
    Assert.That(tc.IsHostileCharacter(alivePlayerGo.transform), Is.False);

    var deadPlayerGo = new GameObject("DeadPlayer");
    AttachCharacter(deadPlayerGo, isPlayer: true, isTamed: false, isDead: true);
    TargetController.canShootPlayer = true;
    Assert.That(tc.IsHostileCharacter(deadPlayerGo.transform), Is.False);

    var hostileMobGo = new GameObject("Troll");
    AttachCharacter(hostileMobGo, isPlayer: false, isTamed: false, isDead: false);
    Assert.That(tc.IsHostileCharacter(hostileMobGo.transform), Is.True);

    var tamedMobGo = new GameObject("Boar");
    AttachCharacter(tamedMobGo, isPlayer: false, isTamed: true, isDead: false);
    Assert.That(tc.IsHostileCharacter(tamedMobGo.transform), Is.False);

    var deadMobGo = new GameObject("DeadTroll");
    AttachCharacter(deadMobGo, isPlayer: false, isTamed: false, isDead: true);
    Assert.That(tc.IsHostileCharacter(deadMobGo.transform), Is.False);
  }

  [Test]
  public void DefenseAreas_Add_Remove_Refresh_And_GetBounds()
  {
    var tc = CreateTargetController();
    tc.AddDefenseArea(new Vector3(1f, 2f, 3f), new Vector3(10f, 8f, 6f));
    Assert.That(tc.defendAreas.Count, Is.EqualTo(1));
    Assert.That(tc.defendAreas[0].trigger != null, Is.True);
    Assert.That(tc.defendAreas[0].GetBounds(), Is.EqualTo(new Bounds(new Vector3(1f, 2f, 3f), new Vector3(10f, 8f, 6f))));

    var firstTriggerGo = tc.defendAreas[0].trigger.gameObject;

    // Out-of-bounds removals are no-ops
    tc.RemoveDefenseArea(-1);
    tc.RemoveDefenseArea(5);
    Assert.That(tc.defendAreas.Count, Is.EqualTo(1));

    // Refresh destroys previous trigger and spawns a new one
    tc.RefreshAllDefenseAreaTriggers();
    Assert.That(firstTriggerGo == null, Is.True);
    Assert.That(tc.defendAreas[0].trigger != null, Is.True);

    // Valid removal
    tc.RemoveDefenseArea(0);
    Assert.That(tc.defendAreas, Is.Empty);
  }

  [Test]
  public void AddPlayer_RemovePlayer_And_RefreshPlayerDefenseTriggers()
  {
    var tc = CreateTargetController();
    tc.AddPlayer(null!);
    Assert.That(tc.defendPlayers, Is.Empty);

    var p1Go = new GameObject("P1");
    p1Go.transform.position = new Vector3(1f, 0f, 0f);
    var p1Child = new GameObject("P1Col");
    p1Child.transform.SetParent(p1Go.transform, false);
    var p1Col = p1Child.AddComponent<BoxCollider>();

    var p2Go = new GameObject("P2");
    p2Go.AddComponent<BoxCollider>();
    var existingTrigger = p2Go.AddComponent<DefenseAreaTrigger>();

    tc.AddPlayer(p1Go.transform);
    tc.AddPlayer(p1Go.transform); // duplicate ignored
    tc.defendPlayers.Add(null!); // null skipped in refresh
    tc.AddPlayer(p2Go.transform);

    var map = (Dictionary<Transform, DefenseAreaTrigger>)PlayerAreaTriggersField.GetValue(tc)!;
    Assert.That(map.ContainsKey(p1Go.transform), Is.True);
    Assert.That(map[p2Go.transform], Is.SameAs(existingTrigger));
    Assert.That(IgnoreCollisionCalls.Any(c => c.B == p1Col && c.Ignore), Is.True);

    tc.RemovePlayer(p1Go.transform);
    Assert.That(tc.defendPlayers, Does.Not.Contain(p1Go.transform));
  }

  [Test]
  public void IsNearAnyPlayer_ReturnsExpectedResults()
  {
    var tc = CreateTargetController();
    tc.defendPlayers.Add(null!);
    var pGo = new GameObject("Player");
    pGo.transform.position = new Vector3(10f, 0f, 0f);
    tc.defendPlayers.Add(pGo.transform);

    Assert.That((bool)InvokeMethod(tc, "IsNearAnyPlayer", new Vector3(12f, 0f, 0f), 5f)!, Is.True);
    Assert.That((bool)InvokeMethod(tc, "IsNearAnyPlayer", new Vector3(50f, 0f, 0f), 5f)!, Is.False);
  }

  #endregion

  #region Targeting & Auto-Fire Assignment

  [Test]
  public void UpdateAutoCannonTargets_DefendArea_AssignsAndReassignsAndPrunes()
  {
    var tc = CreateTargetController();
    tc.targetingMode = TargetController.TargetingMode.DefendArea;
    tc.maxCannonsPerEnemy = 1;

    // Valid area first (AddDefenseArea refreshes all triggers), then append an area with a null trigger
    tc.AddDefenseArea(Vector3.zero, Vector3.one * 40f);
    tc.defendAreas.Add(new TargetController.DefenseArea { center = Vector3.zero, size = Vector3.one, trigger = null! });
    var areaTrigger = tc.defendAreas[0].trigger;
    var enemiesSet = (HashSet<Transform>)DefenseAreaTriggerEnemiesField.GetValue(areaTrigger)!;

    var e1 = new GameObject("enemy_1");
    e1.transform.position = new Vector3(10f, 0f, 0f);
    var e2 = new GameObject("enemy_2");
    e2.transform.position = new Vector3(20f, 0f, 0f);
    var friendly = new GameObject("friendly_npc");
    friendly.transform.position = new Vector3(5f, 0f, 0f);
    enemiesSet.Add(e1.transform);
    enemiesSet.Add(e2.transform);
    enemiesSet.Add(friendly.transform);

    var c1 = CreateCannon("C1", CannonFiringMode.Auto, Vector3.zero);
    var c2 = CreateCannon("C2", CannonFiringMode.Auto, Vector3.zero);
    var c3 = CreateCannon("C3", CannonFiringMode.Auto, Vector3.zero);
    c3.maxFiringRange = 5f; // e2 out of range; e1 already taken by c1
    c1.firingTarget = e1.transform; // already assigned & still valid
    c2.firingTarget = friendly.transform; // assigned to invalid target -> cleared and reassigned to e2
    c3.firingTarget = e2.transform; // out of range -> cleared

    tc.AddCannon(c1);
    tc.AddCannon(c2);
    tc.AddCannon(c3);
    tc.allCannonControllers.Add(null!);

    _canHitHandler = (cannon, target) =>
    {
      if (cannon == c3 && target == e1.transform) return (false, Vector3.zero);
      return (true, target.position);
    };

    InvokeMethod(tc, "UpdateAutoCannonTargets");

    Assert.That(c1.firingTarget, Is.EqualTo(e1.transform));
    Assert.That(c1.currentAimPoint, Is.EqualTo(e1.transform.position));
    Assert.That(c2.firingTarget, Is.EqualTo(e2.transform));
    Assert.That(c3.firingTarget, Is.Null);
    Assert.That(tc.allCannonControllers.Contains(null!), Is.False);
  }

  [Test]
  public void UpdateAutoCannonTargets_DefendPlayer_RespectsSafeRadiusAndMissingTriggers()
  {
    var tc = CreateTargetController();
    tc.targetingMode = TargetController.TargetingMode.DefendPlayer;
    tc.DefendPlayerSafeRadius = 5f;
    tc.maxCannonsPerEnemy = 2;

    var pNoTrigger = new GameObject("PNoTrigger");
    var pValid = new GameObject("PValid");
    pValid.transform.position = Vector3.zero;
    tc.defendPlayers.Add(null!);
    tc.defendPlayers.Add(pNoTrigger.transform);
    tc.AddPlayer(pValid.transform);

    var map = (Dictionary<Transform, DefenseAreaTrigger>)PlayerAreaTriggersField.GetValue(tc)!;
    var trigger = map[pValid.transform];
    var enemiesSet = (HashSet<Transform>)DefenseAreaTriggerEnemiesField.GetValue(trigger)!;

    var tooClose = new GameObject("enemy_close");
    tooClose.transform.position = new Vector3(2f, 0f, 0f);
    var farEnough = new GameObject("enemy_far");
    farEnough.transform.position = new Vector3(10f, 0f, 0f);
    enemiesSet.Add(tooClose.transform);
    enemiesSet.Add(farEnough.transform);

    var cannon = CreateCannon("Auto1", CannonFiringMode.Auto, Vector3.zero);
    tc.AddCannon(cannon);

    InvokeMethod(tc, "UpdateAutoCannonTargets");
    Assert.That(cannon.firingTarget, Is.EqualTo(farEnough.transform));

    // Mode None clears firingTarget (and skips null cannon in allCannonControllers)
    tc.targetingMode = TargetController.TargetingMode.None;
    tc.allCannonControllers.Add(null!);
    InvokeMethod(tc, "UpdateAutoCannonTargets");
    Assert.That(cannon.firingTarget, Is.Null);
  }

  [Test]
  public void UpdateAutoCannonTargets_CatchesAndLogsExceptions()
  {
    var tc = CreateTargetController();
    tc.targetingMode = TargetController.TargetingMode.DefendArea;
    tc.AddDefenseArea(Vector3.zero, Vector3.one * 20f);
    var trigger = tc.defendAreas[0].trigger;
    var enemiesSet = (HashSet<Transform>)DefenseAreaTriggerEnemiesField.GetValue(trigger)!;
    enemiesSet.Add(new GameObject("enemy_err").transform);

    var cannon = CreateCannon("C1", CannonFiringMode.Auto, Vector3.zero);
    tc.AddCannon(cannon);
    _canHitHandler = (_, _) => throw new InvalidOperationException("boom");

    Assert.DoesNotThrow(() => InvokeMethod(tc, "UpdateAutoCannonTargets"));
  }

  [Test]
  public void StartUpdatingAutoCannonTargets_And_UpdateCannonTargetsRoutine()
  {
    var tc = CreateTargetController();
    var handle = (CoroutineHandle)AcquireTargetsRoutineField.GetValue(tc)!;
    var starts = 0;
    handle.StartCoroutineOverride = _ =>
    {
      starts++;
      return (Coroutine)RuntimeHelpers.GetUninitializedObject(typeof(Coroutine));
    };

    InvokeMethod(tc, "StartUpdatingAutoCannonTargets");
    InvokeMethod(tc, "StartUpdatingAutoCannonTargets"); // already running -> skipped
    Assert.That(starts, Is.EqualTo(1));

    var routine = (IEnumerator)InvokeMethod(tc, "UpdateCannonTargetsRoutine")!;
    Assert.That(routine.MoveNext(), Is.True);
    Assert.That(routine.Current, Is.InstanceOf<WaitForSeconds>());
    Assert.That(routine.MoveNext(), Is.False);
  }

  #endregion

  #region RPC Networking & Async Lookup

  [Test]
  public void RegisterCannonControllerRPCs_RegistersAllThreeEntities()
  {
    TargetController.RegisterCannonControllerRPCs();
    Assert.That(TargetController.FireCannonGroup_RPC, Is.Not.Null);
    Assert.That(TargetController.AutoFireCannonGroup_RPC, Is.Not.Null);
    Assert.That(TargetController.SyncCannonGroup_RPC, Is.Not.Null);
  }

  [Test]
  public void GetNetView_ResolvesFromCache_PiecesController_Parent_OrLogsWarning()
  {
    var tc = CreateTargetController();
    // Missing everywhere -> null + warning
    Assert.That(tc.GetNetView(), Is.Null);

    // Via parent ZNetView
    var parent = new GameObject("ParentNv");
    var parentNv = AttachZNetView(parent, 11u);
    tc.transform.SetParent(parent.transform);
    Assert.That(tc.GetNetView(), Is.SameAs(parentNv));

    // Via _piecesController.Manager.m_nview
    var tc2 = CreateTargetController("TC2");
    var pieces = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    var manager = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    var mgrGo = new GameObject("Mgr");
    var mgrNv = AttachZNetView(mgrGo, 12u);
    manager.m_nview = mgrNv;
    pieces.Manager = manager;
    UnityTestHarness.Current!.Registry.RegisterComponent(tc2.gameObject, pieces);
    PiecesControllerField.SetValue(tc2, pieces);
    Assert.That(tc2.GetNetView(), Is.SameAs(mgrNv));
  }

  [Test]
  public void Request_AutoFireCannons_CoversAllBranches()
  {
    var tc = CreateTargetController();
    SetAmmo(tc.ammoController, 10, 5);

    // No auto cannons -> returns
    tc.Request_AutoFireCannons();
    Assert.That(AutoFireSendNearbyCalls, Is.Empty);

    var cannon = CreateCannon("Auto", CannonFiringMode.Auto);
    tc.AddCannon(cannon);

    // No m_nview -> logs warning and returns
    tc.Request_AutoFireCannons();
    Assert.That(AutoFireSendNearbyCalls, Is.Empty);

    // Invalid m_nview -> returns
    tc.m_nview = AttachZNetView(tc.gameObject, 20u, valid: false, owner: true);
    tc.Request_AutoFireCannons();
    Assert.That(AutoFireSendNearbyCalls, Is.Empty);

    // Valid m_nview, no ammo -> cannonFireDataList empty -> returns
    NetViewValidMap[tc.m_nview] = true;
    SetAmmo(tc.ammoController, 0, 0);
    tc.Request_AutoFireCannons();
    Assert.That(AutoFireSendNearbyCalls, Is.Empty);

    // Valid m_nview, owner, ammo -> sends RPC & calls OnAmmoChanged
    SetAmmo(tc.ammoController, 5, 0);
    tc.Request_AutoFireCannons();
    Assert.That(AutoFireSendNearbyCalls.Count, Is.EqualTo(1));
    Assert.That(AmmoChangedCalls.Count, Is.EqualTo(1));

    // Non-owner -> sends RPC & logs warning without calling OnAmmoChanged
    AmmoChangedCalls.Clear();
    NetViewOwnerMap[tc.m_nview] = false;
    tc.Request_AutoFireCannons();
    Assert.That(AutoFireSendNearbyCalls.Count, Is.EqualTo(2));
    Assert.That(AmmoChangedCalls, Is.Empty);
  }

  [Test]
  public void Request_ManualFireCannonGroup_And_AllGroups_CoverAllBranches()
  {
    var tc = CreateTargetController();

    // No ammo -> returns
    SetAmmo(tc.ammoController, 0, 0);
    tc.Request_ManualFireCannonGroup(CannonDirectionGroup.Forward);
    Assert.That(FireGroupSendCalls, Is.Empty);

    // Has ammo, no netview -> returns
    SetAmmo(tc.ammoController, 5, 0);
    tc.Request_ManualFireCannonGroup(CannonDirectionGroup.Forward);
    Assert.That(FireGroupSendCalls, Is.Empty);

    // Invalid netview -> returns
    tc.m_nview = AttachZNetView(tc.gameObject, 30u, valid: false, owner: true);
    tc.Request_ManualFireCannonGroup(CannonDirectionGroup.Forward);
    Assert.That(FireGroupSendCalls, Is.Empty);

    // Valid netview, null zdo -> returns
    NetViewValidMap[tc.m_nview] = true;
    NetViewZdoMap[tc.m_nview] = null;
    tc.Request_ManualFireCannonGroup(CannonDirectionGroup.Forward);
    Assert.That(FireGroupSendCalls, Is.Empty);

    // Valid zdo, empty cannon group -> returns
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(42L, 30u);
    NetViewZdoMap[tc.m_nview] = zdo;
    tc.Request_ManualFireCannonGroup(CannonDirectionGroup.Forward);
    Assert.That(FireGroupSendCalls, Is.Empty);

    // Add manual cannon, owner -> sends & consumes ammo
    var cannon = CreateCannon("Manual", CannonFiringMode.Manual, yaw: 0f);
    tc.AddCannon(cannon);
    tc.Request_ManualFireAllCannonGroups(new[] { CannonDirectionGroup.Forward, CannonDirectionGroup.Left });
    Assert.That(FireGroupSendCalls.Count, Is.EqualTo(1));
    Assert.That(AmmoChangedCalls.Count, Is.EqualTo(1));

    // Non-owner -> sends & warns without consuming ammo
    AmmoChangedCalls.Clear();
    NetViewOwnerMap[tc.m_nview] = false;
    tc.Request_ManualFireCannonGroup(CannonDirectionGroup.Forward);
    Assert.That(FireGroupSendCalls.Count, Is.EqualTo(2));
    Assert.That(AmmoChangedCalls, Is.Empty);
  }

  [Test]
  public void ServerDelegateCannonDataToPeers_IsCallable()
  {
    var tc = CreateTargetController();
    Assert.DoesNotThrow(() => tc.ServerDelegateCannonDataToPeers(1L, new ZPackage()));
  }

  [Test]
  public void ScheduleGroupCannonSync_And_Coroutine_CoverAllBranches()
  {
    var tc = CreateTargetController();
    var handle = (CoroutineHandle)SyncSchedulerRoutineField.GetValue(tc)!;
    var starts = 0;
    handle.StartCoroutineOverride = _ =>
    {
      starts++;
      return (Coroutine)RuntimeHelpers.GetUninitializedObject(typeof(Coroutine));
    };

    tc.ScheduleGroupCannonSync(CannonDirectionGroup.Forward);
    tc.ScheduleGroupCannonSync(CannonDirectionGroup.Left); // already running
    Assert.That(starts, Is.EqualTo(1));
    Assert.That(tc.groupsToSync, Has.Count.EqualTo(2));

    // Coroutine exits early when ZNet.instance is null
    DrainEnumerator(tc.ScheduleGroupCannonSync_Coroutine());
    Assert.That(SyncSendCalls, Is.Empty);

    // Coroutine sends each group when ZNet, groups, and valid m_nview exist
    SeedSingletons();
    tc.m_nview = AttachZNetView(tc.gameObject, 40u, valid: true, owner: true);
    tc.SetManualGroupTilt(CannonDirectionGroup.Forward, 12f);
    DrainEnumerator(tc.ScheduleGroupCannonSync_Coroutine());
    Assert.That(tc.groupsToSync, Is.Empty);
    Assert.That(SyncSendCalls.Count, Is.EqualTo(2));
  }

  [Test]
  public void GetTargetControllerFromNetViewRoot_HandlesVehicleAndNonVehicle()
  {
    // Vehicle prefab with no VehicleManager -> null
    var vehNoMgr = new GameObject(PrefabNames.WaterVehicleShip + "_1");
    Assert.That(TargetController.GetTargetControllerFromNetViewRoot(vehNoMgr), Is.Null);

    // Vehicle prefab with VehicleManager but null PiecesController -> null
    var vehNoPieces = new GameObject(PrefabNames.LandVehicle + "_2");
    var vm1 = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    UnityTestHarness.Current!.Registry.RegisterComponent(vehNoPieces, vm1);
    Assert.That(TargetController.GetTargetControllerFromNetViewRoot(vehNoPieces), Is.Null);

    // Vehicle prefab with PiecesController lacking TargetController -> null
    var vehPiecesNoTc = new GameObject(PrefabNames.RailVehicle + "_3");
    var vm2 = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    var vpNoTc = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    var vpNoTcGo = new GameObject("PiecesNoTc");
    UnityTestHarness.Current!.Registry.RegisterComponent(vpNoTcGo, vpNoTc);
    UnityTestHarness.Current!.Registry.RegisterComponent(vehPiecesNoTc, vm2);
    vm2.PiecesController = vpNoTc;
    Assert.That(TargetController.GetTargetControllerFromNetViewRoot(vehPiecesNoTc), Is.Null);

    // Vehicle prefab with PiecesController having TargetController -> returns it
    var vpWithTc = vpNoTcGo.AddComponent<TargetController>();
    Assert.That(TargetController.GetTargetControllerFromNetViewRoot(vehPiecesNoTc), Is.SameAs(vpWithTc));

    // Non-vehicle prefab finds TargetController in children
    var root = new GameObject("HandheldOrFixed");
    var child = new GameObject("Child");
    child.transform.SetParent(root.transform, false);
    var childTc = child.AddComponent<TargetController>();
    Assert.That(TargetController.GetTargetControllerFromNetViewRoot(root), Is.SameAs(childTc));
  }

  [Test]
  public void FindInstanceAsync_Immediate_RetryFound_And_Timeout()
  {
    SeedSingletons();
    var targetGo = new GameObject("TargetObj");
    var id = new ZDOID(7L, 8u);

    // Immediate hit
    _findInstanceOverride = _ => targetGo;
    GameObject? found = null;
    DrainEnumerator(TargetController.FindInstanceAsync(id, x => found = x));
    Assert.That(found, Is.SameAs(targetGo));

    // Miss, request ZDO, then found on second poll
    var attempts = 0;
    _deltaTime = 0.05f;
    TargetController.maxAsyncSearchTimeInSeconds = 1f;
    _findInstanceOverride = _ =>
    {
      attempts++;
      return attempts >= 3 ? targetGo : null;
    };
    found = null;
    DrainEnumerator(TargetController.FindInstanceAsync(id, x => found = x));
    Assert.That(found, Is.SameAs(targetGo));
    Assert.That(RequestedZdos, Contains.Item(id));

    // Never found -> times out and does not invoke callback
    _deltaTime = 0.1f;
    TargetController.maxAsyncSearchTimeInSeconds = 0.5f;
    _findInstanceOverride = _ => null;
    found = null;
    DrainEnumerator(TargetController.FindInstanceAsync(id, x => found = x));
    Assert.That(found, Is.Null);
  }

  [Test]
  public void RPC_SyncCannonGroup_CoversNullMissingAndSuccess()
  {
    SeedSingletons();
    var id = new ZDOID(9L, 1u);

    ZPackage BuildPkg(ZDOID zdoid, CannonDirectionGroup g, float tilt)
    {
      var p = new ZPackage();
      ZPkgWriteZdoid.Invoke(p, new object[] { zdoid });
      ZPkgWriteInt.Invoke(p, new object[] { (int)g });
      ZPkgWriteFloat.Invoke(p, new object[] { tilt });
      return p;
    }

    // Object not found -> exits
    _findInstanceOverride = _ => null;
    DrainEnumerator(TargetController.RPC_SyncCannonGroup(1L, BuildPkg(id, CannonDirectionGroup.Right, 18f)));

    // Object found, no TargetController -> warns and exits
    var emptyGo = new GameObject("Empty");
    _findInstanceOverride = _ => emptyGo;
    DrainEnumerator(TargetController.RPC_SyncCannonGroup(1L, BuildPkg(id, CannonDirectionGroup.Right, 18f)));

    // Valid TargetController -> sets manual group tilt
    var tc = CreateTargetController();
    _findInstanceOverride = _ => tc.gameObject;
    DrainEnumerator(TargetController.RPC_SyncCannonGroup(1L, BuildPkg(id, CannonDirectionGroup.Right, 18f)));
    Assert.That(tc.GetManualGroupTilt(CannonDirectionGroup.Right), Is.EqualTo(18f));
  }

  [Test]
  public void RPC_AutoFireAllCannons_CoversNullMissingAndSuccess()
  {
    SeedSingletons();
    var id = new ZDOID(9L, 2u);

    ZPackage BuildPkg(ZDOID zdoid, List<CannonFireData> list)
    {
      var p = new ZPackage();
      ZPkgWriteZdoid.Invoke(p, new object[] { zdoid });
      CannonFireData.WriteListToPackage(p, list);
      return p;
    }

    var fireDataList = new List<CannonFireData> { CreateFireData(new ZDOID(42L, 10u)) };

    // Not found
    _findInstanceOverride = _ => null;
    DrainEnumerator(TargetController.RPC_AutoFireAllCannons(1L, BuildPkg(id, fireDataList)));

    // Found without TargetController
    var emptyGo = new GameObject("Empty");
    _findInstanceOverride = _ => emptyGo;
    DrainEnumerator(TargetController.RPC_AutoFireAllCannons(1L, BuildPkg(id, fireDataList)));

    // Found with TargetController
    var tc = CreateTargetController();
    var cannon = CreateCannon("Auto", CannonFiringMode.Auto);
    tc.AddCannon(cannon);
    _findInstanceOverride = _ => tc.gameObject;
    DrainEnumerator(TargetController.RPC_AutoFireAllCannons(1L, BuildPkg(id, fireDataList)));
    Assert.That(StartedCoroutines.Count, Is.EqualTo(1));
  }

  [Test]
  public void RPC_FireAllCannonsInGroup_CoversNullMissingAndSuccess()
  {
    SeedSingletons();
    var id = new ZDOID(9L, 3u);

    ZPackage BuildPkg(ZDOID zdoid, CannonDirectionGroup g, float tilt, List<CannonFireData> list)
    {
      var p = new ZPackage();
      ZPkgWriteZdoid.Invoke(p, new object[] { zdoid });
      ZPkgWriteInt.Invoke(p, new object[] { (int)g });
      ZPkgWriteFloat.Invoke(p, new object[] { tilt });
      CannonFireData.WriteListToPackage(p, list);
      return p;
    }

    var fireDataList = new List<CannonFireData> { CreateFireData(new ZDOID(42L, 10u)) };

    // Not found
    _findInstanceOverride = _ => null;
    DrainEnumerator(TargetController.RPC_FireAllCannonsInGroup(1L, BuildPkg(id, CannonDirectionGroup.Back, -5f, fireDataList)));

    // Found without TargetController
    var emptyGo = new GameObject("Empty");
    _findInstanceOverride = _ => emptyGo;
    DrainEnumerator(TargetController.RPC_FireAllCannonsInGroup(1L, BuildPkg(id, CannonDirectionGroup.Back, -5f, fireDataList)));

    // Found with TargetController
    var tc = CreateTargetController();
    var cannon = CreateCannon("ManualBack", CannonFiringMode.Manual, yaw: 180f);
    tc.AddCannon(cannon);
    _findInstanceOverride = _ => tc.gameObject;
    DrainEnumerator(TargetController.RPC_FireAllCannonsInGroup(1L, BuildPkg(id, CannonDirectionGroup.Back, -5f, fireDataList)));
    Assert.That(tc.GetManualGroupTilt(CannonDirectionGroup.Back), Is.EqualTo(-5f));
    Assert.That(StartedCoroutines.Count, Is.EqualTo(1));
  }

  #endregion

  #region Firing Coroutines & CanUpdateAmmo

  [Test]
  public void AutoFireCannons_And_FireCannonDelayed_CoverAllPaths()
  {
    SeedSingletons();
    var tc = CreateTargetController();
    var cannon = CreateCannon("Auto", CannonFiringMode.Auto, zdoId: 100u);
    var cannonZdoid = cannon.m_nview.GetZDO()!.m_uid;
    var noCannonGo = new GameObject("NoCannon");
    var noCannonId = new ZDOID(99L, 101u);
    ZNetSceneInstances[noCannonId] = noCannonGo;
    var missingId = new ZDOID(99L, 102u);

    // 1. With 0 cannons in autoTargetCannonControllers -> exercises fallback GetComponent and removal
    var fireResults = new Queue<bool>(new[] { true, false });
    _cannonFireHandler = (_, _, _, _, _) => fireResults.Count > 0 && fireResults.Dequeue();

    var dataList = new List<CannonFireData>
    {
      CreateFireData(missingId),
      CreateFireData(noCannonId),
      CreateFireData(cannonZdoid),
      CreateFireData(cannonZdoid)
    };

    var coroutine = (IEnumerator)InvokeMethod(tc, "AutoFireCannons", dataList)!;
    DrainEnumerator(coroutine);

    // 2. With 1 cannon in autoTargetCannonControllers -> exercises ToDictionary hit
    tc.AddCannon(cannon);
    _cannonFireHandler = (_, _, _, _, _) => true;
    var singleData = new List<CannonFireData> { CreateFireData(cannonZdoid) };
    DrainEnumerator((IEnumerator)InvokeMethod(tc, "AutoFireCannons", singleData)!);
  }

  [Test]
  public void StartAutoFiring_GuardsEmptyAndRunningState()
  {
    var tc = CreateTargetController();
    // Empty auto cannons -> no start
    tc.StartAutoFiring(new List<CannonFireData>());
    Assert.That(StartedCoroutines, Is.Empty);

    var cannon = CreateCannon("Auto", CannonFiringMode.Auto);
    tc.AddCannon(cannon);
    var handle = (CoroutineHandle)AutoFireRoutineField.GetValue(tc)!;
    var starts = 0;
    handle.StartCoroutineOverride = _ =>
    {
      starts++;
      return (Coroutine)RuntimeHelpers.GetUninitializedObject(typeof(Coroutine));
    };

    tc.StartAutoFiring(new List<CannonFireData>());
    tc.StartAutoFiring(new List<CannonFireData>()); // already running
    Assert.That(starts, Is.EqualTo(1));
  }

  [Test]
  public void ManualFireCannonsGroupCoroutine_And_StartManualGroupFiring_CoverAllPaths()
  {
    SeedSingletons();
    var tc = CreateTargetController();
    var cannon = CreateCannon("Manual", CannonFiringMode.Manual, yaw: 0f, zdoId: 200u, variant: CannonballVariant.Solid);
    var cannonZdoid = cannon.m_nview.GetZDO()!.m_uid;
    var noCannonGo = new GameObject("NoCannonManual");
    var noCannonId = new ZDOID(99L, 201u);
    ZNetSceneInstances[noCannonId] = noCannonGo;
    var missingId = new ZDOID(99L, 202u);

    // Empty group -> does not start
    tc.StartManualGroupFiring(new List<CannonFireData>(), CannonDirectionGroup.Forward);
    Assert.That(StartedCoroutines, Is.Empty);

    tc.AddCannon(cannon);

    // Existing running routine -> returns early
    var runningHandle = new CoroutineHandle(tc);
    runningHandle.StartCoroutineOverride = _ => (Coroutine)RuntimeHelpers.GetUninitializedObject(typeof(Coroutine));
    runningHandle.Start(Enumerable.Empty<object>().GetEnumerator());
    var dict = (Dictionary<int, CoroutineHandle>)ManualFireRoutinesField.GetValue(tc)!;
    dict[(int)CannonDirectionGroup.Forward] = runningHandle;
    tc.StartManualGroupFiring(new List<CannonFireData>(), CannonDirectionGroup.Forward);
    Assert.That(StartedCoroutines, Is.Empty);

    // Drain coroutine directly covering null obj, missing component, ammo variant sync, Fire true/false
    var fireResults = new Queue<bool>(new[] { true, false });
    _cannonFireHandler = (_, _, _, _, _) => fireResults.Count > 0 && fireResults.Dequeue();
    var dataList = new List<CannonFireData>
    {
      CreateFireData(missingId),
      CreateFireData(noCannonId),
      CreateFireData(cannonZdoid, CannonballVariant.Explosive, 2),
      CreateFireData(cannonZdoid, CannonballVariant.Explosive, 1)
    };
    DrainEnumerator((IEnumerator)InvokeMethod(tc, "ManualFireCannonsGroupCoroutine", dataList, CannonDirectionGroup.Forward)!);
    Assert.That(cannon.AmmoVariant, Is.EqualTo(CannonballVariant.Explosive));
  }

  [Test]
  public void CanUpdateAmmo_ChecksCountAndOwnership()
  {
    var tc = CreateTargetController();
    tc.m_nview = AttachZNetView(tc.gameObject, 50u, valid: true, owner: true);

    Assert.That(tc.CanUpdateAmmo(new List<CannonFireData>()), Is.False);
    var nonEmpty = new List<CannonFireData> { CreateFireData(new ZDOID(1L, 1u)) };
    Assert.That(tc.CanUpdateAmmo(nonEmpty), Is.True);

    NetViewOwnerMap[tc.m_nview] = false;
    Assert.That(tc.CanUpdateAmmo(nonEmpty), Is.False);
  }

  #endregion

  #region Manual Controls, Tilt & Grouping

  [Test]
  public void UpdateCannonTiltSpeedLerp_UsesConfigAndFixedDeltaTime()
  {
    _fixedDeltaTime = 0.02f;
    CannonPrefabConfig.CannonControlCenter_CannonTiltAdjustSpeed.Value = 0.5f;
    TargetController.UpdateCannonTiltSpeedLerp();
    var val = (float)CachedCannonTiltLerpField.GetValue(null)!;
    Assert.That(val, Is.EqualTo(0.02f * Mathf.Lerp(5f, 50f, 0.5f)).Within(0.0001f));
  }

  [Test]
  public void SetGroup_And_GetNextGroup_CoverAllDirectionsAndErrors()
  {
    var tc = CreateTargetController();
    var events = new List<CannonDirectionGroup>();
    tc.OnCannonGroupChange += g => events.Add(g);

    tc.SetGroup(CannonDirectionGroup.Forward); // same -> no event
    Assert.That(events, Is.Empty);
    tc.SetGroup(CannonDirectionGroup.Right);
    Assert.That(events, Is.EqualTo(new[] { CannonDirectionGroup.Right }));

    // Cycle dir = -1
    tc.lastManualGroup = CannonDirectionGroup.Forward;
    Assert.That(tc.GetNextGroup(-1), Is.EqualTo(CannonDirectionGroup.Right));
    tc.lastManualGroup = CannonDirectionGroup.Right;
    Assert.That(tc.GetNextGroup(-1), Is.EqualTo(CannonDirectionGroup.Left));
    tc.lastManualGroup = CannonDirectionGroup.Left;
    Assert.That(tc.GetNextGroup(-1), Is.EqualTo(CannonDirectionGroup.Back));
    tc.lastManualGroup = CannonDirectionGroup.Back;
    Assert.That(tc.GetNextGroup(-1), Is.EqualTo(CannonDirectionGroup.Forward));

    // Cycle dir = 1
    tc.lastManualGroup = CannonDirectionGroup.Forward;
    Assert.That(tc.GetNextGroup(1), Is.EqualTo(CannonDirectionGroup.Back));
    tc.lastManualGroup = CannonDirectionGroup.Back;
    Assert.That(tc.GetNextGroup(1), Is.EqualTo(CannonDirectionGroup.Left));
    tc.lastManualGroup = CannonDirectionGroup.Left;
    Assert.That(tc.GetNextGroup(1), Is.EqualTo(CannonDirectionGroup.Right));
    tc.lastManualGroup = CannonDirectionGroup.Right;
    Assert.That(tc.GetNextGroup(1), Is.EqualTo(CannonDirectionGroup.Forward));

    // Invalid dir and invalid enum
    Assert.Throws<Exception>(() => tc.GetNextGroup(0));
    tc.lastManualGroup = (CannonDirectionGroup)99;
    Assert.Throws<ArgumentOutOfRangeException>(() => tc.GetNextGroup(-1));
    Assert.Throws<ArgumentOutOfRangeException>(() => tc.GetNextGroup(1));
  }

  [Test]
  public void HandleManualCannonControls_CoversFireTiltCycleAndIdle()
  {
    var tc = CreateTargetController();
    _fixedTime = 10f;
    CachedCannonTiltLerpField.SetValue(null, 1f);

    // Idle (not blocking, no pending click timer)
    Assert.That(tc.HandleManualCannonControls(Vector3.zero, Vector3.forward, false, false, false), Is.False);

    // Begin block -> sets timer
    Assert.That(tc.HandleManualCannonControls(Vector3.zero, Vector3.forward, false, false, true), Is.True);

    // Release before timer expires -> fires group and returns true
    _fixedTime = 10.1f;
    Assert.That(tc.HandleManualCannonControls(Vector3.zero, Vector3.forward, false, false, false), Is.True);
    Assert.That((float)LastStartBlockTimeField.GetValue(tc)!, Is.EqualTo(-1f));

    // Block + forward (tilt up) + back (tilt down)
    var initialTilt = tc.GetManualGroupTilt(CannonDirectionGroup.Forward);
    tc.HandleManualCannonControls(Vector3.forward, Vector3.forward, false, false, true);
    Assert.That(tc.GetManualGroupTilt(CannonDirectionGroup.Forward), Is.GreaterThan(initialTilt));
    var afterUp = tc.GetManualGroupTilt(CannonDirectionGroup.Forward);
    tc.HandleManualCannonControls(Vector3.back, Vector3.forward, false, false, true);
    Assert.That(tc.GetManualGroupTilt(CannonDirectionGroup.Forward), Is.LessThan(afterUp));

    // Block + left cycles (-1); repeating left does not cycle again
    tc.lastManualGroup = CannonDirectionGroup.Forward;
    tc.HandleManualCannonControls(Vector3.left, Vector3.forward, false, false, true);
    Assert.That(tc.lastManualGroup, Is.EqualTo(CannonDirectionGroup.Right));
    tc.HandleManualCannonControls(Vector3.left, Vector3.forward, false, false, true);
    Assert.That(tc.lastManualGroup, Is.EqualTo(CannonDirectionGroup.Right));

    // Block + right cycles (+1)
    tc.HandleManualCannonControls(Vector3.right, Vector3.forward, false, false, true);
    Assert.That(tc.lastManualGroup, Is.EqualTo(CannonDirectionGroup.Forward));
  }

  [Test]
  public void AdjustManualGroupTilt_And_SetManualGroupTilt_ClampAndSkipNulls()
  {
    var tc = CreateTargetController();
    var cannon = CreateCannon("Manual", CannonFiringMode.Manual, yaw: 0f);
    tc.AddCannon(cannon);
    tc.GetCannonManualFiringGroup(CannonDirectionGroup.Forward).Add(null!);

    tc.AdjustManualGroupTilt(CannonDirectionGroup.Forward, 999f);
    Assert.That(tc.GetManualGroupTilt(CannonDirectionGroup.Forward), Is.EqualTo(tc.cannonGroupMaxPitch));

    tc.AdjustManualGroupTilt(CannonDirectionGroup.Forward, -999f);
    Assert.That(tc.GetManualGroupTilt(CannonDirectionGroup.Forward), Is.EqualTo(tc.cannonGroupMinPitch));
    Assert.That(ManualTiltCalls.Any(c => c.Cannon == cannon), Is.True);
  }

  [Test]
  public void AddRemoveRefreshCannon_And_RecalculateGroups_AllDirectionsAndErrors()
  {
    var tc = CreateTargetController();
    var updates = 0;
    tc.OnCannonListUpdated += () => updates++;

    var cFwd = CreateCannon("Fwd", CannonFiringMode.Manual, new Vector3(1f, 0f, 1f), yaw: 0f);
    var cFwd2 = CreateCannon("Fwd2", CannonFiringMode.Manual, new Vector3(-1f, 0f, 2f), yaw: 0f);
    var cRight = CreateCannon("Right", CannonFiringMode.Manual, new Vector3(2f, 0f, 0f), yaw: 90f);
    var cBack = CreateCannon("Back", CannonFiringMode.Manual, new Vector3(0f, 0f, -2f), yaw: 180f);
    var cLeft = CreateCannon("Left", CannonFiringMode.Manual, new Vector3(-2f, 0f, 0f), yaw: -90f);
    var cAuto = CreateCannon("Auto", CannonFiringMode.Auto, new Vector3(0f, 0f, 3f), yaw: 0f);

    tc.AddCannon(cFwd);
    tc.AddCannon(cFwd2);
    tc.AddCannon(cRight);
    tc.AddCannon(cBack);
    tc.AddCannon(cLeft);
    tc.AddCannon(cAuto);

    Assert.That(updates, Is.EqualTo(6));
    Assert.That(tc.LastGroupSize, Is.EqualTo(2));
    Assert.That(tc.GetLastManualCannonGroupSize(), Is.EqualTo(2));

    // Refresh moves cannon to new direction group
    cFwd.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
    tc.RefreshManualCannonGroup(cFwd);
    Assert.That(cFwd.CurrentManualDirectionGroup, Is.EqualTo(CannonDirectionGroup.Right));

    // Fallback removal when CurrentManualDirectionGroup is null
    cFwd.CurrentManualDirectionGroup = null;
    tc.RemoveCannon(cFwd);
    Assert.That(tc.GetCannonManualFiringGroup(CannonDirectionGroup.Right), Does.Not.Contain(cFwd));

    // Remove auto cannon
    tc.RemoveCannon(cAuto);
    Assert.That(tc.autoTargetCannonControllers, Does.Not.Contain(cAuto));

    // Recalculate groups skips nulls and buckets all 4 directions
    tc.allCannonControllers.Add(null!);
    tc.RecalculateCannonGroups();
    Assert.That(tc.GetCannonsByDirection(CannonDirectionGroup.Forward), Contains.Item(cFwd2));
    Assert.That(tc.GetCannonsByDirection(CannonDirectionGroup.Right), Contains.Item(cRight));
    Assert.That(tc.GetCannonsByDirection(CannonDirectionGroup.Back), Contains.Item(cBack));
    Assert.That(tc.GetCannonsByDirection(CannonDirectionGroup.Left), Contains.Item(cLeft));
    Assert.That(tc.GetCannonsByDirection((CannonDirectionGroup)99), Is.Null);

    // Invalid CannonFiringMode throws
    var badCannon = CreateCannon("Bad");
    badCannon.cannonFiringMode = (CannonFiringMode)99;
    Assert.Throws<ArgumentOutOfRangeException>(() => tc.AddCannon(badCannon));
    Assert.Throws<ArgumentOutOfRangeException>(() => tc.RemoveCannon(badCannon));

    // Missing bucket in _manualCannonGroups gets initialized inside AddManualCannonToGroup
    var manualGroups = (Dictionary<CannonDirectionGroup, HashSet<CannonController>>)ManualCannonGroupsField.GetValue(tc)!;
    manualGroups.Remove(CannonDirectionGroup.Forward);
    var cNewFwd = CreateCannon("NewFwd", CannonFiringMode.Manual, yaw: 0f);
    tc.AddCannon(cNewFwd);
    Assert.That(manualGroups[CannonDirectionGroup.Forward], Contains.Item(cNewFwd));
  }

  #endregion
}
