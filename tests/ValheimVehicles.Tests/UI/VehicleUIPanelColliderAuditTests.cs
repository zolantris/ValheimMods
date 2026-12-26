using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.UI;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
[NonParallelizable]
public class VehicleUIPanelColliderAuditTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  private static readonly Dictionary<Collider, bool> ColliderEnabled = new(RefEq<Collider>.Instance);
  private static readonly Dictionary<Collider, bool> ColliderIsTrigger = new(RefEq<Collider>.Instance);
  private static readonly Dictionary<Collider, Bounds> ColliderBounds = new(RefEq<Collider>.Instance);
  private static readonly Dictionary<Collider, LayerMask> ColliderIncludeLayers = new(RefEq<Collider>.Instance);
  private static readonly Dictionary<Collider, LayerMask> ColliderExcludeLayers = new(RefEq<Collider>.Instance);
  private static readonly Dictionary<Collider, Rigidbody?> ColliderAttachedBody = new(RefEq<Collider>.Instance);
  private static readonly Dictionary<Rigidbody, LayerMask> BodyIncludeLayers = new(RefEq<Rigidbody>.Instance);
  private static readonly Dictionary<Rigidbody, LayerMask> BodyExcludeLayers = new(RefEq<Rigidbody>.Instance);
  private static readonly HashSet<(Collider, Collider)> IgnoredPairs = new();
  private static readonly HashSet<(int, int)> IgnoredLayerPairs = new();
  private static Collider[] _overlapBoxResults = Array.Empty<Collider>();
  private static int _ignoreCollisionCalls;

  private static VehicleManager? _resolvedTarget;
  private static bool _resolveSuccess;
  private static string _resolveError = string.Empty;

  private sealed class RefEq<T> : IEqualityComparer<T> where T : class
  {
    public static readonly RefEq<T> Instance = new();
    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
    public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    ResetState();

    _harmony = new Harmony($"com.valheimvehicles.tests.collideraudit.{Guid.NewGuid():N}");

    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.enabled)), nameof(Collider_GetEnabled));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.isTrigger)), nameof(Collider_GetIsTrigger));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)), nameof(Collider_GetBounds));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(Collider_GetIncludeLayers));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.excludeLayers)), nameof(Collider_GetExcludeLayers));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.attachedRigidbody)), nameof(Collider_GetAttachedRigidbody));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.includeLayers)), nameof(Body_GetIncludeLayers));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.excludeLayers)), nameof(Body_GetExcludeLayers));

    PatchStrip(
      AccessTools.Method(typeof(Physics), nameof(Physics.GetIgnoreCollision), new[] { typeof(Collider), typeof(Collider) }),
      nameof(Physics_GetIgnoreCollision));
    PatchStrip(
      AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }),
      nameof(Physics_IgnoreCollision));
    PatchStrip(
      AccessTools.Method(typeof(Physics), nameof(Physics.GetIgnoreLayerCollision), new[] { typeof(int), typeof(int) }),
      nameof(Physics_GetIgnoreLayerCollision));
    PatchStrip(
      AccessTools.Method(
        typeof(Physics),
        nameof(Physics.OverlapBox),
        new[] { typeof(Vector3), typeof(Vector3), typeof(Quaternion), typeof(int), typeof(QueryTriggerInteraction) }),
      nameof(Physics_OverlapBox));

    PatchPrefix(AccessTools.Method(typeof(VehicleManager), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleUIPanel), "ResolveTargetVehicle"), nameof(Panel_ResolveTargetVehicle));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    ResetState();
    _unity.Dispose();
  }

  private static void ResetState()
  {
    ColliderEnabled.Clear();
    ColliderIsTrigger.Clear();
    ColliderBounds.Clear();
    ColliderIncludeLayers.Clear();
    ColliderExcludeLayers.Clear();
    ColliderAttachedBody.Clear();
    BodyIncludeLayers.Clear();
    BodyExcludeLayers.Clear();
    IgnoredPairs.Clear();
    IgnoredLayerPairs.Clear();
    _overlapBoxResults = Array.Empty<Collider>();
    _ignoreCollisionCalls = 0;
    _resolvedTarget = null;
    _resolveSuccess = false;
    _resolveError = string.Empty;
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(VehicleUIPanelColliderAuditTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(VehicleUIPanelColliderAuditTests), prefixName),
      transpiler: new HarmonyMethod(typeof(VehicleUIPanelColliderAuditTests), nameof(StripOriginalBody)));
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

  private static bool Panel_ResolveTargetVehicle(ref global::ValheimVehicles.UI.State.VehicleTargetResolution<VehicleManager> __result)
  {
    __result = new global::ValheimVehicles.UI.State.VehicleTargetResolution<VehicleManager>(
      _resolveSuccess,
      false,
      _resolvedTarget,
      _resolveError);
    return false;
  }

  private static bool Collider_GetEnabled(Collider __instance, ref bool __result)
  {
    __result = !ColliderEnabled.TryGetValue(__instance, out var v) || v;
    return false;
  }

  private static bool Collider_GetIsTrigger(Collider __instance, ref bool __result)
  {
    __result = ColliderIsTrigger.TryGetValue(__instance, out var v) && v;
    return false;
  }

  private static bool Collider_GetBounds(Collider __instance, ref Bounds __result)
  {
    __result = ColliderBounds.TryGetValue(__instance, out var b) ? b : new Bounds(Vector3.zero, Vector3.one);
    return false;
  }

  private static bool Collider_GetIncludeLayers(Collider __instance, ref LayerMask __result)
  {
    __result = ColliderIncludeLayers.TryGetValue(__instance, out var m) ? m : 0;
    return false;
  }

  private static bool Collider_GetExcludeLayers(Collider __instance, ref LayerMask __result)
  {
    __result = ColliderExcludeLayers.TryGetValue(__instance, out var m) ? m : 0;
    return false;
  }

  private static bool Collider_GetAttachedRigidbody(Collider __instance, ref Rigidbody? __result)
  {
    __result = ColliderAttachedBody.TryGetValue(__instance, out var rb) ? rb : null;
    return false;
  }

  private static bool Body_GetIncludeLayers(Rigidbody __instance, ref LayerMask __result)
  {
    __result = BodyIncludeLayers.TryGetValue(__instance, out var m) ? m : 0;
    return false;
  }

  private static bool Body_GetExcludeLayers(Rigidbody __instance, ref LayerMask __result)
  {
    __result = BodyExcludeLayers.TryGetValue(__instance, out var m) ? m : 0;
    return false;
  }

  private static bool Physics_GetIgnoreCollision(Collider collider1, Collider collider2, ref bool __result)
  {
    __result = IgnoredPairs.Contains((collider1, collider2)) || IgnoredPairs.Contains((collider2, collider1));
    return false;
  }

  private static bool Physics_IgnoreCollision(Collider collider1, Collider collider2, bool ignore)
  {
    _ignoreCollisionCalls++;
    if (ignore)
    {
      IgnoredPairs.Add((collider1, collider2));
      IgnoredPairs.Add((collider2, collider1));
    }
    else
    {
      IgnoredPairs.Remove((collider1, collider2));
      IgnoredPairs.Remove((collider2, collider1));
    }
    return false;
  }

  private static bool Physics_GetIgnoreLayerCollision(int layer1, int layer2, ref bool __result)
  {
    __result = IgnoredLayerPairs.Contains((layer1, layer2)) || IgnoredLayerPairs.Contains((layer2, layer1));
    return false;
  }

  private static bool Physics_OverlapBox(
    Vector3 center,
    Vector3 halfExtents,
    Quaternion orientation,
    int layerMask,
    QueryTriggerInteraction queryTriggerInteraction,
    ref Collider[] __result)
  {
    __result = _overlapBoxResults;
    return false;
  }

  private static string GetAuditSummary(VehicleUIPanel panel)
  {
    var field = typeof(VehicleUIPanel).GetField("_colliderAuditSummary", BindingFlags.Instance | BindingFlags.NonPublic)!;
    return (string)field.GetValue(panel)!;
  }

  [Test]
  public void RunVehicleColliderAudit_WhenTargetResolutionFails_SetsErrorStatus()
  {
    var panel = new GameObject("Panel").AddComponent<VehicleUIPanel>();
    _resolveSuccess = false;
    _resolveError = "No vehicle nearby";

    panel.RunVehicleColliderAudit(autoIgnore: false);

    Assert.That(panel.State.StatusMessage, Does.Contain("No vehicle nearby"));
    Assert.That(panel.State.StatusIsError, Is.True);
  }

  [Test]
  public void RunVehicleColliderAudit_ScansSiblingPiecesControllerAndOverlappingExternalCannonball()
  {
    var prevTerrainLayer = LayerHelpers.TerrainLayer;
    LayerHelpers.TerrainLayer = 11;

    try
    {
      var panel = new GameObject("Panel").AddComponent<VehicleUIPanel>();

      // Root 1: VehicleManager with ConvexHull_0 + secondary hull collider on same Rigidbody
      var vehicleGo = new GameObject("ValheimVehicles_WaterVehicle");
      var manager = vehicleGo.AddComponent<VehicleManager>();
      var vehicleRb = vehicleGo.AddComponent<Rigidbody>();
      BodyIncludeLayers[vehicleRb] = 1 << 0;

      var hullGo = new GameObject("ValheimVehicles_ConvexHull_0") { layer = 29 };
      hullGo.transform.SetParent(vehicleGo.transform, false);
      var hullCollider = hullGo.AddComponent<MeshCollider>();
      ColliderBounds[hullCollider] = new Bounds(Vector3.zero, new Vector3(10f, 6f, 16f));
      ColliderIncludeLayers[hullCollider] = (1 << 0) | (1 << 10);
      ColliderExcludeLayers[hullCollider] = 1 << 12;
      ColliderAttachedBody[hullCollider] = vehicleRb;

      var floatGo = new GameObject("FloatCollider") { layer = 27 };
      floatGo.transform.SetParent(vehicleGo.transform, false);
      var floatCollider = floatGo.AddComponent<BoxCollider>();
      ColliderBounds[floatCollider] = new Bounds(Vector3.zero, new Vector3(8f, 2f, 12f));
      ColliderAttachedBody[floatCollider] = vehicleRb;

      var triggerGo = new GameObject("OnboardCollider") { layer = 29 };
      triggerGo.transform.SetParent(vehicleGo.transform, false);
      var triggerCollider = triggerGo.AddComponent<BoxCollider>();
      ColliderIsTrigger[triggerCollider] = true;
      ColliderBounds[triggerCollider] = new Bounds(Vector3.zero, new Vector3(10f, 6f, 16f));

      // Root 2: Separate sibling root VehiclePiecesContainer (NOT a child of VehicleManager!)
      var piecesGo = new GameObject("ValheimVehicles_piecesContainer");
      var piecesController = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
      _unity.Registry.RegisterComponent(piecesGo, piecesController);
      manager.PiecesController = piecesController;

      var deckGo = new GameObject("deck_floor") { layer = 10 };
      deckGo.transform.SetParent(piecesGo.transform, false);
      var deckCollider = deckGo.AddComponent<BoxCollider>();
      ColliderBounds[deckCollider] = new Bounds(Vector3.zero, new Vector3(4f, 0.5f, 4f));

      // Root 3: External overlapping cannonball_collider on Default layer (0) + Terrain collider (filtered out)
      var cannonballGo = new GameObject("cannonball_collider") { layer = 0 };
      var cannonballRb = cannonballGo.AddComponent<Rigidbody>();
      var cannonballCollider = cannonballGo.AddComponent<SphereCollider>();
      ColliderBounds[cannonballCollider] = new Bounds(Vector3.zero, Vector3.one * 0.2f);
      ColliderIncludeLayers[cannonballCollider] = (1 << 0) | (1 << 27) | (1 << 29);
      ColliderAttachedBody[cannonballCollider] = cannonballRb;

      var terrainGo = new GameObject("Terrain") { layer = 11 };
      var terrainCollider = terrainGo.AddComponent<BoxCollider>();
      ColliderBounds[terrainCollider] = new Bounds(Vector3.zero, Vector3.one * 100f);

      _overlapBoxResults = new Collider[] { hullCollider, deckCollider, cannonballCollider, terrainCollider };

      // Even when matrix ignores 29<->0, hull's includeLayers still causes a real PhysX conflict!
      IgnoredLayerPairs.Add((29, 0));
      // Deck piece is ignored against vehicle colliders already
      IgnoredPairs.Add((hullCollider, deckCollider));
      IgnoredPairs.Add((floatCollider, deckCollider));

      _resolvedTarget = manager;
      _resolveSuccess = true;

      // Scan without auto-ignore: must catch cannonball_collider pushing the hull/float colliders,
      // and must have scanned the sibling PiecesController deck collider too (not just 1/2!).
      panel.RunVehicleColliderAudit(autoIgnore: false);

      var summary = GetAuditSummary(panel);
      Assert.That(summary, Does.Contain("cannonball_collider"));
      Assert.That(summary, Does.Contain("ValheimVehicles_ConvexHull_0"));
      Assert.That(summary, Does.Not.Contain("Terrain"));
#if DEBUG
      Assert.That(panel.State.StatusMessage, Does.Contain("conflict(s)"));
#else
      Assert.That(panel.State.StatusMessage, Is.EqualTo("Saved"));
#endif
      Assert.That(_ignoreCollisionCalls, Is.EqualTo(0));

      // Now run with autoIgnore: true -> must ignore the conflicting pairs and report 0 remaining.
      panel.RunVehicleColliderAudit(autoIgnore: true);

      Assert.That(_ignoreCollisionCalls, Is.GreaterThanOrEqualTo(1));
#if DEBUG
      Assert.That(panel.State.StatusMessage, Does.Contain("0 remaining"));
#else
      Assert.That(panel.State.StatusMessage, Is.EqualTo("Saved"));
#endif
      Assert.That(GetAuditSummary(panel), Does.Contain("0 non-ignored"));
    }
    finally
    {
      LayerHelpers.TerrainLayer = prevTerrainLayer;
    }
  }
}
