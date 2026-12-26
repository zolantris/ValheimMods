using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Patches;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Tests.RailSystem;
using ZdoWatcher;
using ZdoWatcher.ZdoWatcher.Utils;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Tests.Patches;

[TestFixture]
[NonParallelizable]
public class WearNTearPatchTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private UnityMathAndHierarchyModule _math = null!;
  private RigidbodyHarnessModule _physics = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;

  private ConfigEntry<bool>? _prevCanRepairRams;
  private ConfigEntry<bool>? _prevProtectVehiclePieces;
  private ZdoWatchController? _prevZdoWatchInstance;
  private IWaterZoneService _prevWaterZoneService = NoOpWaterZoneService.Instance;
  private object? _prevZdoMan;

  private readonly List<ZDO> _createdZdos = new();
  private static Heightmap? _heightmapResult;
  private static bool _canDestroyVehicleResult;
  private static bool _canDestroyVehicleThrow;
  private static ZDO? _zdoWatchGetZdoResult;
  private static int _effectCreateCalls;
  private static readonly Dictionary<Collider, Rigidbody?> ColliderAttachedBodies =
    new(ReferenceEqualityComparer.Instance);

  private static readonly FieldInfo ZdoManInstanceField =
    AccessTools.Field(typeof(ZDOMan), "s_instance") ?? AccessTools.Field(typeof(ZDOMan), "m_instance")!;
  private static readonly FieldInfo ZNetViewZdoField = AccessTools.Field(typeof(ZNetView), "m_zdo")!;
  private static readonly FieldInfo WearNTearNViewField = AccessTools.Field(typeof(WearNTear), "m_nview")!;
  private static readonly FieldInfo WearNTearConnectedHeightMapField =
    AccessTools.Field(typeof(WearNTear), "m_connectedHeightMap")!;
  private static readonly FieldInfo WearNTearSupportField = AccessTools.Field(typeof(WearNTear), "m_support")!;
  private static readonly FieldInfo WearNTearSupportsField = AccessTools.Field(typeof(WearNTear), "m_supports")!;
  private static readonly FieldInfo WearNTearNoSupportWearField = AccessTools.Field(typeof(WearNTear), "m_noSupportWear")!;

  private sealed class ReferenceEqualityComparer : IEqualityComparer<Collider>
  {
    public static readonly ReferenceEqualityComparer Instance = new();
    public bool Equals(Collider? x, Collider? y) => ReferenceEquals(x, y);
    public int GetHashCode(Collider obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
  }

  private sealed class TestPieceControllerBehaviour : MonoBehaviour, IPieceController
  {
    public IPieceController Inner = Substitute.For<IPieceController>();
    public string ComponentName => Inner.ComponentName;
    public int GetPieceCount() => Inner.GetPieceCount();
    public bool CanRaycastHitPiece() => Inner.CanRaycastHitPiece();
    public bool CanDestroy() => Inner.CanDestroy();
    public void AddPiece(ZNetView nv, bool isNew = false) => Inner.AddPiece(nv, isNew);
    public void AddNewPiece(ZNetView nv) => Inner.AddNewPiece(nv);
    public void AddTempUtilityPiece(ZNetView nv, bool isNew = false) => Inner.AddTempUtilityPiece(nv, isNew);
    public void AddTempUtilityPiece(GameObject prefab, bool isNew = false) => Inner.AddTempUtilityPiece(prefab, isNew);
    public void DestroyPiece(WearNTear wnt) => Inner.DestroyPiece(wnt);
    public void RemovePiece(ZNetView nv) => Inner.RemovePiece(nv);
    public void TrySetPieceToParent(ZNetView netView) => Inner.TrySetPieceToParent(netView);
    public void TrySetPieceToParent(GameObject netView, bool isForced = false) => Inner.TrySetPieceToParent(netView, isForced);
    public bool CanPlacePiece(ZNetView? nv) => Inner.CanPlacePiece(nv);
  }

  private sealed class TestPieceActivatorHostBehaviour : MonoBehaviour, IPieceActivatorHost
  {
    public int GetPersistentId() => 1;
    public ZNetView? GetNetView() => null;
    public Transform GetPieceContainer() => transform;
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _math = new UnityMathAndHierarchyModule();
    _physics = new RigidbodyHarnessModule();
    _unity.UseModule(_math);
    _unity.UseModule(_physics);
    _harmony = new Harmony($"com.valheimvehicles.tests.wearntearpatch.{Guid.NewGuid():N}");

    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv-wnt-patch-{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };

    _prevCanRepairRams = RamConfig.CanRepairRams;
    _prevProtectVehiclePieces = PrefabConfig.ProtectVehiclePiecesOnErrorFromWearNTearDamage;
    _prevZdoWatchInstance = ZdoWatchController.Instance;
    _prevWaterZoneService = WaterZoneServiceRegistry.Current;
    _prevZdoMan = ZdoManInstanceField.GetValue(null);

    RamConfig.CanRepairRams = _configFile.Bind("Rams", "CanRepairRams", true);
    PrefabConfig.ProtectVehiclePiecesOnErrorFromWearNTearDamage =
      _configFile.Bind("Prefabs", "ProtectVehiclePiecesOnErrorFromWearNTearDamage", true);

    var zdoMan = (ZDOMan)FormatterServices.GetUninitializedObject(typeof(ZDOMan));
    AccessTools.Field(typeof(ZDOMan), "m_sessionID")?.SetValue(zdoMan, 100L);
    AccessTools.Field(typeof(ZDOMan), "m_clientChangeQueue")?.SetValue(zdoMan, new HashSet<ZDOID>());
    AccessTools.Field(typeof(ZDOMan), "m_objectsByID")?.SetValue(zdoMan, new Dictionary<ZDOID, ZDO>());
    ZdoManInstanceField.SetValue(null, zdoMan);

    var watchGo = new GameObject("ZdoWatchController");
    var watchCtrl = (ZdoWatchController)FormatterServices.GetUninitializedObject(typeof(ZdoWatchController));
    _unity.Registry.RegisterComponent(watchGo, watchCtrl);
    ZdoWatchController.Instance = watchCtrl;

    _heightmapResult = null;
    _canDestroyVehicleResult = true;
    _canDestroyVehicleThrow = false;
    _zdoWatchGetZdoResult = null;
    _effectCreateCalls = 0;
    ColliderAttachedBodies.Clear();
    WaterZoneServiceRegistry.Register(NoOpWaterZoneService.Instance);

    var skip = new HarmonyMethod(typeof(WearNTearPatchTests), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(Heightmap), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"), skip);
    PatchPrefix(AccessTools.Method(typeof(ZdoWatchController), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), "SetDirtySector"), skip);
    PatchPrefix(AccessTools.Method(typeof(ZDO), "IncreaseDataRevision"), skip);

    PatchPrefix(
      AccessTools.Method(typeof(Heightmap), nameof(Heightmap.FindHeightmap), new[] { typeof(Vector3) }),
      new HarmonyMethod(typeof(WearNTearPatchTests), nameof(Heightmap_FindHeightmap_Stub)));
    PatchPrefix(
      AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.CanDestroyVehicle)),
      new HarmonyMethod(typeof(WearNTearPatchTests), nameof(CanDestroyVehicle_Stub)));
    PatchPrefix(
      AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetZdo), new[] { typeof(int) }),
      new HarmonyMethod(typeof(WearNTearPatchTests), nameof(ZdoWatch_GetZdo_Stub)));
    foreach (var createMethod in typeof(EffectList).GetMethods(BindingFlags.Public | BindingFlags.Instance)
               .Where(m => m.Name == nameof(EffectList.Create)))
    {
      PatchPrefix(createMethod, new HarmonyMethod(typeof(WearNTearPatchTests), nameof(EffectList_Create_Stub)));
    }
    PatchStrip(
      AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.attachedRigidbody)),
      nameof(Collider_GetAttachedRigidbody_Stub));
    PatchPrefix(
      AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.DestroyPiece)),
      skip);
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);

    foreach (var zdo in _createdZdos)
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { /* best-effort cleanup */ }
    }
    _createdZdos.Clear();

    ColliderAttachedBodies.Clear();
    _heightmapResult = null;
    _zdoWatchGetZdoResult = null;
    _canDestroyVehicleThrow = false;
    _effectCreateCalls = 0;

    RamConfig.CanRepairRams = _prevCanRepairRams!;
    PrefabConfig.ProtectVehiclePiecesOnErrorFromWearNTearDamage = _prevProtectVehiclePieces!;
    ZdoWatchController.Instance = _prevZdoWatchInstance!;
    WaterZoneServiceRegistry.Register(_prevWaterZoneService);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);

    _physics.Reset();
    _math.Reset();
    _unity.Dispose();

    if (File.Exists(_tempConfigPath))
    {
      try { File.Delete(_tempConfigPath); } catch { /* best-effort cleanup */ }
    }
  }

  private void PatchPrefix(MethodBase? target, HarmonyMethod prefix)
  {
    if (target != null) _harmony.Patch(target, prefix: prefix);
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(WearNTearPatchTests), prefixName),
      transpiler: new HarmonyMethod(typeof(WearNTearPatchTests), nameof(StripOriginalBody)));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
    IEnumerable<CodeInstruction> instructions,
    MethodBase original)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void))
    {
      yield return new CodeInstruction(OpCodes.Ldnull);
    }
    yield return new CodeInstruction(OpCodes.Ret);
  }

  private static bool SkipMethod() => false;
  private static bool Heightmap_FindHeightmap_Stub(ref Heightmap? __result) { __result = _heightmapResult; return false; }
  private static bool CanDestroyVehicle_Stub(ref bool __result)
  {
    if (_canDestroyVehicleThrow) throw new InvalidOperationException("Simulated vehicle destruction error");
    __result = _canDestroyVehicleResult;
    return false;
  }
  private static bool ZdoWatch_GetZdo_Stub(ref ZDO? __result) { __result = _zdoWatchGetZdoResult; return false; }
  private static bool EffectList_Create_Stub(ref GameObject[] __result)
  {
    _effectCreateCalls++;
    __result = Array.Empty<GameObject>();
    return false;
  }
  private static bool Collider_GetAttachedRigidbody_Stub(Collider __instance, ref Rigidbody? __result)
  {
    if (__instance != null && ColliderAttachedBodies.TryGetValue(__instance, out var rb))
    {
      __result = rb;
      return false;
    }
    __result = null;
    return false;
  }

  private static MethodInfo GetPatchMethod(string name)
  {
    var method = typeof(WearNTear_Patch).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
    Assert.That(method, Is.Not.Null, $"Expected method {name} on WearNTear_Patch");
    return method!;
  }

  private const long TestZdoUserId = 0x574E5401L;

  private ZDO CreateZdo(uint id)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(TestZdoUserId, id);
    _createdZdos.Add(zdo);
    return zdo;
  }

  private (GameObject go, WearNTear wnt, ZNetView nv, ZDO zdo) CreateWearNTear(string name, bool withZdo = true)
  {
    var go = new GameObject(name);
    var wnt = (WearNTear)FormatterServices.GetUninitializedObject(typeof(WearNTear));
    _unity.Registry.RegisterComponent(go, wnt);
    wnt.m_switchEffect = new EffectList();

    ZDO? zdo = null;
    ZNetView? nv = null;
    if (withZdo)
    {
      zdo = CreateZdo((uint)(100 + _createdZdos.Count));
      nv = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
      _unity.Registry.RegisterComponent(go, nv);
      ZNetViewZdoField.SetValue(nv, zdo);
      WearNTearNViewField.SetValue(wnt, nv);
    }

    return (go, wnt, nv!, zdo!);
  }

  // ==================== WearNTear_Start ====================

  [Test]
  public void WearNTear_Start_ReturnsTrueWhenHeightmapExists_AndFalseWhenMissing()
  {
    var startMethod = GetPatchMethod("WearNTear_Start");
    var (_, wnt, _, _) = CreateWearNTear("TestPiece");

    var hmGo = new GameObject("Heightmap");
    var hm = (Heightmap)FormatterServices.GetUninitializedObject(typeof(Heightmap));
    _unity.Registry.RegisterComponent(hmGo, hm);

    _heightmapResult = hm;
    Assert.That((bool)startMethod.Invoke(null, new object[] { wnt })!, Is.True);

    _heightmapResult = null;
    WearNTearConnectedHeightMapField.SetValue(wnt, hm);
    Assert.That((bool)startMethod.Invoke(null, new object[] { wnt })!, Is.False);
    Assert.That(WearNTearConnectedHeightMapField.GetValue(wnt), Is.Null);
  }

  // ==================== WearNTear_Repair ====================

  [Test]
  public void WearNTear_Repair_BlocksRamRepairOnlyWhenConfigDisabled()
  {
    var repairMethod = GetPatchMethod("WearNTear_Repair");
    var (_, ramWnt, _, _) = CreateWearNTear($"{PrefabNames.RamBladePrefix}top");
    var (_, woodWnt, _, _) = CreateWearNTear("wood_wall");

    // Config allows repairing rams -> allow
    RamConfig.CanRepairRams.Value = true;
    var args1 = new object[] { ramWnt, true };
    Assert.That((bool)repairMethod.Invoke(null, args1)!, Is.True);
    Assert.That((bool)args1[1], Is.True);

    // Config disallows repairing rams, non-ram piece -> allow
    RamConfig.CanRepairRams.Value = false;
    var args2 = new object[] { woodWnt, true };
    Assert.That((bool)repairMethod.Invoke(null, args2)!, Is.True);
    Assert.That((bool)args2[1], Is.True);

    // Config disallows repairing rams, ram piece -> block and return false
    var args3 = new object[] { ramWnt, true };
    Assert.That((bool)repairMethod.Invoke(null, args3)!, Is.False);
    Assert.That((bool)args3[1], Is.False);
  }

  // ==================== WearNTear_Destroy ====================

  [Test]
  public void WearNTear_Destroy_DelegatesVehicleToCanDestroyVehicle_AndCatchesExceptions()
  {
    var destroyMethod = GetPatchMethod("WearNTear_Destroy");
    var (_, vehicleWnt, _, _) = CreateWearNTear($"{PrefabNames.WaterVehicleShip}(Clone)");

    _canDestroyVehicleResult = true;
    Assert.That((bool)destroyMethod.Invoke(null, new object[] { vehicleWnt })!, Is.True);

    _canDestroyVehicleResult = false;
    Assert.That((bool)destroyMethod.Invoke(null, new object[] { vehicleWnt })!, Is.False);

    _canDestroyVehicleThrow = true;
    Assert.That((bool)destroyMethod.Invoke(null, new object[] { vehicleWnt })!, Is.False);
  }

  [Test]
  public void WearNTear_Destroy_NotifiesPieceControllerOrRamVehicleFallback()
  {
    var destroyMethod = GetPatchMethod("WearNTear_Destroy");

    // 1. Direct parent IPieceController
    var parentGo = new GameObject("PieceCtrlParent");
    var pieceCtrl = parentGo.AddComponent<TestPieceControllerBehaviour>();
    var (pieceGo, pieceWnt, _, _) = CreateWearNTear("wood_floor");
    pieceGo.transform.SetParent(parentGo.transform, false);

    Assert.That((bool)destroyMethod.Invoke(null, new object[] { pieceWnt })!, Is.True);
    pieceCtrl.Inner.Received(1).DestroyPiece(pieceWnt);

    // 2. Ram without IPieceController, parent VehicleManager with PiecesController
    var vmGo = new GameObject("VehicleManagerHost");
    var vm = (VehicleManager)FormatterServices.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(vmGo, vm);
    var piecesGo = new GameObject("PiecesCtrl");
    var piecesCtrl = (VehiclePiecesController)FormatterServices.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(piecesGo, piecesCtrl);
    vm.PiecesController = piecesCtrl;

    var (ramGo, ramWnt, _, _) = CreateWearNTear($"{PrefabNames.RamStakePrefix}wood_1x2");
    ramGo.transform.SetParent(vmGo.transform, false);
    Assert.That((bool)destroyMethod.Invoke(null, new object[] { ramWnt })!, Is.True);

    // 3. Ram with VehicleManager whose PiecesController is null
    vm.PiecesController = null;
    Assert.That((bool)destroyMethod.Invoke(null, new object[] { ramWnt })!, Is.True);

    // 4. Standalone non-ram piece without controller
    var (_, looseWnt, _, _) = CreateWearNTear("stone_wall");
    Assert.That((bool)destroyMethod.Invoke(null, new object[] { looseWnt })!, Is.True);
  }

  // ==================== WearNTear_SetHealthVisual ====================

  [Test]
  public void WearNTear_SetHealthVisual_NonHullReturnsTrue_AndNullVisualsReturnsFalse()
  {
    var method = GetPatchMethod("WearNTear_SetHealthVisual");

    var (_, nonHullWnt, _, _) = CreateWearNTear("wood_wall");
    Assert.That((bool)method.Invoke(null, new object[] { nonHullWnt, 0.5f, true })!, Is.True);

    var (_, emptyHullWnt, _, _) = CreateWearNTear($"{PrefabNames.HullWall}wood");
    emptyHullWnt.m_new = null;
    emptyHullWnt.m_worn = null;
    emptyHullWnt.m_broken = null;
    Assert.That((bool)method.Invoke(null, new object[] { emptyHullWnt, 0.5f, true })!, Is.False);
  }

  [Test]
  public void WearNTear_SetHealthVisual_TogglesHullVisualsAndEffectsAcrossAllThresholds()
  {
    var method = GetPatchMethod("WearNTear_SetHealthVisual");
    var (_, hullWnt, _, _) = CreateWearNTear($"{PrefabNames.HullSlab}wood");
    var newGo = new GameObject("new");
    var wornGo = new GameObject("worn");
    var brokenGo = new GameObject("broken");
    hullWnt.m_new = newGo;
    hullWnt.m_worn = wornGo;
    hullWnt.m_broken = brokenGo;

    // Healthy (> 0.75f)
    newGo.SetActive(false);
    wornGo.SetActive(true);
    brokenGo.SetActive(true);
    Assert.That((bool)method.Invoke(null, new object[] { hullWnt, 0.9f, true })!, Is.False);
    Assert.That(newGo.activeSelf, Is.True);
    Assert.That(wornGo.activeSelf, Is.False);
    Assert.That(brokenGo.activeSelf, Is.False);

    // Worn (0.25f < health <= 0.75f) with triggerEffects=true while inactive -> plays effect
    Assert.That((bool)method.Invoke(null, new object[] { hullWnt, 0.5f, true })!, Is.False);
    Assert.That(newGo.activeSelf, Is.False);
    Assert.That(wornGo.activeSelf, Is.True);
    Assert.That(brokenGo.activeSelf, Is.False);
    Assert.That(_effectCreateCalls, Is.EqualTo(1));

    // Worn again while already active -> no duplicate effect
    Assert.That((bool)method.Invoke(null, new object[] { hullWnt, 0.4f, true })!, Is.False);
    Assert.That(_effectCreateCalls, Is.EqualTo(1));

    // Broken (<= 0.25f) with triggerEffects=true while inactive -> plays effect
    Assert.That((bool)method.Invoke(null, new object[] { hullWnt, 0.1f, true })!, Is.False);
    Assert.That(newGo.activeSelf, Is.False);
    Assert.That(wornGo.activeSelf, Is.False);
    Assert.That(brokenGo.activeSelf, Is.True);
    Assert.That(_effectCreateCalls, Is.EqualTo(2));

    // Broken again with triggerEffects=false -> no effect
    brokenGo.SetActive(false);
    Assert.That((bool)method.Invoke(null, new object[] { hullWnt, 0.2f, false })!, Is.False);
    Assert.That(brokenGo.activeSelf, Is.True);
    Assert.That(_effectCreateCalls, Is.EqualTo(2));

    // Shared object references do not deactivate the active target
    hullWnt.m_worn = newGo;
    hullWnt.m_broken = newGo;
    Assert.That((bool)method.Invoke(null, new object[] { hullWnt, 1.0f, false })!, Is.False);
    Assert.That(newGo.activeSelf, Is.True);
    Assert.That((bool)method.Invoke(null, new object[] { hullWnt, 0.5f, false })!, Is.False);
    Assert.That(newGo.activeSelf, Is.True);
    Assert.That((bool)method.Invoke(null, new object[] { hullWnt, 0.1f, false })!, Is.False);
    Assert.That(newGo.activeSelf, Is.True);
  }

  // ==================== WearNTear_IsUnderWater ====================

  [Test]
  public void WearNTear_IsUnderWater_UsesWaterZoneServiceRegistry_AndRespectsGuards()
  {
    var method = GetPatchMethod("WearNTear_IsUnderWater");
    var (go, wnt, _, _) = CreateWearNTear("HullPiece");
    var pos = new Vector3(12f, 25f, -8f);
    go.transform.position = pos;

    var service = Substitute.For<IWaterZoneService>();
    WaterZoneServiceRegistry.Register(service);

    // __result == false -> short-circuits without calling service
    var argsFalse = new object[] { wnt, false };
    method.Invoke(null, argsFalse);
    Assert.That((bool)argsFalse[1], Is.False);
    service.DidNotReceive().IsPositionInDryWaterZone(Arg.Any<Vector3>());

    // __instance == null -> short-circuits without calling service
    var argsNull = new object?[] { null, true };
    method.Invoke(null, argsNull);
    Assert.That((bool)argsNull[1]!, Is.True);
    service.DidNotReceive().IsPositionInDryWaterZone(Arg.Any<Vector3>());

    // Dry zone returns false -> __result stays true
    service.IsPositionInDryWaterZone(pos).Returns(false);
    var argsWet = new object[] { wnt, true };
    method.Invoke(null, argsWet);
    Assert.That((bool)argsWet[1], Is.True);

    // Dry zone returns true -> __result becomes false
    service.IsPositionInDryWaterZone(pos).Returns(true);
    var argsDry = new object[] { wnt, true };
    method.Invoke(null, argsDry);
    Assert.That((bool)argsDry[1], Is.False);
  }

  // ==================== WearNTear_ApplyDamage & PreventDestructionOfItemWithoutInitializedRaft ====================

  [Test]
  public void WearNTear_ApplyDamage_CoversVehiclePiecesControllerAndProtectionSafetyGuards()
  {
    var method = GetPatchMethod("WearNTear_ApplyDamage");

    // 1. Vehicle root never takes wear'n'tear damage
    var (_, vehicleWnt, _, _) = CreateWearNTear($"{PrefabNames.WaterVehicleShip}(Clone)");
    Assert.That((bool)method.Invoke(null, new object[] { vehicleWnt, 10f })!, Is.False);

    // 2. Child of VehiclePiecesController takes normal damage
    var piecesGo = new GameObject("PiecesContainer");
    var piecesCtrl = (VehiclePiecesController)FormatterServices.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(piecesGo, piecesCtrl);
    var (childGo, childWnt, _, _) = CreateWearNTear("wood_wall");
    childGo.transform.SetParent(piecesGo.transform, false);
    Assert.That((bool)method.Invoke(null, new object[] { childWnt, 10f })!, Is.True);

    // 3. Orphan piece with protection disabled -> allows damage
    var (_, orphanWnt, _, orphanZdo) = CreateWearNTear("wood_floor");
    ZDOExtraData.Set(orphanZdo.m_uid, VehicleZdoVars.MBParentId, 42);
    PrefabConfig.ProtectVehiclePiecesOnErrorFromWearNTearDamage.Value = false;
    Assert.That((bool)method.Invoke(null, new object[] { orphanWnt, 10f })!, Is.True);

    // 4. Orphan piece with protection enabled but MBParentId == 0 -> allows damage
    PrefabConfig.ProtectVehiclePiecesOnErrorFromWearNTearDamage.Value = true;
    ZDOExtraData.Set(orphanZdo.m_uid, VehicleZdoVars.MBParentId, 0);
    Assert.That((bool)method.Invoke(null, new object[] { orphanWnt, 10f })!, Is.True);

    // 5. Orphan piece with MBParentId != 0 but ZdoWatchController.GetZdo == null -> allows damage
    ZDOExtraData.Set(orphanZdo.m_uid, VehicleZdoVars.MBParentId, 42);
    _zdoWatchGetZdoResult = null;
    Assert.That((bool)method.Invoke(null, new object[] { orphanWnt, 10f })!, Is.True);

    // 6. Orphan piece with MBParentId != 0 and ZDO exists -> disables WearNTear and blocks damage
    _zdoWatchGetZdoResult = CreateZdo(999u);
    orphanWnt.enabled = true;
    Assert.That((bool)method.Invoke(null, new object[] { orphanWnt, 10f })!, Is.False);
    Assert.That(orphanWnt.enabled, Is.False);
  }

  // ==================== WearNTear_AttachShip Transpiler & AttachRigidbodyMovableBase ====================

  [Test]
  public void WearNTear_AttachShip_ReplacesOnlyFirstAttachedRigidbodyGetterCall()
  {
    var transpiler = GetPatchMethod("WearNTear_AttachShip");
    var getter = AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.attachedRigidbody))!;
    var helper = GetPatchMethod("AttachRigidbodyMovableBase");

    var input = new List<CodeInstruction>
    {
      new(OpCodes.Nop),
      new(OpCodes.Callvirt, getter),
      new(OpCodes.Callvirt, getter),
      new(OpCodes.Ret)
    };

    var output = ((IEnumerable<CodeInstruction>)transpiler.Invoke(null, new object[] { input })!).ToList();

    Assert.That(output, Has.Count.EqualTo(4));
    Assert.That(output[1].opcode, Is.EqualTo(OpCodes.Call));
    Assert.That(output[1].operand, Is.EqualTo(helper));
    Assert.That(output[2].opcode, Is.EqualTo(OpCodes.Callvirt));
    Assert.That(output[2].operand, Is.EqualTo(getter));

    // Input with no matching call stays unchanged
    var noMatch = new List<CodeInstruction> { new(OpCodes.Nop), new(OpCodes.Ret) };
    var noMatchOut = ((IEnumerable<CodeInstruction>)transpiler.Invoke(null, new object[] { noMatch })!).ToList();
    Assert.That(noMatchOut, Has.Count.EqualTo(2));
    Assert.That(noMatchOut[0].opcode, Is.EqualTo(OpCodes.Nop));
  }

  [Test]
  public void AttachRigidbodyMovableBase_FiltersOutNullAndVehiclePiecesRigidbodies()
  {
    var helper = GetPatchMethod("AttachRigidbodyMovableBase");

    var colGo = new GameObject("Col");
    var col = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(colGo, col);

    // Null rigidbody -> null
    ColliderAttachedBodies[col] = null;
    Assert.That(helper.Invoke(null, new object[] { col }), Is.Null);

    // VehiclePiecesController rigidbody -> null
    var vehicleGo = new GameObject("VehicleBody");
    var vehicleRb = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(vehicleGo, vehicleRb);
    var piecesCtrl = (VehiclePiecesController)FormatterServices.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(vehicleGo, piecesCtrl);
    ColliderAttachedBodies[col] = vehicleRb;
    Assert.That(helper.Invoke(null, new object[] { col }), Is.Null);

    // Normal rigidbody -> returned as-is
    var normalGo = new GameObject("NormalBody");
    var normalRb = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(normalGo, normalRb);
    ColliderAttachedBodies[col] = normalRb;
    Assert.That(helper.Invoke(null, new object[] { col }), Is.SameAs(normalRb));
  }

  // ==================== UpdateSupport ====================

  [Test]
  public void UpdateSupport_SetsFullSupportForPieceActivatorHost_AndRespectsGuards()
  {
    var updateSupport = GetPatchMethod("UpdateSupport");

    // 1. Disabled WearNTear -> false
    var (go, wnt, _, zdo) = CreateWearNTear("Piece");
    wnt.enabled = false;
    Assert.That((bool)updateSupport.Invoke(null, new object[] { wnt })!, Is.False);

    // 2. Enabled without IPieceActivatorHost -> true (run vanilla)
    wnt.enabled = true;
    Assert.That((bool)updateSupport.Invoke(null, new object[] { wnt })!, Is.True);

    // 3. Enabled under IPieceActivatorHost with m_support != 1500 -> writes ZDO & forces flags
    var hostGo = new GameObject("ActivatorHost");
    hostGo.AddComponent<TestPieceActivatorHostBehaviour>();
    go.transform.SetParent(hostGo.transform, false);
    WearNTearSupportField.SetValue(wnt, 10f);
    WearNTearSupportsField.SetValue(wnt, false);
    WearNTearNoSupportWearField.SetValue(wnt, false);

    Assert.That((bool)updateSupport.Invoke(null, new object[] { wnt })!, Is.False);
    Assert.That((float)WearNTearSupportField.GetValue(wnt)!, Is.EqualTo(1500f));
    Assert.That((bool)WearNTearSupportsField.GetValue(wnt)!, Is.True);
    Assert.That((bool)WearNTearNoSupportWearField.GetValue(wnt)!, Is.True);
    Assert.That(zdo.GetFloat(ZDOVars.s_support, 0f), Is.EqualTo(1500f));

    // 4. Already at 1500f -> leaves ZDO alone and keeps flags
    ZDOExtraData.Set(zdo.m_uid, ZDOVars.s_support, 99f);
    Assert.That((bool)updateSupport.Invoke(null, new object[] { wnt })!, Is.False);
    Assert.That(zdo.GetFloat(ZDOVars.s_support, 0f), Is.EqualTo(99f));

    // 5. Missing ZNetView -> still sets local fields without throwing
    WearNTearNViewField.SetValue(wnt, null);
    WearNTearSupportField.SetValue(wnt, 5f);
    Assert.That((bool)updateSupport.Invoke(null, new object[] { wnt })!, Is.False);
    Assert.That((float)WearNTearSupportField.GetValue(wnt)!, Is.EqualTo(1500f));
  }
}
