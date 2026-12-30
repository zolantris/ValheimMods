using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Patches;
using ValheimVehicles.Shared.Constants;
using ZdoWatcher;

namespace ValheimVehicles.Tests.Patches;

[TestFixture]
[NonParallelizable]
public class PlantablePatchTests
{
  private static readonly FieldInfo ZdoWatchInstanceField =
    typeof(ZdoWatchController).GetField("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoManInstanceField =
    AccessTools.Field(typeof(ZDOMan), "s_instance") ?? AccessTools.Field(typeof(ZDOMan), "m_instance")!;
  private static readonly FieldInfo ZNetInstanceField =
    AccessTools.Field(typeof(ZNet), "m_instance")!;
  private static readonly FieldInfo PlayerPlacementGhostField =
    AccessTools.Field(typeof(Player), "m_placementGhost")!;
  private static readonly FieldInfo PlayerPlacementStatusField =
    AccessTools.Field(typeof(Player), "m_placementStatus")!;
  private static readonly FieldInfo PlantNViewField =
    AccessTools.Field(typeof(Plant), "m_nview")!;
  private static readonly FieldInfo PlantStatusField =
    AccessTools.Field(typeof(Plant), "m_status")!;
  private static readonly FieldInfo PlantSpawnTimeField =
    AccessTools.Field(typeof(Plant), "m_spawnTime")!;
  private static readonly FieldInfo PlantRoofMaskField =
    AccessTools.Field(typeof(Plant), "m_roofMask")!;
  private static readonly FieldInfo ZNetViewZdoField =
    AccessTools.Field(typeof(ZNetView), "m_zdo")!;
  private static readonly FieldInfo CultivatableIsCultivatableField =
    AccessTools.Field(typeof(CultivatableComponent), "isCultivatable")
    ?? AccessTools.Field(typeof(CultivatableComponent), "<isCultivatable>k__BackingField")!;

  private static readonly Dictionary<int, GameObject> WatchGameObjects = new();
  private static readonly Dictionary<ZDOID, int> PersistentIdsByZdo = new();
  private static readonly Dictionary<Renderer, Material?> RendererSharedMaterials = new();
  private static readonly Dictionary<Renderer, MaterialPropertyBlock?> RendererPropertyBlocks = new();
  private static readonly Dictionary<MaterialPropertyBlock, Dictionary<int, Color>> BlockColors = new();
  private static readonly List<string> ZLogWarnings = new();
  private static readonly List<string> ZLogInfos = new();
  private static readonly List<ZDO> CreatedZdos = new();

  private static bool _raycast4Result;
  private static int _lastRaycast4Mask;
  private static bool _pieceRayTestResult;
  private static Piece? _pieceRayTestHoverPiece;
  private static int _nextPersistentId = 500;
  private static int _nextBlockId = 1;
  private static bool _throwInGetParentId;
  private static bool _throwInAddNewChild;
  private static int _getMaskCalls;
  private static int _zdoSetCalls;
  private static bool _plantIsOwner = true;
  private static double _plantTimeSincePlanted = 100.0;
  private static float _plantGrowTime = 1800.0f;
  private static Plant.Status _plantStatusValue = Plant.Status.Healthy;
  private static int _emissionColorId = 777;

  private UnityTestHarness _unity = null!;
  private UnityMathAndHierarchyModule _math = null!;
  private Harmony _harmony = null!;

  private ZdoWatchController? _prevZdoWatch;
  private object? _prevZdoMan;
  private object? _prevZNet;
  private Player? _prevLocalPlayer;
  private int _prevRoofMask;
#if DEBUG
  private bool _prevAllowNearInstantGrowTime;
  private bool _prevEnablePlantUpdateDebugLogging;
#endif

  private sealed class TestPieceControllerBehaviour : MonoBehaviour, IPieceController
  {
    public IPieceController Inner = Substitute.For<IPieceController>();
    public Transform? ParentTarget;
    public List<ZNetView> AddedNewPieces = new();

    public string ComponentName => Inner.ComponentName;
    public int GetPieceCount() => Inner.GetPieceCount();
    public bool CanRaycastHitPiece() => Inner.CanRaycastHitPiece();
    public bool CanDestroy() => Inner.CanDestroy();
    public void AddPiece(ZNetView nv, bool isNew = false) => Inner.AddPiece(nv, isNew);
    public void AddNewPiece(ZNetView nv)
    {
      Inner.AddNewPiece(nv);
      AddedNewPieces.Add(nv);
      if (ParentTarget != null && nv != null)
      {
        nv.transform.SetParent(ParentTarget, worldPositionStays: true);
      }
    }
    public void AddTempUtilityPiece(ZNetView nv, bool isNew = false) => Inner.AddTempUtilityPiece(nv, isNew);
    public void AddTempUtilityPiece(GameObject prefab, bool isNew = false) => Inner.AddTempUtilityPiece(prefab, isNew);
    public void DestroyPiece(WearNTear wnt) => Inner.DestroyPiece(wnt);
    public void RemovePiece(ZNetView nv) => Inner.RemovePiece(nv);
    public void TrySetPieceToParent(ZNetView netView) => Inner.TrySetPieceToParent(netView);
    public void TrySetPieceToParent(GameObject netView, bool isForced = false) => Inner.TrySetPieceToParent(netView, isForced);
    public bool CanPlacePiece(ZNetView? nv) => Inner.CanPlacePiece(nv);
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _math = new UnityMathAndHierarchyModule();
    _unity.UseModule(_math);
    _harmony = new Harmony($"com.valheimvehicles.tests.plantablepatch.{Guid.NewGuid():N}");

    _prevZdoWatch = (ZdoWatchController?)ZdoWatchInstanceField.GetValue(null);
    _prevZdoMan = ZdoManInstanceField.GetValue(null);
    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevLocalPlayer = Player.m_localPlayer;
    _prevRoofMask = (int)PlantRoofMaskField.GetValue(null)!;
#if DEBUG
    _prevAllowNearInstantGrowTime = Plantable_Patch.AllowNearInstantGrowTime;
    _prevEnablePlantUpdateDebugLogging = Plantable_Patch.EnablePlantUpdateDebugLogging;
#endif

    ResetStubState();
    PlantRoofMaskField.SetValue(null, 0);

    var fakeWatch = (ZdoWatchController)RuntimeHelpers.GetUninitializedObject(typeof(ZdoWatchController));
    ZdoWatchInstanceField.SetValue(null, fakeWatch);

    var fakeZNet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    ZNetInstanceField.SetValue(null, fakeZNet);

    var fakeZdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    AccessTools.Field(typeof(ZDOMan), "m_sessionID")?.SetValue(fakeZdoMan, 77L);
    AccessTools.Field(typeof(ZDOMan), "m_clientChangeQueue")?.SetValue(fakeZdoMan, new HashSet<ZDOID>());
    AccessTools.Field(typeof(ZDOMan), "m_objectsByID")?.SetValue(fakeZdoMan, new Dictionary<ZDOID, ZDO>());
    ZdoManInstanceField.SetValue(null, fakeZdoMan);

    ApplyStubPatches();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    ResetStubState();

    foreach (var zdo in CreatedZdos)
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { /* ignore cleanup */ }
    }
    CreatedZdos.Clear();

    ZdoWatchInstanceField.SetValue(null, _prevZdoWatch);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);
    ZNetInstanceField.SetValue(null, _prevZNet);
    Player.m_localPlayer = _prevLocalPlayer;
    PlantRoofMaskField.SetValue(null, _prevRoofMask);
#if DEBUG
    Plantable_Patch.AllowNearInstantGrowTime = _prevAllowNearInstantGrowTime;
    Plantable_Patch.EnablePlantUpdateDebugLogging = _prevEnablePlantUpdateDebugLogging;
#endif

