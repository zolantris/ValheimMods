using PowerSystem.Config;
using PowerSystem.Enums;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using Registry;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Constants;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using PowerSystem.Services;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Enums;
using PowerSystem.Compute;
using ValheimVehicles.Tests.RailSystem;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.Controllers;

[TestFixture]
[NonParallelizable]
public class VehicleManagerCoverageTests
{
  private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
  private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly FieldInfo ZNetViewZdoField = typeof(ZNetView).GetField("m_zdo", AnyInstance)!;
  private static readonly FieldInfo ZdoPositionField = typeof(ZDO).GetField("m_position", AnyInstance)!;
  private static readonly Type AudioSourceType =
    Type.GetType("UnityEngine.AudioSource, UnityEngine.AudioModule") ?? AccessTools.TypeByName("UnityEngine.AudioSource");

  private string _tempConfigPath = null!;
  private UnityTestHarness _unity = null!;
  private Harmony? _harmony;

  private sealed class FakeRbState
  {
    public Vector3 Position;
    public Quaternion Rotation = Quaternion.identity;
    public Vector3 CenterOfMass;
    public bool IsKinematic;
    public Vector3 LinearVelocity;
    public Vector3 AngularVelocity;
  }

  private static readonly Dictionary<Rigidbody, FakeRbState> RbStates = new();
  private static FakeRbState GetRb(Rigidbody rb)
  {
    if (!RbStates.TryGetValue(rb, out var s)) { s = new FakeRbState(); RbStates[rb] = s; }
    return s;
  }

  private bool _origForceDisableInit;
  private bool _origCanInitHullPiece;
  private float _origSyncInterval;
  private GameObject? _origVehiclePiecesContainer;
  private GameObject? _origFallbackTreadPrefab;
  private GameObject? _origFallbackWheelPrefab;
  private ZDOMan? _origZdoMan;
  private ZNetScene? _origZNetScene;
  private ZNet? _origZNet;

  // Harmony hook controls
  private static readonly Dictionary<ZDOID, ZDO> HookZdosById = new();
  private static readonly Dictionary<ZDO, ZNetView?> HookSceneInstances = new();
  private static readonly Dictionary<string, GameObject?> HookPrefabsByName = new(StringComparer.Ordinal);
  private static readonly Dictionary<ZDO, int> HookPersistentIds = new();
  private static bool _hookUsePrefabStub;
  private static bool _hookThrowOnGetPrefab;
  private static int _hookCommitConfigChangeCalls;
  private static VehicleCustomConfig? _hookLastCommittedConfig;
  private static int _hookSaveConfigCalls;
  private static int _hookLoadConfigCalls;
  private static int _hookRequestSyncBuildModeCalls;
  private static VehicleBuildMode _hookLastRequestedBuildMode;
  private static int _hookUpdateCreativeRotationCalls;
  private static int _hookOnFlightChangePollingCalls;
  private static int _hookTryAddOrRemoveFrozenSyncCalls;
  private static int _hookUpdateAnchorCapabilitiesCalls;
  private static int _hookForceRebuildBoundsCalls;
  private static int _hookCleanUpCalls;
  private static int _hookInitFromShipCalls;
  private static int _hookSetInitCompleteCalls;
  private static int _hookAddNewPieceCalls;
  private static int _hookAddNewPieceAssignParentId;
  private static int _hookRemoveVehicleDataCalls;
  private static int _hookDockAddPointCalls;
  private static int _hookDockRemoveAllRopesCalls;
  private static bool _hookBindAllControllersOverride;
  private static bool _hookBindAllControllersResult = true;
  private static bool _hookThrowOnInitFromShip;
  private static int _hookPieceCount;
  private static InitializationState _hookBaseVehicleInitState = InitializationState.Created;
  private static long _hookSessionId = 42L;
  private static bool _hookForceIsOwner = true;
  private Dictionary<FieldInfo, object?>? _savedVehicleGuiMenuConfigFields;
  private HashSet<string>? _savedVehicleGuiMenuBoundKeys;

