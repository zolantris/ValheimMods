using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.SharedScripts;

[TestFixture]
[NonParallelizable]
public class MeshBoundsVisualizerTests
{
  private delegate bool RaycastDelegate(Vector3 origin, Vector3 direction, out RaycastHit hitInfo, float maxDistance, int layerMask);

  private static readonly FieldInfo DebugCubeListField =
    typeof(MeshBoundsVisualizer).GetField("debugCubeWithLabel", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo HitColliderIdField =
    typeof(RaycastHit).GetField("m_Collider", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private LayerMask _prevCustomRaftLayerMask;

  private static bool _fakeIsEditor;
  private static bool _fakeIsPlaying = true;
  private static Camera? _fakeMainCamera;
  private static RaycastDelegate? _raycastHandler;
  private static int _nextColliderId = 1;

  private static readonly Dictionary<int, Collider> CollidersById = new();
  private static readonly Dictionary<MeshCollider, Mesh?> MeshColliderMeshes = new();
  private static readonly Dictionary<Collider, Bounds> ColliderBounds = new();
  private static readonly Dictionary<TextMesh, string> TextMeshStrings = new();
  private static readonly Dictionary<TextMesh, float> TextMeshSizes = new();
  private static readonly Dictionary<TextMesh, Color> TextMeshColors = new();
  private static readonly List<(Vector3 start, Vector3 end, Color color)> DebugLines = new();
  private static readonly List<(Vector3 start, Vector3 dir, Color color, float duration)> DebugRays = new();
  private static readonly List<string> LoggedErrors = new();
  private static readonly List<string> LoggedMessages = new();
  private static readonly List<Transform> LookAtTargets = new();
  private static readonly List<Vector3> RotateCalls = new();

  [SetUp]
  public void SetUp()
  {
    _prevCustomRaftLayerMask = LayerHelpers.CustomRaftLayerMask;
    LayerHelpers.CustomRaftLayerMask = 1 << LayerHelpers.CustomRaftLayer;

    _fakeIsEditor = false;
    _fakeIsPlaying = true;
    _fakeMainCamera = null;
    _raycastHandler = null;
    _nextColliderId = 1;

    CollidersById.Clear();
    MeshColliderMeshes.Clear();
    ColliderBounds.Clear();
    TextMeshStrings.Clear();
    TextMeshSizes.Clear();
    TextMeshColors.Clear();
    DebugLines.Clear();
    DebugRays.Clear();
    LoggedErrors.Clear();
    LoggedMessages.Clear();
    LookAtTargets.Clear();
    RotateCalls.Clear();

    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityRenderingHarnessModule());

    _harmony = new Harmony($"com.valheimvehicles.tests.meshboundsvisualizer.{Guid.NewGuid():N}");
    PatchUnityApis();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    LayerHelpers.CustomRaftLayerMask = _prevCustomRaftLayerMask;
    _raycastHandler = null;
    _fakeMainCamera = null;
    CollidersById.Clear();
    MeshColliderMeshes.Clear();
    ColliderBounds.Clear();
    TextMeshStrings.Clear();
    TextMeshSizes.Clear();
    TextMeshColors.Clear();
    DebugLines.Clear();
    DebugRays.Clear();
    LoggedErrors.Clear();
    LoggedMessages.Clear();
    LookAtTargets.Clear();
    RotateCalls.Clear();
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
          prefix: new HarmonyMethod(typeof(MeshBoundsVisualizerTests), prefixName),
          transpiler: new HarmonyMethod(typeof(MeshBoundsVisualizerTests), nameof(StripOriginalBody)));
      }
    }

    PatchMethod(AccessTools.PropertyGetter(typeof(Application), nameof(Application.isEditor)), nameof(GetIsEditor));
    PatchMethod(AccessTools.PropertyGetter(typeof(Application), nameof(Application.isPlaying)), nameof(GetIsPlaying));
    PatchMethod(AccessTools.PropertyGetter(typeof(Camera), nameof(Camera.main)), nameof(GetMainCamera));

    PatchMethod(AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(GetMeshColliderSharedMesh));
    PatchMethod(AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(SetMeshColliderSharedMesh));
    PatchMethod(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)), nameof(GetColliderBounds));

    PatchMethod(
      AccessTools.Method(typeof(Physics), nameof(Physics.Raycast),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int) }),
      nameof(Physics_Raycast));
    PatchMethod(AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.collider)), nameof(RaycastHit_GetCollider));

    PatchMethod(AccessTools.Method(typeof(GameObject), nameof(GameObject.CreatePrimitive), new[] { typeof(PrimitiveType) }), nameof(CreatePrimitive));
    PatchMethod(AccessTools.PropertyGetter(typeof(TextMesh), nameof(TextMesh.text)), nameof(GetTextMeshText));
    PatchMethod(AccessTools.PropertySetter(typeof(TextMesh), nameof(TextMesh.text)), nameof(SetTextMeshText));
    PatchMethod(AccessTools.PropertyGetter(typeof(TextMesh), nameof(TextMesh.characterSize)), nameof(GetTextMeshSize));
    PatchMethod(AccessTools.PropertySetter(typeof(TextMesh), nameof(TextMesh.characterSize)), nameof(SetTextMeshSize));
    PatchMethod(AccessTools.PropertyGetter(typeof(TextMesh), nameof(TextMesh.color)), nameof(GetTextMeshColor));
    PatchMethod(AccessTools.PropertySetter(typeof(TextMesh), nameof(TextMesh.color)), nameof(SetTextMeshColor));

    PatchMethod(AccessTools.Method(typeof(Transform), nameof(Transform.LookAt), new[] { typeof(Transform) }), nameof(Transform_LookAt));
    PatchMethod(AccessTools.Method(typeof(Transform), nameof(Transform.Rotate), new[] { typeof(float), typeof(float), typeof(float) }), nameof(Transform_Rotate));

    PatchMethod(AccessTools.Method(typeof(Debug), nameof(Debug.DrawLine), new[] { typeof(Vector3), typeof(Vector3), typeof(Color) }), nameof(Debug_DrawLine));
    PatchMethod(AccessTools.Method(typeof(Debug), nameof(Debug.DrawRay), new[] { typeof(Vector3), typeof(Vector3), typeof(Color), typeof(float) }), nameof(Debug_DrawRay));
    PatchMethod(AccessTools.Method(typeof(Debug), nameof(Debug.LogError), new[] { typeof(object) }), nameof(Debug_LogError));
    PatchMethod(AccessTools.Method(typeof(Debug), nameof(Debug.Log), new[] { typeof(object) }), nameof(Debug_Log));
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

  private static bool GetIsEditor(ref bool __result) { __result = _fakeIsEditor; return false; }
  private static bool GetIsPlaying(ref bool __result) { __result = _fakeIsPlaying; return false; }
  private static bool GetMainCamera(ref Camera? __result) { __result = _fakeMainCamera; return false; }

  private static bool GetMeshColliderSharedMesh(MeshCollider __instance, ref Mesh? __result)
  {
    MeshColliderMeshes.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool SetMeshColliderSharedMesh(MeshCollider __instance, Mesh? value)
  {
    MeshColliderMeshes[__instance] = value;
    return false;
  }

  private static bool GetColliderBounds(Collider __instance, ref Bounds __result)
  {
    __result = ColliderBounds.TryGetValue(__instance, out var b) ? b : new Bounds(Vector3.zero, Vector3.one * 2f);
    return false;
  }

  private static bool Physics_Raycast(Vector3 origin, Vector3 direction, out RaycastHit hitInfo, float maxDistance, int layerMask, ref bool __result)
  {
    if (_raycastHandler != null)
    {
      __result = _raycastHandler(origin, direction, out hitInfo, maxDistance, layerMask);
      return false;
    }
    hitInfo = default;
    __result = false;
    return false;
  }

  private static bool RaycastHit_GetCollider(RaycastHit __instance, ref Collider? __result)
  {
    var id = (int)HitColliderIdField.GetValue(__instance)!;
    CollidersById.TryGetValue(id, out __result);
    return false;
  }

  private static bool CreatePrimitive(PrimitiveType type, ref GameObject __result)
  {
    var go = new GameObject(type.ToString());
    var mr = (MeshRenderer)RuntimeHelpers.GetUninitializedObject(typeof(MeshRenderer));
    UnityTestHarness.Current!.Registry.RegisterComponent(go, mr);
    __result = go;
    return false;
  }

  private static bool GetTextMeshText(TextMesh __instance, ref string __result)
  {
    __result = TextMeshStrings.TryGetValue(__instance, out var s) ? s : string.Empty;
    return false;
  }

  private static bool SetTextMeshText(TextMesh __instance, string value)
  {
    TextMeshStrings[__instance] = value;
    return false;
  }

  private static bool GetTextMeshSize(TextMesh __instance, ref float __result)
  {
    __result = TextMeshSizes.TryGetValue(__instance, out var s) ? s : 1f;
    return false;
  }

  private static bool SetTextMeshSize(TextMesh __instance, float value)
  {
    TextMeshSizes[__instance] = value;
    return false;
  }

  private static bool GetTextMeshColor(TextMesh __instance, ref Color __result)
  {
    __result = TextMeshColors.TryGetValue(__instance, out var c) ? c : Color.white;
    return false;
  }

  private static bool SetTextMeshColor(TextMesh __instance, Color value)
  {
    TextMeshColors[__instance] = value;
    return false;
  }

  private static bool Transform_LookAt(Transform target)
  {
    LookAtTargets.Add(target);
    return false;
  }

  private static bool Transform_Rotate(float xAngle, float yAngle, float zAngle)
  {
    RotateCalls.Add(new Vector3(xAngle, yAngle, zAngle));
    return false;
  }

  private static bool Debug_DrawLine(Vector3 start, Vector3 end, Color color)
  {
    DebugLines.Add((start, end, color));
    return false;
  }

  private static bool Debug_DrawRay(Vector3 start, Vector3 dir, Color color, float duration)
  {
    DebugRays.Add((start, dir, color, duration));
    return false;
  }

  private static bool Debug_LogError(object message)
  {
    LoggedErrors.Add(message?.ToString() ?? string.Empty);
    return false;
  }

  private static bool Debug_Log(object message)
  {
    LoggedMessages.Add(message?.ToString() ?? string.Empty);
    return false;
  }

  private static RaycastHit MakeHit(Collider col, Vector3 point)
  {
    var id = _nextColliderId++;
    CollidersById[id] = col;
    RaycastHit hit = default;
    hit.point = point;
    object boxed = hit;
    HitColliderIdField.SetValue(boxed, id);
    return (RaycastHit)boxed;
  }

  private MeshBoundsVisualizer CreateVisualizer()
  {
    var go = new GameObject("BoundsVisualizer");
    var viz = go.AddComponent<MeshBoundsVisualizer>();
    _unity.Lifecycle.FlushPendingStarts();
    return viz;
  }

  private (GameObject go, MeshCollider col, Mesh? mesh) CreateMeshCollider(string name, Bounds bounds, bool withMesh = true)
  {
    var go = new GameObject(name);
    var col = (MeshCollider)RuntimeHelpers.GetUninitializedObject(typeof(MeshCollider));
    _unity.Registry.RegisterComponent(go, col);
    ColliderBounds[col] = bounds;
    Mesh? mesh = withMesh ? (Mesh)FormatterServices.GetUninitializedObject(typeof(Mesh)) : null;
    MeshColliderMeshes[col] = mesh;
    return (go, col, mesh);
  }

  private Camera CreateMainCamera()
  {
    var camGo = new GameObject("MainCamera");
    camGo.transform.position = new Vector3(0f, 5f, -10f);
    var cam = (Camera)RuntimeHelpers.GetUninitializedObject(typeof(Camera));
    _unity.Registry.RegisterComponent(camGo, cam);
    _fakeMainCamera = cam;
    return cam;
  }

  private static List<GameObject> GetDebugCubes(MeshBoundsVisualizer viz)
  {
    return (List<GameObject>)DebugCubeListField.GetValue(viz)!;
  }

  [Test]
  public void Start_SetsLayerMaskFromCustomRaftLayerMask()
  {
    var viz = CreateVisualizer();
    Assert.That(viz.layerMask.value, Is.EqualTo(LayerHelpers.CustomRaftLayerMask.value));
  }

  [Test]
  public void CalculateAndVisualizeBounds_ReturnsEmptyWhenInactiveOrMeshNull()
  {
    var viz = CreateVisualizer();
    var (colGo, col, _) = CreateMeshCollider("Hull", new Bounds(Vector3.zero, new Vector3(4f, 2f, 6f)), withMesh: false);

    // Null sharedMesh logs error and returns empty.
    var nullMeshResult = viz.CalculateAndVisualizeBounds(col, colGo.transform);
    Assert.That(nullMeshResult, Is.Empty);
    Assert.That(LoggedErrors, Does.Contain("Mesh is null!"));

    // Inactive visualizer returns empty immediately.
    viz.gameObject.SetActive(false);
    var inactiveResult = viz.CalculateAndVisualizeBounds(col, colGo.transform);
    Assert.That(inactiveResult, Is.Empty);
  }

  [Test]
  public void CalculateAndVisualizeBounds_WhenRaycastsMiss_FallsBackToBoundsDrawsDebugAndCreatesCubesAndLabels()
  {
    var cam = CreateMainCamera();
    var viz = CreateVisualizer();
    viz.shouldDrawRaycast = true;
    viz.shouldDrawCubes = true;
    viz.showDebugCubes = true;
    viz.showDebugText = true;
    viz.cubeSize = 0.5f;
    viz.cubeColor = Color.cyan;
    viz.textColor = Color.magenta;

    var bounds = new Bounds(new Vector3(1f, 2f, 3f), new Vector3(4f, 2f, 6f)); // extents (2, 1, 3)
    var (hullGo, col, _) = CreateMeshCollider("HullMesh", bounds);

    var points = viz.CalculateAndVisualizeBounds(col, hullGo.transform);

    Assert.That(points, Has.Count.EqualTo(4));
    Assert.That(points[0].direction, Is.EqualTo(MeshBoundsVisualizer.Direction.Forward));
    Assert.That(points[0].point, Is.EqualTo(bounds.center + new Vector3(0f, 0f, 3f)));
    Assert.That(points[1].direction, Is.EqualTo(MeshBoundsVisualizer.Direction.Left));
    Assert.That(points[1].point, Is.EqualTo(bounds.center + new Vector3(-2f, 0f, 0f)));
    Assert.That(points[2].direction, Is.EqualTo(MeshBoundsVisualizer.Direction.Right));
    Assert.That(points[2].point, Is.EqualTo(bounds.center + new Vector3(2f, 0f, 0f)));
    Assert.That(points[3].direction, Is.EqualTo(MeshBoundsVisualizer.Direction.Backward));
    Assert.That(points[3].point, Is.EqualTo(bounds.center + new Vector3(0f, 0f, -3f)));

    // 4 corner lines and 8 debug rays (4 corners + 4 centers).
    Assert.That(DebugLines, Has.Count.EqualTo(4));
    Assert.That(DebugRays, Has.Count.EqualTo(8));
    Assert.That(LoggedMessages, Has.Count.EqualTo(8));

    var cubes = GetDebugCubes(viz);
    Assert.That(cubes, Has.Count.EqualTo(4));
    for (var i = 0; i < 4; i++)
    {
      Assert.That(cubes[i].transform.parent, Is.SameAs(viz.transform));
      Assert.That(cubes[i].transform.position, Is.EqualTo(points[i].point));
      var cubeTransform = cubes[i].transform.GetChild(0);
      Assert.That(cubeTransform.localScale, Is.EqualTo(Vector3.one * 0.5f));
      Assert.That(cubeTransform.GetComponent<Renderer>().material.color, Is.EqualTo(Color.cyan));

      var textObj = cubes[i].transform.GetChild(1).gameObject;
      var tm = textObj.GetComponent<TextMesh>();
      Assert.That(tm.text, Is.EqualTo(MeshBoundsVisualizer.centerNames[i]));
      Assert.That(tm.characterSize, Is.EqualTo(0.2f));
      Assert.That(tm.color, Is.EqualTo(Color.magenta));
    }

    Assert.That(LookAtTargets, Has.Count.EqualTo(4));
    Assert.That(LookAtTargets[0], Is.SameAs(cam.transform));
    Assert.That(RotateCalls, Has.Count.EqualTo(4));
    Assert.That(RotateCalls[0], Is.EqualTo(new Vector3(0f, 180f, 0f)));

    // Calling again with identical points hits cache and avoids recreating debug objects.
    var originalCube = cubes[0];
    viz.CalculateAndVisualizeBounds(col, hullGo.transform);
    Assert.That(GetDebugCubes(viz)[0], Is.SameAs(originalCube));

    // Disabling destroys and clears debug objects.
    viz.gameObject.SetActive(false);
    Assert.That(GetDebugCubes(viz), Is.Empty);
    Assert.That(originalCube == null, Is.True);
  }

  [Test]
  public void CalculateAndVisualizeBounds_WhenRaycastHitsMatchingMeshCollider_ReturnsHitPoints()
  {
    CreateMainCamera();
    var viz = CreateVisualizer();
    viz.shouldDrawCubes = false;

    var bounds = new Bounds(Vector3.zero, new Vector3(10f, 2f, 10f));
    var (hullGo, col, _) = CreateMeshCollider("HullMesh", bounds);

    var hitIndex = 0;
    _raycastHandler = (Vector3 origin, Vector3 direction, out RaycastHit hit, float maxDist, int mask) =>
    {
      Assert.That(maxDist, Is.EqualTo(30f));
      Assert.That(mask, Is.EqualTo(viz.layerMask.value));
      hit = MakeHit(col, new Vector3(hitIndex++, 0f, 0f));
      return true;
    };

    var points = viz.CalculateAndVisualizeBounds(col, hullGo.transform);

    Assert.That(points, Has.Count.EqualTo(4));
    // First 4 hits are corners; next 4 hits are center points.
    Assert.That(points[0].point, Is.EqualTo(new Vector3(4f, 0f, 0f)));
    Assert.That(points[1].point, Is.EqualTo(new Vector3(5f, 0f, 0f)));
    Assert.That(points[2].point, Is.EqualTo(new Vector3(6f, 0f, 0f)));
    Assert.That(points[3].point, Is.EqualTo(new Vector3(7f, 0f, 0f)));
    Assert.That(GetDebugCubes(viz), Is.Empty);
  }

  [Test]
  public void DrawDebugCubesAndLabels_SkipsInEditorEditMode_AndRespectsShowFlags()
  {
    CreateMainCamera();
    var viz = CreateVisualizer();
    var (hullGo, col, _) = CreateMeshCollider("HullMesh", new Bounds(Vector3.zero, Vector3.one * 2f));

    // In editor edit mode, no debug cubes are spawned.
    _fakeIsEditor = true;
    _fakeIsPlaying = false;
    viz.CalculateAndVisualizeBounds(col, hullGo.transform);
    Assert.That(GetDebugCubes(viz), Is.Empty);

    // In play mode with showDebugCubes = false and showDebugText = false, container objects have no children.
    _fakeIsEditor = false;
    _fakeIsPlaying = true;
    viz.showDebugCubes = false;
    viz.showDebugText = false;
    viz.CalculateAndVisualizeBounds(col, hullGo.transform);
    var cubes = GetDebugCubes(viz);
    Assert.That(cubes, Has.Count.EqualTo(4));
    Assert.That(cubes[0].transform.childCount, Is.EqualTo(0));

    // OnDestroy clears created debug objects.
    var firstContainer = cubes[0];
    UnityEngine.Object.Destroy(viz.gameObject);
    Assert.That(firstContainer == null, Is.True);
  }
}