    _math.Reset();
    _unity.Dispose();
  }

  private static void ResetStubState()
  {
    WatchGameObjects.Clear();
    PersistentIdsByZdo.Clear();
    RendererSharedMaterials.Clear();
    RendererPropertyBlocks.Clear();
    BlockColors.Clear();
    ZLogWarnings.Clear();
    ZLogInfos.Clear();

    _raycast4Result = false;
    _lastRaycast4Mask = 0;
    _pieceRayTestResult = false;
    _pieceRayTestHoverPiece = null;
    _nextPersistentId = 500;
    _nextBlockId = 1;
    _throwInGetParentId = false;
    _throwInAddNewChild = false;
    _getMaskCalls = 0;
    _zdoSetCalls = 0;
    _plantIsOwner = true;
    _plantTimeSincePlanted = 100.0;
    _plantGrowTime = 1800.0f;
    _plantStatusValue = Plant.Status.Healthy;
  }

  private void ApplyStubPatches()
  {
    PatchPrefix(AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetGameObject), new[] { typeof(int) }),
      nameof(ZdoWatch_GetGameObject_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetOrCreatePersistentID), new[] { typeof(ZDO) }),
      nameof(ZdoWatch_GetOrCreatePersistentId_Prefix));
    PatchPrefix(AccessTools.Method(typeof(CultivatableComponent), nameof(CultivatableComponent.GetParentID), new[] { typeof(ZNetView) }),
      nameof(Cultivatable_GetParentID_Prefix));
    PatchPrefix(AccessTools.Method(typeof(CultivatableComponent), nameof(CultivatableComponent.AddNewChild), new[] { typeof(int), typeof(ZNetView) }),
      nameof(Cultivatable_AddNewChild_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZLog), nameof(ZLog.LogWarning), new[] { typeof(object) }),
      nameof(ZLog_LogWarning_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZLog), nameof(ZLog.Log), new[] { typeof(object) }),
      nameof(ZLog_Log_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)),
      nameof(ZNetView_IsOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Player), "PieceRayTest"),
      nameof(Player_PieceRayTest_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Plant), "TimeSincePlanted"),
      nameof(Plant_TimeSincePlanted_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Plant), "GetGrowTime"),
      nameof(Plant_GetGrowTime_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Plant), nameof(Plant.GetStatus)),
      nameof(Plant_GetStatus_Prefix));

    PatchStrip(AccessTools.Method(typeof(Physics), nameof(Physics.Raycast),
      new[] { typeof(Vector3), typeof(Vector3), typeof(float), typeof(int) }),
      nameof(Physics_Raycast4_Prefix));
    PatchStrip(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.GetMask), new[] { typeof(string[]) }),
      nameof(LayerMask_GetMask_Prefix));
    PatchStrip(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterial)),
      nameof(Renderer_GetSharedMaterial_Prefix));
    PatchStrip(AccessTools.Method(typeof(Renderer), nameof(Renderer.GetPropertyBlock), new[] { typeof(MaterialPropertyBlock) }),
      nameof(Renderer_GetPropertyBlock_Prefix));
    PatchStrip(AccessTools.Method(typeof(Renderer), nameof(Renderer.SetPropertyBlock), new[] { typeof(MaterialPropertyBlock) }),
      nameof(Renderer_SetPropertyBlock_Prefix));
    PatchStrip(AccessTools.Method(typeof(MaterialPropertyBlock), "CreateImpl"),
      nameof(Mpb_CreateImpl_Prefix));
    PatchStrip(AccessTools.Method(typeof(MaterialPropertyBlock), "DestroyImpl"),
      nameof(Skip_Prefix));
    PatchStrip(AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetColor), new[] { typeof(int), typeof(Color) }),
      nameof(Mpb_SetColor_Prefix));
    PatchStrip(AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetColor), new[] { typeof(string), typeof(Color) }),
      nameof(Mpb_SetColorByName_Prefix));
    PatchStrip(AccessTools.Method(typeof(Shader), nameof(Shader.PropertyToID), new[] { typeof(string) }),
      nameof(Shader_PropertyToId_Prefix));
    PatchPrefix(AccessTools.Method(typeof(CultivatableComponent), "Awake"), nameof(Skip_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(Skip_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Plant), "Awake"), nameof(Skip_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Pickable), "Awake"), nameof(Skip_Prefix));
    PatchPrefix(AccessTools.Method(typeof(StaticPhysics), "Awake"), nameof(Skip_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), "SetDirtySector"), nameof(Skip_Prefix));
  }

  private void PatchPrefix(MethodBase? target, string handlerName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(PlantablePatchTests), handlerName));
  }

  private void PatchStrip(MethodBase? target, string handlerName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(PlantablePatchTests), handlerName),
      transpiler: new HarmonyMethod(typeof(PlantablePatchTests), nameof(StripOriginalBody)));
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

  private static bool Skip_Prefix() => false;

  private static bool ZdoWatch_GetGameObject_Prefix(int id, ref GameObject? __result)
  {
    __result = WatchGameObjects.TryGetValue(id, out var go) ? go : null;
    return false;
  }

  private static bool ZdoWatch_GetOrCreatePersistentId_Prefix(ZDO zdo, ref int __result)
  {
    if (!PersistentIdsByZdo.TryGetValue(zdo.m_uid, out var id))
    {
      id = ++_nextPersistentId;
      PersistentIdsByZdo[zdo.m_uid] = id;
    }
    __result = id;
    return false;
  }

  private static bool Cultivatable_GetParentID_Prefix()
  {
    if (_throwInGetParentId) throw new InvalidOperationException("GetParentID boom");
    return true;
  }

  private static bool Cultivatable_AddNewChild_Prefix()
  {
    _zdoSetCalls++;
    if (_throwInAddNewChild) throw new InvalidOperationException("AddNewChild boom");
    return true;
  }

  private static bool ZLog_LogWarning_Prefix(object o)
  {
    ZLogWarnings.Add(o?.ToString() ?? string.Empty);
    return false;
  }

  private static bool ZLog_Log_Prefix(object o)
  {
    ZLogInfos.Add(o?.ToString() ?? string.Empty);
    return false;
  }

  private static bool ZNetView_IsOwner_Prefix(ref bool __result)
  {
    __result = _plantIsOwner;
    return false;
  }

  private static bool Player_PieceRayTest_Prefix(
    out Vector3 point,
    out Vector3 normal,
    out Piece? piece,
    out Heightmap? heightmap,
    out Collider? waterSurface,
    ref bool __result)
  {
    point = Vector3.zero;
    normal = Vector3.up;
    piece = _pieceRayTestHoverPiece;
    heightmap = null;
    waterSurface = null;
    __result = _pieceRayTestResult;
    return false;
  }

  private static bool Plant_TimeSincePlanted_Prefix(ref double __result)
  {
    __result = _plantTimeSincePlanted;
    return false;
  }

  private static bool Plant_GetGrowTime_Prefix(ref float __result)
  {
    __result = _plantGrowTime;
    return false;
  }

  private static bool Plant_GetStatus_Prefix(ref Plant.Status __result)
  {
    __result = _plantStatusValue;
    return false;
  }

  private static bool Physics_Raycast4_Prefix(Vector3 origin, Vector3 direction, float maxDistance, int layerMask, ref bool __result)
  {
    _lastRaycast4Mask = layerMask;
    __result = _raycast4Result;
    return false;
  }

  private static bool LayerMask_GetMask_Prefix(string[] layerNames, ref int __result)
  {
    _getMaskCalls++;
    __result = 1 << 10;
    return false;
  }

  private static bool Renderer_GetSharedMaterial_Prefix(Renderer __instance, ref Material? __result)
  {
    __result = RendererSharedMaterials.TryGetValue(__instance, out var mat) ? mat : null;
    return false;
  }

  private static bool Renderer_GetPropertyBlock_Prefix(Renderer __instance, MaterialPropertyBlock properties)
  {
    return false;
  }

  private static bool Renderer_SetPropertyBlock_Prefix(Renderer __instance, MaterialPropertyBlock? properties)
  {
    RendererPropertyBlocks[__instance] = properties;
    return false;
  }

  private static bool Mpb_CreateImpl_Prefix(ref IntPtr __result)
  {
    __result = new IntPtr(++_nextBlockId);
    return false;
  }

  private static bool Mpb_SetColor_Prefix(MaterialPropertyBlock __instance, int nameID, Color value)
  {
    if (!BlockColors.TryGetValue(__instance, out var map))
    {
      map = new Dictionary<int, Color>();
      BlockColors[__instance] = map;
    }
    map[nameID] = value;
    return false;
  }

  private static bool Mpb_SetColorByName_Prefix(MaterialPropertyBlock __instance, string name, Color value)
  {
    var id = string.Equals(name, "_EmissionColor", StringComparison.Ordinal) ? _emissionColorId : 1;
    return Mpb_SetColor_Prefix(__instance, id, value);
  }

  private static bool Shader_PropertyToId_Prefix(string name, ref int __result)
  {
    __result = string.Equals(name, "_EmissionColor", StringComparison.Ordinal) ? _emissionColorId : 1;
    return false;
  }

  private ZDO CreateZdo(uint id)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(77L, id);
    zdo.SetOwner(77L);
    CreatedZdos.Add(zdo);
    return zdo;
  }

  private ZNetView AttachZNetView(GameObject go, ZDO? zdo)
  {
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(go, nv);
    ZNetViewZdoField.SetValue(nv, zdo);
    return nv;
  }

  private Plant AttachPlant(GameObject go, ZNetView? nv)
  {
    var plant = (Plant)RuntimeHelpers.GetUninitializedObject(typeof(Plant));
    _unity.Registry.RegisterComponent(go, plant);
    PlantNViewField.SetValue(plant, nv);
    return plant;
  }

  private CultivatableComponent AttachCultivatable(GameObject go, bool isCultivatable)
  {
    var cul = (CultivatableComponent)RuntimeHelpers.GetUninitializedObject(typeof(CultivatableComponent));
    _unity.Registry.RegisterComponent(go, cul);
    CultivatableIsCultivatableField.SetValue(cul, isCultivatable);
    return cul;
  }

  private (GameObject VehicleGo, TestPieceControllerBehaviour Controller, Transform PiecesContainer, GameObject DirtFloorGo, int DirtFloorId)
    CreateVehicleWithDirtFloor(int dirtFloorId = 42)
  {
    var vehicleGo = new GameObject("Vehicle");
    var controller = vehicleGo.AddComponent<TestPieceControllerBehaviour>();
    var piecesContainer = new GameObject("VehiclePieces").transform;
    piecesContainer.SetParent(vehicleGo.transform, false);
    controller.ParentTarget = piecesContainer;

    var dirtFloorGo = new GameObject("MBDirtFloor_2x2");
    dirtFloorGo.transform.SetParent(piecesContainer, false);
    AttachCultivatable(dirtFloorGo, isCultivatable: true);
    WatchGameObjects[dirtFloorId] = dirtFloorGo;

    return (vehicleGo, controller, piecesContainer, dirtFloorGo, dirtFloorId);
  }

  // ==================== Plant.Grow Regression & Parenting Tests ====================

  [Test]
  public void PlantGrow_OnVehicleDirtFloor_ParentsUnparentedGrownCropAndLinksCultivatableChild()
  {
    var (_, controller, piecesContainer, _, dirtFloorId) = CreateVehicleWithDirtFloor(42);

    var saplingGo = new GameObject("sapling_carrot");
    saplingGo.transform.SetParent(piecesContainer, false);
    var saplingZdo = CreateZdo(1u);
    saplingZdo.Set(VehicleZdoVars.MBCultivatableParentIdHash, dirtFloorId);
    var saplingNv = AttachZNetView(saplingGo, saplingZdo);
    var sapling = AttachPlant(saplingGo, saplingNv);

    // Prefix captures both the dirt floor ID and the owning IPieceController before Plant.Grow destroys the sapling.
    Plantable_Patch.Plant_Grow_Prefix(sapling, out var state);
    Assert.That(state.CultivatableParentId, Is.EqualTo(dirtFloorId));
    Assert.That(state.PieceController, Is.SameAs(controller));

    // Simulate Plant.Grow destroying the sapling and instantiating Pickable_Carrot with NO parent.
    UnityEngine.Object.DestroyImmediate(saplingGo);
    var grownCarrotGo = new GameObject("Pickable_Carrot(Clone)");
    var grownZdo = CreateZdo(2u);
    var grownNv = AttachZNetView(grownCarrotGo, grownZdo);
    _unity.Registry.RegisterComponent(grownCarrotGo, (Pickable)RuntimeHelpers.GetUninitializedObject(typeof(Pickable)));
    var staticPhysics = (StaticPhysics)RuntimeHelpers.GetUninitializedObject(typeof(StaticPhysics));
    _unity.Registry.RegisterComponent(grownCarrotGo, staticPhysics);
    Assert.That(grownCarrotGo.transform.parent, Is.Null);

    Plantable_Patch.Plant_Grow_Postfix(sapling, grownCarrotGo, state);

    Assert.That(grownZdo.GetInt(VehicleZdoVars.MBCultivatableParentIdHash), Is.EqualTo(dirtFloorId));
    Assert.That(grownCarrotGo.transform.parent, Is.SameAs(piecesContainer));
    Assert.That(controller.AddedNewPieces, Is.EqualTo(new[] { grownNv }));
    controller.Inner.Received(1).AddNewPiece(grownNv);
    Assert.That(grownCarrotGo.GetComponent<StaticPhysics>() == null, Is.True);
  }

  [Test]
  public void PlantGrow_WhenSaplingIsUnparented_ResolvesControllerFromOwningDirtFloor()
  {
    var (_, controller, piecesContainer, _, dirtFloorId) = CreateVehicleWithDirtFloor(55);

    var saplingGo = new GameObject("sapling_carrot_unparented");
    var saplingZdo = CreateZdo(3u);
    saplingZdo.Set(VehicleZdoVars.MBCultivatableParentIdHash, dirtFloorId);
    var saplingNv = AttachZNetView(saplingGo, saplingZdo);
    var sapling = AttachPlant(saplingGo, saplingNv);

    Plantable_Patch.Plant_Grow_Prefix(sapling, out var state);
    Assert.That(state.CultivatableParentId, Is.EqualTo(dirtFloorId));
    Assert.That(state.PieceController, Is.SameAs(controller));

    var grownCarrotGo = new GameObject("Pickable_Carrot(Clone)");
    var grownNv = AttachZNetView(grownCarrotGo, CreateZdo(4u));

    Plantable_Patch.Plant_Grow_Postfix(sapling, grownCarrotGo, state);

    Assert.That(grownCarrotGo.transform.parent, Is.SameAs(piecesContainer));
    controller.Inner.Received(1).AddNewPiece(grownNv);
  }

  [Test]
  public void PlantGrow_WildPlantEvenUnderVehicleHierarchy_NeverParentsToVehicle()
  {
    var (_, controller, piecesContainer, _, _) = CreateVehicleWithDirtFloor(60);

    var wildPlantGo = new GameObject("wild_raspberry");
    wildPlantGo.transform.SetParent(piecesContainer, false);
    var wildZdo = CreateZdo(5u); // MBCultivatableParentIdHash == 0
    var wildNv = AttachZNetView(wildPlantGo, wildZdo);
    var wildPlant = AttachPlant(wildPlantGo, wildNv);

    Plantable_Patch.Plant_Grow_Prefix(wildPlant, out var state);
    Assert.That(state.CultivatableParentId, Is.EqualTo(0));
    Assert.That(state.PieceController, Is.Null);

    var grownWildGo = new GameObject("Pickable_Raspberry");
    AttachZNetView(grownWildGo, CreateZdo(6u));

    Plantable_Patch.Plant_Grow_Postfix(wildPlant, grownWildGo, state);

    Assert.That(grownWildGo.transform.parent, Is.Null);
    Assert.That(_zdoSetCalls, Is.EqualTo(0));
    controller.Inner.DidNotReceiveWithAnyArgs().AddNewPiece(default!);
  }

  [Test]
  public void PlantGrow_OnGroundDirtFloorWithoutVehicle_LinksCultivatableOnly()
  {
    var dirtFloorId = 71;
    var groundDirtGo = new GameObject("GroundDirtFloor");
    AttachCultivatable(groundDirtGo, isCultivatable: true);
    WatchGameObjects[dirtFloorId] = groundDirtGo;

    var saplingGo = new GameObject("sapling_turnip");
    var saplingZdo = CreateZdo(7u);
    saplingZdo.Set(VehicleZdoVars.MBCultivatableParentIdHash, dirtFloorId);
    var saplingNv = AttachZNetView(saplingGo, saplingZdo);
    var sapling = AttachPlant(saplingGo, saplingNv);

    Plantable_Patch.Plant_Grow_Prefix(sapling, out var state);
    Assert.That(state.CultivatableParentId, Is.EqualTo(dirtFloorId));
    Assert.That(state.PieceController, Is.Null);

    var grownGo = new GameObject("Pickable_Turnip");
    var grownZdo = CreateZdo(8u);
    AttachZNetView(grownGo, grownZdo);

    Plantable_Patch.Plant_Grow_Postfix(sapling, grownGo, state);

    Assert.That(grownZdo.GetInt(VehicleZdoVars.MBCultivatableParentIdHash), Is.EqualTo(dirtFloorId));
    Assert.That(grownGo.transform.parent, Is.Null);
  }

  [Test]
  public void ResolveDirtFloorPieceController_FallbackRejectsMissingWatcherMissingObjectOrNonDirtFloor()
  {
    Assert.That(Plantable_Patch.ResolveDirtFloorPieceController(null!, 0), Is.Null);

    // Watcher is null
    var savedWatch = ZdoWatchInstanceField.GetValue(null);
    ZdoWatchInstanceField.SetValue(null, null);
    Assert.That(Plantable_Patch.ResolveDirtFloorPieceController(null!, 99), Is.Null);
    ZdoWatchInstanceField.SetValue(null, savedWatch);

    // GameObject not found
    Assert.That(Plantable_Patch.ResolveDirtFloorPieceController(null!, 999), Is.Null);

    // GameObject exists under vehicle controller, but is NOT a CultivatableComponent (e.g. wood wall / rock)
    var vehicleGo = new GameObject("Vehicle");
    vehicleGo.AddComponent<TestPieceControllerBehaviour>();
    var nonDirtGo = new GameObject("wood_wall");
    nonDirtGo.transform.SetParent(vehicleGo.transform, false);
    WatchGameObjects[88] = nonDirtGo;
    Assert.That(Plantable_Patch.ResolveDirtFloorPieceController(null!, 88), Is.Null);
  }

  [Test]
  public void IsLivePieceController_HandlesNullDestroyedUnityObjectAndNonUnityMock()
  {
    Assert.That(Plantable_Patch.IsLivePieceController(null), Is.False);
    Assert.That(Plantable_Patch.IsLivePieceController(Substitute.For<IPieceController>()), Is.True);

    var vehicleGo = new GameObject("DestroyedVehicle");
    var controller = vehicleGo.AddComponent<TestPieceControllerBehaviour>();
    Assert.That(Plantable_Patch.IsLivePieceController(controller), Is.True);

    UnityEngine.Object.DestroyImmediate(vehicleGo);
    Assert.That(Plantable_Patch.IsLivePieceController(controller), Is.False);

    // Postfix skips AddNewPiece if controller was destroyed between Prefix and Postfix
    var grownGo = new GameObject("Pickable_Onion");
    var grownZdo = CreateZdo(9u);
    AttachZNetView(grownGo, grownZdo);
    var state = new Plantable_Patch.PlantGrowState
    {
      CultivatableParentId = 42,
      PieceController = controller
    };
    Plantable_Patch.Plant_Grow_Postfix(null!, grownGo, state);
    Assert.That(grownZdo.GetInt(VehicleZdoVars.MBCultivatableParentIdHash), Is.EqualTo(42));
    controller.Inner.DidNotReceiveWithAnyArgs().AddNewPiece(default!);
  }

  [Test]
  public void PlantGrow_GuardsNullsMissingZNetViewAndLogsExceptions()
  {
    Plantable_Patch.Plant_Grow_Prefix(null!, out var state);
    Assert.That(state.CultivatableParentId, Is.EqualTo(0));

    var noNvGo = new GameObject("no_nv");
    var noNvPlant = AttachPlant(noNvGo, null);
    Plantable_Patch.Plant_Grow_Prefix(noNvPlant, out state);
    Assert.That(state.CultivatableParentId, Is.EqualTo(0));

    var noZdoGo = new GameObject("no_zdo");
    var noZdoPlant = AttachPlant(noZdoGo, AttachZNetView(noZdoGo, null));
    Plantable_Patch.Plant_Grow_Prefix(noZdoPlant, out state);
    Assert.That(state.CultivatableParentId, Is.EqualTo(0));

    // Exception in Prefix is caught and logged
    var errGo = new GameObject("err_plant");
    var errZdo = CreateZdo(10u);
    var errPlant = AttachPlant(errGo, AttachZNetView(errGo, errZdo));
    _throwInGetParentId = true;
    Plantable_Patch.Plant_Grow_Prefix(errPlant, out state);
    _throwInGetParentId = false;
    Assert.That(ZLogWarnings, Has.Some.Contains("Grow_Prefix"));

    // Postfix guards null result, zero parent id, missing ZNetView, null m_zdo
    Plantable_Patch.Plant_Grow_Postfix(null!, null!, new Plantable_Patch.PlantGrowState { CultivatableParentId = 1 });
    Plantable_Patch.Plant_Grow_Postfix(null!, new GameObject("zero"), default);
    Plantable_Patch.Plant_Grow_Postfix(null!, new GameObject("no_nv_res"), new Plantable_Patch.PlantGrowState { CultivatableParentId = 1 });
    var noZdoRes = new GameObject("no_zdo_res");
    AttachZNetView(noZdoRes, null);
    Plantable_Patch.Plant_Grow_Postfix(null!, noZdoRes, new Plantable_Patch.PlantGrowState { CultivatableParentId = 1 });

    // Exception in Postfix is caught and logged
    var errRes = new GameObject("err_res");
    AttachZNetView(errRes, CreateZdo(11u));
    _throwInAddNewChild = true;
    Plantable_Patch.Plant_Grow_Postfix(null!, errRes, new Plantable_Patch.PlantGrowState { CultivatableParentId = 1 });
    _throwInAddNewChild = false;
    Assert.That(ZLogWarnings, Has.Some.Contains("Failed to setup grown plant"));
  }

  // ==================== Placement Ghost, Roof, Health, GrowSpace ====================

  [Test]
  public void UpdatePlacementGhost_Postfix_AndVisuals_HandleValidAndInvalidStates()
  {
    Plantable_Patch.UpdatePlacementGhost_Postfix(null!);
    Plantable_Patch.UpdatePlacementGhostVisuals(null!, true);

    var playerGo = new GameObject("Player");
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(playerGo, player);
    Player.m_localPlayer = player;

    var ghostGo = new GameObject("Ghost");
    _unity.Registry.RegisterComponent(ghostGo, (Piece)RuntimeHelpers.GetUninitializedObject(typeof(Piece)));
    var rWithMat = (MeshRenderer)RuntimeHelpers.GetUninitializedObject(typeof(MeshRenderer));
    var rNoMat = (MeshRenderer)RuntimeHelpers.GetUninitializedObject(typeof(MeshRenderer));
    var mat = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));
    _unity.Registry.RegisterComponent(ghostGo, rWithMat);
    var childNoMat = new GameObject("NoMatChild");
    childNoMat.transform.SetParent(ghostGo.transform, false);
    _unity.Registry.RegisterComponent(childNoMat, rNoMat);
    RendererSharedMaterials[rWithMat] = mat;
    RendererSharedMaterials[rNoMat] = null;

    PlayerPlacementGhostField.SetValue(player, ghostGo);
    PlayerPlacementStatusField.SetValue(player, Player.PlacementStatus.NeedCultivated);

    // Valid cultivatable piece flips status to Valid and sets green emission
    var hoverGo = new GameObject("DirtFloorHover");
    AttachCultivatable(hoverGo, isCultivatable: true);
    var hoverPiece = (Piece)RuntimeHelpers.GetUninitializedObject(typeof(Piece));
    _unity.Registry.RegisterComponent(hoverGo, hoverPiece);
    _pieceRayTestResult = true;
    _pieceRayTestHoverPiece = hoverPiece;

    Plantable_Patch.UpdatePlacementGhost_Postfix(player);
    Assert.That((Player.PlacementStatus)PlayerPlacementStatusField.GetValue(player)!, Is.EqualTo(Player.PlacementStatus.Valid));
    var block = RendererPropertyBlocks[rWithMat];
    Assert.That(block, Is.Not.Null);
    Assert.That(BlockColors[block!][_emissionColorId], Is.EqualTo(new Color(0f, 1f, 0f, 0.5f)));
    Assert.That(RendererPropertyBlocks.ContainsKey(rNoMat), Is.False);

    // Red emission path for invalid visual feedback
    Plantable_Patch.UpdatePlacementGhostVisuals(ghostGo, false);
    block = RendererPropertyBlocks[rWithMat];
    Assert.That(BlockColors[block!][_emissionColorId], Is.EqualTo(new Color(1f, 0f, 0f, 0.5f)));

    // Disabled cultivatable does not flip NeedCultivated
    CultivatableIsCultivatableField.SetValue(hoverGo.GetComponent<CultivatableComponent>(), false);
    PlayerPlacementStatusField.SetValue(player, Player.PlacementStatus.NeedCultivated);
    Plantable_Patch.UpdatePlacementGhost_Postfix(player);
    Assert.That((Player.PlacementStatus)PlayerPlacementStatusField.GetValue(player)!, Is.EqualTo(Player.PlacementStatus.NeedCultivated));
  }

  [Test]
  public void HaveRoof_InitializesMaskAndReturnsRaycastOutcome()
  {
    var dummyResult = false;
    Assert.That(Plantable_Patch.HaveRoof(null!, ref dummyResult), Is.True);

    var plantGo = new GameObject("PlantRoof");
    var plant = AttachPlant(plantGo, null);
    PlantRoofMaskField.SetValue(null, 0);

    _raycast4Result = true;
    Assert.That(Plantable_Patch.HaveRoof(plant, ref dummyResult), Is.False);
    Assert.That(dummyResult, Is.True);
    Assert.That(_getMaskCalls, Is.EqualTo(1));
    Assert.That(_lastRaycast4Mask, Is.EqualTo(1 << 10));

    _raycast4Result = false;
    Assert.That(Plantable_Patch.HaveRoof(plant, ref dummyResult), Is.False);
    Assert.That(dummyResult, Is.False);
    Assert.That(_getMaskCalls, Is.EqualTo(1));
  }

  [Test]
  public void UpdateHealth_AndHaveGrowSpace_OnlyOverridePlantsOnCultivatable()
  {
    Assert.That(Plantable_Patch.Plant_UpdateHealth(null!, 10.0), Is.True);
    var growSpace = false;
    Assert.That(Plantable_Patch.Plant_HaveGrowSpace(null!, ref growSpace), Is.True);

    var wildGo = new GameObject("Wild");
    var wildPlant = AttachPlant(wildGo, AttachZNetView(wildGo, CreateZdo(12u)));
    Assert.That(Plantable_Patch.Plant_UpdateHealth(wildPlant, 10.0), Is.True);
    Assert.That(Plantable_Patch.Plant_HaveGrowSpace(wildPlant, ref growSpace), Is.True);

    var farmedGo = new GameObject("Farmed");
    var farmedZdo = CreateZdo(13u);
    farmedZdo.Set(VehicleZdoVars.MBCultivatableParentIdHash, 42);
    var farmedPlant = AttachPlant(farmedGo, AttachZNetView(farmedGo, farmedZdo));
    PlantStatusField.SetValue(farmedPlant, Plant.Status.NoSpace);
    Assert.That(Plantable_Patch.Plant_UpdateHealth(farmedPlant, 10.0), Is.False);
    Assert.That((Plant.Status)PlantStatusField.GetValue(farmedPlant)!, Is.EqualTo(Plant.Status.Healthy));

    growSpace = false;
    Assert.That(Plantable_Patch.Plant_HaveGrowSpace(farmedPlant, ref growSpace), Is.False);
    Assert.That(growSpace, Is.True);
  }

