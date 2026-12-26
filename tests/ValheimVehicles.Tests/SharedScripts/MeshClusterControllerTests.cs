using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.Rendering;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.SharedScripts;

[TestFixture]
[NonParallelizable]
public class MeshClusterControllerTests
{
  private sealed class FakeMeshState
  {
    public int SubMeshCount = 1;
    public bool IsReadable = true;
    public int VertexCount = 24;
    public IndexFormat IndexFormat = IndexFormat.UInt16;
    public readonly Dictionary<int, MeshTopology> Topologies = new();
    public CombineInstance[]? LastCombineInstances;
    public bool LastMergeSubMeshes;
    public bool LastUseMatrices;
  }

  private sealed class TestableBasePiecesController : BasePiecesController
  {
    public int FakePieceCount { get; set; }
    public override void Awake() { }
    public override int GetPieceCount() => FakePieceCount;
  }

  private static readonly FieldInfo ClusteredPiecesField =
    typeof(MeshClusterController).GetField("_clusteredPieces", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo CurrentCombinedMeshesField =
    typeof(MeshClusterController).GetField("_currentCombinedMeshes", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo RebuildCoroutineField =
    typeof(MeshClusterController).GetField("_rebuildCombinedMeshesCoroutine", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ScheduledRebuildListField =
    typeof(MeshClusterController).GetField("_scheduledRebuildGameObjects", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  private bool _prevClusteringEnabled;
  private int _prevThreshold;
  private bool _prevNonWntEnabled;
  private bool _prevOverlapHelper;
  private Action<string> _prevLogger = null!;
  private Func<GameObject?, IWearNTearStub?> _prevWntResolver = null!;

  private static readonly Dictionary<Mesh, FakeMeshState> MeshStates = new();
  private static readonly Dictionary<MeshFilter, Mesh?> MeshFilterMeshes = new();
  private static readonly Dictionary<MeshCollider, Mesh?> MeshColliderMeshes = new();
  private static readonly Dictionary<MeshCollider, bool> MeshColliderConvex = new();
  private static readonly Dictionary<Collider, bool> ColliderEnabled = new();
  private static readonly Dictionary<Renderer, Material[]?> RendererSharedMaterials = new();
  private static readonly Dictionary<LODGroup, LOD[]> LodGroups = new();
  private static readonly Dictionary<GameObject, IWearNTearStub> WntMap = new();

  [SetUp]
  public void SetUp()
  {
    _prevClusteringEnabled = MeshClusterController.IsClusteringEnabled;
    _prevThreshold = MeshClusterController.ClusterRenderingPieceThreshold;
    _prevNonWntEnabled = MeshClusterController.IsNonWearNTearMeshCombinationEnabled;
    _prevOverlapHelper = MeshClusterController.ShouldRunPieceOverlapHelper;
    _prevLogger = MeshClusterController.Logger;
    _prevWntResolver = WearNTearProviderBase.GetWearNTearComponent;

    MeshClusterController.IsClusteringEnabled = true;
    MeshClusterController.ClusterRenderingPieceThreshold = 500;
    MeshClusterController.IsNonWearNTearMeshCombinationEnabled = false;
    WearNTearProviderBase.GetWearNTearComponent = go => go != null && WntMap.TryGetValue(go, out var wnt) ? wnt : null;

    MeshStates.Clear();
    MeshFilterMeshes.Clear();
    MeshColliderMeshes.Clear();
    MeshColliderConvex.Clear();
    ColliderEnabled.Clear();
    RendererSharedMaterials.Clear();
    LodGroups.Clear();
    WntMap.Clear();

    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityRenderingHarnessModule());

    _harmony = new Harmony($"com.valheimvehicles.tests.meshcluster.{Guid.NewGuid():N}");
    PatchUnityApis();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);

    MeshClusterController.IsClusteringEnabled = _prevClusteringEnabled;
    MeshClusterController.ClusterRenderingPieceThreshold = _prevThreshold;
    MeshClusterController.IsNonWearNTearMeshCombinationEnabled = _prevNonWntEnabled;
    MeshClusterController.ShouldRunPieceOverlapHelper = _prevOverlapHelper;
    MeshClusterController.Logger = _prevLogger;
    WearNTearProviderBase.GetWearNTearComponent = _prevWntResolver;

    MeshStates.Clear();
    MeshFilterMeshes.Clear();
    MeshColliderMeshes.Clear();
    MeshColliderConvex.Clear();
    ColliderEnabled.Clear();
    RendererSharedMaterials.Clear();
    LodGroups.Clear();
    WntMap.Clear();

    _unity.Dispose();
  }

  private void PatchUnityApis()
  {
    void PatchMethod(MethodBase? target, string prefixName)
    {
      if (target != null)
      {
        _harmony.Patch(
          target,
          prefix: new HarmonyMethod(typeof(MeshClusterControllerTests), prefixName),
          transpiler: new HarmonyMethod(typeof(MeshClusterControllerTests), nameof(StripOriginalBody)));
      }
    }

    PatchMethod(AccessTools.Method(typeof(Mesh), "Internal_Create", new[] { typeof(Mesh) }), nameof(Mesh_InternalCreate));
    PatchMethod(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.subMeshCount)), nameof(Mesh_GetSubMeshCount));
    PatchMethod(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.subMeshCount)), nameof(Mesh_SetSubMeshCount));
    PatchMethod(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.isReadable)), nameof(Mesh_GetIsReadable));
    PatchMethod(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.vertexCount)), nameof(Mesh_GetVertexCount));
    PatchMethod(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.indexFormat)), nameof(Mesh_GetIndexFormat));
    PatchMethod(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.indexFormat)), nameof(Mesh_SetIndexFormat));
    PatchMethod(AccessTools.Method(typeof(Mesh), nameof(Mesh.GetTopology), new[] { typeof(int) }), nameof(Mesh_GetTopology));
    PatchMethod(
      AccessTools.Method(typeof(Mesh), nameof(Mesh.CombineMeshes), new[] { typeof(CombineInstance[]), typeof(bool), typeof(bool) }),
      nameof(Mesh_CombineMeshes3));
    PatchMethod(
      AccessTools.Method(typeof(Mesh), nameof(Mesh.CombineMeshes), new[] { typeof(CombineInstance[]), typeof(bool), typeof(bool), typeof(bool) }),
      nameof(Mesh_CombineMeshes4));

    PatchMethod(AccessTools.PropertyGetter(typeof(MeshFilter), nameof(MeshFilter.sharedMesh)), nameof(MeshFilter_GetSharedMesh));
    PatchMethod(AccessTools.PropertySetter(typeof(MeshFilter), nameof(MeshFilter.sharedMesh)), nameof(MeshFilter_SetSharedMesh));
    PatchMethod(AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(MeshCollider_GetSharedMesh));
    PatchMethod(AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(MeshCollider_SetSharedMesh));
    PatchMethod(AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.convex)), nameof(MeshCollider_GetConvex));
    PatchMethod(AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.convex)), nameof(MeshCollider_SetConvex));
    PatchMethod(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.enabled)), nameof(Collider_GetEnabled));
    PatchMethod(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.enabled)), nameof(Collider_SetEnabled));

    PatchMethod(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterials)), nameof(Renderer_GetSharedMaterials));
    PatchMethod(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sharedMaterials)), nameof(Renderer_SetSharedMaterials));

    PatchMethod(AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.localToWorldMatrix)), nameof(Transform_GetLocalToWorld));
    PatchMethod(AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.worldToLocalMatrix)), nameof(Transform_GetWorldToLocal));

    PatchMethod(AccessTools.Method(typeof(LODGroup), nameof(LODGroup.GetLODs), Type.EmptyTypes), nameof(LODGroup_GetLODs));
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
        var local = il.DeclareLocal(mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloca, local);
        yield return new CodeInstruction(OpCodes.Initobj, mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloc, local);
      }
      else
      {
        yield return new CodeInstruction(OpCodes.Ldnull);
      }
    }
    yield return new CodeInstruction(OpCodes.Ret);
  }

  private static FakeMeshState GetOrCreateMeshState(Mesh mesh)
  {
    if (!MeshStates.TryGetValue(mesh, out var state))
    {
      state = new FakeMeshState();
      MeshStates[mesh] = state;
    }
    return state;
  }

  private static bool Mesh_InternalCreate(Mesh mono)
  {
    GetOrCreateMeshState(mono);
    return false;
  }

  private static bool Mesh_GetSubMeshCount(Mesh __instance, ref int __result)
  {
    __result = GetOrCreateMeshState(__instance).SubMeshCount;
    return false;
  }

  private static bool Mesh_SetSubMeshCount(Mesh __instance, int value)
  {
    GetOrCreateMeshState(__instance).SubMeshCount = value;
    return false;
  }

  private static bool Mesh_GetIsReadable(Mesh __instance, ref bool __result)
  {
    __result = GetOrCreateMeshState(__instance).IsReadable;
    return false;
  }

  private static bool Mesh_GetVertexCount(Mesh __instance, ref int __result)
  {
    __result = GetOrCreateMeshState(__instance).VertexCount;
    return false;
  }

  private static bool Mesh_GetIndexFormat(Mesh __instance, ref IndexFormat __result)
  {
    __result = GetOrCreateMeshState(__instance).IndexFormat;
    return false;
  }

  private static bool Mesh_SetIndexFormat(Mesh __instance, IndexFormat value)
  {
    GetOrCreateMeshState(__instance).IndexFormat = value;
    return false;
  }

  private static bool Mesh_GetTopology(Mesh __instance, int submesh, ref MeshTopology __result)
  {
    var state = GetOrCreateMeshState(__instance);
    __result = state.Topologies.TryGetValue(submesh, out var topo) ? topo : MeshTopology.Triangles;
    return false;
  }

  private static bool Mesh_CombineMeshes3(Mesh __instance, CombineInstance[] combine, bool mergeSubMeshes, bool useMatrices)
  {
    var state = GetOrCreateMeshState(__instance);
    state.LastCombineInstances = combine;
    state.LastMergeSubMeshes = mergeSubMeshes;
    state.LastUseMatrices = useMatrices;
    return false;
  }

  private static bool Mesh_CombineMeshes4(Mesh __instance, CombineInstance[] combine, bool mergeSubMeshes, bool useMatrices, bool hasLightmapData)
  {
    return Mesh_CombineMeshes3(__instance, combine, mergeSubMeshes, useMatrices);
  }

  private static bool MeshFilter_GetSharedMesh(MeshFilter __instance, ref Mesh? __result)
  {
    MeshFilterMeshes.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool MeshFilter_SetSharedMesh(MeshFilter __instance, Mesh? value)
  {
    MeshFilterMeshes[__instance] = value;
    return false;
  }

  private static bool MeshCollider_GetSharedMesh(MeshCollider __instance, ref Mesh? __result)
  {
    MeshColliderMeshes.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool MeshCollider_SetSharedMesh(MeshCollider __instance, Mesh? value)
  {
    MeshColliderMeshes[__instance] = value;
    return false;
  }

  private static bool MeshCollider_GetConvex(MeshCollider __instance, ref bool __result)
  {
    __result = MeshColliderConvex.TryGetValue(__instance, out var c) && c;
    return false;
  }

  private static bool MeshCollider_SetConvex(MeshCollider __instance, bool value)
  {
    MeshColliderConvex[__instance] = value;
    return false;
  }

  private static bool Collider_GetEnabled(Collider __instance, ref bool __result)
  {
    __result = !ColliderEnabled.TryGetValue(__instance, out var e) || e;
    return false;
  }

  private static bool Collider_SetEnabled(Collider __instance, bool value)
  {
    ColliderEnabled[__instance] = value;
    return false;
  }

  private static bool Renderer_GetSharedMaterials(Renderer __instance, ref Material[] __result)
  {
    __result = RendererSharedMaterials.TryGetValue(__instance, out var mats) && mats != null
      ? mats
      : Array.Empty<Material>();
    return false;
  }

  private static bool Renderer_SetSharedMaterials(Renderer __instance, Material[] value)
  {
    RendererSharedMaterials[__instance] = value;
    return false;
  }

  private static bool Transform_GetLocalToWorld(Transform __instance, ref Matrix4x4 __result)
  {
    __result = Matrix4x4.TRS(__instance.position, __instance.rotation, __instance.localScale);
    return false;
  }

  private static bool Transform_GetWorldToLocal(Transform __instance, ref Matrix4x4 __result)
  {
    __result = Matrix4x4.TRS(__instance.position, __instance.rotation, __instance.localScale).inverse;
    return false;
  }

  private static bool LODGroup_GetLODs(LODGroup __instance, ref LOD[] __result)
  {
    __result = LodGroups.TryGetValue(__instance, out var lods) ? lods : Array.Empty<LOD>();
    return false;
  }

  private (GameObject root, MeshClusterController controller, TestableBasePiecesController pieces) CreateController(int pieceCount = 600)
  {
    var root = new GameObject("VehicleRoot");
    var pieces = root.AddComponent<TestableBasePiecesController>();
    pieces.FakePieceCount = pieceCount;
    var controller = root.AddComponent<MeshClusterController>();
    return (root, controller, pieces);
  }

  private Material CreateMaterial(string name)
  {
    var mat = (Material)FormatterServices.GetUninitializedObject(typeof(Material));
    _unity.Registry.SetName(mat, name);
    return mat;
  }

  private Mesh CreateMesh(string name, int subMeshCount = 1, bool isReadable = true, int vertexCount = 24, MeshTopology topology = MeshTopology.Triangles)
  {
    var mesh = new Mesh { name = name };
    var state = GetOrCreateMeshState(mesh);
    state.SubMeshCount = subMeshCount;
    state.IsReadable = isReadable;
    state.VertexCount = vertexCount;
    for (var i = 0; i < subMeshCount; i++)
    {
      state.Topologies[i] = topology;
    }
    return mesh;
  }

  private (GameObject go, MeshRenderer renderer, MeshFilter filter) CreateMeshObject(
    string name,
    Mesh? mesh,
    Material[]? materials,
    Transform? parent = null,
    bool active = true,
    bool rendererEnabled = true)
  {
    var go = new GameObject(name);
    if (parent != null)
    {
      go.transform.SetParent(parent, false);
    }
    var filter = go.AddComponent<MeshFilter>();
    filter.sharedMesh = mesh;
    var renderer = go.AddComponent<MeshRenderer>();
    renderer.sharedMaterials = materials ?? Array.Empty<Material>();
    renderer.enabled = rendererEnabled;
    go.SetActive(active);
    return (go, renderer, filter);
  }

  private IWearNTearStub AttachWnt(GameObject piece, GameObject? mNew = null, GameObject? mWorn = null, GameObject? mBroken = null, GameObject? mWet = null)
  {
    var wnt = Substitute.For<IWearNTearStub>();
    wnt.m_new.Returns(mNew);
    wnt.m_worn.Returns(mWorn);
    wnt.m_broken.Returns(mBroken);
    wnt.m_wet.Returns(mWet);
    WntMap[piece] = wnt;
    return wnt;
  }

  [Test]
  public void Awake_CachesBasePiecesController()
  {
    var (_, controller, pieces) = CreateController();
    Assert.That(controller.MBasePiecesController, Is.SameAs(pieces));
  }

  [Test]
  public void GenerateRegexFromList_HandlesEmptyNullAndSpecialCharacters()
  {
    Assert.That(MeshClusterController.GenerateRegexFromList(null!).IsMatch("wood_floor"), Is.False);
    Assert.That(MeshClusterController.GenerateRegexFromList(new List<string>()).IsMatch("wood_floor"), Is.False);

    var regex = MeshClusterController.GenerateRegexFromList(new List<string> { "wood.floor", "stone[1]" });
    Assert.That(regex.IsMatch("wood.floor_01"), Is.True);
    Assert.That(regex.IsMatch("woodXfloor_01"), Is.False);
    Assert.That(regex.IsMatch("stone[1]_copy"), Is.True);
    Assert.That(regex.IsMatch("prefix_wood.floor"), Is.False);
  }

  [Test]
  public void ShouldInclude_ExcludeTakesPrecedenceOverInclude()
  {
    var (_, controller, _) = CreateController();
    var include = MeshClusterController.GenerateRegexFromList(new List<string> { "Combined" });
    var exclude = MeshClusterController.GenerateRegexFromList(new List<string> { "Combined_Bad" });

    Assert.That(controller.ShouldInclude("Combined_Mesh", include, exclude), Is.True);
    Assert.That(controller.ShouldInclude("Combined_Bad", include, exclude), Is.False);
    Assert.That(controller.ShouldInclude("Plain_Mesh", include, exclude), Is.False);
  }

  [Test]
  public void GetWNTActiveComponent_PrefersWetThenWornThenBrokenThenNew()
  {
    var (_, controller, _) = CreateController();
    var mNew = new GameObject("new");
    var mWorn = new GameObject("worn");
    var mBroken = new GameObject("broken");
    var mWet = new GameObject("wet");

    var wnt = Substitute.For<IWearNTearStub>();
    wnt.m_new.Returns(mNew);
    wnt.m_worn.Returns(mWorn);
    wnt.m_broken.Returns(mBroken);
    wnt.m_wet.Returns(mWet);

    Assert.That(controller.GetWNTActiveComponent(wnt), Is.SameAs(mWet));

    mWet.SetActive(false);
    Assert.That(controller.GetWNTActiveComponent(wnt), Is.SameAs(mWorn));

    mWorn.SetActive(false);
    Assert.That(controller.GetWNTActiveComponent(wnt), Is.SameAs(mBroken));

    mBroken.SetActive(false);
    Assert.That(controller.GetWNTActiveComponent(wnt), Is.SameAs(mNew));
  }

  [Test]
  public void InitCombinedMeshParentObj_CreatesOnceOnCustomRaftLayer()
  {
    var (root, controller, _) = CreateController();

    controller.InitCombinedMeshParentObj();
    var first = controller.combinedMeshParent;
    Assert.That(first, Is.Not.Null);
    Assert.That(first.name, Is.EqualTo("ValheimVehicles_VehicleCombinedMesh"));
    Assert.That(first.layer, Is.EqualTo(LayerHelpers.CustomRaftLayer));
    Assert.That(first.transform.parent, Is.SameAs(root.transform));

    controller.InitCombinedMeshParentObj();
    Assert.That(controller.combinedMeshParent, Is.SameAs(first));
  }

  [Test]
  public void GenerateCombinedMeshes_MergesMultiMaterialAndSharedMaterialPieces_AndRestoresOnRegenerate()
  {
    var (_, controller, _) = CreateController();
    var woodMat = CreateMaterial("Wood");
    var ironMat = CreateMaterial("Iron");
    var meshDual = CreateMesh("WallMesh", subMeshCount: 2);
    var meshSingle = CreateMesh("BeamMesh", subMeshCount: 1);

    // Piece 1: 2 submeshes (Wood, Iron)
    var piece1 = new GameObject("wood_wall_1");
    piece1.transform.position = new Vector3(1f, 0f, 0f);
    var (_, ren1, _) = CreateMeshObject("new", meshDual, new[] { woodMat, ironMat }, piece1.transform);
    AttachWnt(piece1, mNew: ren1.gameObject);

    // Piece 2: shares Wood material
    var piece2 = new GameObject("wood_beam_1");
    piece2.transform.position = new Vector3(3f, 0f, 0f);
    var (_, ren2, _) = CreateMeshObject("new", meshSingle, new[] { woodMat }, piece2.transform);
    AttachWnt(piece2, mNew: ren2.gameObject);

    // Piece 3: two identical material submeshes (verifies dedup in relation maps)
    var piece3 = new GameObject("wood_double_1");
    var (_, ren3, _) = CreateMeshObject("new", meshDual, new[] { woodMat, woodMat }, piece3.transform);
    AttachWnt(piece3, mNew: ren3.gameObject);

    controller.GenerateCombinedMeshes(new[] { piece1, piece2, piece3, null! });

    Assert.That(controller._currentCombinedMeshObjects, Has.Count.EqualTo(2));
    Assert.That(controller._currentCombinedMeshObjects.ContainsKey(woodMat), Is.True);
    Assert.That(controller._currentCombinedMeshObjects.ContainsKey(ironMat), Is.True);

    var woodCombinedGo = controller._currentCombinedMeshObjects[woodMat];
    Assert.That(woodCombinedGo.name, Is.EqualTo("CombinedMesh_Wood"));
    Assert.That(woodCombinedGo.layer, Is.EqualTo(LayerHelpers.CustomRaftLayer));
    Assert.That(woodCombinedGo.transform.parent, Is.SameAs(controller.combinedMeshParent.transform));
    Assert.That(woodCombinedGo.GetComponent<MeshRenderer>().sharedMaterial, Is.SameAs(woodMat));

    var woodCombinedMesh = woodCombinedGo.GetComponent<MeshFilter>().sharedMesh;
    Assert.That(woodCombinedMesh.indexFormat, Is.EqualTo(IndexFormat.UInt32));
    Assert.That(MeshStates[woodCombinedMesh].LastCombineInstances, Has.Length.EqualTo(4));
    Assert.That(MeshStates[woodCombinedMesh].LastMergeSubMeshes, Is.True);
    Assert.That(MeshStates[woodCombinedMesh].LastUseMatrices, Is.True);

    // Originals were hidden and tracked.
    Assert.That(ren1.enabled, Is.False);
    Assert.That(ren2.enabled, Is.False);
    Assert.That(ren3.enabled, Is.False);
    Assert.That(controller.wntSubscribers, Does.Contain(piece1).And.Contain(piece2).And.Contain(piece3));
    Assert.That(controller._relatedMaterialToGameObjectsMap[woodMat], Has.Count.EqualTo(3));
    Assert.That(controller._relatedGameObjectToMaterialsMap[piece3], Has.Count.EqualTo(1));

    // Re-generating with null/empty replaces tracked pieces, restores renderers, and destroys old combined meshes.
    controller.GenerateCombinedMeshes(null!, canRebuildExisting: false);
    Assert.That(controller._currentCombinedMeshObjects, Is.Empty);
    Assert.That(ren1.enabled, Is.True);
    Assert.That(ren2.enabled, Is.True);
    Assert.That(ren3.enabled, Is.True);
    Assert.That(woodCombinedGo == null, Is.True);
    Assert.That(woodCombinedMesh == null, Is.True);
  }

  [Test]
  public void GenerateCombinedMeshes_PrefersCombinedChildAndSkipsExcludedOrInvalidRenderers()
  {
    var (_, controller, _) = CreateController();
    var mat = CreateMaterial("Stone");
    var validMesh = CreateMesh("Valid");
    var unreadableMesh = CreateMesh("Unreadable", isReadable: false);
    var emptyMesh = CreateMesh("Empty", vertexCount: 0);
    var linesMesh = CreateMesh("Lines", topology: MeshTopology.Lines);
    var twoSubMesh = CreateMesh("TwoSub", subMeshCount: 2);

    // Excluded by own name and by parent name.
    var excludedPiece = new GameObject("door_wood");
    var excludedParent = new GameObject("chest_container");
    var childOfExcluded = new GameObject("wood_floor");
    childOfExcluded.transform.SetParent(excludedParent.transform, false);

    // WNT piece containing both normal and Combined_Mesh renderers -> only Combined_Mesh is merged.
    var wntWithCombined = new GameObject("stone_wall");
    var activeState = new GameObject("new");
    activeState.transform.SetParent(wntWithCombined.transform, false);
    var (_, regularRen, _) = CreateMeshObject("Regular", validMesh, new[] { mat }, activeState.transform);
    var (_, combinedRen, _) = CreateMeshObject("Combined_Mesh", validMesh, new[] { mat }, activeState.transform);
    AttachWnt(wntWithCombined, mNew: activeState);

    // WNT piece with null active component -> safely skipped.
    var wntNoActive = new GameObject("stone_null");
    AttachWnt(wntNoActive);

    // WNT piece exercising every renderer skip guard.
    var wntInvalid = new GameObject("stone_invalid");
    var invalidRoot = new GameObject("new");
    invalidRoot.transform.SetParent(wntInvalid.transform, false);
    var (_, excludedNameRen, _) = CreateMeshObject("Destruction_Cube", validMesh, new[] { mat }, invalidRoot.transform);
    var (_, disabledRen, _) = CreateMeshObject("Disabled", validMesh, new[] { mat }, invalidRoot.transform, rendererEnabled: false);
    var (_, inactiveRen, _) = CreateMeshObject("Inactive", validMesh, new[] { mat }, invalidRoot.transform, active: false);
    var noFilterGo = new GameObject("NoFilter");
    noFilterGo.transform.SetParent(invalidRoot.transform, false);
    var noFilterRen = noFilterGo.AddComponent<MeshRenderer>();
    noFilterRen.sharedMaterials = new[] { mat };
    var (_, nullMeshRen, _) = CreateMeshObject("NullMesh", null, new[] { mat }, invalidRoot.transform);
    var (_, unreadableRen, _) = CreateMeshObject("Unreadable", unreadableMesh, new[] { mat }, invalidRoot.transform);
    var (_, emptyRen, _) = CreateMeshObject("Empty", emptyMesh, new[] { mat }, invalidRoot.transform);
    var (_, linesRen, _) = CreateMeshObject("Lines", linesMesh, new[] { mat }, invalidRoot.transform);
    var (_, mismatchRen, _) = CreateMeshObject("Mismatch", twoSubMesh, new[] { mat }, invalidRoot.transform);
    var (_, nullMatRen, _) = CreateMeshObject("NullMat", validMesh, new Material[] { null! }, invalidRoot.transform);
    AttachWnt(wntInvalid, mNew: invalidRoot);

    controller.GenerateCombinedMeshes(new[]
    {
      excludedPiece, childOfExcluded, wntWithCombined, wntNoActive, wntInvalid
    });

    Assert.That(controller._currentCombinedMeshObjects, Has.Count.EqualTo(1));
    Assert.That(combinedRen.enabled, Is.False);
    Assert.That(regularRen.enabled, Is.True);
    Assert.That(excludedNameRen.enabled, Is.True);
    Assert.That(disabledRen.enabled, Is.False);
    Assert.That(inactiveRen.enabled, Is.True);
    Assert.That(noFilterRen.enabled, Is.True);
    Assert.That(nullMeshRen.enabled, Is.True);
    Assert.That(unreadableRen.enabled, Is.True);
    Assert.That(emptyRen.enabled, Is.True);
    Assert.That(linesRen.enabled, Is.True);
    Assert.That(mismatchRen.enabled, Is.True);
    Assert.That(nullMatRen.enabled, Is.True);
  }

  [Test]
  public void GenerateCombinedMeshes_NonWearNTearCombination_HandlesLodGroupsAndSkipsWntChildren()
  {
    MeshClusterController.IsNonWearNTearMeshCombinationEnabled = true;
    var (_, controller, _) = CreateController();
    var mat = CreateMaterial("Bark");
    var validMesh = CreateMesh("BarkMesh");

    var piece = new GameObject("custom_prop");
    var wntNew = new GameObject("new");
    wntNew.transform.SetParent(piece.transform, false);
    var (_, wntRen, _) = CreateMeshObject("WntMesh", validMesh, new[] { mat }, wntNew.transform);
    AttachWnt(piece, mNew: wntNew);

    // LODGroup child must come before lower-LOD sibling due to sibling-order tracking.
    var lodHost = new GameObject("LodHost");
    lodHost.transform.SetParent(piece.transform, false);
    var (_, lod0Ren, _) = CreateMeshObject("Lod0", validMesh, new[] { mat }, lodHost.transform);
    var (lod1Go, lod1Ren, _) = CreateMeshObject("Lod1", validMesh, new[] { mat }, piece.transform);
    var lodGroup = lodHost.AddComponent<LODGroup>();
    LodGroups[lodGroup] = new[]
    {
      new LOD(0.5f, new Renderer[] { lod0Ren }),
      new LOD(0.1f, new Renderer[] { lod1Ren })
    };

    var (_, plainChildRen, _) = CreateMeshObject("PlainChild", validMesh, new[] { mat }, piece.transform);

    controller.GenerateCombinedMeshes(new[] { piece });

    Assert.That(wntRen.enabled, Is.False);
    Assert.That(lod0Ren.enabled, Is.False);
    Assert.That(plainChildRen.enabled, Is.False);
    Assert.That(lod1Ren.enabled, Is.True);
    Assert.That(lod1Go, Is.Not.Null);

    // Second piece with a Combined non-WNT child prefers Combined child over non-combined siblings.
    var pieceCombined = new GameObject("custom_combined");
    var (_, nonCombinedRen, _) = CreateMeshObject("OtherMesh", validMesh, new[] { mat }, pieceCombined.transform);
    var (_, combinedChildRen, _) = CreateMeshObject("Combined_Prop", validMesh, new[] { mat }, pieceCombined.transform);

    controller.GenerateCombinedMeshes(new[] { pieceCombined }, canRebuildExisting: false);

    Assert.That(combinedChildRen.enabled, Is.False);
    Assert.That(nonCombinedRen.enabled, Is.True);
  }

  [Test]
  public void RestoreGeneratedMeshes_AndRestoreAll_ReEnableRenderersAndHandleUnknownObject()
  {
    var (_, controller, _) = CreateController();
    var mat = CreateMaterial("Plank");
    var mesh = CreateMesh("PlankMesh");

    var pieceA = new GameObject("wood_a");
    var (_, renA, _) = CreateMeshObject("new", mesh, new[] { mat }, pieceA.transform);
    AttachWnt(pieceA, mNew: renA.gameObject);

    var pieceB = new GameObject("wood_b");
    var (_, renB, _) = CreateMeshObject("new", mesh, new[] { mat }, pieceB.transform);
    AttachWnt(pieceB, mNew: renB.gameObject);

    controller.GenerateCombinedMeshes(new[] { pieceA, pieceB });
    Assert.That(renA.enabled, Is.False);
    Assert.That(renB.enabled, Is.False);

    controller.RestoreGeneratedMeshes(new GameObject("Unknown"));
    controller.RestoreGeneratedMeshes(pieceA);
    Assert.That(renA.enabled, Is.True);
    Assert.That(renB.enabled, Is.False);

    controller.RestoreAllGeneratedMeshes();
    Assert.That(renB.enabled, Is.True);
    Assert.That(controller.hiddenMeshRenderersObjMap, Is.Empty);
  }

  [Test]
  public void EnableCollisionsForCombinedMeshColliders_EnablesLiveAndPrunesDestroyed()
  {
    var (_, controller, _) = CreateController();
    var liveGo = new GameObject("LiveCollider");
    var deadGo = new GameObject("DeadCollider");
    var liveCol = (MeshCollider)RuntimeHelpers.GetUninitializedObject(typeof(MeshCollider));
    var deadCol = (MeshCollider)RuntimeHelpers.GetUninitializedObject(typeof(MeshCollider));
    _unity.Registry.RegisterComponent(liveGo, liveCol);
    _unity.Registry.RegisterComponent(deadGo, deadCol);
    liveCol.enabled = false;
    deadCol.enabled = false;

    controller._currentCombinedMeshColliders.Add(deadCol);
    controller._currentCombinedMeshColliders.Add(liveCol);

    UnityEngine.Object.Destroy(deadGo);
    controller.EnableCollisionsForCombinedMeshColliders();

    Assert.That(controller._currentCombinedMeshColliders, Is.EqualTo(new[] { liveCol }));
    Assert.That(liveCol.enabled, Is.True);
  }

  [Test]
  public void OnPieceDestroyHandler_RebuildsRemainingPiecesInvokesCallbackAndCleansNullEntries()
  {
    var (_, controller, pieces) = CreateController(pieceCount: 600);
    var mat = CreateMaterial("Oak");
    var mesh = CreateMesh("OakMesh");
    var ignoreCalls = 0;
    controller.IgnoreAllVehicleCollidersCallback = () => ignoreCalls++;

    var piece1 = new GameObject("wood_1");
    var (_, ren1, _) = CreateMeshObject("new", mesh, new[] { mat }, piece1.transform);
    AttachWnt(piece1, mNew: ren1.gameObject);

    var piece2 = new GameObject("wood_2");
    var (_, ren2, _) = CreateMeshObject("new", mesh, new[] { mat }, piece2.transform);
    AttachWnt(piece2, mNew: ren2.gameObject);

    controller.GenerateCombinedMeshes(new[] { piece1, piece2 });
    Assert.That(controller.wntSubscribers, Has.Count.EqualTo(2));

    // Inject a destroyed piece key to verify CleanupRelatedCombinedMeshes.
    var deadPiece = new GameObject("dead_piece");
    controller._relatedGameObjectToMaterialsMap[deadPiece] = new List<Material> { mat };
    controller._relatedMaterialToGameObjectsMap[mat].Add(deadPiece);
    UnityEngine.Object.Destroy(deadPiece);

    controller.OnPieceDestroyHandler(new List<GameObject> { piece1 });

    Assert.That(ignoreCalls, Is.EqualTo(1));
    Assert.That(controller._relatedGameObjectToMaterialsMap.Keys.Any(k => k == null), Is.False);
    Assert.That(controller._relatedMaterialToGameObjectsMap[mat].Any(v => v == null), Is.False);
    Assert.That(controller._currentCombinedMeshObjects.ContainsKey(mat), Is.True);

    // Below piece threshold or clustering disabled skips rebuild work.
    pieces.FakePieceCount = 10;
    ignoreCalls = 0;
    controller.OnPieceDestroyHandler(new List<GameObject> { piece2 });
    Assert.That(ignoreCalls, Is.EqualTo(0));
    Assert.That(controller.wntSubscribers, Does.Not.Contain(piece2));

    // Unsubscribed piece is ignored.
    controller.OnPieceDestroyHandler(new List<GameObject> { new GameObject("untracked") });
    Assert.That(ignoreCalls, Is.EqualTo(0));

    // Missing controller safely skips.
    controller.MBasePiecesController = null!;
    controller.wntSubscribers.Add(piece1);
    controller.OnPieceDestroyHandler(new List<GameObject> { piece1 });
    Assert.That(ignoreCalls, Is.EqualTo(0));
  }

  [Test]
  public void ScheduleRebuildCombinedMeshes_OnDisableAndOnDestroy_ManageCoroutineAndDestroyAssets()
  {
    var (_, controller, _) = CreateController();
    var mat = CreateMaterial("Pine");
    var mesh = CreateMesh("PineMesh");
    var piece = new GameObject("wood_pine");
    var (_, ren, _) = CreateMeshObject("new", mesh, new[] { mat }, piece.transform);
    AttachWnt(piece, mNew: ren.gameObject);
    controller.GenerateCombinedMeshes(new[] { piece });

    var combinedGo = controller._currentCombinedMeshObjects[mat];
    var combinedMesh = ((List<Mesh>)CurrentCombinedMeshesField.GetValue(controller)!)[0];

    controller.ScheduleRebuildCombinedMeshes(piece);
    Assert.That(RebuildCoroutineField.GetValue(controller), Is.Not.Null);

    // Second call queues onto scheduled list while coroutine is active.
    controller.ScheduleRebuildCombinedMeshes(piece);
    var queued = (List<GameObject>)ScheduledRebuildListField.GetValue(controller)!;
    Assert.That(queued, Has.Count.EqualTo(1));

    // Disabling stops the running coroutine and clears the handle.
    controller.gameObject.SetActive(false);
    Assert.That(RebuildCoroutineField.GetValue(controller), Is.Null);

    // Direct RebuildDestroyedMeshes exits cleanly when inactive.
    var inactiveRoutine = controller.RebuildDestroyedMeshes();
    Assert.That(inactiveRoutine.MoveNext(), Is.False);

    // Re-enable, start rebuild, then destroy controller -> stops coroutine and destroys combined mesh assets.
    controller.gameObject.SetActive(true);
    controller.ScheduleRebuildCombinedMeshes(piece);
    Assert.That(RebuildCoroutineField.GetValue(controller), Is.Not.Null);

    UnityEngine.Object.Destroy(controller.gameObject);
    Assert.That(RebuildCoroutineField.GetValue(controller), Is.Null);
    Assert.That(combinedGo == null, Is.True);
    Assert.That(combinedMesh == null, Is.True);
  }

#if DEBUG
  [Test]
  public void AddMeshColliderToCombinedMesh_ConfiguresNonConvexDisabledMeshCollider()
  {
    var (_, controller, _) = CreateController();
    var go = new GameObject("CombinedMesh_Test");
    var mesh = CreateMesh("CombinedTestMesh");

    controller.AddMeshColliderToCombinedMesh(go, mesh);

    var col = go.GetComponent<MeshCollider>();
    Assert.That(col, Is.Not.Null);
    Assert.That(col.sharedMesh, Is.SameAs(mesh));
    Assert.That(col.convex, Is.False);
    Assert.That(col.enabled, Is.False);
  }
#endif
}