  private static ZDO? GetNvZdo(ZNetView? nv) => nv != null ? (ZDO?)ZNetViewZdoField.GetValue(nv) : null;
  private static void SetNvZdo(ZNetView nv, ZDO? zdo) => ZNetViewZdoField.SetValue(nv, zdo);
  private static void SetZdoPos(ZDO zdo, Vector3 pos) => ZdoPositionField.SetValue(zdo, pos);

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_vm_cov_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };

    if (WaterConfig.WaterBallastEnabled == null) new WaterConfig().OnBindConfig(cfg);
    if (PropulsionConfig.AllowFlight == null)
      PropulsionConfig.AllowFlight = cfg.Bind("Propulsion", "AllowFlight", false, "Allow flight");
    if (PropulsionConfig.VehicleLandTurnSpeed == null)
      PropulsionConfig.VehicleLandTurnSpeed = cfg.Bind("Propulsion", "VehicleLandTurnSpeed", 0.5f, "Turn speed");
    if (PropulsionConfig.DefaultPhysicsMode == null)
      PropulsionConfig.DefaultPhysicsMode = cfg.Bind("Propulsion", "DefaultPhysicsMode", VehiclePhysicsMode.ForceSyncedRigidbody, "Physics mode");
    if (VehicleGlobalConfig.EnableShipInWaterSounds == null) new VehicleGlobalConfig().OnBindConfig(cfg);
    if (VehicleGuiMenuConfig.VehicleDebugMenuEnabled == null)
    {
      _savedVehicleGuiMenuConfigFields = SnapshotStaticFields(typeof(VehicleGuiMenuConfig));
      var boundKeys = (HashSet<string>?)typeof(Zolantris.ModUtils.BepInExConfigUtils)
        .GetField("BoundKeys", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
      if (boundKeys != null) _savedVehicleGuiMenuBoundKeys = new HashSet<string>(boundKeys, StringComparer.Ordinal);
      new VehicleGuiMenuConfig().OnBindConfig(cfg);
    }
    if (PhysicsConfig.VehicleLandTreadVerticalOffset == null) new PhysicsConfig().OnBindConfig(cfg);
    if (PrefabConfig.StartingPiece == null) new PrefabConfig().OnBindConfig(cfg);
    if (PowerSystemConfig.LandVehicle_InternalEitrCapacity == null) new PowerSystemConfig().OnBindConfig(cfg);
  }

  [OneTimeTearDown]
  public void OneTimeTearDown()
  {
    if (_savedVehicleGuiMenuConfigFields != null)
    {
      foreach (var kv in _savedVehicleGuiMenuConfigFields)
        kv.Key.SetValue(null, kv.Value);
      _savedVehicleGuiMenuConfigFields = null;
    }
    if (_savedVehicleGuiMenuBoundKeys != null)
    {
      var boundKeys = (HashSet<string>?)typeof(Zolantris.ModUtils.BepInExConfigUtils)
        .GetField("BoundKeys", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
      if (boundKeys != null)
      {
        boundKeys.Clear();
        foreach (var key in _savedVehicleGuiMenuBoundKeys)
          boundKeys.Add(key);
      }
      _savedVehicleGuiMenuBoundKeys = null;
    }
    try
    {
      if (File.Exists(_tempConfigPath)) File.Delete(_tempConfigPath);
    }
    catch
    {
      // Best-effort cleanup
    }
  }

  private static Dictionary<FieldInfo, object?> SnapshotStaticFields(Type type)
  {
    var dict = new Dictionary<FieldInfo, object?>();
    foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
    {
      if (field.IsLiteral || field.IsInitOnly) continue;
      dict[field] = field.GetValue(null);
    }
    return dict;
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    RbStates.Clear();

    _origForceDisableInit = ZNetView.m_forceDisableInit;
    _origCanInitHullPiece = VehicleManager.CanInitHullPiece;
    _origSyncInterval = VehicleManager.VehiclePropertySyncInterval;
    _origVehiclePiecesContainer = VehiclePiecesPrefab.VehiclePiecesContainer;
    _origFallbackTreadPrefab = MovingTreadComponent.fallbackTreadPrefab;
    _origFallbackWheelPrefab = MovingTreadComponent.fallbackWheelPrefab;
    _origZdoMan = ZDOMan.instance;
    _origZNetScene = ZNetScene.instance;
    _origZNet = GetStaticField<ZNet?>(typeof(ZNet), "m_instance");

    ResetStaticAndHookState();

    _harmony = new Harmony($"com.valheimvehicles.tests.vehiclemanager.{Guid.NewGuid():N}");
    InstallPatches();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony?.UnpatchAll(_harmony.Id);

    ResetStaticAndHookState();
    RbStates.Clear();

    ZNetView.m_forceDisableInit = _origForceDisableInit;
    VehicleManager.CanInitHullPiece = _origCanInitHullPiece;
    VehicleManager.VehiclePropertySyncInterval = _origSyncInterval;
    VehiclePiecesPrefab.VehiclePiecesContainer = _origVehiclePiecesContainer;
    MovingTreadComponent.fallbackTreadPrefab = _origFallbackTreadPrefab;
    MovingTreadComponent.fallbackWheelPrefab = _origFallbackWheelPrefab;
    SetStaticField(typeof(ZDOMan), "s_instance", _origZdoMan);
    SetStaticField(typeof(ZNetScene), "s_instance", _origZNetScene);
    SetStaticField(typeof(ZNet), "m_instance", _origZNet);
    PowerServiceRegistry.Reset();

    _unity.Dispose();
  }

  private static void ResetStaticAndHookState()
  {
    VehicleManager.VehicleInstances.Clear();
    VehicleManager.VehicleParentToChildrenMap.Clear();
    VehicleManager.VehicleChildToParentMap.Clear();
    VehicleManager.CanInitHullPiece = true;
    VehicleManager.VehiclePropertySyncInterval = 0.01f;
    ZNetView.m_forceDisableInit = false;
    if (VehicleGuiMenuConfig.VehicleDebugMenuEnabled != null)
      VehicleGuiMenuConfig.VehicleDebugMenuEnabled.Value = false;

    ClearPowerSystemRegistry();
    PowerServiceRegistry.Register(PowerNetworkService.Instance);

    HookZdosById.Clear();
    HookSceneInstances.Clear();
    HookPrefabsByName.Clear();
    HookPersistentIds.Clear();
    _hookUsePrefabStub = true;
    _hookThrowOnGetPrefab = false;
    _hookCommitConfigChangeCalls = 0;
    _hookLastCommittedConfig = null;
    _hookSaveConfigCalls = 0;
    _hookLoadConfigCalls = 0;
    _hookRequestSyncBuildModeCalls = 0;
    _hookLastRequestedBuildMode = default;
    _hookUpdateCreativeRotationCalls = 0;
    _hookOnFlightChangePollingCalls = 0;
    _hookTryAddOrRemoveFrozenSyncCalls = 0;
    _hookUpdateAnchorCapabilitiesCalls = 0;
    _hookForceRebuildBoundsCalls = 0;
    _hookCleanUpCalls = 0;
    _hookInitFromShipCalls = 0;
    _hookSetInitCompleteCalls = 0;
    _hookAddNewPieceCalls = 0;
    _hookAddNewPieceAssignParentId = 0;
    _hookRemoveVehicleDataCalls = 0;
    _hookDockAddPointCalls = 0;
    _hookDockRemoveAllRopesCalls = 0;
    _hookBindAllControllersOverride = false;
    _hookBindAllControllersResult = true;
    _hookThrowOnInitFromShip = false;
    _hookPieceCount = 0;
    _hookBaseVehicleInitState = InitializationState.Created;
    _hookSessionId = 42L;
    _hookForceIsOwner = true;
  }

  private static void ClearPowerSystemRegistry()
  {
    GetStaticField<IDictionary>(typeof(PowerSystemRegistry), "_byZdoId")?.Clear();
    GetStaticField<IDictionary>(typeof(PowerSystemRegistry), "_byData")?.Clear();
    GetStaticField<IList>(typeof(PowerSystemRegistry), "_storages")?.Clear();
    GetStaticField<IList>(typeof(PowerSystemRegistry), "_sources")?.Clear();
    GetStaticField<IList>(typeof(PowerSystemRegistry), "_conduits")?.Clear();
    GetStaticField<IList>(typeof(PowerSystemRegistry), "_consumers")?.Clear();
    GetStaticField<IList>(typeof(PowerSystemRegistry), "_pylons")?.Clear();
  }

  private static T GetStaticField<T>(Type type, string name)
  {
    var f = type.GetField(name, AnyStatic);
    return f != null ? (T)f.GetValue(null)! : default!;
  }

  private static void SetStaticField(Type type, string name, object? value)
  {
    var f = type.GetField(name, AnyStatic);
    f?.SetValue(null, value);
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

  private void InstallPatches()
  {
    void PatchPrefix(MethodBase? target, string prefixName)
    {
      Assert.That(target, Is.Not.Null, $"Method for {prefixName} not found");
      var isUnity = target!.DeclaringType?.Assembly.GetName().Name?.StartsWith("UnityEngine", StringComparison.Ordinal) == true;
      if (isUnity)
      {
        _harmony!.Patch(
          target,
          prefix: new HarmonyMethod(typeof(VehicleManagerCoverageTests), prefixName),
          transpiler: new HarmonyMethod(typeof(VehicleManagerCoverageTests), nameof(StripOriginalBody)));
      }
      else
      {
        _harmony!.Patch(target, prefix: new HarmonyMethod(typeof(VehicleManagerCoverageTests), prefixName));
      }
    }

    // Unity non-generic Instantiate seams (never patch generic Object.Instantiate<T>)
    PatchPrefix(
      AccessTools.Method(typeof(UnityEngine.Object), "Internal_InstantiateSingle",
        new[] { typeof(UnityEngine.Object), typeof(Vector3), typeof(Quaternion) }),
      nameof(Object_InternalInstantiateSingle));
    PatchPrefix(
      AccessTools.Method(typeof(UnityEngine.Object), "Internal_InstantiateSingleWithParent",
        new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(Vector3), typeof(Quaternion) }),
      nameof(Object_InternalInstantiateSingleWithParent));

    // Unity Rigidbody ECall seams
    PatchPrefix(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.position)), nameof(Rb_get_position));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.position)), nameof(Rb_set_position));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.worldCenterOfMass)), nameof(Rb_get_worldCenterOfMass));

    // Jotunn.Logger seam for headless runs
    PatchPrefix(
      AccessTools.Method(typeof(Jotunn.Logger), "Log",
        new[] { typeof(BepInEx.Logging.LogLevel), typeof(BepInEx.BepInPlugin), typeof(object) }),
      nameof(SkipPrefix));

    // ZDOMan / ZNetScene / ZDO / ZNetView seams
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetZDO), new[] { typeof(ZDOID) }), nameof(ZDOMan_GetZDO_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetSessionID)), nameof(ZDOMan_GetSessionID_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.FindInstance), new[] { typeof(ZDO) }), nameof(ZNetScene_FindInstance_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "OnDestroy"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(ZNetView_IsValid_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)), nameof(ZNetView_IsOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)), nameof(ZNetView_GetZDO_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid)), nameof(ZDO_IsValid_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.IsOwner)), nameof(ZDO_IsOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.SetOwner)), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.SetPosition), new[] { typeof(Vector3) }), nameof(ZDO_SetPosition_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(float) }), nameof(ZDO_SetFloat_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(bool) }), nameof(ZDO_SetBool_Prefix));

    // PrefabManager seam
    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(PrefabManager_Instance_Prefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.GetPrefab), new[] { typeof(string) }), nameof(PrefabManager_GetPrefab_Prefix));

    // PersistentIdHelper seam
    PatchPrefix(
      AccessTools.Method(typeof(PersistentIdHelper), nameof(PersistentIdHelper.GetPersistentIdFrom)),
      nameof(PersistentIdHelper_GetPersistentIdFrom_Prefix));

    // VehicleConfigSyncComponent seams
    var baseConfigSyncType = typeof(PrefabConfigSync<VehicleCustomConfig, IVehicleConfig>);
    PatchPrefix(AccessTools.Method(baseConfigSyncType, "Awake"), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.Method(baseConfigSyncType, "OnDisable"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(baseConfigSyncType, "CommitConfigChange"), nameof(ConfigSync_CommitConfigChange_Prefix));
    foreach (var saveMethod in baseConfigSyncType.GetMethods(AnyInstance))
    {
      if (saveMethod.Name == "Save") PatchPrefix(saveMethod, nameof(ConfigSync_Save_Prefix));
    }
    PatchPrefix(AccessTools.Method(typeof(VehicleConfigSyncComponent), nameof(VehicleConfigSyncComponent.Request_SyncBuildMode)), nameof(ConfigSync_RequestSyncBuildMode_Prefix));
    foreach (var loadMethod in typeof(VehicleCustomConfig).GetMethods(AnyInstance))
    {
      if (loadMethod.Name == "Load") PatchPrefix(loadMethod, nameof(SkipPrefix));
    }

    void TryPatchPrefix(MethodBase? target, string prefixName)
    {
      if (target != null) PatchPrefix(target, prefixName);
    }

    // VehicleMovementController seams
    TryPatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "Awake"), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "OnEnable"), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "OnDisable"), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "OnDestroy"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.UpdateShipCreativeModeRotation)), nameof(Movement_UpdateCreativeRotation_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.OnFlightChangePolling)), nameof(Movement_OnFlightChangePolling_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.TryAddOrRemoveFrozenSync)), nameof(Movement_TryAddOrRemoveFrozenSync_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.UpdateAnchorCapabilities)), nameof(Movement_UpdateAnchorCapabilities_Prefix));

    // VehiclePiecesController seams
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnDisable"), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnDestroy"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.ForceRebuildBounds)), nameof(Pieces_ForceRebuildBounds_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.CleanUp)), nameof(Pieces_CleanUp_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.InitFromShip)), nameof(Pieces_InitFromShip_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.SetInitComplete)), nameof(Pieces_SetInitComplete_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.AddNewPiece), new[] { typeof(ZNetView) }), nameof(Pieces_AddNewPiece_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.RemoveVehicleDataFromZdo)), nameof(Pieces_RemoveVehicleDataFromZdo_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.GetPieceCount)), nameof(Pieces_GetPieceCount_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(VehiclePiecesController), nameof(VehiclePiecesController.BaseVehicleInitState)), nameof(Pieces_BaseVehicleInitState_Prefix));

    // VehicleLandMovementController / VehicleDebugHelpers / VehicleShipEffects / RopeAnchorComponent seams
    TryPatchPrefix(AccessTools.Method(typeof(VehicleLandMovementController), "Awake"), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleLandMovementController), "OnEnable"), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleLandMovementController), "OnDisable"), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleDebugHelpers), "Awake"), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleDebugHelpers), "OnEnable"), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleDebugHelpers), "OnDisable"), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleDebugHelpers), nameof(VehicleDebugHelpers.AddColliderToRerender)), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.enabled)), nameof(Collider_get_enabled_Prefix));
    TryPatchPrefix(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.enabled)), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleShipEffects), "Awake"), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleShipEffects), "OnEnable"), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleShipEffects), "OnDisable"), nameof(SkipPrefix));
    TryPatchPrefix(AccessTools.Method(typeof(RopeAnchorComponent), "Awake"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(RopeAnchorComponent), nameof(RopeAnchorComponent.AddDockPoint)), nameof(Dock_AddDockPoint_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RopeAnchorComponent), nameof(RopeAnchorComponent.RemoveAllRopes)), nameof(Dock_RemoveAllRopes_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleSharedPropertiesUtils), nameof(VehicleSharedPropertiesUtils.BindAllControllers)), nameof(BindAllControllers_Prefix));
    PatchPrefix(AccessTools.Method(typeof(PhysicUtils), nameof(PhysicUtils.IgnoreAllCollisionsBetweenChildren)), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(PowerConduitData), nameof(PowerConduitData.SimulateConduit)), nameof(PowerConduit_SimulateConduit_Prefix));
  }

  private static bool SkipPrefix() => false;
  private static bool Collider_get_enabled_Prefix(ref bool __result) { __result = true; return false; }

  private static GameObject CloneGameObject(GameObject source, Vector3 pos, Quaternion rot, Transform? parent)
  {
    var clone = new GameObject(source.name + "(Clone)");
    clone.SetActive(false);
    if (parent != null) clone.transform.SetParent(parent, false);
    clone.transform.position = pos;
    clone.transform.rotation = rot;
    if (source.GetComponent<VehicleManager>() != null) clone.AddComponent<VehicleManager>();
    if (source.GetComponent<ZNetView>() != null) clone.AddComponent<ZNetView>();
    return clone;
  }

  private static bool Object_InternalInstantiateSingle(UnityEngine.Object data, Vector3 pos, Quaternion rot, ref UnityEngine.Object __result)
  {
    if (data is GameObject go)
    {
      __result = CloneGameObject(go, pos, rot, null);
      return false;
    }
    return true;
  }

  private static bool Object_InternalInstantiateSingleWithParent(UnityEngine.Object data, Transform parent, Vector3 pos, Quaternion rot, ref UnityEngine.Object __result)
  {
    if (data is GameObject go)
    {
      __result = CloneGameObject(go, pos, rot, parent);
      return false;
    }
    return true;
  }

  private static bool Rb_get_position(Rigidbody __instance, ref Vector3 __result)
  {
    __result = GetRb(__instance).Position;
    return false;
  }

  private static bool Rb_set_position(Rigidbody __instance, Vector3 value)
  {
    GetRb(__instance).Position = value;
    return false;
  }

  private static bool Rb_get_worldCenterOfMass(Rigidbody __instance, ref Vector3 __result)
  {
    var s = GetRb(__instance);
    __result = s.Position + s.CenterOfMass;
    return false;
  }

  private static bool ZDOMan_GetZDO_Prefix(ZDOID id, ref ZDO? __result)
  {
    HookZdosById.TryGetValue(id, out __result);
    return false;
  }

  private static bool ZDOMan_GetSessionID_Prefix(ref long __result)
  {
    __result = _hookSessionId;
    return false;
  }

  private static bool ZNetScene_FindInstance_Prefix(ZDO zdo, ref ZNetView? __result)
  {
    if (zdo != null && HookSceneInstances.TryGetValue(zdo, out var nv))
      __result = nv;
    else
      __result = null;
    return false;
  }

  private static bool ZNetView_IsValid_Prefix(ZNetView __instance, ref bool __result)
  {
    var zdo = GetNvZdo(__instance);
    __result = __instance != null && zdo != null && zdo.m_uid != ZDOID.None;
    return false;
  }

  private static bool ZNetView_IsOwner_Prefix(ZNetView __instance, ref bool __result)
  {
    __result = _hookForceIsOwner && __instance != null && GetNvZdo(__instance) != null;
    return false;
  }

  private static bool ZNetView_GetZDO_Prefix(ZNetView __instance, ref ZDO? __result)
  {
    __result = GetNvZdo(__instance);
    return false;
  }

  private static bool ZDO_IsValid_Prefix(ZDO __instance, ref bool __result)
  {
    __result = __instance != null && __instance.m_uid != ZDOID.None;
    return false;
  }

  private static bool ZDO_IsOwner_Prefix(ZDO __instance, ref bool __result)
  {
    __result = _hookForceIsOwner;
    return false;
  }

  private static bool ZDO_SetPosition_Prefix(ZDO __instance, Vector3 __0)
  {
    SetZdoPos(__instance, __0);
    return false;
  }

  private static bool ZDO_SetFloat_Prefix(ZDO __instance, int __0, float __1)
  {
    ZDOExtraData.Set(__instance.m_uid, __0, __1);
    return false;
  }

  private static bool ZDO_SetBool_Prefix(ZDO __instance, int __0, bool __1)
  {
    ZDOExtraData.Set(__instance.m_uid, __0, __1 ? 1 : 0);
    return false;
  }

  private static bool PrefabManager_Instance_Prefix(ref PrefabManager __result)
  {
    if (!_hookUsePrefabStub) return true;
    __result = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    return false;
  }

  private static bool PrefabManager_GetPrefab_Prefix(string name, ref GameObject? __result)
  {
    if (!_hookUsePrefabStub) return true;
    if (_hookThrowOnGetPrefab) throw new InvalidOperationException("Simulated prefab lookup failure");
    HookPrefabsByName.TryGetValue(name, out __result);
    return false;
  }

  private static bool PersistentIdHelper_GetPersistentIdFrom_Prefix(ZNetView? netView, ref int cache, ref int __result)
  {
    if (cache != 0)
    {
      __result = cache;
      return false;
    }

    var zdo = GetNvZdo(netView);
    if (zdo != null && HookPersistentIds.TryGetValue(zdo, out var id))
    {
      cache = id;
      __result = id;
      return false;
    }

    __result = 0;
    return false;
  }

  private static bool ConfigSync_CommitConfigChange_Prefix(VehicleCustomConfig __0)
  {
    _hookCommitConfigChangeCalls++;
    _hookLastCommittedConfig = __0;
    return false;
  }

  private static bool ConfigSync_Save_Prefix()
  {
    _hookSaveConfigCalls++;
    return false;
  }

  private static bool ConfigSync_Load_Prefix()
  {
    _hookLoadConfigCalls++;
    return false;
  }

  private static bool ConfigSync_RequestSyncBuildMode_Prefix(VehicleBuildMode __0)
  {
    _hookRequestSyncBuildModeCalls++;
    _hookLastRequestedBuildMode = __0;
    return false;
  }

  private static bool Movement_UpdateCreativeRotation_Prefix()
  {
    _hookUpdateCreativeRotationCalls++;
    return false;
  }

  private static bool Movement_OnFlightChangePolling_Prefix()
  {
    _hookOnFlightChangePollingCalls++;
    return false;
  }

  private static bool Movement_TryAddOrRemoveFrozenSync_Prefix()
  {
    _hookTryAddOrRemoveFrozenSyncCalls++;
    return false;
  }

  private static bool Movement_UpdateAnchorCapabilities_Prefix()
  {
    _hookUpdateAnchorCapabilitiesCalls++;
    return false;
  }

  private static bool Pieces_ForceRebuildBounds_Prefix()
  {
    _hookForceRebuildBoundsCalls++;
    return false;
  }

  private static bool Pieces_CleanUp_Prefix()
  {
    _hookCleanUpCalls++;
    return false;
  }

  private static bool Pieces_InitFromShip_Prefix()
  {
    _hookInitFromShipCalls++;
    if (_hookThrowOnInitFromShip) throw new InvalidOperationException("Simulated InitFromShip error");
    return false;
  }

  private static bool Pieces_SetInitComplete_Prefix()
  {
    _hookSetInitCompleteCalls++;
    return false;
  }

  private static bool Pieces_AddNewPiece_Prefix(ZNetView __0)
  {
    _hookAddNewPieceCalls++;
    var zdo = GetNvZdo(__0);
    if (_hookAddNewPieceAssignParentId != 0 && zdo != null)
    {
      ZDOExtraData.Set(zdo.m_uid, VehicleZdoVars.MBParentId, _hookAddNewPieceAssignParentId);
    }
    return false;
  }

  private static bool Pieces_RemoveVehicleDataFromZdo_Prefix()
  {
    _hookRemoveVehicleDataCalls++;
    return false;
  }

  private static bool Pieces_GetPieceCount_Prefix(ref int __result)
  {
    __result = _hookPieceCount;
    return false;
  }

  private static bool Pieces_BaseVehicleInitState_Prefix(ref InitializationState __result)
  {
    __result = _hookBaseVehicleInitState;
    return false;
  }

  private static bool Dock_AddDockPoint_Prefix()
  {
    _hookDockAddPointCalls++;
    return false;
  }

  private static bool Dock_RemoveAllRopes_Prefix()
  {
    _hookDockRemoveAllRopesCalls++;
    return false;
  }

  private static bool BindAllControllers_Prefix(ref bool __result)
  {
    if (!_hookBindAllControllersOverride) return true;
    __result = _hookBindAllControllersResult;
    return false;
  }

  private static bool PowerConduit_SimulateConduit_Prefix(float __0, ref float __result)
  {
    __result = Mathf.Min(__0, 5f);
    return false;
  }

  // --- Helpers ---

  private static ZDO CreateTestZdo(uint id, int persistentId = 0, Vector3? pos = null)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(_hookSessionId, id);
    if (pos.HasValue)
    {
      SetZdoPos(zdo, pos.Value);
    }
    if (persistentId != 0)
    {
      HookPersistentIds[zdo] = persistentId;
    }
    HookZdosById[zdo.m_uid] = zdo;
    return zdo;
  }

  private VehicleManager CreateBareVehicleManager(
    string name = "ValheimVehicles_TestShip",
    int persistentId = 1001,
    uint zdoUid = 100u,
    bool withValidZdo = true,
    bool activate = false)
  {
    var go = new GameObject(name);
    go.SetActive(false);

    var nview = go.AddComponent<ZNetView>();
    if (withValidZdo)
    {
      var zdo = CreateTestZdo(zdoUid, persistentId);
      SetNvZdo(nview, zdo);
    }

    var configSync = go.AddComponent<VehicleConfigSyncComponent>();
    var configField = typeof(PrefabConfigSync<VehicleCustomConfig, IVehicleConfig>)
      .GetField("_config", AnyInstance)
      ?? typeof(PrefabConfigSync<VehicleCustomConfig, IVehicleConfig>)
        .GetField("<Config>k__BackingField", AnyInstance);
    configField?.SetValue(configSync, new VehicleCustomConfig());

    var vm = go.AddComponent<VehicleManager>();
    vm.m_nview = nview;
    vm.m_zdo = GetNvZdo(nview);
    vm.VehicleConfigSync = configSync;

    if (activate)
    {
      go.SetActive(true);
    }
    return vm;
  }

  private VehiclePiecesController CreatePiecesControllerWithColliders(string name = "PiecesContainer")
  {
    var go = new GameObject(name);
    go.SetActive(false);
    var pieces = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(go, pieces);
    var floatGo = new GameObject("FloatCollider");
    floatGo.transform.SetParent(go.transform, false);
    pieces.FloatCollider = floatGo.AddComponent<BoxCollider>();
    var onboardGo = new GameObject("OnboardCollider");
    onboardGo.transform.SetParent(go.transform, false);
    pieces.OnboardCollider = onboardGo.AddComponent<BoxCollider>();
    pieces.m_localRigidbody = go.AddComponent<Rigidbody>();
    return pieces;
  }

  private VehicleMovementController CreateMovementController(GameObject go)
  {
    var moveGo = new GameObject("vehicle_movement");
    moveGo.transform.SetParent(go.transform, false);
    var movement = moveGo.AddComponent<VehicleMovementController>();
    movement.m_body = moveGo.AddComponent<Rigidbody>();
    return movement;
  }

  private static void EnableZdoManAndScene()
  {
    SetStaticField(typeof(ZDOMan), "s_instance", RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan)));
    SetStaticField(typeof(ZNetScene), "s_instance", RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene)));
  }

  private static void SetField(object target, string fieldName, object? value)
  {
    var t = target.GetType();
    FieldInfo? field = null;
    while (t != null && field == null)
    {
      field = t.GetField(fieldName, AnyInstance);
      t = t.BaseType;
    }
    Assert.That(field, Is.Not.Null, $"Field {fieldName} not found on {target.GetType().Name}");
    field!.SetValue(target, value);
  }

  private static void SetProperty(object target, string propName, object? value)
  {
    var prop = target.GetType().GetProperty(propName, AnyInstance);
    Assert.That(prop, Is.Not.Null, $"Property {propName} not found on {target.GetType().Name}");
    prop!.SetValue(target, value);
  }

  private static object? InvokePrivate(object target, string methodName, params object?[] args)
  {
    var method = target.GetType().GetMethod(methodName, AnyInstance);
    Assert.That(method, Is.Not.Null, $"Method {methodName} not found on {target.GetType().Name}");
    return method!.Invoke(target, args);
  }

  // ==================== TESTS ====================

  [Test]
  public void StaticHierarchyFinders_ReturnExpectedChildren()
  {
    var root = new GameObject("PrefabRoot");
    var movingPieces = new GameObject("vehicle_moving_pieces");
    movingPieces.transform.SetParent(root.transform, false);
    var shipPieces = new GameObject("vehicle_ship_pieces");
    shipPieces.transform.SetParent(root.transform, false);
    var movement = new GameObject("vehicle_movement");
    movement.transform.SetParent(root.transform, false);
    var colliders = new GameObject("colliders");
    colliders.transform.SetParent(movement.transform, false);
    var damageColliders = new GameObject("damage_colliders");
    damageColliders.transform.SetParent(movement.transform, false);

    Assert.That(VehicleManager.GetVehicleMovingPiecesObj(root.transform), Is.SameAs(movingPieces));
    Assert.That(VehicleManager.GetVehiclePiecesObj(root.transform), Is.SameAs(shipPieces));
    Assert.That(VehicleManager.GetVehicleMovementTransform(root.transform), Is.SameAs(movement.transform));
    Assert.That(VehicleManager.GetVehicleMovementCollidersTransform(root.transform), Is.SameAs(colliders.transform));
    Assert.That(VehicleManager.GetVehicleMovementDamageColliders(root.transform), Is.SameAs(damageColliders.transform));
  }

  [Test]
  public void Containers_AndProperties_WorkAsExpected()
  {
    var parent = new GameObject("VehicleRootParent");
    var piecesContainer = new GameObject(PrefabNames.VehiclePiecesContainer);
    piecesContainer.transform.SetParent(parent.transform, false);

    var vm = CreateBareVehicleManager();
    vm.transform.SetParent(parent.transform, false);
    var ghost = new GameObject(PrefabNames.GhostContainer);
    ghost.transform.SetParent(vm.transform, false);

    Assert.That(vm.GhostContainer(), Is.SameAs(ghost));
    Assert.That(vm.PiecesContainer(), Is.SameAs(piecesContainer));

    vm.HideGhostContainer();
    Assert.That(ghost.activeSelf, Is.False);

    var rudder = new GameObject("Rudder");
    vm.RudderObject = rudder;
    Assert.That(vm.RudderObject, Is.SameAs(rudder));
    Assert.That(vm.Instance, Is.SameAs(vm));
    Assert.That(vm.Manager, Is.SameAs(vm));
    vm.Manager = null!;
    Assert.That(vm.Manager, Is.SameAs(vm));

    var guiPos = new GameObject("GuiPos").transform;
    vm.ControlGuiPosition = guiPos;
    Assert.That(vm.ControlGuiPosition, Is.SameAs(guiPos));
    Assert.That(vm.m_controlGuiPos, Is.SameAs(guiPos));

    Assert.That(vm.IsConvexHullInitialized(), Is.False);
    vm.vehicleConvexHullDataVersionHash = 12345;
    Assert.That(vm.IsConvexHullInitialized(), Is.True);

    Assert.That(vm.TargetHeight, Is.EqualTo(0f));
    Assert.That(vm.MovementControllerRigidbody, Is.Null);

    var movement = CreateMovementController(vm.gameObject);
    SetProperty(movement, nameof(VehicleMovementController.TargetHeight), 12.5f);
    vm.MovementController = movement;
    Assert.That(vm.TargetHeight, Is.EqualTo(12.5f));
    Assert.That(vm.MovementControllerRigidbody, Is.SameAs(movement.m_body));

    var floatCol = vm.gameObject.AddComponent<BoxCollider>();
    var onboardCol = vm.gameObject.AddComponent<BoxCollider>();
    vm.FloatCollider = floatCol;
    vm.OnboardCollider = onboardCol;
    Assert.That(vm.FloatCollider, Is.SameAs(floatCol));
    Assert.That(vm.OnboardCollider, Is.SameAs(onboardCol));

    // HideGhostContainer when ghost container is missing is a safe no-op
    var vmNoGhost = CreateBareVehicleManager("NoGhost", 1002, 101u);
    Assert.DoesNotThrow(() => vmNoGhost.HideGhostContainer());
  }

  [Test]
  public void IVehicleConfig_Properties_MirrorConfigAndAcceptNoOpSetters()
  {
    var vm = CreateBareVehicleManager();
    var cfg = vm.Config;
    cfg.Version = "2.5.0";
    cfg.TreadDistance = 3.5f;
    cfg.TreadLength = 8.2f;
    cfg.TreadHeight = 1.4f;
    cfg.TreadScaleX = 1.25f;
    cfg.HasCustomFloatationHeight = true;
    cfg.CustomFloatationHeight = 2.75f;
    cfg.CenterOfMassOffset = -0.5f;
    cfg.ForceDocked = true;
    cfg.DockZdoId = new ZDOID(7, 9);
    cfg.VehicleName = "SS Coverage";
    cfg.BuildMode = VehicleBuildMode.Fixed;

    Assert.That(vm.Version, Is.EqualTo("2.5.0"));
    Assert.That(vm.TreadDistance, Is.EqualTo(3.5f));
    Assert.That(vm.TreadLength, Is.EqualTo(8.2f));
    Assert.That(vm.TreadHeight, Is.EqualTo(1.4f));
    Assert.That(vm.TreadScaleX, Is.EqualTo(1.25f));
    Assert.That(vm.HasCustomFloatationHeight, Is.True);
    Assert.That(vm.CustomFloatationHeight, Is.EqualTo(2.75f));
    Assert.That(vm.CenterOfMassOffset, Is.EqualTo(-0.5f));
    Assert.That(vm.ForceDocked, Is.True);
    Assert.That(vm.DockZdoId, Is.EqualTo(new ZDOID(7, 9)));
    Assert.That(vm.VehicleName, Is.EqualTo("SS Coverage"));
    Assert.That(vm.BuildMode, Is.EqualTo(VehicleBuildMode.Fixed));

    // Exercise explicit no-op setters
    vm.Version = "ignored";
    vm.TreadDistance = 99f;
    vm.TreadLength = 99f;
    vm.TreadHeight = 99f;
    vm.TreadScaleX = 99f;
    vm.HasCustomFloatationHeight = false;
    vm.CustomFloatationHeight = 99f;
    vm.CenterOfMassOffset = 99f;
    vm.ForceDocked = false;
    vm.DockZdoId = ZDOID.None;
    vm.VehicleName = "ignored";
    vm.BuildMode = VehicleBuildMode.Expandable;

    Assert.That(vm.VehicleName, Is.EqualTo("SS Coverage"));
  }

  [Test]
  public void GetVehicle_ReturnsRegisteredInstanceOrNull()
  {
    var vm = CreateBareVehicleManager(persistentId: 5001, zdoUid: 501u);
    VehicleManager.VehicleInstances[5001] = vm;

    Assert.That(VehicleManager.GetVehicle(0), Is.Null);
    Assert.That(VehicleManager.GetVehicle(9999), Is.Null);
    Assert.That(VehicleManager.GetVehicle(5001), Is.SameAs(vm));
  }

  [Test]
  public void IsBallastCapable_And_IsFlightCapable_ReflectConfigAndVariant()
  {
    Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Register(WaterZoneServiceImpl.Instance);
    try
    {
      WaterConfig.WaterBallastEnabled.Value = true;
      Assert.That(VehicleManager.IsBallastCapable(VehicleVariant.All), Is.True);
      Assert.That(VehicleManager.IsBallastCapable(VehicleVariant.Sub), Is.True);
      Assert.That(VehicleManager.IsBallastCapable(VehicleVariant.Water), Is.True);
      Assert.That(VehicleManager.IsBallastCapable(VehicleVariant.Land), Is.False);

      WaterConfig.WaterBallastEnabled.Value = false;
      Assert.That(VehicleManager.IsBallastCapable(VehicleVariant.All), Is.False);
    }
    finally
    {
      Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Reset();
    }

    PropulsionConfig.AllowFlight.Value = true;
    Assert.That(VehicleManager.IsFlightCapable(VehicleVariant.All), Is.True);
    Assert.That(VehicleManager.IsFlightCapable(VehicleVariant.Air), Is.True);
    Assert.That(VehicleManager.IsFlightCapable(VehicleVariant.Water), Is.True);
    Assert.That(VehicleManager.IsFlightCapable(VehicleVariant.Land), Is.False);

    PropulsionConfig.AllowFlight.Value = false;
    Assert.That(VehicleManager.IsFlightCapable(VehicleVariant.All), Is.False);
  }

  [Test]
  public void SetCreativeMode_SetDockedMode_IsDocked_AndSetVehicleMode_WorkProperly()
  {
    EnableZdoManAndScene();
    var vm = CreateBareVehicleManager();
    var movement = CreateMovementController(vm.gameObject);
    vm.MovementController = movement;

    var effectsObj = new GameObject("ShipEffects");
    vm.ShipEffectsObj = effectsObj;

    vm.SetCreativeMode(true);
    Assert.That(vm.isCreative, Is.True);
    Assert.That(_hookUpdateCreativeRotationCalls, Is.EqualTo(1));
    Assert.That(effectsObj.activeSelf, Is.False);

    vm.SetCreativeMode(false);
    Assert.That(vm.isCreative, Is.False);
    Assert.That(effectsObj.activeSelf, Is.True);

    // TargetHeight > 0 hides effects even when not creative
    SetProperty(movement, nameof(VehicleMovementController.TargetHeight), 5f);
    vm.UpdateShipEffects();
    Assert.That(effectsObj.activeSelf, Is.False);

    // SetVehicleMode delegates to VehicleConfigSync.Request_SyncBuildMode
    vm.SetVehicleMode(VehicleBuildMode.Fixed);
    Assert.That(_hookRequestSyncBuildModeCalls, Is.EqualTo(1));
    Assert.That(_hookLastRequestedBuildMode, Is.EqualTo(VehicleBuildMode.Fixed));

    // SetDockedMode commits config with DockZdoId
    var dockId = new ZDOID(42, 777);
    vm.SetDockedMode(dockId);
    Assert.That(_hookCommitConfigChangeCalls, Is.EqualTo(1));
    Assert.That(_hookLastCommittedConfig!.DockZdoId, Is.EqualTo(dockId));

    // IsDocked: None -> false
    vm.Config.DockZdoId = ZDOID.None;
    Assert.That(vm.IsDocked(), Is.False);

    // IsDocked: missing ZDO -> false
    vm.Config.DockZdoId = dockId;
    Assert.That(vm.IsDocked(), Is.False);

    // IsDocked: valid ZDO but no active scene instance -> false
    var dockZdo = CreateTestZdo(777u);
    Assert.That(vm.IsDocked(), Is.False);

    // IsDocked: valid ZDO + active scene instance -> true
    var dockGo = new GameObject("DockInstance");
    var dockNv = dockGo.AddComponent<ZNetView>();
    SetNvZdo(dockNv, dockZdo);
    HookSceneInstances[dockZdo] = dockNv;
    Assert.That(vm.IsDocked(), Is.True);
  }

  [Test]
  public void ChildParentMap_And_AddRemoveVehicleParent_ManageRelationships()
  {
    // Guard cases on static map helpers
    VehicleManager.AddVehicleChildToParentMap(0, 10);
    VehicleManager.AddVehicleChildToParentMap(10, 0);
    VehicleManager.AddVehicleChildToParentMap(10, 10);
    Assert.That(VehicleManager.VehicleParentToChildrenMap, Is.Empty);
    Assert.That(VehicleManager.VehicleChildToParentMap, Is.Empty);

    VehicleManager.AddVehicleChildToParentMap(20, 10);
    VehicleManager.AddVehicleChildToParentMap(21, 10);
    Assert.That(VehicleManager.VehicleParentToChildrenMap[10], Is.EquivalentTo(new[] { 20, 21 }));
    Assert.That(VehicleManager.VehicleChildToParentMap[20], Is.EqualTo(10));

    VehicleManager.RemoveVehicleChildToParentMap(20, 10);
    Assert.That(VehicleManager.VehicleParentToChildrenMap.ContainsKey(10), Is.True);
    Assert.That(VehicleManager.VehicleChildToParentMap.ContainsKey(20), Is.False);

    VehicleManager.RemoveVehicleChildToParentMap(21, 10);
    Assert.That(VehicleManager.VehicleParentToChildrenMap.ContainsKey(10), Is.False);

    // AddVehicleParent guard: null PiecesController
    var parent = CreateBareVehicleManager("ParentShip", 2001, 201u);
    var child = CreateBareVehicleManager("ChildShip", 2002, 202u);
    VehicleManager.AddVehicleParent(parent, child);
    Assert.That(_hookAddNewPieceCalls, Is.EqualTo(0));

    parent.PiecesController = CreatePiecesControllerWithColliders("ParentPieces");
    child.PiecesController = CreatePiecesControllerWithColliders("ChildPieces");
    child.MovementController = CreateMovementController(child.gameObject);
    parent.PiecesController.m_dockAnchor = parent.gameObject.AddComponent<RopeAnchorComponent>();
    child.PiecesController.m_dockAnchor = child.gameObject.AddComponent<RopeAnchorComponent>();

    Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Register(VehicleTools.Services.ToolsService.Instance);
    try
    {
      // When AddNewPiece does NOT assign MBParentId (stays 0), AddVehicleParent bails cleanly
      _hookAddNewPieceAssignParentId = 0;
      VehicleManager.AddVehicleParent(parent, child, isForceDocked: true);
      Assert.That(_hookAddNewPieceCalls, Is.EqualTo(1));
      Assert.That(child.ParentManagerId, Is.EqualTo(0));

      // When AddNewPiece assigns MBParentId = 2001, full parenting succeeds
      _hookAddNewPieceAssignParentId = 2001;
      VehicleManager.AddVehicleParent(parent, child, isForceDocked: true);
      Assert.That(child.ParentManagerId, Is.EqualTo(2001));
      Assert.That(child.Config.ForceDocked, Is.True);
      Assert.That(_hookSaveConfigCalls, Is.EqualTo(1));
      Assert.That(_hookTryAddOrRemoveFrozenSyncCalls, Is.EqualTo(1));
      Assert.That(_hookDockAddPointCalls, Is.EqualTo(1));
      Assert.That(VehicleManager.VehicleChildToParentMap[2002], Is.EqualTo(2001));

      // RemoveVehicleParent guards
      VehicleManager.RemoveVehicleParent(null!);
      var childNoZdo = CreateBareVehicleManager("NoZdoChild", 0, 0u, withValidZdo: false);
      childNoZdo.PiecesController = CreatePiecesControllerWithColliders();
      childNoZdo.MovementController = CreateMovementController(childNoZdo.gameObject);
      VehicleManager.RemoveVehicleParent(childNoZdo);
      Assert.That(_hookRemoveVehicleDataCalls, Is.EqualTo(0));

      // RemoveVehicleParent valid path
      VehicleManager.RemoveVehicleParent(child);
      Assert.That(_hookRemoveVehicleDataCalls, Is.EqualTo(1));
      Assert.That(child.Config.ForceDocked, Is.False);
      Assert.That(child.VehicleParent, Is.Null);
      Assert.That(_hookTryAddOrRemoveFrozenSyncCalls, Is.EqualTo(2));
      Assert.That(_hookDockRemoveAllRopesCalls, Is.EqualTo(1));
      Assert.That(_hookSaveConfigCalls, Is.EqualTo(2));
      Assert.That(VehicleManager.VehicleChildToParentMap.ContainsKey(2002), Is.False);
    }
    finally
    {
      Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Reset();
    }
  }

  [Test]
  public void StaticBroadcastHelpers_OnAllowFlight_UpdateAllShipSounds_AndLandControllers()
  {
    var vm = CreateBareVehicleManager("Ship1", 3001, 301u);
    vm.SetVehicleVariant(VehicleVariant.Land);
    vm.MovementController = CreateMovementController(vm.gameObject);
    vm.LandMovementController = vm.gameObject.AddComponent<VehicleLandMovementController>();

    var effects = vm.gameObject.AddComponent<VehicleShipEffects>();
    effects.m_inWaterSoundRoot = new GameObject("InWater");
    effects.m_wakeSoundRoot = new GameObject("Wake");
    var sailGo = new GameObject("SailSound");
    var sailAudio = sailGo.AddComponent(AudioSourceType);
    SetField(effects, "m_sailSound", sailAudio);
    vm.ShipEffects = effects;

    VehicleManager.VehicleInstances[3001] = vm;
    VehicleManager.VehicleInstances[3002] = null!;

    VehicleManager.OnAllowFlight(this, EventArgs.Empty);
    Assert.That(_hookOnFlightChangePollingCalls, Is.EqualTo(1));

    VehicleGlobalConfig.EnableShipInWaterSounds.Value = false;
    VehicleGlobalConfig.EnableShipWakeSounds.Value = true;
    VehicleGlobalConfig.EnableShipSailSounds.Value = false;
    VehicleManager.UpdateAllShipSounds(this, EventArgs.Empty);
    Assert.That(effects.m_inWaterSoundRoot.activeSelf, Is.False);
    Assert.That(effects.m_wakeSoundRoot.activeSelf, Is.True);
    Assert.That(sailGo.activeSelf, Is.False);

    VehicleManager.VehicleInstances.Remove(3002);
    VehicleManager.UpdateAllLandMovementControllers();
  }

  [Test]
  public void OnVehicleConfigChange_UpdatesTreadsFloatColliderAndRebuildsBounds()
  {
    var vm = CreateBareVehicleManager("LandShip", 3101, 311u);
    vm.SetVehicleVariant(VehicleVariant.Land);
    vm.MovementController = CreateMovementController(vm.gameObject);
    vm.PiecesController = CreatePiecesControllerWithColliders();
    vm.FloatCollider = vm.PiecesController.FloatCollider;
    vm.LandMovementController = vm.gameObject.AddComponent<VehicleLandMovementController>();

    vm.Config.TreadScaleX = 2.0f;
    vm.Config.TreadLength = 10.0f;
    vm.Config.TreadDistance = 4.0f;
    vm.Config.HasCustomFloatationHeight = true;
    vm.Config.CustomFloatationHeight = 3.5f;

    vm.OnVehicleConfigChange();
    Assert.That(vm.LandMovementController.TreadWidthXScale, Is.EqualTo(2.0f));
    Assert.That(vm.LandMovementController.MaxTreadLength, Is.EqualTo(10.0f));
    Assert.That(vm.LandMovementController.MaxTreadWidth, Is.EqualTo(4.0f));
    Assert.That(vm.FloatCollider!.transform.localPosition.y, Is.EqualTo(3.5f));
    Assert.That(_hookForceRebuildBoundsCalls, Is.EqualTo(1));

    // Calling again with identical values does NOT trigger another rebuild
    vm.OnVehicleConfigChange();
    Assert.That(_hookForceRebuildBoundsCalls, Is.EqualTo(1));
  }

  [Test]
  public void UpdateIsControllerValid_ChecksAllConditionsIncludingLandController()
  {
    var vm = CreateBareVehicleManager("ValidShip", 3201, 321u, activate: false);
    vm.PiecesController = CreatePiecesControllerWithColliders();
    vm.MovementController = CreateMovementController(vm.gameObject);
    vm.OnboardController = vm.gameObject.AddComponent<VehicleOnboardController>();
    vm.BindAllControllersAndData(new List<IVehicleSharedProperties>
    {
      vm.PiecesController,
      vm.MovementController,
      vm.OnboardController,
      vm.VehicleConfigSync
    });
    Assert.That(vm.IsInitialized, Is.True);

    // Inactive gameObject -> false
    vm.UpdateIsControllerValid();
    Assert.That(vm.IsControllerValid, Is.False);

    // Active gameObject + all controllers -> true
    vm.gameObject.SetActive(true);
    vm.UpdateIsControllerValid();
    Assert.That(vm.IsControllerValid, Is.True);

    // Land vehicle without LandMovementController -> false
    vm.SetVehicleVariant(VehicleVariant.Land);
    vm.UpdateIsControllerValid();
    Assert.That(vm.IsControllerValid, Is.False);

    // Adding LandMovementController restores validity
    vm.LandMovementController = vm.gameObject.AddComponent<VehicleLandMovementController>();
    vm.UpdateIsControllerValid();
    Assert.That(vm.IsControllerValid, Is.True);
  }

  [Test]
  public void Awake_RegistersVehicle_AndRespectsForceDisableInit()
  {
    ZNetView.m_forceDisableInit = true;
    var skippedGo = new GameObject("SkippedAwake");
    var skippedVm = skippedGo.AddComponent<VehicleManager>();
    Assert.That(skippedVm.m_nview, Is.Null);
    ZNetView.m_forceDisableInit = false;

    // Duplicate registration & zero persistent id branches
    var goZero = new GameObject("ZeroIdShip");
    var vmZero = goZero.AddComponent<VehicleManager>();
    Assert.That(vmZero.PersistentZdoId, Is.EqualTo(0));
    Assert.That(VehicleManager.VehicleInstances.ContainsKey(0), Is.True);

    // Second zero-id hits the "already registered" branch
    var goZero2 = new GameObject("ZeroIdShip2");
    goZero2.AddComponent<VehicleManager>();

    // Valid ZNetView attached before Awake
    var goValid = new GameObject("ValidAwakeShip");
    goValid.SetActive(false);
    var nv = goValid.AddComponent<ZNetView>();
    var zdo = CreateTestZdo(401u, persistentId: 4001);
    SetNvZdo(nv, zdo);
    var vmValid = goValid.AddComponent<VehicleManager>();
    goValid.SetActive(true);
    Assert.That(vmValid.PersistentZdoId, Is.EqualTo(4001));
    Assert.That(vmValid.m_zdo, Is.SameAs(zdo));
    Assert.That(VehicleManager.VehicleInstances[4001], Is.SameAs(vmValid));
  }

  [Test]
  public void InitializeAllComponents_CoversSuccessFailureAndExceptionPaths()
  {
    // 1. Invalid netview -> returns early
    var vmInvalid = CreateBareVehicleManager("InvalidNv", 0, 0u, withValidZdo: false);
    vmInvalid.InitializeAllComponents();
    Assert.That(vmInvalid.IsInitialized, Is.False);
    Assert.That(vmInvalid.InitializeData(), Is.False);

    // 2. TryGetControllersToBind fails (PiecesController null because container prefab is null)
    VehiclePiecesPrefab.VehiclePiecesContainer = null;
    var vmMissingPieces = CreateBareVehicleManager("MissingPieces", 4101, 411u);
    vmMissingPieces.InitializeAllComponents();
    Assert.That(vmMissingPieces.IsInitialized, Is.False);

    // 3. Full success path with prefab container, Ladder child, ShipEffects, Land variant
    var containerPrefab = new GameObject("PiecesContainerPrefab");
    var floatColObj = new GameObject("FloatCollider");
    floatColObj.transform.SetParent(containerPrefab.transform, false);
    floatColObj.AddComponent<BoxCollider>();
    VehiclePiecesPrefab.VehiclePiecesContainer = containerPrefab;

    var vm = CreateBareVehicleManager("FullInitShip", 4102, 412u);
    vm.SetVehicleVariant(VehicleVariant.Land);
    var ladderGo = new GameObject("LadderChild");
    ladderGo.transform.SetParent(vm.transform, false);
    ladderGo.AddComponent<Ladder>();
    vm.gameObject.AddComponent<VehicleShipEffects>();

    // Pre-create PiecesController with colliders so OnboardController can attach to OnboardCollider
    vm.PiecesController = CreatePiecesControllerWithColliders("PrePieces");
    vm.MovementController = CreateMovementController(vm.gameObject);
    vm.LandMovementController = vm.gameObject.AddComponent<VehicleLandMovementController>();
    vm.InitializeAllComponents();

    Assert.That(vm.IsInitialized, Is.True);
    Assert.That(vm.MovementController, Is.Not.Null);
    Assert.That(vm.OnboardController, Is.Not.Null);
    Assert.That(vm.LandMovementController, Is.Not.Null);
    Assert.That(vm.ShipEffectsObj, Is.Not.Null);
    Assert.That(_hookInitFromShipCalls, Is.EqualTo(1));

    // 4. BindAllControllers fails -> IsInitialized = false
    _hookBindAllControllersOverride = true;
    _hookBindAllControllersResult = false;
    vm.InitializeAllComponents();
    Assert.That(vm.IsInitialized, Is.False);
    _hookBindAllControllersOverride = false;

    // 5. Exception during InitFromShip is caught and sets IsInitialized = false
    _hookThrowOnInitFromShip = true;
    vm.InitializeAllComponents();
    Assert.That(vm.IsInitialized, Is.False);
    _hookThrowOnInitFromShip = false;

    // 6. InitializeVehiclePiecesController direct test (with Ladder m_useDistance update)
    var vmPiecesInit = CreateBareVehicleManager("PiecesInitShip", 4103, 413u);
    var ladder2Go = new GameObject("LadderChild2");
    ladder2Go.transform.SetParent(vmPiecesInit.transform, false);
    var ladder2 = ladder2Go.AddComponent<Ladder>();
    vmPiecesInit.gameObject.SetActive(true);
    vmPiecesInit.InitializeVehiclePiecesController();
    Assert.That(ladder2.m_useDistance, Is.EqualTo(10f));
    Assert.That(vmPiecesInit.PiecesController, Is.Not.Null);

    // Calling UnloadAndDestroyPieceContainer cleans up and destroys container
    vmPiecesInit.UnloadAndDestroyPieceContainer();
    Assert.That(_hookCleanUpCalls, Is.EqualTo(1));
    Assert.That(vmPiecesInit.PiecesController, Is.Null);

    // Second call is a no-op
    vmPiecesInit.UnloadAndDestroyPieceContainer();
    Assert.That(_hookCleanUpCalls, Is.EqualTo(1));

    // InitializeOnboardController with null PiecesController logs error and leaves OnboardController null
    var vmNoPieces = CreateBareVehicleManager("NoPiecesOnboard", 4104, 414u);
    vmNoPieces.InitializeOnboardController();
    Assert.That(vmNoPieces.OnboardController, Is.Null);

    // InitializeLandMovementController adds component when LandMovementController is initially null
    var vmFreshLand = CreateBareVehicleManager("FreshLand", 4105, 415u);
    vmFreshLand.SetVehicleVariant(VehicleVariant.Land);
    vmFreshLand.MovementController = CreateMovementController(vmFreshLand.gameObject);
    vmFreshLand.PiecesController = CreatePiecesControllerWithColliders("FreshLandPieces");
    Assert.That(vmFreshLand.LandMovementController, Is.Null);
    var prevLandService = global::Zolantris.ModUtils.Interfaces.LandVehicleServiceRegistry.Current;
    global::Zolantris.ModUtils.Interfaces.LandVehicleServiceRegistry.Register(global::VehicleLand.Services.LandVehicleService.Instance);
    try
    {
      vmFreshLand.InitializeLandMovementController();
    }
    finally
    {
      global::Zolantris.ModUtils.Interfaces.LandVehicleServiceRegistry.Register(prevLandService);
    }
    Assert.That(vmFreshLand.LandMovementController, Is.Not.Null);
    Assert.That(((VehicleLandMovementController)vmFreshLand.LandMovementController!).pieceController, Is.SameAs(vmFreshLand.PiecesController));
  }

  [Test]
  public void OnEnable_Start_OnDisable_OnDestroy_AndCoroutines_WorkProperly()
  {
    var vm = CreateBareVehicleManager("LifecycleShip", 4201, 421u, activate: false);
    vm.HasVehicleDebugger = true;
    vm.PiecesController = CreatePiecesControllerWithColliders();
    vm.MovementController = CreateMovementController(vm.gameObject);
    vm.MovementController.Manager = vm;
    vm.MovementController.PiecesController = vm.PiecesController;
    vm.FloatCollider = vm.PiecesController.FloatCollider;
    vm.OnboardCollider = vm.PiecesController.OnboardCollider;

    VehicleGuiMenuConfig.VehicleDebugMenuEnabled.Value = true;
    vm.gameObject.SetActive(true);
    vm.Start();

    Assert.That(VehicleManager.VehicleInstances.ContainsKey(4201), Is.True);
    Assert.That(vm.VehicleDebugHelpersInstance, Is.Not.Null);

    // Step SyncVehiclePropertiesRoutine and ValidateVehicleCoroutineRoutine directly
    ZDOExtraData.Set(vm.m_zdo!.m_uid, VehicleZdoVars.VehicleConvexHullDataVersionHash, 98765);
    var syncRoutine = (IEnumerator)InvokePrivate(vm, "SyncVehiclePropertiesRoutine")!;
    Assert.That(syncRoutine.MoveNext(), Is.True); // yields WaitForFixedUpdate
    Assert.That(syncRoutine.MoveNext(), Is.True); // reads hash, yields WaitForSeconds
    Assert.That(vm.vehicleConvexHullDataVersionHash, Is.EqualTo(98765));

    // Invalid ZDO branch in SyncVehiclePropertiesRoutine
    var savedZdo = vm.m_zdo;
    vm.m_zdo = null;
    Assert.That(syncRoutine.MoveNext(), Is.True); // continues to next WaitForFixedUpdate
    vm.m_zdo = savedZdo;

    var validateRoutine = (IEnumerator)InvokePrivate(vm, "ValidateVehicleCoroutineRoutine")!;
    Assert.That(validateRoutine.MoveNext(), Is.True);
    Assert.That(validateRoutine.MoveNext(), Is.True);

    // Disable triggers OnDisable
    vm.gameObject.SetActive(false);
    Assert.That(VehicleManager.VehicleInstances.ContainsKey(4201), Is.False);
    Assert.That(vm.IsControllerValid, Is.False);

    // When disabled, ValidateVehicleCoroutineRoutine exits loop and sets IsControllerValid = false
    var validateDisabled = (IEnumerator)InvokePrivate(vm, "ValidateVehicleCoroutineRoutine")!;
    Assert.That(validateDisabled.MoveNext(), Is.False);
    Assert.That(vm.IsControllerValid, Is.False);

    // OnDestroy marks IsDestroying, removes from VehicleInstances, and destroys MovementController
    VehicleManager.VehicleInstances[4201] = vm;
    vm.OnDestroy();
    Assert.That(vm.IsDestroying, Is.True);
    Assert.That(VehicleManager.VehicleInstances.ContainsKey(4201), Is.False);
  }

  [Test]
  public void AddOrRemoveVehicleDebugger_HandlesInactiveRemoveRetryAndAdd()
  {
    var vm = CreateBareVehicleManager("DebugShip", 4301, 431u, activate: false);
    vm.HasVehicleDebugger = true;

    // Inactive -> early return
    vm.AddOrRemoveVehicleDebugger();
    Assert.That(vm.VehicleDebugHelpersInstance, Is.Null);

    VehicleGuiMenuConfig.VehicleDebugMenuEnabled.Value = true;
    vm.gameObject.SetActive(true);

    // Missing MovementController colliders -> schedules Invoke retry and returns
    vm.AddOrRemoveVehicleDebugger();
    Assert.That(vm.VehicleDebugHelpersInstance, Is.Null);

    // Provide colliders via Manager/PiecesController -> creates VehicleDebugHelpers
    var pieces = CreatePiecesControllerWithColliders();
    vm.PiecesController = pieces;
    vm.MovementController = CreateMovementController(vm.gameObject);
    vm.MovementController.Manager = vm;
    vm.MovementController.PiecesController = pieces;
    vm.FloatCollider = pieces.FloatCollider;
    vm.OnboardCollider = pieces.OnboardCollider;

    vm.AddOrRemoveVehicleDebugger();
    Assert.That(vm.VehicleDebugHelpersInstance, Is.Not.Null);
    var created = vm.VehicleDebugHelpersInstance;

    // Second call when already created is a no-op
    vm.AddOrRemoveVehicleDebugger();
    Assert.That(vm.VehicleDebugHelpersInstance, Is.SameAs(created));

    // Disabling debugger destroys it and clears reference
    vm.HasVehicleDebugger = false;
    vm.AddOrRemoveVehicleDebugger();
    Assert.That(vm.VehicleDebugHelpersInstance, Is.Null);
  }

  [Test]
  public void UpdateShipZdoPosition_UpdatesOnlyWhenValidAndActive()
  {
    var vm = CreateBareVehicleManager("PosShip", 4401, 441u, activate: false);
    vm.PiecesController = CreatePiecesControllerWithColliders();
    var targetPos = new Vector3(12f, 34f, 56f);
    vm.PiecesController.m_localRigidbody.position = targetPos;

    // Inactive -> does not update
    vm.UpdateShipZdoPosition();
    Assert.That(vm.m_zdo!.GetPosition(), Is.EqualTo(Vector3.zero));

    // Active -> updates ZDO position to worldCenterOfMass
    vm.gameObject.SetActive(true);
    vm.UpdateShipZdoPosition();
    Assert.That(vm.m_zdo!.GetPosition(), Is.EqualTo(vm.PiecesController.m_localRigidbody.worldCenterOfMass));
  }

  [Test]
  public void InitWithoutStarterPiece_AndInitStarterPiece_CoverAllBranches()
  {
    _hookUsePrefabStub = true;

    // 1. InitWithoutStarterPiece success
    var shipPrefab = new GameObject("WaterVehicleShipPrefab");
    shipPrefab.SetActive(false);
    shipPrefab.AddComponent<VehicleManager>();
    HookPrefabsByName[PrefabNames.WaterVehicleShip] = shipPrefab;

    var spawnTransform = new GameObject("SpawnTransform").transform;
    spawnTransform.position = new Vector3(1f, 2f, 3f);
    var spawnedVm = VehicleManager.InitWithoutStarterPiece(spawnTransform);
    Assert.That(spawnedVm, Is.Not.Null);
    Assert.That(VehicleManager.CanInitHullPiece, Is.True);

    // 2. InitWithoutStarterPiece exception path restores CanInitHullPiece = true
    _hookThrowOnGetPrefab = true;
    var failedVm = VehicleManager.InitWithoutStarterPiece(spawnTransform);
    Assert.That(failedVm, Is.Null);
    Assert.That(VehicleManager.CanInitHullPiece, Is.True);
    _hookThrowOnGetPrefab = false;

    // 3. InitStarterPiece: null PiecesController -> early return
    var vm = CreateBareVehicleManager("StarterShip", 4501, 451u);
    InvokePrivate(vm, "InitStarterPiece");
    Assert.That(_hookAddNewPieceCalls, Is.EqualTo(0));

    vm.PiecesController = CreatePiecesControllerWithColliders();

    // 4. CanInitHullPiece == false -> marks ZdoKeyBaseVehicleInitState true when owner
    VehicleManager.CanInitHullPiece = false;
    InvokePrivate(vm, "InitStarterPiece");
    Assert.That(vm.m_nview.GetZDO()!.GetBool(VehicleZdoVars.ZdoKeyBaseVehicleInitState), Is.True);
    VehicleManager.CanInitHullPiece = true;

    // 5. Already initialized (BaseVehicleInitState == Complete) -> skips spawning
    _hookBaseVehicleInitState = InitializationState.Complete;
    InvokePrivate(vm, "InitStarterPiece");
    Assert.That(_hookAddNewPieceCalls, Is.EqualTo(0));
    _hookBaseVehicleInitState = InitializationState.Created;

    // 6. Missing starter prefab and missing fallback -> logs error and returns
    HookPrefabsByName.Clear();
    InvokePrivate(vm, "InitStarterPiece");
    Assert.That(_hookAddNewPieceCalls, Is.EqualTo(0));

    // 7. Fallback prefab present with ZNetView -> spawns piece and marks init complete
    var fallbackPrefab = new GameObject("FallbackHullPrefab");
    fallbackPrefab.SetActive(false);
    fallbackPrefab.AddComponent<ZNetView>();
    HookPrefabsByName[VehicleStarterPieceCore.FallbackStarterPrefabName] = fallbackPrefab;

    InvokePrivate(vm, "InitStarterPiece");
    Assert.That(_hookAddNewPieceCalls, Is.GreaterThanOrEqualTo(1));
    Assert.That(_hookSetInitCompleteCalls, Is.EqualTo(1));
  }

  [Test]
  public void LandVehiclePower_GetSetInternalEitr_StorageTotals_Consume_Charge_AndHudText()
  {
    var savedProvider = global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.ConfigProvider;
    global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.ConfigProvider = PowerSystemConfig.GetLandVehiclePowerConfig;
    try
    {
    PowerSystemConfig.LandVehicle_InternalEitrCapacity.Value = 100f;
    var vm = CreateBareVehicleManager("PowerTank", 5001, 501u, activate: true);
    vm.SetVehicleVariant(VehicleVariant.Land);

    // InitializePowerConsumerData starts WaitForZNetView
    vm.InitializePowerConsumerData();
    // Non-land vehicle early return
    var waterVm = CreateBareVehicleManager("WaterShip", 5002, 502u, activate: true);
    waterVm.SetVehicleVariant(VehicleVariant.Water);
    waterVm.InitializePowerConsumerData();
    Assert.That(waterVm.PowerConsumerData, Is.Null);
    Assert.That(waterVm.ChargeLandVehicleInternalEitrFromOnboardGenerators(1f), Is.EqualTo(0f));

    // Get/Set internal Eitr
    Assert.That(vm.GetLandVehicleInternalEitrCapacity(), Is.EqualTo(100f));
    Assert.That(vm.GetLandVehicleInternalEitr(), Is.EqualTo(0f));

    vm.SetLandVehicleInternalEitr(40f);
    Assert.That(vm.GetLandVehicleInternalEitr(), Is.EqualTo(40f));

    // Clamping to [0, capacity]
    vm.SetLandVehicleInternalEitr(500f);
    Assert.That(vm.GetLandVehicleInternalEitr(), Is.EqualTo(100f));
    vm.SetLandVehicleInternalEitr(-20f);
    Assert.That(vm.GetLandVehicleInternalEitr(), Is.EqualTo(0f));

    // Invalid netview returns 0 and ignores Set
    var noZdoVm = CreateBareVehicleManager("NoZdoTank", 0, 0u, withValidZdo: false);
    Assert.That(noZdoVm.GetLandVehicleInternalEitr(), Is.EqualTo(0f));
    noZdoVm.SetLandVehicleInternalEitr(50f);

    // Zero deltaTime returns 0
    Assert.That(vm.ChargeLandVehicleInternalEitrFromOnboardGenerators(0f), Is.EqualTo(0f));

    // Onboard storages: register two matching storages and one belonging to another vehicle
    var energyHash = (int)AccessTools.Method("StringExtensionMethods:GetStableHashCode")!
      .Invoke(null, new object[] { VehicleZdoVars.PowerSystem_Energy })!;
    var storageZdo1 = CreateTestZdo(601u);
    ZDOExtraData.Set(storageZdo1.m_uid, VehicleZdoVars.MBParentId, 5001);
    ZDOExtraData.Set(storageZdo1.m_uid, energyHash, 30f);
    var storage1 = (PowerStorageData)RuntimeHelpers.GetUninitializedObject(typeof(PowerStorageData));
    storage1.zdo = storageZdo1;
    storage1.Energy = 30f;
    storage1.EnergyCapacity = 50f;

    var storageZdo2 = CreateTestZdo(602u);
    ZDOExtraData.Set(storageZdo2.m_uid, VehicleZdoVars.MBParentId, 5001);
    ZDOExtraData.Set(storageZdo2.m_uid, energyHash, 20f);
    var storage2 = (PowerStorageData)RuntimeHelpers.GetUninitializedObject(typeof(PowerStorageData));
    storage2.zdo = storageZdo2;
    storage2.Energy = 20f;
    storage2.EnergyCapacity = 50f;

    var otherStorageZdo = CreateTestZdo(603u);
    ZDOExtraData.Set(otherStorageZdo.m_uid, VehicleZdoVars.MBParentId, 9999);
    var otherStorage = (PowerStorageData)RuntimeHelpers.GetUninitializedObject(typeof(PowerStorageData));
    otherStorage.zdo = otherStorageZdo;
    otherStorage.Energy = 99f;
    otherStorage.EnergyCapacity = 100f;

    var storagesList = GetStaticField<List<PowerStorageData>>(typeof(PowerSystemRegistry), "_storages");
    storagesList.Add(storage1);
    storagesList.Add(storage2);
    storagesList.Add(otherStorage);

    vm.GetOnboardPowerStorageTotals(out var totalE, out var totalCap);
    Assert.That(totalE, Is.EqualTo(50f));
    Assert.That(totalCap, Is.EqualTo(100f));

    // Hover & HUD text formatting
    var hoverText = vm.GetLandVehiclePowerHoverStatus();
    var hudText = vm.GetLandVehicleDrivingHudText("Driving");
    Assert.That(hoverText, Is.Not.Empty);
    Assert.That(hudText, Is.Not.Empty);

    // ConsumeOnboardPowerStorageEnergy guards and drain across multiple storages
    vm.ConsumeOnboardPowerStorageEnergy(0f);
    vm.ConsumeOnboardPowerStorageEnergy(35f);
    Assert.That(storage1.Energy, Is.EqualTo(0f));
    Assert.That(storage2.Energy, Is.EqualTo(15f));

    // Charge from onboard PowerStorage + PowerSource + Drain PowerConduit
    var sourceZdo = CreateTestZdo(610u);
    ZDOExtraData.Set(sourceZdo.m_uid, VehicleZdoVars.MBParentId, 5001);
    var source = new PowerSourceData(sourceZdo);
    source.Fuel = 10f;
    source.FuelCapacity = 10f;
    source.OutputRate = 20f;
    source.SetRunning(true);
    var sourcesList = GetStaticField<List<PowerSourceData>>(typeof(PowerSystemRegistry), "_sources");
    sourcesList.Add(source);

    var drainConduitZdo = CreateTestZdo(620u);
    ZDOExtraData.Set(drainConduitZdo.m_uid, VehicleZdoVars.MBParentId, 5001);
    var drainConduit = new PowerConduitData(drainConduitZdo);
    drainConduit.Mode = PowerConduitMode.Drain;
    var chargeConduitZdo = CreateTestZdo(621u);
    ZDOExtraData.Set(chargeConduitZdo.m_uid, VehicleZdoVars.MBParentId, 5001);
    var chargeConduit = new PowerConduitData(chargeConduitZdo);
    chargeConduit.Mode = PowerConduitMode.Charge;
    var conduitsList = GetStaticField<List<PowerConduitData>>(typeof(PowerSystemRegistry), "_conduits");
    conduitsList.Add(chargeConduit);
    conduitsList.Add(drainConduit);

    var transferred = vm.ChargeLandVehicleInternalEitrFromOnboardGenerators(1f);
    Assert.That(transferred, Is.GreaterThan(0f));
    Assert.That(vm.GetLandVehicleInternalEitr(), Is.GreaterThan(0f));

    // Already full -> returns 0
    vm.SetLandVehicleInternalEitr(100f);
    Assert.That(vm.ChargeLandVehicleInternalEitrFromOnboardGenerators(1f), Is.EqualTo(0f));

    // Free-energy fallback when PowerSystem is inactive
    PowerServiceRegistry.Reset();
    vm.GetOnboardPowerStorageTotals(out var freeE, out var freeCap);
    Assert.That(freeE, Is.EqualTo(0f));
    Assert.That(freeCap, Is.EqualTo(0f));
    vm.ConsumeOnboardPowerStorageEnergy(10f);
    Assert.That(vm.ChargeLandVehicleInternalEitrFromOnboardGenerators(1f), Is.EqualTo(0f));
    }
    finally
    {
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.ConfigProvider = savedProvider;
    }
  }
}