#if DEBUG
  [Test]
  public void DebugPatches_LogAndOverrideGrowTimeAndTimeSincePlanted()
  {
    Plantable_Patch.EnablePlantUpdateDebugLogging = false;
    var farmedGo = new GameObject("FarmedDebug");
    var farmedZdo = CreateZdo(14u);
    farmedZdo.Set(VehicleZdoVars.MBCultivatableParentIdHash, 42);
    var farmedPlant = AttachPlant(farmedGo, AttachZNetView(farmedGo, farmedZdo));
    PlantSpawnTimeField.SetValue(farmedPlant, 1f);

    Plantable_Patch.Plant_SUpdate_Debug(farmedPlant, 20f, Vector2i.zero);
    Assert.That(ZLogInfos, Is.Empty);

    Plantable_Patch.EnablePlantUpdateDebugLogging = true;
    Plantable_Patch.Plant_SUpdate_Debug(null!, 20f, Vector2i.zero);
    var wildGo = new GameObject("WildDebug");
    var wildPlant = AttachPlant(wildGo, AttachZNetView(wildGo, CreateZdo(15u)));
    Plantable_Patch.Plant_SUpdate_Debug(wildPlant, 20f, Vector2i.zero);
    Assert.That(ZLogInfos, Is.Empty);

    Plantable_Patch.Plant_SUpdate_Debug(farmedPlant, 20f, Vector2i.zero);
    Assert.That(ZLogInfos, Has.Some.Contains("[Plant Debug]"));

    Plantable_Patch.AllowNearInstantGrowTime = false;
    var growTime = 0f;
    Assert.That(Plantable_Patch.Plant_GetGrowTime_Debug(farmedPlant, ref growTime), Is.True);
    var tsp = 12.0;
    Plantable_Patch.Plant_TimeSincePlanted_Debug(farmedPlant, ref tsp);
    Assert.That(tsp, Is.EqualTo(12.0));

    Plantable_Patch.AllowNearInstantGrowTime = true;
    Assert.That(Plantable_Patch.Plant_GetGrowTime_Debug(farmedPlant, ref growTime), Is.False);
    Assert.That(growTime, Is.EqualTo(11f));

    Plantable_Patch.Plant_TimeSincePlanted_Debug(null!, ref tsp);
    Plantable_Patch.Plant_TimeSincePlanted_Debug(wildPlant, ref tsp);
    Assert.That(tsp, Is.EqualTo(12.0));

    Plantable_Patch.Plant_TimeSincePlanted_Debug(farmedPlant, ref tsp);
    Assert.That(tsp, Is.EqualTo(3600.0));
  }
#endif
}
