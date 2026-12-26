using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using Unity.Collections;
using UnityEngine;
using ValheimVehicles.Serialization;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Tests.RailSystem;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Controllers;

[TestFixture]
[NonParallelizable]
public class BasePiecesControllerTests
{
  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _rbModule = null!;
  private Harmony _harmony = null!;

  private static Vector3[] _lastGeneratedVertices = Array.Empty<Vector3>();
  private static int[] _lastGeneratedTriangles = Array.Empty<int>();
  private static Vector3[] _lastGeneratedNormals = Array.Empty<Vector3>();
  private static int _generateMeshCalls;
  private static int _postGenerateCalls;
  private static int _scheduleRebuildCombinedCalls;
  private static int _generateCombinedMeshesCalls;
  private static int _scheduleJobCalls;
  private static int _ignoreCollisionCalls;
  private static int _landInitCalls;
  private static Bounds _stubHullBounds = new(Vector3.zero, Vector3.one * 4f);
  private static List<Vector3> _stubGlobalPoints = new();
  private static bool _throwOnGenerateMesh;
  private static bool _prevBasicHullCalculation;

  private sealed class TestableBasePiecesController : BasePiecesController
  {
    public bool ActivationFlag { get; set; } = true;
    public override bool IsActivationComplete => ActivationFlag;
    public int CustomRebuildCount { get; private set; }

    public Vector3 CallGetDesiredLocalOriginShift(Bounds b) => GetDesiredLocalOriginShift(b);
    public bool CallShouldApplyLocalOriginShift(Vector3 shift) => ShouldApplyLocalOriginShift(shift);
    public bool CallTryApplyLocalOriginShift(Vector3 shift) => TryApplyLocalOriginShift(shift);
    public void CallRebuildPrefabPieceDataForShiftedPieces(List<GameObject> moved) => RebuildPrefabPieceDataForShiftedPieces(moved);
    public bool CallTryRecenterPiecesToBounds(Bounds b) => TryRecenterPiecesToBounds(b);
    public void CallFinalizeBoundsGenerationAfterShift() => FinalizeBoundsGenerationAfterShift();
    public List<Vector3> CallApplyBoundaryConstraints(List<Vector3> pts) => ApplyBoundaryConstraints(pts);
    public void CallCompleteSuccessfulBoundsRebuild() => CompleteSuccessfulBoundsRebuild();

    public override void RebuildBounds(bool isForced = false)
    {
      CustomRebuildCount++;
      base.RebuildBounds(isForced);
    }
  }

  [SetUp]
  public void SetUp()
  {
    _prevBasicHullCalculation = BasePiecesController.isBasicHullCalculation;
    BasePiecesController.isBasicHullCalculation = false;
    BasePiecesController.m_convexHullJobHandlerObj = null!;

    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _rbModule = new RigidbodyHarnessModule();
    _unity.UseModule(_rbModule);

    ResetCounters();

    _harmony = new Harmony($"com.valheimvehicles.tests.basepieces.{Guid.NewGuid():N}");

    PatchPrefix(AccessTools.Method(typeof(ConvexHullAPI), nameof(ConvexHullAPI.GenerateMeshFromConvexOutput)), nameof(HullApi_GenerateMesh));
    PatchPrefix(AccessTools.Method(typeof(ConvexHullAPI), nameof(ConvexHullAPI.PostGenerateConvexMeshes)), nameof(HullApi_PostGenerate));
    PatchPrefix(AccessTools.Method(typeof(ConvexHullAPI), nameof(ConvexHullAPI.GetConvexHullBounds)), nameof(HullApi_GetBounds));
    PatchPrefix(AccessTools.Method(typeof(ConvexHullAPI), nameof(ConvexHullAPI.GetColliderPointsGlobal)), nameof(HullApi_GetColliderPointsGlobal));
    PatchPrefix(AccessTools.Method(typeof(ConvexHullAPI), "Awake"), nameof(SkipMethod));

    PatchPrefix(AccessTools.Method(typeof(MeshClusterController), nameof(MeshClusterController.ScheduleRebuildCombinedMeshes)), nameof(MeshCluster_ScheduleRebuild));
    PatchPrefix(AccessTools.Method(typeof(MeshClusterController), nameof(MeshClusterController.GenerateCombinedMeshes)), nameof(MeshCluster_GenerateCombined));
    PatchPrefix(AccessTools.Method(typeof(MeshClusterController), "Awake"), nameof(SkipMethod));

    PatchPrefix(AccessTools.Method(typeof(ConvexHullJobHandler), nameof(ConvexHullJobHandler.ScheduleConvexHullJob)), nameof(JobHandler_Schedule));
    PatchPrefix(AccessTools.Method(typeof(VehicleLandMovementController), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleLandMovementController), nameof(VehicleLandMovementController.Initialize)), nameof(LandController_Initialize));

