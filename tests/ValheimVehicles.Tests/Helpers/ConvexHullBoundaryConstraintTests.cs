using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.Serialization;
using ValheimVehicles.ValheimVehicles.Structs;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Helpers;

[TestFixture]
[NonParallelizable]
public class ConvexHullBoundaryConstraintTests
{
  private sealed class FakeMeshState
  {
    public Vector3[] Vertices = Array.Empty<Vector3>();
    public int[] Triangles = Array.Empty<int>();
    public Vector3[] Normals = Array.Empty<Vector3>();
    public Bounds Bounds;
    public int RecalculateBoundsCalls;
  }

  private sealed class FakeColliderState
  {
    public Mesh? SharedMesh;
    public bool Convex;
    public bool IsTrigger;
    public bool Enabled;
    public LayerMask ExcludeLayers;
  }

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private Action<LogLevel, string>? _prevLogSink;
  private LogLevel _prevActiveLogLevel;
  private int _prevIgnoreRaycastLayer;

  private static readonly List<(LogLevel Level, string Message)> Logs = new();
  private static readonly Dictionary<Mesh, FakeMeshState> MeshStates = new();
  private static readonly Dictionary<Collider, FakeColliderState> ColliderStates = new();
  private static bool _throwOnMeshCreate;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());

    _prevActiveLogLevel = LoggerProvider.ActiveLogLevel;
    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.ResetForTesting();
    LoggerProvider.ActiveLogLevel = LogLevel.All;
    LoggerProvider.FallbackLogSink = (level, msg) => Logs.Add((level, msg));

    _prevIgnoreRaycastLayer = LayerHelpers.IgnoreRaycastLayer;
    LayerHelpers.IgnoreRaycastLayer = 2;

    Logs.Clear();
    MeshStates.Clear();
    ColliderStates.Clear();
    _throwOnMeshCreate = false;

    _harmony = new Harmony($"com.valheimvehicles.tests.convexhullboundary.{Guid.NewGuid():N}");
    PatchUnityApis();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);

    LoggerProvider.ResetForTesting();
    LoggerProvider.ActiveLogLevel = _prevActiveLogLevel;
    LoggerProvider.FallbackLogSink = _prevLogSink;
    LayerHelpers.IgnoreRaycastLayer = _prevIgnoreRaycastLayer;

    Logs.Clear();
    MeshStates.Clear();
    ColliderStates.Clear();
    _throwOnMeshCreate = false;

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
          prefix: new HarmonyMethod(typeof(ConvexHullBoundaryConstraintTests), prefixName),
          transpiler: new HarmonyMethod(typeof(ConvexHullBoundaryConstraintTests), nameof(StripOriginalBody)));
      }
    }

    PatchMethod(AccessTools.Method(typeof(Mesh), "Internal_Create", new[] { typeof(Mesh) }), nameof(Mesh_InternalCreate));
    PatchMethod(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.vertices)), nameof(Mesh_GetVertices));
    PatchMethod(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.vertices)), nameof(Mesh_SetVertices));
    PatchMethod(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.triangles)), nameof(Mesh_GetTriangles));
    PatchMethod(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.triangles)), nameof(Mesh_SetTriangles));
    PatchMethod(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.normals)), nameof(Mesh_GetNormals));
    PatchMethod(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.normals)), nameof(Mesh_SetNormals));
    PatchMethod(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.bounds)), nameof(Mesh_GetBounds));
    PatchMethod(AccessTools.Method(typeof(Mesh), nameof(Mesh.RecalculateBounds), Type.EmptyTypes), nameof(Mesh_RecalculateBounds));

    PatchMethod(AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(MeshCollider_GetSharedMesh));
    PatchMethod(AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(MeshCollider_SetSharedMesh));
    PatchMethod(AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.convex)), nameof(MeshCollider_GetConvex));
    PatchMethod(AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.convex)), nameof(MeshCollider_SetConvex));
    PatchMethod(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.isTrigger)), nameof(Collider_GetIsTrigger));
    PatchMethod(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.isTrigger)), nameof(Collider_SetIsTrigger));
    PatchMethod(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.enabled)), nameof(Collider_GetEnabled));
    PatchMethod(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.enabled)), nameof(Collider_SetEnabled));
    PatchMethod(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.excludeLayers)), nameof(Collider_GetExcludeLayers));
    PatchMethod(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.excludeLayers)), nameof(Collider_SetExcludeLayers));
    PatchMethod(AccessTools.Method(typeof(Collider), nameof(Collider.ClosestPoint), new[] { typeof(Vector3) }), nameof(Collider_ClosestPoint));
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

  private static FakeMeshState GetMeshState(Mesh mesh)
  {
    if (!MeshStates.TryGetValue(mesh, out var state))
    {
      state = new FakeMeshState();
      MeshStates[mesh] = state;
    }
    return state;
  }

  private static FakeColliderState GetColliderState(Collider collider)
  {
    if (!ColliderStates.TryGetValue(collider, out var state))
    {
      state = new FakeColliderState();
      ColliderStates[collider] = state;
    }
    return state;
  }

  private static bool Mesh_InternalCreate(Mesh mono)
  {
    if (_throwOnMeshCreate)
    {
      throw new InvalidOperationException("Simulated mesh allocation failure");
    }
    MeshStates[mono] = new FakeMeshState();
    return false;
  }

  private static bool Mesh_GetVertices(Mesh __instance, ref Vector3[] __result)
  {
    __result = GetMeshState(__instance).Vertices;
    return false;
  }

  private static bool Mesh_SetVertices(Mesh __instance, Vector3[] value)
  {
    GetMeshState(__instance).Vertices = value ?? Array.Empty<Vector3>();
    return false;
  }

  private static bool Mesh_GetTriangles(Mesh __instance, ref int[] __result)
  {
    __result = GetMeshState(__instance).Triangles;
    return false;
  }

  private static bool Mesh_SetTriangles(Mesh __instance, int[] value)
  {
    GetMeshState(__instance).Triangles = value ?? Array.Empty<int>();
    return false;
  }

  private static bool Mesh_GetNormals(Mesh __instance, ref Vector3[] __result)
  {
    __result = GetMeshState(__instance).Normals;
    return false;
  }

  private static bool Mesh_SetNormals(Mesh __instance, Vector3[] value)
  {
    GetMeshState(__instance).Normals = value ?? Array.Empty<Vector3>();
    return false;
  }

  private static bool Mesh_GetBounds(Mesh __instance, ref Bounds __result)
  {
    __result = GetMeshState(__instance).Bounds;
    return false;
  }

  private static bool Mesh_RecalculateBounds(Mesh __instance)
  {
    var state = GetMeshState(__instance);
    state.RecalculateBoundsCalls++;
    if (state.Vertices.Length == 0)
    {
      state.Bounds = default;
      return false;
    }

    var bounds = new Bounds(state.Vertices[0], Vector3.zero);
    for (var i = 1; i < state.Vertices.Length; i++)
    {
      bounds.Encapsulate(state.Vertices[i]);
    }
    state.Bounds = bounds;
    return false;
  }

  private static bool MeshCollider_GetSharedMesh(MeshCollider __instance, ref Mesh? __result)
  {
    __result = GetColliderState(__instance).SharedMesh;
    return false;
  }

  private static bool MeshCollider_SetSharedMesh(MeshCollider __instance, Mesh? value)
  {
    GetColliderState(__instance).SharedMesh = value;
    return false;
  }

  private static bool MeshCollider_GetConvex(MeshCollider __instance, ref bool __result)
  {
    __result = GetColliderState(__instance).Convex;
    return false;
  }

  private static bool MeshCollider_SetConvex(MeshCollider __instance, bool value)
  {
    GetColliderState(__instance).Convex = value;
    return false;
  }

  private static bool Collider_GetIsTrigger(Collider __instance, ref bool __result)
  {
    __result = GetColliderState(__instance).IsTrigger;
    return false;
  }

  private static bool Collider_SetIsTrigger(Collider __instance, bool value)
  {
    GetColliderState(__instance).IsTrigger = value;
    return false;
  }

  private static bool Collider_GetEnabled(Collider __instance, ref bool __result)
  {
    __result = GetColliderState(__instance).Enabled;
    return false;
  }

  private static bool Collider_SetEnabled(Collider __instance, bool value)
  {
    GetColliderState(__instance).Enabled = value;
    return false;
  }

  private static bool Collider_GetExcludeLayers(Collider __instance, ref LayerMask __result)
  {
    __result = GetColliderState(__instance).ExcludeLayers;
    return false;
  }

  private static bool Collider_SetExcludeLayers(Collider __instance, LayerMask value)
  {
    GetColliderState(__instance).ExcludeLayers = value;
    return false;
  }

  private static bool Collider_ClosestPoint(Collider __instance, Vector3 position, ref Vector3 __result)
  {
    var state = GetColliderState(__instance);
    if (state.SharedMesh == null)
    {
      __result = position;
      return false;
    }

    var local = __instance.transform.InverseTransformPoint(position);
    var bounds = GetMeshState(state.SharedMesh).Bounds;
    var clamped = new Vector3(
      Mathf.Clamp(local.x, bounds.min.x, bounds.max.x),
      Mathf.Clamp(local.y, bounds.min.y, bounds.max.y),
      Mathf.Clamp(local.z, bounds.min.z, bounds.max.z));
    __result = __instance.transform.TransformPoint(clamped);
    return false;
  }

  [Test]
  public void InitialState_HasZeroCountsAndIsNotInitialized()
  {
    var constraint = new ConvexHullBoundaryConstraint();

    Assert.That(constraint.GetVerticesCount, Is.EqualTo(0));
    Assert.That(constraint.GetObjectsCount, Is.EqualTo(0));
    Assert.That(constraint.IsInitialized, Is.False);
  }

  [Test]
  public void GetBoundaryVerticesArray_ReturnsExactEightCornersForPositionAndScale()
  {
    var pos = new Vector3(10f, -4f, 6f);
    var scale = new Vector3(4f, 6f, 8f);

    var verts = ConvexHullBoundaryConstraint.GetBoundaryVerticesArray(pos, scale);

    Assert.That(verts, Has.Length.EqualTo(8));
    Assert.That(verts, Is.EquivalentTo(new[]
    {
      new Vector3(8f, -7f, 2f),
      new Vector3(12f, -7f, 2f),
      new Vector3(8f, -1f, 2f),
      new Vector3(12f, -1f, 2f),
      new Vector3(8f, -7f, 10f),
      new Vector3(12f, -7f, 10f),
      new Vector3(8f, -1f, 10f),
      new Vector3(12f, -1f, 10f)
    }));
  }

  [Test]
  public void GetChunkBounds_ReturnsExactBoundsForOffsetCoordinateAwayFromOrigin()
  {
    var bounds = ConvexHullBoundaryConstraint.GetChunkBounds(
      new Vector3(100f, 50f, -30f),
      new Vector3(16f, 8f, 12f));

    Assert.That(bounds.center, Is.EqualTo(new Vector3(100f, 50f, -30f)));
    Assert.That(bounds.size, Is.EqualTo(new Vector3(16f, 8f, 12f)));
    Assert.That(bounds.min, Is.EqualTo(new Vector3(92f, 46f, -36f)));
    Assert.That(bounds.max, Is.EqualTo(new Vector3(108f, 54f, -24f)));
  }

  [Test]
  public void UpdateAllBoundaryPoints_RebuildsVerticesWithoutDuplicates()
  {
    var constraint = new ConvexHullBoundaryConstraint();
    var items = new HashSet<VehicleChunkSizeData>
    {
      new() { position = new SerializableVector3(0f, 0f, 0f), chunkSize = 16 },
      new() { position = new SerializableVector3(16f, 0f, 0f), chunkSize = 8 }
    };

    constraint.SetChunkSizeDataItems(items);
    Assert.That(constraint.GetObjectsCount, Is.EqualTo(2));

    constraint.UpdateAllBoundaryPoints();
    Assert.That(constraint.GetVerticesCount, Is.EqualTo(16));

    // Calling again clears prior vertices instead of appending duplicates.
    constraint.UpdateAllBoundaryPoints();
    Assert.That(constraint.GetVerticesCount, Is.EqualTo(16));
  }

  [Test]
  public void GenerateBoundaryMesh_ReturnsFalseSilentlyWhenNoVertices()
  {
    var parent = new GameObject("HullParent");
    var constraint = new ConvexHullBoundaryConstraint();

    var result = constraint.GenerateBoundaryMesh(parent.transform);

    Assert.That(result, Is.False);
    Assert.That(constraint.IsInitialized, Is.False);
    Assert.That(Logs, Is.Empty);
  }

  [Test]
  public void GenerateBoundaryMesh_ReturnsFalseAndLogsWarningWhenFewerThanFourVertices()
  {
    var parent = new GameObject("HullParent");
    var constraint = new ConvexHullBoundaryConstraint();
    constraint.boundaryVertices.Add(new Vector3(0f, 0f, 0f));
    constraint.boundaryVertices.Add(new Vector3(1f, 0f, 0f));
    constraint.boundaryVertices.Add(new Vector3(0f, 1f, 0f));

    var result = constraint.GenerateBoundaryMesh(parent.transform);

    Assert.That(result, Is.False);
    Assert.That(constraint.IsInitialized, Is.False);
    Assert.That(Logs, Has.Some.Matches<(LogLevel Level, string Message)>(l =>
      l.Level == LogLevel.Warning && l.Message.Contains("3")));
  }

  [Test]
  public void GenerateBoundaryMesh_ReturnsFalseAndLogsWarningWhenHullIsDegenerate()
  {
    var parent = new GameObject("HullParent");
    var constraint = new ConvexHullBoundaryConstraint();
    // Four coplanar points cannot form a 3D convex hull.
    constraint.boundaryVertices.Add(new Vector3(0f, 0f, 0f));
    constraint.boundaryVertices.Add(new Vector3(4f, 0f, 0f));
    constraint.boundaryVertices.Add(new Vector3(0f, 0f, 4f));
    constraint.boundaryVertices.Add(new Vector3(4f, 0f, 4f));

    var result = constraint.GenerateBoundaryMesh(parent.transform);

    Assert.That(result, Is.False);
    Assert.That(constraint.IsInitialized, Is.False);
    Assert.That(Logs, Has.Some.Matches<(LogLevel Level, string Message)>(l =>
      l.Level == LogLevel.Warning && l.Message.Contains("Failed to generate boundary hull")));
  }

  [Test]
  public void GenerateBoundaryMesh_CreatesConfiguredBoundaryObjectAndCollider()
  {
    var parent = new GameObject("HullParent");
    parent.transform.position = new Vector3(10f, 2f, -5f);
    var constraint = new ConvexHullBoundaryConstraint();
    constraint.AddBoundaryPiecePoints(Vector3.zero, new Vector3(16f, 16f, 16f));

    var result = constraint.GenerateBoundaryMesh(parent.transform);

    Assert.That(result, Is.True);
    Assert.That(constraint.IsInitialized, Is.True);
    Assert.That(parent.transform.childCount, Is.EqualTo(1));

    var boundaryObj = parent.transform.GetChild(0).gameObject;
    Assert.That(boundaryObj.name, Is.EqualTo("VehicleBoundaryCollider"));
    Assert.That(boundaryObj.transform.localPosition, Is.EqualTo(Vector3.zero));
    Assert.That(boundaryObj.transform.localRotation, Is.EqualTo(Quaternion.identity));
    Assert.That(boundaryObj.transform.localScale, Is.EqualTo(Vector3.one));
    Assert.That(boundaryObj.layer, Is.EqualTo(LayerHelpers.IgnoreRaycastLayer));

    var collider = boundaryObj.GetComponent<MeshCollider>();
    Assert.That(collider, Is.Not.Null);
    Assert.That(collider.sharedMesh, Is.Not.Null);
    Assert.That(collider.convex, Is.True);
    Assert.That(collider.isTrigger, Is.True);
    Assert.That(collider.enabled, Is.True);
    Assert.That((int)collider.excludeLayers, Is.EqualTo(~0));

    var meshState = MeshStates[collider.sharedMesh];
    Assert.That(meshState.Vertices.Length, Is.GreaterThanOrEqualTo(8));
    Assert.That(meshState.Triangles.Length, Is.GreaterThanOrEqualTo(36));
    // ConvexHullCalculator.GenerateHull leaves normals empty when splitVerts is false.
    Assert.That(meshState.Normals, Is.Empty);
    Assert.That(meshState.RecalculateBoundsCalls, Is.EqualTo(1));
    Assert.That(meshState.Bounds.size.x, Is.EqualTo(16f).Within(0.001f));
    Assert.That(meshState.Bounds.size.y, Is.EqualTo(16f).Within(0.001f));
    Assert.That(meshState.Bounds.size.z, Is.EqualTo(16f).Within(0.001f));
    Assert.That(Logs, Has.Some.Matches<(LogLevel Level, string Message)>(l =>
      l.Level == LogLevel.Info && l.Message.Contains("Boundary constraint mesh generated")));
  }

  [Test]
  public void GenerateBoundaryMesh_CatchesExceptionLogsErrorAndReturnsFalse()
  {
    var parent = new GameObject("HullParent");
    var constraint = new ConvexHullBoundaryConstraint();
    constraint.AddBoundaryPiecePoints(Vector3.zero, new Vector3(16f, 16f, 16f));
    _throwOnMeshCreate = true;

    var result = constraint.GenerateBoundaryMesh(parent.transform);

    Assert.That(result, Is.False);
    Assert.That(constraint.IsInitialized, Is.False);
    Assert.That(Logs, Has.Some.Matches<(LogLevel Level, string Message)>(l =>
      l.Level == LogLevel.Error && l.Message.Contains("Error generating boundary mesh")));
  }

  [Test]
  public void ConstrainPoint_And_ConstrainPoints_HandleUninitializedAndInitializedStates()
  {
    var constraint = new ConvexHullBoundaryConstraint();
    var outsidePoint = new Vector3(25f, 0f, -15f);

    Assert.That(constraint.ConstrainPoint(outsidePoint), Is.EqualTo(outsidePoint));

    var uninitList = new List<Vector3> { outsidePoint, new(0f, 0f, 0f) };
    constraint.ConstrainPoints(uninitList);
    Assert.That(uninitList[0], Is.EqualTo(outsidePoint));
    Assert.That(uninitList[1], Is.EqualTo(Vector3.zero));

    var parent = new GameObject("HullParent");
    parent.transform.position = new Vector3(100f, -20f, 40f);
    constraint.AddBoundaryPiecePoints(Vector3.zero, new Vector3(16f, 16f, 16f));
    Assert.That(constraint.GenerateBoundaryMesh(parent.transform), Is.True);

    var insidePoint = new Vector3(2f, -3f, 4f);
    Assert.That(constraint.ConstrainPoint(insidePoint), Is.EqualTo(insidePoint));

    var clamped = constraint.ConstrainPoint(outsidePoint);
    Assert.That(clamped.x, Is.EqualTo(8f).Within(0.001f));
    Assert.That(clamped.y, Is.EqualTo(0f).Within(0.001f));
    Assert.That(clamped.z, Is.EqualTo(-8f).Within(0.001f));

    var batch = new List<Vector3> { insidePoint, outsidePoint, new(-12f, 20f, 0f) };
    constraint.ConstrainPoints(batch);
    Assert.That(batch[0], Is.EqualTo(insidePoint));
    Assert.That(batch[1].x, Is.EqualTo(8f).Within(0.001f));
    Assert.That(batch[1].z, Is.EqualTo(-8f).Within(0.001f));
    Assert.That(batch[2].x, Is.EqualTo(-8f).Within(0.001f));
    Assert.That(batch[2].y, Is.EqualTo(8f).Within(0.001f));
    Assert.That(batch[2].z, Is.EqualTo(0f).Within(0.001f));
  }

  [Test]
  public void Clear_DestroysBoundaryObjectAndResetsState_AndIsSafeWhenEmpty()
  {
    var emptyConstraint = new ConvexHullBoundaryConstraint();
    Assert.DoesNotThrow(emptyConstraint.Clear);
    Assert.That(emptyConstraint.IsInitialized, Is.False);

    var parent = new GameObject("HullParent");
    var constraint = new ConvexHullBoundaryConstraint();
    constraint.SetChunkSizeDataItems(new HashSet<VehicleChunkSizeData>
    {
      new() { position = new SerializableVector3(0f, 0f, 0f), chunkSize = 16 }
    });
    constraint.UpdateAllBoundaryPoints();
    Assert.That(constraint.GenerateBoundaryMesh(parent.transform), Is.True);
    var boundaryObj = parent.transform.GetChild(0).gameObject;

    constraint.Clear();

    Assert.That(constraint.GetVerticesCount, Is.EqualTo(0));
    Assert.That(constraint.GetObjectsCount, Is.EqualTo(0));
    Assert.That(constraint.IsInitialized, Is.False);
    Assert.That(boundaryObj == null, Is.True);
    Assert.That(constraint.ConstrainPoint(new Vector3(99f, 99f, 99f)), Is.EqualTo(new Vector3(99f, 99f, 99f)));
  }
}
