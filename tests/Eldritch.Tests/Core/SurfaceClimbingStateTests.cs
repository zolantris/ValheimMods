using System;
using System.Collections.Generic;
using Eldritch.Core;
using Eldritch.Core.Nav;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;
using Zolantris.ModUtils;

namespace Eldritch.Tests.Core;

[TestFixture]
[NonParallelizable]
public class SurfaceClimbingStateTests
{
  private sealed class DummyHost : MonoBehaviour
  {
  }

  private sealed class FakePathfindingShim : IPathfindingShim
  {
    public Func<Vector3, Vector3, List<Vector3>, bool>? OnGetPath;

    public bool GetPath(Vector3 from, Vector3 to, List<Vector3> path, int agentType,
      bool requireFullPath = false, bool cleanup = true, bool havePath = false)
    {
      path.Clear();
      return OnGetPath != null && OnGetPath(from, to, path);
    }

    public bool TrySnapToNav(Vector3 center, int agentType, out Vector3 snapped)
    {
      snapped = center;
      return false;
    }

    public bool FindValidPoint(out Vector3 point, Vector3 center, float range, int agentType)
    {
      point = Vector3.zero;
      return false;
    }

    public bool HavePath(Vector3 from, Vector3 to, int agentType) => false;
  }

  private delegate bool RaycastDelegate(Vector3 origin, Vector3 direction, out RaycastHit hitInfo, float maxDistance, int layerMask);
  private delegate bool SphereCastDelegate(Vector3 origin, float radius, Vector3 direction, out RaycastHit hitInfo, float maxDistance, int layerMask);

  private static readonly Dictionary<Collider, bool> ColEnabled = new();
  private static readonly Dictionary<Collider, Bounds> ColBounds = new();
  private static readonly List<(Vector3 A, Vector3 B, Color C)> DrawnLines = new();
  private static readonly List<(Vector3 Origin, Vector3 Dir, Color C)> DrawnRays = new();
  private static RaycastDelegate? _raycastHandler;
  private static SphereCastDelegate? _sphereCastHandler;

  private EldritchCoreTestScope _scope = null!;
  private FakePathfindingShim _shim = null!;

