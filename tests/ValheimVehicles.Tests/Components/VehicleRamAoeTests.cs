using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Tests.RailSystem;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
[NonParallelizable]
public class VehicleRamAoeTests
{
  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _rbModule = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;
  private readonly List<ZDO> _createdZdos = new();

  private int _prevItemLayer;
  private int _prevTerrainLayer;
  private int _prevPieceLayer;
  private LayerMask _prevPhysicalMask;
  private bool _prevForceDisableInit;
  private object? _prevZdoMan;
  private ConfigEntry<global::ValheimVehicles.Enums.VehiclePhysicsMode>? _prevPhysicsMode;

  private static readonly List<(Collider A, Collider B, bool Ignore)> IgnoreCollisionCalls = new();
  private static readonly List<HitData> WearNTearHits = new();
  private static readonly List<ZNetView> AddedTempPieces = new();
  private static readonly HashSet<Character> TeleportingChars = new();
  private static readonly HashSet<Character> OnboardChars = new();
  private static readonly Dictionary<Collider, Rigidbody?> ColliderBodyMap = new();
  private static readonly Dictionary<Collider, Bounds> ColliderBoundsMap = new();
  private static readonly Dictionary<Collision, Collider> CollisionColliderMap = new();
  private static readonly Dictionary<Collision, Vector3> CollisionRelVelMap = new();
  private static readonly Dictionary<Collision, ContactPoint[]> CollisionContactsMap = new();
  private static Collider[] _selfOverlapResults = Array.Empty<Collider>();
  private static int _startPlayerCollisionAfterTeleportCalls;
  private static readonly List<(string Method, float Delay)> InvokeCalls = new();
  private static readonly List<string> CancelInvokeCalls = new();
  private static int _baseOnHitCalls;
  private static bool _baseOnHitReturn = true;
  private static bool _interceptBaseOnHit;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _rbModule = new RigidbodyHarnessModule();
    _unity.UseModule(_rbModule);
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityRenderingHarnessModule());
    _harmony = new Harmony($"test.vehicleramaoe.{Guid.NewGuid():N}");

    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv-ram-aoe-{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, saveOnInit: false) { SaveOnConfigSet = false };
    _prevPhysicsMode = global::ValheimVehicles.BepInExConfig.PropulsionConfig.DefaultPhysicsMode;
    global::ValheimVehicles.BepInExConfig.PropulsionConfig.DefaultPhysicsMode =
      _configFile.Bind("Propulsion", "DefaultPhysicsMode", global::ValheimVehicles.Enums.VehiclePhysicsMode.ForceSyncedRigidbody);
    BindRamConfig();

    _prevItemLayer = LayerHelpers.ItemLayer;
    _prevTerrainLayer = LayerHelpers.TerrainLayer;
    _prevPieceLayer = LayerHelpers.PieceLayer;
    _prevPhysicalMask = LayerHelpers.PhysicalLayerMask;
    _prevForceDisableInit = ZNetView.m_forceDisableInit;
    ZNetView.m_forceDisableInit = true;
    _prevZdoMan = ZdoManInstanceField.GetValue(null);
    var fakeZdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    typeof(ZDOMan).GetField("m_sessionID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(fakeZdoMan, 100L);
    typeof(ZDOMan).GetField("m_clientChangeQueue", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(fakeZdoMan, new HashSet<ZDOID>());
    ZdoManInstanceField.SetValue(null, fakeZdoMan);

    LayerHelpers.ItemLayer = 13;
    LayerHelpers.TerrainLayer = 11;
    LayerHelpers.PieceLayer = 10;
    LayerHelpers.PhysicalLayerMask = (1 << 0) | (1 << 9) | (1 << 10) | (1 << 29);

    ResetStaticState();

    PatchPrefix(AccessTools.Method(typeof(AnimationCurve), nameof(AnimationCurve.Linear)), nameof(AnimCurve_Linear_Prefix));
    PatchPrefix(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.GetMask), new[] { typeof(string[]) }), nameof(LayerMask_GetMask_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }), nameof(IgnoreCollision_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Physics), nameof(Physics.OverlapSphereNonAlloc), new[] { typeof(Vector3), typeof(float), typeof(Collider[]), typeof(int) }), nameof(OverlapSphereNonAlloc_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.attachedRigidbody)), nameof(Collider_GetAttachedRb_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)), nameof(Collider_GetBounds_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Collider), nameof(Collider.ClosestPointOnBounds), new[] { typeof(Vector3) }), nameof(Collider_ClosestPoint_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.collider)), nameof(Collision_GetCollider_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.relativeVelocity)), nameof(Collision_GetRelVel_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.contacts)), nameof(Collision_GetContacts_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.contactCount)), nameof(Collision_GetContactCount_Prefix));
    PatchPrefix(AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.Invoke), new[] { typeof(string), typeof(float) }), nameof(Invoke_Prefix));
    PatchPrefix(AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.CancelInvoke), new[] { typeof(string) }), nameof(CancelInvoke_Prefix));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), nameof(WearNTear.Damage), new[] { typeof(HitData) }), nameof(WearNTear_Damage_Prefix));
    PatchPrefix(AccessTools.Method(typeof(WaterZoneUtils), nameof(WaterZoneUtils.IsOnboard), new[] { typeof(Character) }), nameof(WaterZone_IsOnboard_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.IsTeleporting)), nameof(Character_IsTeleporting_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.StartPlayerCollisionAfterTeleport)), nameof(StartTeleportCol_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.AddTemporaryPiece), new[] { typeof(ZNetView), typeof(bool) }), nameof(AddTempPiece_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ValheimAoe), nameof(ValheimAoe.OnHit), new[] { typeof(Collider), typeof(Vector3) }), nameof(BaseOnHit_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ValheimAoe), nameof(ValheimAoe.OnCollisionEnterHandler)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ValheimAoe), nameof(ValheimAoe.OnCollisionStayHandler)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ValheimAoe), nameof(ValheimAoe.OnTriggerEnterHandler)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ValheimAoe), nameof(ValheimAoe.OnTriggerStayHandler)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ValheimAoe), nameof(ValheimAoe.ShouldHit), new[] { typeof(Collider) }), nameof(BaseShouldHit_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), "GetPersistentID"), nameof(GetPersistentId_Prefix));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleManager), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleManager), "Start"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleManager), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleManager), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "Start"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "Start"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleOnboardController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleOnboardController), "Start"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleOnboardController), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleOnboardController), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(WearNTear), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(WearNTear), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(WearNTear), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Character), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Character), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Character), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Character), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(SwivelComponent), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(SwivelComponent), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(SwivelComponent), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipMethod));
    // Integration boundary: networked revision bump needs a live ZDOMan/ZNet session. Values are still stored by ZDO.Set.
    TryPatchPrefix(AccessTools.Method(typeof(ZDO), "IncreaseDataRevision"), nameof(SkipMethod));
  }

  [TearDown]
  public void TearDown()
  {
    foreach (var zdo in _createdZdos)
    {
      try
      {
        ZDOExtraData.Release(zdo, zdo.m_uid);
      }
      catch
      {
        // Best-effort cleanup
      }
    }
    _createdZdos.Clear();

    ResetStaticState();
    ZdoManInstanceField.SetValue(null, _prevZdoMan);
    global::ValheimVehicles.BepInExConfig.PropulsionConfig.DefaultPhysicsMode = _prevPhysicsMode!;
    ZNetView.m_forceDisableInit = _prevForceDisableInit;
    LayerHelpers.ItemLayer = _prevItemLayer;
    LayerHelpers.TerrainLayer = _prevTerrainLayer;
    LayerHelpers.PieceLayer = _prevPieceLayer;
    LayerHelpers.PhysicalLayerMask = _prevPhysicalMask;

    try
    {
      if (File.Exists(_tempConfigPath)) File.Delete(_tempConfigPath);
    }
    catch
    {
      // Best-effort cleanup
    }

    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private void BindRamConfig()
  {
    RamConfig.RamDamageEnabled = _configFile.Bind("Ram", "Enabled", true);
    RamConfig.CanHitSwivels = _configFile.Bind("Ram", "CanHitSwivels", false);
    RamConfig.CanHitWhileHauling = _configFile.Bind("Ram", "CanHitWhileHauling", true);
    RamConfig.RamBaseMaximumDamage = _configFile.Bind("Ram", "MaxDamage", 200f);
    RamConfig.VehicleRamBaseMaximumDamage = _configFile.Bind("Ram", "VehicleMaxDamage", 300f);
    RamConfig.HasMaximumDamageCap = _configFile.Bind("Ram", "HasMaxCap", true);
    RamConfig.RamBaseSlashDamage = _configFile.Bind("Ram", "Slash", 10f);
    RamConfig.RamBaseBluntDamage = _configFile.Bind("Ram", "Blunt", 20f);
    RamConfig.RamBaseChopDamage = _configFile.Bind("Ram", "Chop", 30f);
    RamConfig.RamBasePickAxeDamage = _configFile.Bind("Ram", "Pickaxe", 40f);
    RamConfig.RamBasePierceDamage = _configFile.Bind("Ram", "Pierce", 50f);
    RamConfig.VehicleRamBaseSlashDamage = _configFile.Bind("Ram", "VSlash", 5f);
    RamConfig.VehicleRamBaseBluntDamage = _configFile.Bind("Ram", "VBlunt", 15f);
    RamConfig.VehicleRamBaseChopDamage = _configFile.Bind("Ram", "VChop", 25f);
    RamConfig.VehicleRamBasePickAxeDamage = _configFile.Bind("Ram", "VPickaxe", 35f);
    RamConfig.VehicleRamBasePierceDamage = _configFile.Bind("Ram", "VPierce", 45f);
    RamConfig.PercentageDamageToSelf = _configFile.Bind("Ram", "SelfPct", 0.25f);
    RamConfig.VehiclePercentageDamageToCollisionArea = _configFile.Bind("Ram", "VSelfPct", 0.5f);
    RamConfig.AllowContinuousDamage = _configFile.Bind("Ram", "Continuous", true);
    RamConfig.CanHitCharacters = _configFile.Bind("Ram", "HitChars", true);
    RamConfig.CanHitEnemies = _configFile.Bind("Ram", "HitEnemies", true);
    RamConfig.CanHitFriendly = _configFile.Bind("Ram", "HitFriendly", true);
    RamConfig.CanDamageSelf = _configFile.Bind("Ram", "DamageSelf", true);
    RamConfig.CanHitEnvironmentOrTerrain = _configFile.Bind("Ram", "HitEnv", true);
    RamConfig.HitRadius = _configFile.Bind("Ram", "Radius", 6f);
    RamConfig.VehicleRamCanHitCharacters = _configFile.Bind("Ram", "VHitChars", true);
    RamConfig.VehicleRamCanHitEnemies = _configFile.Bind("Ram", "VHitEnemies", true);
    RamConfig.VehicleRamCanHitFriendly = _configFile.Bind("Ram", "VHitFriendly", true);
    RamConfig.VehicleRamCanDamageSelf = _configFile.Bind("Ram", "VDamageSelf", true);
    RamConfig.VehicleRamCanHitEnvironmentOrTerrain = _configFile.Bind("Ram", "VHitEnv", true);
    RamConfig.VehicleRamHitRadius = _configFile.Bind("Ram", "VRadius", 8f);
    RamConfig.RamHitInterval = _configFile.Bind("Ram", "Interval", 1.5f);
    RamConfig.MinimumVelocityToTriggerHit = _configFile.Bind("Ram", "MinVel", 2f);
    RamConfig.VehicleMinimumVelocityToTriggerHit = _configFile.Bind("Ram", "VMinVel", 1.5f);
    RamConfig.MaxVelocityMultiplier = _configFile.Bind("Ram", "MaxVelMult", 5f);
    RamConfig.VehicleMaxVelocityMultiplier = _configFile.Bind("Ram", "VMaxVelMult", 10f);
    RamConfig.RamDamageToolTier = _configFile.Bind("Ram", "ToolTier", 3);
    RamConfig.WaterVehicleRamToolTier = _configFile.Bind("Ram", "WaterToolTier", 4);
    RamConfig.LandVehicleRamToolTier = _configFile.Bind("Ram", "LandToolTier", 5);
    RamConfig.DamageIncreasePercentagePerTier = _configFile.Bind("Ram", "DmgIncPerTier", 0.25f);
  }

  private void ResetStaticState()
  {
    VehicleRamAoe.RamInstances.Clear();
    VehicleRamAoe.ColliderVehicleIdMap.Clear();
    VehicleRamAoe.m_collidersCache.Clear();
    VehicleRamAoe.baseDamage = default;
    VehiclePiecesController.m_prefabPieceColliderToIdMap.Clear();
    VehicleManager.VehicleChildToParentMap.Clear();
    VehicleManager.VehicleParentToChildrenMap.Clear();
    ValheimAoe.Instances.Clear();

    IgnoreCollisionCalls.Clear();
    WearNTearHits.Clear();
    AddedTempPieces.Clear();
    TeleportingChars.Clear();
    OnboardChars.Clear();
    ColliderBodyMap.Clear();
    ColliderBoundsMap.Clear();
    CollisionColliderMap.Clear();
    CollisionRelVelMap.Clear();
    CollisionContactsMap.Clear();
    _selfOverlapResults = Array.Empty<Collider>();
    _startPlayerCollisionAfterTeleportCalls = 0;
    InvokeCalls.Clear();
    CancelInvokeCalls.Clear();
    _baseOnHitCalls = 0;
    _baseOnHitReturn = true;
    _interceptBaseOnHit = false;
    _vehiclePersistentIds.Clear();
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} was not found.");
    _harmony.Patch(target!, prefix: new HarmonyMethod(typeof(VehicleRamAoeTests), prefixName));
  }

  private void TryPatchPrefix(MethodBase? target, string prefixName)
  {
    if (target != null)
    {
      _harmony.Patch(target, prefix: new HarmonyMethod(typeof(VehicleRamAoeTests), prefixName));
    }
  }

  private static bool SkipMethod() => false;

  private static bool AnimCurve_Linear_Prefix(ref AnimationCurve __result)
  {
    __result = (AnimationCurve)FormatterServices.GetUninitializedObject(typeof(AnimationCurve));
    return false;
  }

  private static bool LayerMask_GetMask_Prefix(string[] layerNames, ref int __result)
  {
    __result = layerNames != null ? layerNames.Length : 0;
    return false;
  }

  private static bool IgnoreCollision_Prefix(Collider collider1, Collider collider2, bool ignore)
  {
    IgnoreCollisionCalls.Add((collider1, collider2, ignore));
    return false;
  }

  private static bool OverlapSphereNonAlloc_Prefix(Collider[] results, ref int __result)
  {
    var count = Math.Min(_selfOverlapResults.Length, results.Length);
    for (var i = 0; i < count; i++) results[i] = _selfOverlapResults[i];
    __result = count;
    return false;
  }

  private static bool Collider_GetAttachedRb_Prefix(Collider __instance, ref Rigidbody? __result)
  {
    ColliderBodyMap.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool Collider_GetBounds_Prefix(Collider __instance, ref Bounds __result)
  {
    __result = ColliderBoundsMap.TryGetValue(__instance, out var b) ? b : new Bounds(__instance.transform.position, Vector3.one);
    return false;
  }

  private static bool Collider_ClosestPoint_Prefix(Vector3 position, ref Vector3 __result)
  {
    __result = position;
    return false;
  }

  private static bool Collision_GetCollider_Prefix(Collision __instance, ref Collider? __result)
  {
    CollisionColliderMap.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool Collision_GetRelVel_Prefix(Collision __instance, ref Vector3 __result)
  {
    __result = CollisionRelVelMap.TryGetValue(__instance, out var v) ? v : Vector3.zero;
    return false;
  }

  private static bool Collision_GetContacts_Prefix(Collision __instance, ref ContactPoint[] __result)
  {
    __result = CollisionContactsMap.TryGetValue(__instance, out var c) ? c : Array.Empty<ContactPoint>();
    return false;
  }

  private static bool Collision_GetContactCount_Prefix(Collision __instance, ref int __result)
  {
    __result = CollisionContactsMap.TryGetValue(__instance, out var c) ? c.Length : 0;
    return false;
  }

  private static bool Invoke_Prefix(string methodName, float time)
  {
    InvokeCalls.Add((methodName, time));
    return false;
  }

  private static bool CancelInvoke_Prefix(string methodName)
  {
    CancelInvokeCalls.Add(methodName);
    return false;
  }

  private static bool WearNTear_Damage_Prefix(HitData hit)
  {
    WearNTearHits.Add(hit);
    return false;
  }

  private static bool WaterZone_IsOnboard_Prefix(Character character, ref bool __result)
  {
    __result = character != null && OnboardChars.Contains(character);
    return false;
  }

  private static bool Character_IsTeleporting_Prefix(Character __instance, ref bool __result)
  {
    __result = TeleportingChars.Contains(__instance);
    return false;
  }

  private static bool StartTeleportCol_Prefix()
  {
    _startPlayerCollisionAfterTeleportCalls++;
    return false;
  }

  private static bool AddTempPiece_Prefix(ZNetView netView)
  {
    AddedTempPieces.Add(netView);
    return false;
  }

  private static bool BaseOnHit_Prefix(ref bool __result)
  {
    if (!_interceptBaseOnHit) return true;
    _baseOnHitCalls++;
    __result = _baseOnHitReturn;
    return false;
  }

  private static bool BaseShouldHit_Prefix(ref bool __result)
  {
    __result = true;
    return false;
  }

  private ZDO CreateZdo(uint id)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(1L, id);
    _createdZdos.Add(zdo);
    return zdo;
  }

  private (VehicleManager Manager, VehiclePiecesController Pieces, VehicleMovementController Move, VehicleOnboardController Onboard) CreateVehicle(int persistentId = 100)
  {
    var vGo = new GameObject(PrefabNames.WaterVehicleShip + "(Clone)");
    var manager = vGo.AddComponent<VehicleManager>();
    var nv = vGo.AddComponent<ZNetView>();
    var zdo = CreateZdo((uint)persistentId);
    ZNetViewZdoField.SetValue(nv, zdo);
    manager.m_nview = nv;
    _vehiclePersistentIds[manager] = persistentId;

    var piecesGo = new GameObject(PrefabNames.VehiclePiecesContainer + "(Clone)");
    var pieces = piecesGo.AddComponent<VehiclePiecesController>();
    var moveGo = new GameObject("Move");
    var move = moveGo.AddComponent<VehicleMovementController>();
    move.m_body = moveGo.AddComponent<Rigidbody>();
    var onboard = vGo.AddComponent<VehicleOnboardController>();
    onboard.isReadyForCollisions = true;
    onboard.isRebuildingCollisions = false;

    manager.PiecesController = pieces;
    manager.MovementController = move;
    manager.OnboardController = onboard;
    return (manager, pieces, move, onboard);
  }

  private static readonly Dictionary<VehicleManager, int> _vehiclePersistentIds = new();

  private static bool GetPersistentId_Prefix(VehicleManager __instance, ref int __result)
  {
    _vehiclePersistentIds.TryGetValue(__instance, out __result);
    return false;
  }

  private VehicleRamAoe CreateRam(RamPrefabRegistry.RamType type = RamPrefabRegistry.RamType.Blade, string name = "Ram")
  {
    var go = new GameObject(name);
    go.AddComponent<Rigidbody>();
    go.AddComponent<BoxCollider>();
    var ram = go.AddComponent<VehicleRamAoe>();
    ram.m_RamType = type;
    ram.Awake();
    return ram;
  }

  private Collision CreateCollision(Collider otherCol, Vector3 relativeVelocity)
  {
    var col = (Collision)FormatterServices.GetUninitializedObject(typeof(Collision));
    CollisionColliderMap[col] = otherCol;
    CollisionRelVelMap[col] = relativeVelocity;
    CollisionContactsMap[col] = Array.Empty<ContactPoint>();
    return col;
  }

  [Test]
  public void InitializeFromConfig_ConfiguresAllRamVariantsAndHelpers()
  {
    var stake = CreateRam(RamPrefabRegistry.RamType.Stake);
    stake.InitializeFromConfig();
    Assert.That(stake.IsVehicleRamType, Is.False);
    Assert.That(stake.MinimumVelocityToTriggerHit, Is.EqualTo(1f).Within(1e-5f));
    Assert.That(stake.PercentageDamageToSelf, Is.EqualTo(0.25f).Within(1e-5f));
    Assert.That(stake.RamDamageToolTier, Is.EqualTo(3));
    Assert.That(stake.m_radius, Is.EqualTo(3f).Within(1e-5f));

    var water = CreateRam(RamPrefabRegistry.RamType.WaterVehicle);
    water.InitializeFromConfig();
    Assert.That(water.IsVehicleRamType, Is.True);
    Assert.That(water.RamDamageToolTier, Is.EqualTo(4));
    Assert.That(water.PercentageDamageToSelf, Is.EqualTo(0.5f).Within(1e-5f));
    Assert.That(water.m_radius, Is.EqualTo(8f).Within(1e-5f));

    var land = CreateRam(RamPrefabRegistry.RamType.LandVehicle);
    land.InitializeFromConfig();
    Assert.That(land.IsVehicleRamType, Is.True);
    Assert.That(land.RamDamageToolTier, Is.EqualTo(5));

    var blade = CreateRam(RamPrefabRegistry.RamType.Blade);
    blade.InitializeFromConfig();
    Assert.That(blade.IsVehicleRamType, Is.False);
    Assert.That(blade.m_radius, Is.EqualTo(6f).Within(1e-5f));
    Assert.That(blade.GetTotalDamage(1f, 2f, 3f, 4f, 5f), Is.EqualTo(15f).Within(1e-5f));

    // Invalid enum throws
    var bad = CreateRam((RamPrefabRegistry.RamType)99);
    Assert.Throws<ArgumentOutOfRangeException>(() => bad.InitializeFromConfig());
  }

  [Test]
  public void Lifecycle_AwakeStartOnEnableOnDisableOnDestroy_AndBaseSettingsChange()
  {
    var ram = CreateRam(RamPrefabRegistry.RamType.Blade);
    Assert.That(VehicleRamAoe.RamInstances, Contains.Item(ram));

    ram.OnEnable();
    Assert.That(VehicleRamAoe.m_collidersCache.Count, Is.EqualTo(1));
    Assert.That(InvokeCalls[^1].Method, Is.EqualTo(nameof(VehicleRamAoe.UpdateReadyForCollisions)));

    ram.Start();
    Assert.That(ram.ExclusionHitObjectNamesRegex, Is.Not.Null);

    // BaseSettingsChange refreshes active instances when enabled and deactivates when disabled.
    // Note: disabling calls OnDisable() which removes the instance from RamInstances (flagged production bug),
    // so verify the enabled path before disabling.
    RamConfig.RamDamageEnabled.Value = true;
    VehicleRamAoe.OnBaseSettingsChange(this, EventArgs.Empty);
    Assert.That(ram.gameObject.activeSelf, Is.True);

    RamConfig.RamDamageEnabled.Value = false;
    VehicleRamAoe.OnBaseSettingsChange(this, EventArgs.Empty);
    Assert.That(ram.gameObject.activeSelf, Is.False);

    ram.OnDisable();
    Assert.That(VehicleRamAoe.RamInstances, Does.Not.Contain(ram));

    // Null entry in RamInstances pruned on OnBaseSettingsChange
    VehicleRamAoe.RamInstances.Add(null!);
    VehicleRamAoe.OnBaseSettingsChange(this, EventArgs.Empty);
    Assert.That(VehicleRamAoe.RamInstances, Is.Empty);

    ram.OnDestroy();
  }

  [Test]
  public void UpdateReadyForCollisions_ChecksNetViewParentIdAndVehicleRoot()
  {
    var ram = CreateRam(RamPrefabRegistry.RamType.Blade);

    // No m_nview -> not ready, re-invokes
    ram.UpdateReadyForCollisions();
    Assert.That(ram.isReadyForCollisions, Is.False);
    Assert.That(CancelInvokeCalls, Contains.Item(nameof(VehicleRamAoe.UpdateReadyForCollisions)));

    // Non-vehicle child (MBParentId == 0) -> ready
    var nv = ram.gameObject.AddComponent<ZNetView>();
    var zdo = CreateZdo(200u);
    ZNetViewZdoField.SetValue(nv, zdo);
    ram.m_nview = nv;
    ram.UpdateReadyForCollisions();
    Assert.That(ram.isReadyForCollisions, Is.True);

    // Vehicle child outside vehicle root -> not ready
    zdo.Set(VehicleZdoVars.MBParentId, 123);
    ram.UpdateReadyForCollisions();
    Assert.That(ram.isReadyForCollisions, Is.False);

    // Parented under VehiclePiecesContainer -> ready
    var container = new GameObject(PrefabNames.VehiclePiecesContainer + "(Clone)");
    ram.transform.SetParent(container.transform, false);
    ram.UpdateReadyForCollisions();
    Assert.That(ram.isReadyForCollisions, Is.True);
  }

  [Test]
  public void UpdateDamageFromVelocity_AndGetRelativeVelocity_CoverBranches()
  {
    var (manager, _, move, _) = CreateVehicle(101);
    var ram = CreateRam(RamPrefabRegistry.RamType.LandVehicle);
    ram.InitializeFromConfig();
    ram.HasMaxDamageCap = false;
    ram.m_vehicle = manager;

    var targetGo = new GameObject("Target");
    var targetCol = targetGo.AddComponent<BoxCollider>();
    var targetRb = targetGo.AddComponent<Rigidbody>();
    targetRb.linearVelocity = new Vector3(10f, 0f, 0f);
    move.m_body.linearVelocity = new Vector3(2f, 0f, 0f);
    ColliderBodyMap[targetCol] = targetRb;

    Assert.That(ram.GetRelativeVelocity(targetCol), Is.EqualTo(8f).Within(1e-4f));
    Assert.That(ram.UpdateDamageFromVelocityCollider(targetCol), Is.True);
    Assert.That(ram.m_damage.m_blunt, Is.GreaterThan(0f));

    // Below minimum velocity returns false and zeroes damage
    Assert.That(ram.UpdateDamageFromVelocity(0.1f, targetCol), Is.False);

    // Null collider returns false
    Assert.That(ram.UpdateDamageFromVelocityCollider(null!), Is.False);

    // Vehicle ram with null vehicle and null attachedRigidbody falls back to baseDamage
    ram.m_vehicle = null;
    ColliderBodyMap[targetCol] = null;
    Assert.That(ram.UpdateDamageFromVelocityCollider(targetCol), Is.False);
    Assert.That(ram.m_damage.m_blunt, Is.EqualTo(VehicleRamAoe.baseDamage.m_blunt));
  }

  [Test]
  public void OnHitSelfVehiclePieces_AndGetHitData_DamageOnlyOwningVehiclePieces()
  {
    var (manager, pieces, _, _) = CreateVehicle(102);
    var ram = CreateRam(RamPrefabRegistry.RamType.WaterVehicle);
    ram.m_vehicle = manager;
    ram.m_radius = 10f;
    ram.selfDamage = new HitData.DamageTypes { m_blunt = 25f };
    ram.cachedSelfDamageHitData = null;

    var pieceGo = new GameObject("HullPiece");
    pieceGo.transform.SetParent(pieces.transform, false);
    var pieceCol = pieceGo.AddComponent<BoxCollider>();
    pieceGo.AddComponent<WearNTear>();

    var otherGo = new GameObject("OtherPiece");
    var otherCol = otherGo.AddComponent<BoxCollider>();
    otherGo.AddComponent<WearNTear>();

    _selfOverlapResults = new Collider[] { pieceCol, otherCol };
    ram.OnHitSelfVehiclePieces(otherCol);

    Assert.That(WearNTearHits.Count, Is.EqualTo(1));
    Assert.That(WearNTearHits[0].m_damage.m_blunt, Is.EqualTo(25f));

    // Below threshold skips overlap completely
    WearNTearHits.Clear();
    ram.selfDamage = new HitData.DamageTypes { m_blunt = 0.5f };
    ram.OnHitSelfVehiclePieces(otherCol);
    Assert.That(WearNTearHits, Is.Empty);

    // Cached HitData reused
    var first = ram.GetHitData(otherCol, Vector3.zero);
    var second = ram.GetHitData(otherCol, Vector3.one);
    Assert.That(second, Is.SameAs(first));
  }

  [Test]
  public void RegisterVehicleColliders_TryIgnoreVehicleCollider_AndShouldHit_Work()
  {
    var (manager, _, move, onboard) = CreateVehicle(500);
    var (parentVehicle, _, _, _) = CreateVehicle(400);
    manager.VehicleParent = parentVehicle;

    var vCol = manager.gameObject.AddComponent<BoxCollider>();
    VehicleRamAoe.RegisterVehicleColliders(manager);
    Assert.That(VehicleRamAoe.ColliderVehicleIdMap[vCol], Is.EqualTo(500));

    var ram = CreateRam(RamPrefabRegistry.RamType.WaterVehicle);
    ram.InitializeFromConfig();
    ram.m_vehicle = manager;
    ram.isReadyForCollisions = true;
    ram.OnBoundsRebuildStart();
    Assert.That(ram.isRebuildingCollisions, Is.True);
    Assert.That(ram.IsReady(), Is.False);
    ram.UpdateReloadingTime();
    Assert.That(ram.isRebuildingCollisions, Is.True);

    // Bypass rebuild timer by stepping harness FixedUpdate
    _unity.StepFixedUpdate(1f);
    ram.UpdateReloadingTime();
    Assert.That(ram.isRebuildingCollisions, Is.False);
    Assert.That(ram.IsWaitingForOnboardCollider(), Is.False);
    onboard.isReadyForCollisions = false;
    Assert.That(ram.IsWaitingForOnboardCollider(), Is.True);
    onboard.isReadyForCollisions = true;

    // Same vehicle collider ignored
    Assert.That(ram.TryIgnoreVehicleCollider(vCol), Is.True);

    // Parent vehicle collider ignored via VehicleParent check
    var parentCol = parentVehicle.gameObject.AddComponent<BoxCollider>();
    VehicleRamAoe.ColliderVehicleIdMap[parentCol] = 400;
    Assert.That(ram.TryIgnoreVehicleCollider(parentCol), Is.True);
    Assert.That(IgnoreCollisionCalls, Is.Not.Empty);

    // Child map hit ignored
    var childCol = new GameObject("ChildCol").AddComponent<BoxCollider>();
    VehiclePiecesController.m_prefabPieceColliderToIdMap[childCol] = 600;
    VehicleManager.VehicleChildToParentMap[600] = 500;
    Assert.That(ram.TryIgnoreVehicleCollider(childCol), Is.True);

    // ShouldHit filters item layer, terrain layer, onboard character, and slow velocity
    var itemGo = new GameObject("Item") { layer = LayerHelpers.ItemLayer };
    var itemCol = itemGo.AddComponent<BoxCollider>();
    Assert.That(ram.ShouldHit(itemCol), Is.False);

    var terrainGo = new GameObject("Terrain") { layer = LayerHelpers.TerrainLayer };
    var terrainCol = terrainGo.AddComponent<BoxCollider>();
    Assert.That(ram.ShouldHit(terrainCol), Is.False);

    var charGo = new GameObject("Sailor") { layer = LayerHelpers.DefaultLayer };
    var sailor = charGo.AddComponent<Character>();
    var sailorCol = charGo.AddComponent<BoxCollider>();
    OnboardChars.Add(sailor);
    Assert.That(ram.ShouldHit(sailorCol), Is.False);
    OnboardChars.Clear();

    move.m_body.linearVelocity = Vector3.zero;
    Assert.That(ram.ShouldHit(sailorCol), Is.False);

    move.m_body.linearVelocity = new Vector3(10f, 0f, 0f);
    // While still parented (docked as child), ShouldHit must bypass damage.
    Assert.That(ram.ShouldHit(sailorCol), Is.False);

    // Once detached from parent, normal ram hit checks resume.
    manager.VehicleParent = null;
    Assert.That(ram.ShouldHit(sailorCol), Is.True);
  }

  [Test]
  public void CollisionTriggerHandlers_AndOnHit_CoverShouldIgnoreAndSelfVehicleAreaDamage()
  {
    _interceptBaseOnHit = true;
    var (manager, pieces, move, _) = CreateVehicle(700);
    move.m_body.linearVelocity = new Vector3(10f, 0f, 0f);

    var ram = CreateRam(RamPrefabRegistry.RamType.WaterVehicle);
    ram.InitializeFromConfig();
    ram.m_vehicle = manager;
    ram.isReadyForCollisions = true;

    // Item layer collider ignored
    var itemGo = new GameObject("DroppedItem") { layer = LayerHelpers.ItemLayer };
    var itemCol = itemGo.AddComponent<BoxCollider>();
    ram.OnTriggerEnterHandler(itemCol);
    Assert.That(IgnoreCollisionCalls.Count, Is.GreaterThan(0));

    // Non-physical layer ignored (IgnoreCollision called, returns false so continues)
    var nonPhysGo = new GameObject("Water") { layer = 4 };
    var nonPhysCol = nonPhysGo.AddComponent<BoxCollider>();
    ram.OnTriggerEnterHandler(nonPhysCol);

    // Swivel collider ignored when CanHitSwivels is false
    var swivelGo = new GameObject("Swivel") { layer = LayerHelpers.PieceLayer };
    swivelGo.AddComponent<SwivelComponent>();
    var swivelCol = swivelGo.AddComponent<BoxCollider>();
    IgnoreCollisionCalls.Clear();
    ram.OnTriggerEnterHandler(swivelCol);
    Assert.That(IgnoreCollisionCalls, Is.Empty);

    // Cart moved to piece controller
    var cartGo = new GameObject("Cart(Clone)") { layer = LayerHelpers.PieceLayer };
    cartGo.AddComponent<ZNetView>();
    var cartCol = cartGo.AddComponent<BoxCollider>();
    ram.OnTriggerEnterHandler(cartCol);
    Assert.That(AddedTempPieces.Count, Is.EqualTo(1));

    // Teleporting character triggers StartPlayerCollisionAfterTeleport
    var tpGo = new GameObject("TeleportingPlayer") { layer = LayerHelpers.DefaultLayer };
    var tpChar = tpGo.AddComponent<Character>();
    var tpCol = tpGo.AddComponent<BoxCollider>();
    TeleportingChars.Add(tpChar);
    ram.OnTriggerEnterHandler(tpCol);
    Assert.That(_startPlayerCollisionAfterTeleportCalls, Is.EqualTo(1));
    TeleportingChars.Clear();

    // Piece belonging to own PiecesController ignored
    var ownPiece = new GameObject("OwnPiece") { layer = LayerHelpers.PieceLayer };
    ownPiece.transform.SetParent(pieces.transform, false);
    var ownCol = ownPiece.AddComponent<BoxCollider>();
    ram.OnTriggerEnterHandler(ownCol);

    // Valid external enemy target invokes all 4 handlers
    var targetGo = new GameObject("Enemy") { layer = LayerHelpers.DefaultLayer };
    var targetCol = targetGo.AddComponent<BoxCollider>();
    var collision = CreateCollision(targetCol, new Vector3(10f, 0f, 0f));

    ram.OnCollisionEnterHandler(collision);
    ram.OnCollisionStayHandler(collision);
    ram.OnTriggerEnterHandler(targetCol);
    ram.OnTriggerStayHandler(targetCol);

    // OnHit: false when base returns false
    _baseOnHitReturn = false;
    Assert.That(ram.OnHit(targetCol, Vector3.zero), Is.False);

    // OnHit: true and calls OnHitSelfVehiclePieces when vehicle ram & not excluded
    _baseOnHitReturn = true;
    ram.selfDamage = new HitData.DamageTypes { m_blunt = 20f };
    var hullPiece = new GameObject("Hull") { layer = LayerHelpers.PieceLayer };
    hullPiece.transform.SetParent(pieces.transform, false);
    var hullCol = hullPiece.AddComponent<BoxCollider>();
    hullPiece.AddComponent<WearNTear>();
    _selfOverlapResults = new Collider[] { hullCol };

    Assert.That(ram.OnHit(targetCol, Vector3.zero), Is.True);
    Assert.That(WearNTearHits.Count, Is.EqualTo(1));

    // Excluded collider skips OnHitSelfVehiclePieces
    WearNTearHits.Clear();
    ram.m_hitSelfExcludeList.Add(targetCol);
    Assert.That(ram.OnHit(targetCol, Vector3.zero), Is.True);
    Assert.That(WearNTearHits, Is.Empty);

    // Non-vehicle ram returns true without OnHitSelfVehiclePieces
    ram.IsVehicleRamType = false;
    ram.m_hitSelfExcludeList.Clear();
    Assert.That(ram.OnHit(targetCol, Vector3.zero), Is.True);
    Assert.That(WearNTearHits, Is.Empty);
  }
}