    PatchStrip(
      AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }),
      nameof(Physics_IgnoreCollision));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    BasePiecesController.isBasicHullCalculation = _prevBasicHullCalculation;
    BasePiecesController.m_convexHullJobHandlerObj = null!;
    ResetCounters();
    _unity.Dispose();
  }

  private static void ResetCounters()
  {
    _lastGeneratedVertices = Array.Empty<Vector3>();
    _lastGeneratedTriangles = Array.Empty<int>();
    _lastGeneratedNormals = Array.Empty<Vector3>();
    _generateMeshCalls = 0;
    _postGenerateCalls = 0;
    _scheduleRebuildCombinedCalls = 0;
    _generateCombinedMeshesCalls = 0;
    _scheduleJobCalls = 0;
    _ignoreCollisionCalls = 0;
    _landInitCalls = 0;
    _stubHullBounds = new Bounds(Vector3.zero, Vector3.one * 4f);
    _stubGlobalPoints = new List<Vector3>();
    _throwOnGenerateMesh = false;
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(BasePiecesControllerTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(BasePiecesControllerTests), prefixName),
      transpiler: new HarmonyMethod(typeof(BasePiecesControllerTests), nameof(StripOriginalBody)));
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

  private static bool SkipMethod() => false;

  private static bool HullApi_GenerateMesh(Vector3[] vertices, int[] triangles, Vector3[] normals, int meshIndex)
  {
    if (_throwOnGenerateMesh) throw new InvalidOperationException("simulated mesh failure");
    _generateMeshCalls++;
    _lastGeneratedVertices = vertices ?? Array.Empty<Vector3>();
    _lastGeneratedTriangles = triangles ?? Array.Empty<int>();
    _lastGeneratedNormals = normals ?? Array.Empty<Vector3>();
    return false;
  }

  private static bool HullApi_PostGenerate()
  {
    _postGenerateCalls++;
    return false;
  }

  private static bool HullApi_GetBounds(ref Bounds __result)
  {
    __result = _stubHullBounds;
    return false;
  }

  private static bool HullApi_GetColliderPointsGlobal(ref List<Vector3> __result)
  {
    __result = new List<Vector3>(_stubGlobalPoints);
    return false;
  }

  private static bool MeshCluster_ScheduleRebuild()
  {
    _scheduleRebuildCombinedCalls++;
    return false;
  }

  private static bool MeshCluster_GenerateCombined()
  {
    _generateCombinedMeshesCalls++;
    return false;
  }

  private static bool JobHandler_Schedule(Action onComplete)
  {
    _scheduleJobCalls++;
    onComplete?.Invoke();
    return false;
  }

  private static bool LandController_Initialize()
  {
    _landInitCalls++;
    return false;
  }

  private static bool Physics_IgnoreCollision(Collider collider1, Collider collider2, bool ignore)
  {
    _ignoreCollisionCalls++;
    return false;
  }

  private static List<Vector3> CreateFibonacciSphere(int count, float radius)
  {
    return Enumerable.Range(0, count).Select(i =>
    {
      var y = 1.0 - 2.0 * (i + 0.5) / count;
      var r = Math.Sqrt(1.0 - y * y);
      var angle = i * Math.PI * (3.0 - Math.Sqrt(5.0));
      return new Vector3((float)(r * Math.Cos(angle)), (float)y, (float)(r * Math.Sin(angle))) * radius;
    }).ToList();
  }

  private static PrefabPieceData CreatePieceData(GameObject go, Vector3[] points, bool isSwivelChild = false)
  {
    var data = new PrefabPieceData
    {
      Prefab = go,
      AllColliders = new List<Collider>(),
      HullColliders = new List<Collider>(),
      IsSwivelChild = isSwivelChild,
      ColliderPointData = new PrefabColliderPointData(go.transform.localPosition, points, Allocator.Persistent)
    };
    return data;
  }

  private static void DisposePieceData(BasePiecesController controller)
  {
    controller.m_prefabPieceDataItems.Clear();
  }

  private TestableBasePiecesController CreateController()
  {
    var jobObj = new GameObject("JobHandler");
    BasePiecesController.m_convexHullJobHandlerObj = jobObj;

    var root = new GameObject("PiecesRoot");
    var localRb = root.AddComponent<Rigidbody>();
    var syncGo = new GameObject("SyncRoot");
    var syncRb = syncGo.AddComponent<Rigidbody>();
    syncGo.transform.position = new Vector3(1f, 2f, 3f);

    var controller = root.AddComponent<TestableBasePiecesController>();
    controller.m_localRigidbody = localRb;
    controller.m_syncRigidbody = syncRb;
    return controller;
  }

  [Test]
  public void GenerateConvexHullOnMainThread_LargeCurvedShip_CapsTrianglesWithin255Limit()
  {
    var controller = CreateController();
    try
    {
      var pieceGo = new GameObject("CurvedHull");
      pieceGo.transform.SetParent(controller.transform, false);

      // 160 points on a sphere -> unconstrained convex hull has ~316 triangles (> 255)
      var points = CreateFibonacciSphere(160, 10f).ToArray();
      controller.m_prefabPieceDataItems[pieceGo] = CreatePieceData(pieceGo, points);

      // Also include edge-case pieces: swivel child, swivel prefab name, empty points, null ColliderPointData
      var swivelChild = new GameObject("SwivelChild");
      controller.m_prefabPieceDataItems[swivelChild] = CreatePieceData(swivelChild, Array.Empty<Vector3>(), isSwivelChild: true);

      var swivelPiece = new GameObject($"{PrefabNames.SwivelPrefabName}(Clone)");
      controller.m_prefabPieceDataItems[swivelPiece] = CreatePieceData(swivelPiece, Array.Empty<Vector3>());

      var emptyPiece = new GameObject("EmptyPiece");
      controller.m_prefabPieceDataItems[emptyPiece] = CreatePieceData(emptyPiece, Array.Empty<Vector3>());

      var nullDataPiece = new GameObject("NullDataPiece");
      controller.m_prefabPieceDataItems[nullDataPiece] = new PrefabPieceData
      {
        Prefab = nullDataPiece,
        AllColliders = new List<Collider>(),
        HullColliders = new List<Collider>(),
        ColliderPointData = null
      };

      var succeeded = false;
      controller.GenerateConvexHullOnMainThread(500f, ok => succeeded = ok);

      Assert.That(succeeded, Is.True);
      Assert.That(_generateMeshCalls, Is.EqualTo(1));
      Assert.That(_lastGeneratedTriangles.Length % 3, Is.EqualTo(0));
      Assert.That(_lastGeneratedTriangles.Length / 3, Is.InRange(4, ConvexHullDataSerializer.MaxTrianglesPerCollider));
    }
    finally
    {
      DisposePieceData(controller);
    }
  }

  [Test]
  public void GenerateConvexHullOnMainThread_BasicHullModeAndDegenerateFailurePaths()
  {
    var controller = CreateController();
    try
    {
      // Degenerate (0 points) -> callback(false)
      var ok = true;
      controller.GenerateConvexHullOnMainThread(500f, s => ok = s);
      Assert.That(ok, Is.False);

      // Basic hull calculation mode uses LocalBounds.center
      BasePiecesController.isBasicHullCalculation = true;
      var corners = new[]
      {
        new Vector3(0f, 0f, 0f),
        new Vector3(2f, 0f, 0f),
        new Vector3(0f, 2f, 0f),
        new Vector3(0f, 0f, 2f)
      };
      for (var i = 0; i < corners.Length; i++)
      {
        var g = new GameObject($"P{i}");
        g.transform.localPosition = corners[i];
        controller.m_prefabPieceDataItems[g] = CreatePieceData(g, new[] { corners[i] });
      }

      controller.GenerateConvexHullOnMainThread(500f, s => ok = s);
      Assert.That(ok, Is.True);
      Assert.That(_lastGeneratedTriangles.Length / 3, Is.GreaterThanOrEqualTo(4));
    }
    finally
    {
      DisposePieceData(controller);
    }
  }

  [Test]
  public void Lifecycle_PieceAddRemove_SyncAndRebuildFlows_WorkEndToEnd()
  {
    var origPhysical = LayerHelpers.PhysicalLayerMask;
    LayerHelpers.PhysicalLayerMask = 1 << 0;
    try
    {
      var controller = CreateController();
      try
      {
        Assert.That(controller.m_convexHullAPI, Is.Not.Null);
        Assert.That(controller.m_meshClusterComponent, Is.Not.Null);
        Assert.That(controller.m_convexHullJobHandler, Is.Not.Null);
        Assert.That(controller.convexHullMeshes, Is.Not.Null);
        Assert.That(controller.convexHullTriggerMeshes, Is.Not.Null);
        Assert.That(controller.IsActivationComplete, Is.True);

        // CustomFixedUpdate syncs localRigidbody to syncRigidbody
        controller.CustomFixedUpdate(0.02f);
        Assert.That(_rbModule.GetOrCreateState(controller.m_localRigidbody).MoveCalls, Is.EqualTo(1));

        // OnPieceAdded + OnPieceRemoved
        var p1 = new GameObject("Piece1");
        p1.AddComponent<BoxCollider>();
        _stubGlobalPoints = new List<Vector3>
        {
          new(-1, -1, -1), new(1, -1, -1), new(-1, 1, -1), new(1, 1, -1),
          new(-1, -1, 1), new(1, -1, 1), new(-1, 1, 1), new(1, 1, 1)
        };
        controller.IsInitialPieceActivationComplete = true;
        controller.OnPieceAdded(p1);
        Assert.That(controller.GetPieceCount(), Is.EqualTo(1));

        // Duplicate OnPieceAdded does not duplicate dictionary entry
        controller.OnPieceAdded(p1);
        Assert.That(controller.GetPieceCount(), Is.EqualTo(1));

        // UpdateCollidersIgnoresOnChange & ApplyBoundaryConstraints
        controller.UpdateCollidersIgnoresOnChange(controller.m_prefabPieceDataItems[p1]);
        var samplePts = new List<Vector3> { Vector3.zero };
        Assert.That(controller.CallApplyBoundaryConstraints(samplePts), Is.SameAs(samplePts));

        // IgnoreAllCollisionsFromConvexColliders
        var hullColGo = new GameObject("HullCol");
        var hullCol = hullColGo.AddComponent<MeshCollider>();
        controller.m_convexHullAPI.convexHullMeshColliders.Add(hullCol);
        var vehColGo = new GameObject("VehCol");
        var vehCol = vehColGo.AddComponent<BoxCollider>();
        controller.vehicleCollidersToIgnore.Add(vehCol);
        controller.IgnoreAllCollisionsFromConvexColliders();
        Assert.That(_ignoreCollisionCalls, Is.GreaterThanOrEqualTo(2));

        // RebuildBoundsFromData (normal + exception catch path)
        var colliderData = new List<ConvexHullDataSerializer.ColliderData>
        {
          new(new[] { Vector3.zero, Vector3.right, Vector3.up }, new[] { 0, 1, 2 }, false)
        };
        controller.RebuildBoundsFromData(colliderData, isForced: true);
        Assert.That(_generateMeshCalls, Is.EqualTo(1));
        Assert.That(_postGenerateCalls, Is.EqualTo(1));

        _throwOnGenerateMesh = true;
        controller.RebuildBoundsFromData(colliderData, isForced: false);
        _throwOnGenerateMesh = false;

        // RebuildBounds foreground success
        controller.RebuildBounds(isForced: true);
        Assert.That(controller.isRebuildingVehicle, Is.False);

        // RebuildBounds background mode
        controller.selectedHullGenerationMode = BasePiecesController.HullGenerationMode.ConvexHullBackground;
        controller.RebuildBounds(isForced: true);
        Assert.That(_scheduleJobCalls, Is.EqualTo(1));

        // TryGenerateConvexHull unknown enum throws
        controller.selectedHullGenerationMode = (BasePiecesController.HullGenerationMode)999;
        Assert.Throws<ArgumentOutOfRangeException>(() => controller.TryGenerateConvexHull(500f, null));
        controller.selectedHullGenerationMode = BasePiecesController.HullGenerationMode.ConvexHullForeground;

        // OnPieceRemoved triggers cluster rebuild & bounds rebuild request
        controller.OnPieceRemoved(p1);
        Assert.That(controller.GetPieceCount(), Is.EqualTo(0));
        Assert.That(_scheduleRebuildCombinedCalls, Is.EqualTo(1));

        // Removing non-existent piece is a no-op
        controller.OnPieceRemoved(p1);

        // OnDisable cancels pending rebuild coroutine
        controller.OnDisable();
        Assert.That(controller._rebuildBoundsRoutineInstance, Is.Null);
      }
      finally
      {
        DisposePieceData(controller);
      }
    }
    finally
    {
      LayerHelpers.PhysicalLayerMask = origPhysical;
    }
  }

  [Test]
  public void OriginRecentering_And_ThrottleRoutine_WorkCorrectly()
  {
    var controller = CreateController();
    try
    {
      // Desired shift XZ vs XYZ
      var b = new Bounds(new Vector3(4f, 3f, -2f), Vector3.one * 2f);
      controller.recenterOnlyXZ = true;
      Assert.That(controller.CallGetDesiredLocalOriginShift(b), Is.EqualTo(new Vector3(4f, 0f, -2f)));
      controller.recenterOnlyXZ = false;
      Assert.That(controller.CallGetDesiredLocalOriginShift(b), Is.EqualTo(new Vector3(4f, 3f, -2f)));

      // ShouldApplyLocalOriginShift guards
      controller.enableOriginRecentering = false;
      Assert.That(controller.CallShouldApplyLocalOriginShift(Vector3.one * 5f), Is.False);
      controller.enableOriginRecentering = true;
      Assert.That(controller.CallShouldApplyLocalOriginShift(Vector3.zero), Is.False);
      Assert.That(controller.CallTryApplyLocalOriginShift(Vector3.zero), Is.False);
      Assert.That(controller.CallTryApplyLocalOriginShift(Vector3.right * 2f), Is.False); // empty pieces

      // Add a normal piece + a swivel child piece
      var p1 = new GameObject("NormalPiece");
      p1.transform.SetParent(controller.transform, false);
      p1.transform.localPosition = new Vector3(4f, 0f, 0f);
      var cube = new[]
      {
        new Vector3(3,-1,-1), new Vector3(5,-1,-1), new Vector3(3,1,-1), new Vector3(5,1,-1),
        new Vector3(3,-1,1), new Vector3(5,-1,1), new Vector3(3,1,1), new Vector3(5,1,1)
      };
      controller.m_prefabPieceDataItems[p1] = CreatePieceData(p1, cube);

      var swivelOnly = new GameObject("SwivelChild");
      controller.m_prefabPieceDataItems[swivelOnly] = CreatePieceData(swivelOnly, Array.Empty<Vector3>(), isSwivelChild: true);

      Vector3? shiftedEvent = null;
      controller.OnLocalOriginShiftApplied += s => shiftedEvent = s;

      // UpdateVehicleTrueCenter with UNSTABLE_canUpdateVehicleCentral = true
      _stubHullBounds = new Bounds(new Vector3(4f, 0f, 0f), Vector3.one * 2f);
      controller.HasClusterMeshesEnabled = true;
      controller.MinClusterThreshold = 1;
      controller.LandMovementController = controller.gameObject.AddComponent<VehicleLandMovementController>();
      controller.UNSTABLE_canUpdateVehicleCentral = true;

      controller.OnConvexHullGenerated(true);

      Assert.That(shiftedEvent, Is.EqualTo(new Vector3(4f, 0f, 0f)));
      Assert.That(_generateCombinedMeshesCalls, Is.EqualTo(1));
      Assert.That(_landInitCalls, Is.EqualTo(1));

      // No shift needed -> invokes onComplete(true) directly
      _stubHullBounds = new Bounds(Vector3.zero, Vector3.one * 2f);
      var completed = false;
      controller.UpdateVehicleTrueCenter(ok => completed = ok);
      Assert.That(completed, Is.True);

      // RebuildPrefabPieceDataForShiftedPieces
      controller.CallRebuildPrefabPieceDataForShiftedPieces(new List<GameObject> { p1 });
      Assert.That(controller.m_prefabPieceDataItems.ContainsKey(p1), Is.True);

      // OnConvexHullGenerated(false) schedules rebuild request
      controller.IsInitialPieceActivationComplete = true;
      controller._lastPieceRevision = 99;
      controller._lastRebuildPieceRevision = 1;
      controller.OnConvexHullGenerated(false);
      Assert.That(controller._rebuildBoundsRoutineInstance, Is.Not.Null);

      // Duplicate RequestBoundsRebuild is ignored while routine is active
      controller.RequestBoundsRebuild();

      // Step through RebuildBoundsThrottleRoutine
      controller._lastRebuildTime = -100f;
      BasePiecesController.RebuildPieceMinDelay = 0.01f;
      var throttleDone = false;
      var routine = controller.RebuildBoundsThrottleRoutine(() => throttleDone = true);
      while (routine.MoveNext()) { }
      Assert.That(throttleDone, Is.True);

      // RebuildBounds failure branch (empty pieces -> GenerateBoundedHull fails -> keeps revision retryable)
      DisposePieceData(controller);
      controller._lastRebuildPieceRevision = controller._lastPieceRevision;
      controller.RebuildBounds(isForced: true);
      Assert.That(controller.isRebuildingVehicle, Is.False);
      Assert.That(controller._lastRebuildPieceRevision, Is.Not.EqualTo(controller._lastPieceRevision));

      // Throttle routine with 0 pieces exits cleanly without callback
      var emptyCallbackCalled = false;
      var emptyRoutine = controller.RebuildBoundsThrottleRoutine(() => emptyCallbackCalled = true);
      while (emptyRoutine.MoveNext()) { }
      Assert.That(emptyCallbackCalled, Is.False);

      // Inactive guards
      controller.gameObject.SetActive(false);
      controller.RequestBoundsRebuild();
      controller.RebuildResetVariables(true);
      controller.RebuildBounds(true);
      controller.RebuildBoundsFromData(new List<ConvexHullDataSerializer.ColliderData>(), true);
    }
    finally
    {
      DisposePieceData(controller);
    }
  }
}