  [SetUp]
  public void SetUp()
  {
    ColEnabled.Clear();
    ColBounds.Clear();
    DrawnLines.Clear();
    DrawnRays.Clear();
    _raycastHandler = null;
    _sphereCastHandler = null;

    _scope = new EldritchCoreTestScope("zolantris.eldritch.tests.core.surface_climbing");
    _shim = new FakePathfindingShim();
    Eldritch.Core.Nav.Pathfinding.Register(_shim);

    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.enabled)),
      new HarmonyMethod(typeof(SurfaceClimbingStateTests), nameof(GetColEnabled)));
    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)),
      new HarmonyMethod(typeof(SurfaceClimbingStateTests), nameof(GetColBounds)));

    _scope.PatchStrip(
      AccessTools.Method(typeof(Physics), nameof(Physics.Raycast),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }),
      new HarmonyMethod(typeof(SurfaceClimbingStateTests), nameof(PatchRaycast6)));
    _scope.PatchStrip(
      AccessTools.Method(typeof(Physics), nameof(Physics.Raycast),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int) }),
      new HarmonyMethod(typeof(SurfaceClimbingStateTests), nameof(PatchRaycast5)));
    _scope.PatchStrip(
      AccessTools.Method(typeof(Physics), nameof(Physics.SphereCast),
        new[] { typeof(Vector3), typeof(float), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int) }),
      new HarmonyMethod(typeof(SurfaceClimbingStateTests), nameof(PatchSphereCast6)));

    _scope.PatchStrip(
      AccessTools.Method(typeof(Debug), nameof(Debug.DrawLine),
        new[] { typeof(Vector3), typeof(Vector3), typeof(Color), typeof(float), typeof(bool) }),
      new HarmonyMethod(typeof(SurfaceClimbingStateTests), nameof(PatchDrawLine)));
    _scope.PatchStrip(
      AccessTools.Method(typeof(Debug), nameof(Debug.DrawRay),
        new[] { typeof(Vector3), typeof(Vector3), typeof(Color), typeof(float), typeof(bool) }),
      new HarmonyMethod(typeof(SurfaceClimbingStateTests), nameof(PatchDrawRay)));
  }

  [TearDown]
  public void TearDown()
  {
    _raycastHandler = null;
    _sphereCastHandler = null;
    _scope.Dispose();
  }

  private (SurfaceClimbingState State, GameObject Root, DummyHost Host) CreateRig()
  {
    var go = new GameObject("climber");
    var host = go.AddComponent<DummyHost>();
    var rb = go.AddComponent<Rigidbody>();
    var state = new SurfaceClimbingState();
    state.Init(host, rb, go.transform);
    return (state, go, host);
  }

  [Test]
  public void Init_SetsDefaultGroundMaskAndRecalculatesBodyFromEnabledColliders()
  {
    var go = new GameObject("climber");
    var host = go.AddComponent<DummyHost>();
    var rb = go.AddComponent<Rigidbody>();
    var disabledCol = go.AddComponent<BoxCollider>();
    ColEnabled[disabledCol] = false;
    ColBounds[disabledCol] = new Bounds(Vector3.zero, new Vector3(10f, 10f, 10f));

    var c1 = go.AddComponent<BoxCollider>();
    ColEnabled[c1] = true;
    ColBounds[c1] = new Bounds(new Vector3(0f, 1f, 0f), new Vector3(1f, 2f, 1f));

    var c2 = go.AddComponent<BoxCollider>();
    ColEnabled[c2] = true;
    ColBounds[c2] = new Bounds(new Vector3(0f, 2f, 0f), new Vector3(0.8f, 1f, 0.8f));

    var state = new SurfaceClimbingState();
    state.Init(host, rb, go.transform);

    Assert.That(EldritchCoreTestScope.GetField<LayerMask>(state, "solidMask"), Is.EqualTo(LayerHelpers.GroundLayers));
    Assert.That(EldritchCoreTestScope.GetField<float>(state, "bodyHeight"), Is.EqualTo(2.5f).Within(1e-4f));
    Assert.That(EldritchCoreTestScope.GetField<float>(state, "bodyRadius"), Is.EqualTo(0.325f).Within(1e-4f));
  }

  [Test]
  public void DebugPlanTo_WhenDrawDebugDisabled_SkipsPlanningAndDrawing()
  {
    var (state, _, _) = CreateRig();
    EldritchCoreTestScope.SetField(state, "drawDebug", false);

    state.DebugPlanTo(new Vector3(0f, 0f, 5f));

    Assert.That(DrawnLines, Is.Empty);
    Assert.That(DrawnRays, Is.Empty);
  }

  [Test]
  public void DebugPlanTo_SameFloorDirectPath_DrawsWalkSegmentsAndCachesUntilCooldown()
  {
    var (state, root, _) = CreateRig();
    root.transform.position = new Vector3(0f, 0.2f, 0f);
    var pathCalls = 0;

    // GroundSnap hits Y=0
    _raycastHandler = (Vector3 origin, Vector3 dir, out RaycastHit hit, float maxDist, int mask) =>
    {
      hit = new RaycastHit { point = new Vector3(origin.x, 0f, origin.z), normal = Vector3.up, distance = origin.y };
      return true;
    };
    _shim.OnGetPath = (from, to, path) =>
    {
      pathCalls++;
      path.Add(from);
      path.Add(new Vector3(2f, 0f, 2f));
      path.Add(to);
      return true;
    };

    state.DebugPlanTo(new Vector3(4f, 0.1f, 0f));
    Assert.That(pathCalls, Is.EqualTo(1));
    Assert.That(DrawnLines.Count, Is.EqualTo(2));
    Assert.That(DrawnRays, Is.Empty);
    Assert.That(DrawnLines[0].C, Is.EqualTo(new Color(0.2f, 1f, 1f)));

    // Calling again within cooldown reuses cache
    DrawnLines.Clear();
    _scope.Unity.StepUpdate(0.1f);
    state.DebugPlanTo(new Vector3(4f, 0.1f, 0f));
    Assert.That(pathCalls, Is.EqualTo(1));
    Assert.That(DrawnLines.Count, Is.EqualTo(2));

    // After cooldown expires, replans
    _scope.Unity.StepUpdate(0.5f);
    state.DebugPlanTo(new Vector3(4f, 0.1f, 0f));
    Assert.That(pathCalls, Is.EqualTo(2));
  }

  [Test]
  public void DebugPlanTo_MantlePortalPath_PlansAndDrawsYellowMantlePortal()
  {
    var (state, root, _) = CreateRig();
    root.transform.position = Vector3.zero;
    var target = new Vector3(0f, 2.5f, 4f);

    // Wall face hit at z=1.5, y=1.5; step-over down ray lands on y=2.5
    _sphereCastHandler = (Vector3 origin, float radius, Vector3 dir, out RaycastHit hit, float maxDist, int mask) =>
    {
      if (origin.z > 0.5f && origin.z < 2.2f)
      {
        hit = new RaycastHit
        {
          point = new Vector3(origin.x, 1.5f, 1.5f),
          normal = Vector3.back,
          distance = 0.2f
        };
        return true;
      }
      hit = default;
      return false;
    };

    _raycastHandler = (Vector3 origin, Vector3 dir, out RaycastHit hit, float maxDist, int mask) =>
    {
      // Step-over raycast starts at y=4.05 (> 3.5) and lands on ledge y=2.5
      if (origin.y > 3.5f && origin.z < 3f)
      {
        hit = new RaycastHit { point = new Vector3(origin.x, 2.5f, origin.z), normal = Vector3.up, distance = 1.55f };
        return true;
      }
      // GroundSnap for climber/mantle approach hits ground at y=0
      if (origin.y <= 3.5f && origin.z < 3f)
      {
        hit = new RaycastHit { point = new Vector3(origin.x, 0f, origin.z), normal = Vector3.up, distance = origin.y };
        return true;
      }
      hit = default;
      return false;
    };

    _shim.OnGetPath = (from, to, path) =>
    {
      // Connect any two points on the same floor
      if (Mathf.Abs(from.y - to.y) <= 0.9f)
      {
        path.Add(from);
        path.Add(to);
        return true;
      }
      return false;
    };

    state.DebugPlanTo(target);

    Assert.That(DrawnLines.Exists(l => l.C == new Color(1f, 1f, 0.2f)), Is.True); // yellow mantle portal
    Assert.That(DrawnRays.Count, Is.GreaterThanOrEqualTo(1));
  }

  [Test]
  public void DebugPlanTo_IngressPortalPath_RanksCandidatesAndDrawsMagentaPortal()
  {
    var (state, root, _) = CreateRig();
    root.transform.position = new Vector3(0f, 3f, 0f);
    var target = new Vector3(0f, 0f, 5f);

    // Every downward probe sees an upper floor at y=3 and a lower drop floor at y=0 (more than 6 candidates -> exercises worst-replacement!)
    var rayCount = 0;
    _raycastHandler = (Vector3 origin, Vector3 dir, out RaycastHit hit, float maxDist, int mask) =>
    {
      rayCount++;
      if (origin.y > 3.5f && maxDist >= 4f && maxDist < 7f)
      {
        hit = new RaycastHit { point = new Vector3(origin.x, 3f, origin.z), normal = Vector3.up, distance = origin.y - 3f };
        return true;
      }
      if (origin.y > 3.0f && origin.y < 3.5f && maxDist > 5f)
      {
        hit = new RaycastHit { point = new Vector3(origin.x, 0f, origin.z), normal = Vector3.up, distance = 3.2f };
        return true;
      }
      hit = default;
      return false;
    };

    _shim.OnGetPath = (from, to, path) =>
    {
      if (Mathf.Abs(from.y - to.y) <= 0.9f)
      {
        path.Add(from);
        path.Add(to);
        return true;
      }
      return false;
    };

    state.DebugPlanTo(target);

    Assert.That(rayCount, Is.GreaterThan(10));
    Assert.That(DrawnLines.Exists(l => l.C == new Color(1f, 0f, 1f)), Is.True); // magenta ingress portal
    Assert.That(DrawnRays.Count, Is.GreaterThanOrEqualTo(1));
  }

  [Test]
  public void DebugPlanTo_NoValidPathOrShortNavCorners_DrawsNothing()
  {
    var (state, root, _) = CreateRig();
    root.transform.position = Vector3.zero;

    // Return single corner (< 2) so TryGetNavCorners returns false
    _shim.OnGetPath = (from, to, path) =>
    {
      path.Add(from);
      return true;
    };

    // Zero planar target distance also exercises fallback direction branch
    state.DebugPlanTo(new Vector3(0f, 5f, 0f));

    Assert.That(DrawnLines, Is.Empty);
    Assert.That(DrawnRays, Is.Empty);
  }

  [Test]
  public void DebugPlanTo_RejectsInvalidMantleHeightsLowAscentAndSteepDrops()
  {
    var (state, root, _) = CreateRig();
    root.transform.position = Vector3.zero;

    // 1) Mantle face too low (h < minLedge)
    _sphereCastHandler = (Vector3 origin, float radius, Vector3 dir, out RaycastHit hit, float maxDist, int mask) =>
    {
      hit = new RaycastHit { point = new Vector3(origin.x, 0.1f, 1.5f), normal = Vector3.back, distance = 0.2f };
      return true;
    };
    state.DebugPlanTo(new Vector3(0f, 3f, 4f));
    Assert.That(DrawnLines, Is.Empty);

    // 2) Mantle valid face but step-over down ray misses
    _scope.Unity.StepUpdate(0.6f);
    _sphereCastHandler = (Vector3 origin, float radius, Vector3 dir, out RaycastHit hit, float maxDist, int mask) =>
    {
      hit = new RaycastHit { point = new Vector3(origin.x, 1.5f, 1.5f), normal = Vector3.back, distance = 0.2f };
      return true;
    };
    _raycastHandler = (Vector3 origin, Vector3 dir, out RaycastHit hit, float maxDist, int mask) =>
    {
      hit = default;
      return false;
    };
    state.DebugPlanTo(new Vector3(0f, 3f, 4f));
    Assert.That(DrawnLines, Is.Empty);

    // 3) Mantle valid face + step-over hits below minAscent
    _scope.Unity.StepUpdate(0.6f);
    _raycastHandler = (Vector3 origin, Vector3 dir, out RaycastHit hit, float maxDist, int mask) =>
    {
      if (origin.y > 3.5f)
      {
        hit = new RaycastHit { point = new Vector3(origin.x, 0.1f, origin.z), normal = Vector3.up, distance = 3.9f };
        return true;
      }
      hit = default;
      return false;
    };
    state.DebugPlanTo(new Vector3(0f, 3f, 4f));
    Assert.That(DrawnLines, Is.Empty);

    // 4) Steep ingress drop normal (> 45 deg) and out-of-range drop delta rejected
    _scope.Unity.StepUpdate(0.6f);
    _sphereCastHandler = null;
    _raycastHandler = (Vector3 origin, Vector3 dir, out RaycastHit hit, float maxDist, int mask) =>
    {
      if (origin.y > 1.0f && maxDist < 5f)
      {
        hit = new RaycastHit { point = new Vector3(origin.x, 3f, origin.z), normal = Vector3.up, distance = 1f };
        return true;
      }
      if (origin.y > 3.0f && maxDist > 5f)
      {
        hit = new RaycastHit { point = new Vector3(origin.x, 0f, origin.z), normal = Vector3.right, distance = 3f };
        return true;
      }
      hit = default;
      return false;
    };
    state.DebugPlanTo(new Vector3(0f, 0f, 4f));
    Assert.That(DrawnLines, Is.Empty);
  }

  private static bool GetColEnabled(Collider __instance, ref bool __result)
  {
    __result = !ColEnabled.TryGetValue(__instance, out var v) || v;
    return false;
  }

  private static bool GetColBounds(Collider __instance, ref Bounds __result)
  {
    __result = ColBounds.TryGetValue(__instance, out var b) ? b : new Bounds(Vector3.zero, Vector3.zero);
    return false;
  }

  private static bool PatchRaycast6(Vector3 origin, Vector3 direction, out RaycastHit hitInfo, float maxDistance, int layerMask, QueryTriggerInteraction queryTriggerInteraction, ref bool __result)
  {
    hitInfo = default;
    __result = _raycastHandler != null && _raycastHandler(origin, direction, out hitInfo, maxDistance, layerMask);
    return false;
  }

  private static bool PatchRaycast5(Vector3 origin, Vector3 direction, out RaycastHit hitInfo, float maxDistance, int layerMask, ref bool __result)
  {
    hitInfo = default;
    __result = _raycastHandler != null && _raycastHandler(origin, direction, out hitInfo, maxDistance, layerMask);
    return false;
  }

  private static bool PatchSphereCast6(Vector3 origin, float radius, Vector3 direction, out RaycastHit hitInfo, float maxDistance, int layerMask, ref bool __result)
  {
    hitInfo = default;
    __result = _sphereCastHandler != null && _sphereCastHandler(origin, radius, direction, out hitInfo, maxDistance, layerMask);
    return false;
  }

  private static bool PatchDrawLine(Vector3 start, Vector3 end, Color color, float duration, bool depthTest)
  {
    DrawnLines.Add((start, end, color));
    return false;
  }

  private static bool PatchDrawRay(Vector3 start, Vector3 dir, Color color, float duration, bool depthTest)
  {
    DrawnRays.Add((start, dir, color));
    return false;
  }
}
