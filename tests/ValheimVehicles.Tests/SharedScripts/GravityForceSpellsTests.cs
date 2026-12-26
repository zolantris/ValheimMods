using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.SharedScripts.Magic;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.SharedScripts;

[TestFixture]
[NonParallelizable]
public class GravityForceSpellsTests
{
  private sealed class ReferenceComparer<T> : IEqualityComparer<T> where T : class
  {
    public static readonly ReferenceComparer<T> Instance = new();
    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
    public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
  }

  private sealed class ForceCall
  {
    public Rigidbody Body = null!;
    public Vector3 Force;
    public ForceMode Mode;
  }

  private sealed class TestableGravityForceSpells : GravityForceSpells
  {
    public readonly List<Rigidbody> LastCrushAffected = new();
    public float LastCrushStunSeconds;
    public int CrushCallbackCount;

    protected override void OnCrushApplied(List<Rigidbody> affected, float stunSeconds)
    {
      CrushCallbackCount++;
      LastCrushAffected.Clear();
      LastCrushAffected.AddRange(affected);
      LastCrushStunSeconds = stunSeconds;
    }
  }

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  // Static Harmony stub state (reset in SetUp and TearDown)
  private static Camera? _mainCamera;
  private static Ray _viewportRay = new(Vector3.zero, Vector3.forward);
  private static bool _raycastHits;
  private static Vector3 _raycastHitPoint;
  private static Collider[] _sphereCastColliders = Array.Empty<Collider>();
  private static Collider[] _overlapSphereColliders = Array.Empty<Collider>();
  private static readonly HashSet<KeyCode> DownKeys = new();
  private static readonly HashSet<KeyCode> HeldKeys = new();

  private static readonly Dictionary<int, Collider> HitCollidersById = new();
  private static readonly Dictionary<Collider, Rigidbody?> AttachedRigidbodies = new(ReferenceComparer<Collider>.Instance);
  private static readonly Dictionary<Collider, Bounds> ColliderBounds = new(ReferenceComparer<Collider>.Instance);
  private static readonly Dictionary<Rigidbody, Vector3> RbWorldCenters = new(ReferenceComparer<Rigidbody>.Instance);
  private static readonly Dictionary<Rigidbody, bool> RbKinematic = new(ReferenceComparer<Rigidbody>.Instance);
  private static readonly Dictionary<Rigidbody, float> RbMass = new(ReferenceComparer<Rigidbody>.Instance);
  private static readonly Dictionary<Rigidbody, Vector3> RbLinearVelocity = new(ReferenceComparer<Rigidbody>.Instance);
  private static readonly List<ForceCall> RecordedForces = new();
  private static int _nextHitColliderId = 1;

  private static readonly FieldInfo RaycastHitColliderField =
    typeof(RaycastHit).GetField("m_Collider", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo RaycastHitPointField =
    typeof(RaycastHit).GetField("m_Point", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly Type? UnityInputType =
    Type.GetType("UnityEngine.Input, UnityEngine.InputLegacyModule") ?? AccessTools.TypeByName("UnityEngine.Input");

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    ResetStubState();
    _harmony = new Harmony($"com.valheimvehicles.tests.gravityforcespells.{Guid.NewGuid():N}");
    ApplyPatches();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony?.UnpatchAll(_harmony.Id);
    ResetStubState();
    _unity?.Dispose();
  }

  private static void ResetStubState()
  {
    _mainCamera = null;
    _viewportRay = new Ray(Vector3.zero, Vector3.forward);
    _raycastHits = false;
    _raycastHitPoint = Vector3.zero;
    _sphereCastColliders = Array.Empty<Collider>();
    _overlapSphereColliders = Array.Empty<Collider>();
    DownKeys.Clear();
    HeldKeys.Clear();
    HitCollidersById.Clear();
    AttachedRigidbodies.Clear();
    ColliderBounds.Clear();
    RbWorldCenters.Clear();
    RbKinematic.Clear();
    RbMass.Clear();
    RbLinearVelocity.Clear();
    RecordedForces.Clear();
    _nextHitColliderId = 1;
  }

  private void ApplyPatches()
  {
    PatchStrip(AccessTools.PropertyGetter(typeof(Camera), nameof(Camera.main)), nameof(Camera_GetMain));
    PatchStrip(
      AccessTools.Method(typeof(Camera), nameof(Camera.ViewportPointToRay), new[] { typeof(Vector3) }),
      nameof(Camera_ViewportPointToRay));

    if (UnityInputType != null)
    {
      PatchStrip(
        AccessTools.Method(UnityInputType, "GetKeyDown", new[] { typeof(KeyCode) }),
        nameof(Input_GetKeyDown));
      PatchStrip(
        AccessTools.Method(UnityInputType, "GetKey", new[] { typeof(KeyCode) }),
        nameof(Input_GetKey));
    }

    PatchStrip(
      AccessTools.Method(
        typeof(Physics),
        nameof(Physics.Raycast),
        new[] { typeof(Ray), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }),
      nameof(Physics_Raycast));
    PatchStrip(
      AccessTools.Method(
        typeof(Physics),
        nameof(Physics.SphereCastAll),
        new[] { typeof(Vector3), typeof(float), typeof(Vector3), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }),
      nameof(Physics_SphereCastAll));
    PatchStrip(
      AccessTools.Method(
        typeof(Physics),
        nameof(Physics.OverlapSphere),
        new[] { typeof(Vector3), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }),
      nameof(Physics_OverlapSphere));

    PatchStrip(AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.collider)), nameof(RaycastHit_GetCollider));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.attachedRigidbody)), nameof(Collider_GetAttachedRigidbody));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)), nameof(Collider_GetBounds));

    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.worldCenterOfMass)), nameof(Rb_GetWorldCenterOfMass));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)), nameof(Rb_GetIsKinematic));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)), nameof(Rb_SetIsKinematic));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.mass)), nameof(Rb_GetMass));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.mass)), nameof(Rb_SetMass));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.linearVelocity)), nameof(Rb_GetLinearVelocity));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.linearVelocity)), nameof(Rb_SetLinearVelocity));
    PatchStrip(
      AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.AddForce), new[] { typeof(Vector3), typeof(ForceMode) }),
      nameof(Rb_AddForce));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Expected target method for prefix '{prefixName}' to exist.");
    _harmony.Patch(
      target!,
      prefix: new HarmonyMethod(typeof(GravityForceSpellsTests), prefixName) { priority = Priority.First },
      transpiler: new HarmonyMethod(typeof(GravityForceSpellsTests), nameof(StripOriginalBody)));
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

  private static bool Camera_GetMain(ref Camera? __result)
  {
    __result = _mainCamera;
    return false;
  }

  private static bool Camera_ViewportPointToRay(Camera __instance, Vector3 pos, ref Ray __result)
  {
    __result = _viewportRay;
    return false;
  }

  private static bool Input_GetKeyDown(KeyCode key, ref bool __result)
  {
    __result = DownKeys.Contains(key);
    return false;
  }

  private static bool Input_GetKey(KeyCode key, ref bool __result)
  {
    __result = HeldKeys.Contains(key);
    return false;
  }

  private static bool Physics_Raycast(
    Ray ray,
    out RaycastHit hitInfo,
    float maxDistance,
    int layerMask,
    QueryTriggerInteraction queryTriggerInteraction,
    ref bool __result)
  {
    hitInfo = default;
    if (!_raycastHits)
    {
      __result = false;
      return false;
    }

    object boxed = hitInfo;
    RaycastHitPointField.SetValue(boxed, _raycastHitPoint);
    hitInfo = (RaycastHit)boxed;
    __result = true;
    return false;
  }

  private static bool Physics_SphereCastAll(
    Vector3 origin,
    float radius,
    Vector3 direction,
    float maxDistance,
    int layerMask,
    QueryTriggerInteraction queryTriggerInteraction,
    ref RaycastHit[] __result)
  {
    var hits = new RaycastHit[_sphereCastColliders.Length];
    for (var i = 0; i < _sphereCastColliders.Length; i++)
    {
      var id = _nextHitColliderId++;
      HitCollidersById[id] = _sphereCastColliders[i];
      object boxed = default(RaycastHit);
      RaycastHitColliderField.SetValue(boxed, id);
      hits[i] = (RaycastHit)boxed;
    }
    __result = hits;
    return false;
  }

  private static bool Physics_OverlapSphere(
    Vector3 position,
    float radius,
    int layerMask,
    QueryTriggerInteraction queryTriggerInteraction,
    ref Collider[] __result)
  {
    __result = _overlapSphereColliders;
    return false;
  }

  private static bool RaycastHit_GetCollider(ref RaycastHit __instance, ref Collider? __result)
  {
    var id = (int)RaycastHitColliderField.GetValue(__instance)!;
    __result = HitCollidersById.TryGetValue(id, out var col) ? col : null;
    return false;
  }

  private static bool Collider_GetAttachedRigidbody(Collider __instance, ref Rigidbody? __result)
  {
    __result = AttachedRigidbodies.TryGetValue(__instance, out var rb) ? rb : null;
    return false;
  }

  private static bool Collider_GetBounds(Collider __instance, ref Bounds __result)
  {
    __result = ColliderBounds.TryGetValue(__instance, out var bounds)
      ? bounds
      : new Bounds(__instance.transform.position, Vector3.one);
    return false;
  }

  private static bool Rb_GetWorldCenterOfMass(Rigidbody __instance, ref Vector3 __result)
  {
    __result = RbWorldCenters.TryGetValue(__instance, out var center)
      ? center
      : __instance.transform.position;
    return false;
  }

  private static bool Rb_GetIsKinematic(Rigidbody __instance, ref bool __result)
  {
    __result = RbKinematic.TryGetValue(__instance, out var kin) && kin;
    return false;
  }

  private static bool Rb_SetIsKinematic(Rigidbody __instance, bool value)
  {
    RbKinematic[__instance] = value;
    return false;
  }

  private static bool Rb_GetMass(Rigidbody __instance, ref float __result)
  {
    __result = RbMass.TryGetValue(__instance, out var mass) ? mass : 1f;
    return false;
  }

  private static bool Rb_SetMass(Rigidbody __instance, float value)
  {
    RbMass[__instance] = value;
    return false;
  }

  private static bool Rb_GetLinearVelocity(Rigidbody __instance, ref Vector3 __result)
  {
    __result = RbLinearVelocity.TryGetValue(__instance, out var vel) ? vel : Vector3.zero;
    return false;
  }

  private static bool Rb_SetLinearVelocity(Rigidbody __instance, Vector3 value)
  {
    RbLinearVelocity[__instance] = value;
    return false;
  }

  private static bool Rb_AddForce(Rigidbody __instance, Vector3 force, ForceMode mode)
  {
    RecordedForces.Add(new ForceCall { Body = __instance, Force = force, Mode = mode });
    return false;
  }

  private static Camera CreateCamera(Vector3 position, Vector3 forward)
  {
    var camGo = new GameObject("MainCamera");
    camGo.transform.position = position;
    camGo.transform.forward = forward;
    var cam = camGo.AddComponent<Camera>();
    _mainCamera = cam;
    _viewportRay = new Ray(position, forward.normalized);
    return cam;
  }

  private static T CreateCaster<T>(
    out Rigidbody selfBody,
    out BoxCollider selfCol,
    out BoxCollider childCol,
    Vector3? origin = null,
    bool withColliders = true) where T : GravityForceSpells
  {
    var root = new GameObject("Player");
    root.SetActive(false);
    root.transform.position = origin ?? Vector3.zero;
    selfBody = root.AddComponent<Rigidbody>();
    RbWorldCenters[selfBody] = root.transform.position;
    RbMass[selfBody] = 80f;

    if (withColliders)
    {
      selfCol = root.AddComponent<BoxCollider>();
      ColliderBounds[selfCol] = new Bounds(root.transform.position + Vector3.up, Vector3.one);

      var child = new GameObject("ChildCollider");
      child.transform.SetParent(root.transform);
      child.transform.position = root.transform.position + Vector3.up * 2f;
      childCol = child.AddComponent<BoxCollider>();
      ColliderBounds[childCol] = new Bounds(child.transform.position, Vector3.one);
    }
    else
    {
      selfCol = null!;
      childCol = null!;
    }

    var spells = root.AddComponent<T>();
    root.SetActive(true);
    return spells;
  }

  private static (Rigidbody rb, BoxCollider col) CreateTarget(
    string name,
    Vector3 pos,
    float mass = 10f,
    bool isKinematic = false,
    bool attachDirectly = true)
  {
    var go = new GameObject(name);
    go.transform.position = pos;
    var rb = go.AddComponent<Rigidbody>();
    RbWorldCenters[rb] = pos;
    RbMass[rb] = mass;
    RbKinematic[rb] = isKinematic;
    RbLinearVelocity[rb] = Vector3.zero;

    var colGo = attachDirectly ? go : new GameObject($"{name}_ChildCol");
    if (!attachDirectly)
    {
      colGo.transform.SetParent(go.transform);
      colGo.transform.position = pos;
    }

    var col = colGo.AddComponent<BoxCollider>();
    AttachedRigidbodies[col] = attachDirectly ? rb : null;
    return (rb, col);
  }

  private static void SetPrivateField<T>(GravityForceSpells target, string fieldName, T value)
  {
    var field = typeof(GravityForceSpells).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
    Assert.That(field, Is.Not.Null, $"Field '{fieldName}' not found on GravityForceSpells.");
    field!.SetValue(target, value);
  }

  private static int GetActivePullCount(GravityForceSpells target)
  {
    var field = typeof(GravityForceSpells).GetField("_activePullSet", BindingFlags.Instance | BindingFlags.NonPublic)!;
    return ((HashSet<Rigidbody>)field.GetValue(target)!).Count;
  }

  [Test]
  public void Awake_CachesSelfBodyCollidersCameraAndValheimLayerMasks()
  {
    var cam = CreateCamera(new Vector3(0f, 1f, -2f), Vector3.forward);
    var spells = CreateCaster<GravityForceSpells>(out var selfBody, out var selfCol, out var childCol);

    Assert.That(spells.body, Is.SameAs(selfBody));
    Assert.That(spells.selfColliders, Has.Count.EqualTo(2));
    Assert.That(spells.selfColliders, Contains.Item(selfCol));
    Assert.That(spells.selfColliders, Contains.Item(childCol));

    var camField = typeof(GravityForceSpells).GetField("_cam", BindingFlags.Instance | BindingFlags.NonPublic)!;
    Assert.That(camField.GetValue(spells), Is.SameAs(cam));

    var aimMask = (LayerMask)typeof(GravityForceSpells)
      .GetField("aimRayMask", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(spells)!;
    var targetMask = (LayerMask)typeof(GravityForceSpells)
      .GetField("targetMask", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(spells)!;
    Assert.That(aimMask, Is.EqualTo(LayerHelpers.PhysicalLayerMask));
    Assert.That(targetMask, Is.EqualTo(LayerHelpers.PhysicalLayerMask));
  }

  [Test]
  public void Spells_WhenNoCameraOrAimTooClose_DoNotApplyForces()
  {
    var spells = CreateCaster<TestableGravityForceSpells>(out _, out _, out _);
    var (_, col) = CreateTarget("Target", new Vector3(0f, 1f, 5f));
    _sphereCastColliders = new Collider[] { col };
    _overlapSphereColliders = new Collider[] { col };

    // No camera available
    spells.ForceBlast();
    spells.ForceHold();
    spells.ForceCrush();
    spells.ForcePush();
    spells.ForceThrow();
    spells.ForcePull();
    Assert.That(RecordedForces, Is.Empty);
    Assert.That(spells.CrushCallbackCount, Is.EqualTo(0));

    // Camera present, but raycast hits right at playerPos (distance < 0.01f)
    CreateCamera(new Vector3(0f, 1f, -2f), Vector3.forward);
    _raycastHits = true;
    _raycastHitPoint = new Vector3(0f, 1f, 0.005f);

    spells.ForceBlast();
    spells.ForceHold();
    spells.ForceCrush();
    spells.ForcePush();
    spells.ForceThrow();
    Assert.That(RecordedForces, Is.Empty);
    Assert.That(spells.CrushCallbackCount, Is.EqualTo(0));
  }

  [Test]
  public void ForceBlast_GathersPathAndSplash_DeduplicatesFiltersAndAppliesOutwardImpulse()
  {
    CreateCamera(new Vector3(0f, 1f, -2f), Vector3.forward);
    _raycastHits = true;
    _raycastHitPoint = new Vector3(0f, 1f, 10f);

    var spells = CreateCaster<GravityForceSpells>(out _, out var selfCol, out _);
    var (pathRb, pathCol) = CreateTarget("PathTarget", new Vector3(0f, 1f, 12f), mass: 10f);
    var (parentRb, childCol) = CreateTarget("ParentRbTarget", new Vector3(0f, 3f, 10f), mass: 5f, attachDirectly: false);
    var (heavyRb, heavyCol) = CreateTarget("Heavy", new Vector3(0f, 1f, 8f), mass: 6000f);
    var (kinematicRb, kinematicCol) = CreateTarget("Kinematic", new Vector3(0f, 1f, 9f), mass: 10f, isKinematic: true);
    var (selfBodyTarget, selfBodyCol) = CreateTarget("SelfRbChild", new Vector3(0f, 1f, 1f));
    AttachedRigidbodies[selfBodyCol] = spells.body;
    var noRbGo = new GameObject("NoRb");
    var noRbCol = noRbGo.AddComponent<BoxCollider>();
    AttachedRigidbodies[noRbCol] = null;

    var (splashRb, splashCol) = CreateTarget("SplashOnly", new Vector3(2f, 1f, 10f), mass: 10f);
    var (heavySplashRb, heavySplashCol) = CreateTarget("HeavySplash", new Vector3(3f, 1f, 10f), mass: 5500f);
    var noRbSplashGo = new GameObject("NoRbSplash");
    var noRbSplashCol = noRbSplashGo.AddComponent<BoxCollider>();
    AttachedRigidbodies[noRbSplashCol] = null;

    _sphereCastColliders = new Collider[] { selfCol, selfBodyCol, noRbCol, kinematicCol, heavyCol, pathCol, pathCol };
    _overlapSphereColliders = new Collider[] { pathCol, heavySplashCol, noRbSplashCol, childCol, splashCol };

    spells.ForceBlast();

    Assert.That(RecordedForces, Has.Count.EqualTo(3));
    Assert.That(RecordedForces[0].Body, Is.SameAs(pathRb));
    Assert.That(RecordedForces[0].Mode, Is.EqualTo(ForceMode.Impulse));
    Assert.That(RecordedForces[0].Force.z, Is.EqualTo(4000f).Within(0.01f));

    Assert.That(RecordedForces[1].Body, Is.SameAs(parentRb));
    Assert.That(RecordedForces[1].Force.y, Is.EqualTo(4000f).Within(0.01f));

    Assert.That(RecordedForces[2].Body, Is.SameAs(splashRb));
    Assert.That(RecordedForces[2].Force.x, Is.EqualTo(4000f).Within(0.01f));

    // Heavy, kinematic, self, and parent-less colliders must never receive force
    Assert.That(heavyRb, Is.Not.Null);
    Assert.That(kinematicRb, Is.Not.Null);
    Assert.That(selfBodyTarget, Is.Not.Null);
    Assert.That(heavySplashRb, Is.Not.Null);
  }

  [Test]
  public void ForceBlast_WhenRaycastMisses_UsesMaxDistanceFallbackPoint()
  {
    CreateCamera(new Vector3(0f, 1f, -2f), Vector3.forward);
    _raycastHits = false;

    var spells = CreateCaster<GravityForceSpells>(out _, out _, out _);
    var (targetRb, targetCol) = CreateTarget("Target", new Vector3(0f, 1f, 50f));
    _sphereCastColliders = new Collider[] { targetCol };
    _overlapSphereColliders = Array.Empty<Collider>();

    spells.ForceBlast();

    // Default aimRayMaxDistance is 60 from cam origin (0,1,-2) => aimPoint = (0,1,58)
    // Outward vector from (0,1,58) to (0,1,50) points along -Z
    Assert.That(RecordedForces, Has.Count.EqualTo(1));
    Assert.That(RecordedForces[0].Body, Is.SameAs(targetRb));
    Assert.That(RecordedForces[0].Force.z, Is.EqualTo(-4000f).Within(0.01f));
  }

  [Test]
  public void ForceCrush_AppliesDownwardImpulseAndInvokesOnCrushApplied()
  {
    CreateCamera(new Vector3(0f, 1f, -2f), Vector3.forward);
    _raycastHits = true;
    _raycastHitPoint = new Vector3(0f, 1f, 10f);

    var spells = CreateCaster<TestableGravityForceSpells>(out _, out _, out _);
    var (rb, col) = CreateTarget("Target", new Vector3(0f, 1f, 5f));
    _sphereCastColliders = new Collider[] { col };

    spells.ForceCrush();

    Assert.That(RecordedForces, Has.Count.EqualTo(1));
    Assert.That(RecordedForces[0].Body, Is.SameAs(rb));
    Assert.That(RecordedForces[0].Force, Is.EqualTo(Vector3.down * 2800f));
    Assert.That(RecordedForces[0].Mode, Is.EqualTo(ForceMode.Impulse));
    Assert.That(spells.CrushCallbackCount, Is.EqualTo(1));
    Assert.That(spells.LastCrushAffected, Is.EqualTo(new[] { rb }));
    Assert.That(spells.LastCrushStunSeconds, Is.EqualTo(1.0f).Within(0.001f));
  }

  [Test]
  public void ForcePush_AppliesBlendedAwayAndAimDirectionImpulse()
  {
    CreateCamera(new Vector3(0f, 1f, -2f), Vector3.forward);
    _raycastHits = true;
    _raycastHitPoint = new Vector3(0f, 1f, 10f); // dir from playerPos(0,1,0) = (0,0,1)

    var spells = CreateCaster<GravityForceSpells>(out _, out _, out _);
    var (rb, col) = CreateTarget("Target", new Vector3(5f, 1f, 0f)); // away from (0,1,0) = (1,0,0)
    _sphereCastColliders = new Collider[] { col };

    spells.ForcePush();

    var expectedDir = (new Vector3(1f, 0f, 0f) + new Vector3(0f, 0f, 1f)).normalized;
    Assert.That(RecordedForces, Has.Count.EqualTo(1));
    Assert.That(RecordedForces[0].Body, Is.SameAs(rb));
    Assert.That(RecordedForces[0].Mode, Is.EqualTo(ForceMode.Impulse));
    Assert.That(Vector3.Distance(RecordedForces[0].Force, expectedDir * 2000f), Is.LessThan(0.01f));
  }

  [Test]
  public void ForceThrow_AppliesUpwardImpulse()
  {
    CreateCamera(new Vector3(0f, 1f, -2f), Vector3.forward);
    _raycastHits = true;
    _raycastHitPoint = new Vector3(0f, 1f, 10f);

    var spells = CreateCaster<GravityForceSpells>(out _, out _, out _);
    var (rb, col) = CreateTarget("Target", new Vector3(0f, 1f, 4f));
    _sphereCastColliders = new Collider[] { col };

    spells.ForceThrow();

    Assert.That(RecordedForces, Has.Count.EqualTo(1));
    Assert.That(RecordedForces[0].Body, Is.SameAs(rb));
    Assert.That(RecordedForces[0].Force, Is.EqualTo(Vector3.up * 2200f));
    Assert.That(RecordedForces[0].Mode, Is.EqualTo(ForceMode.Impulse));
  }

  [Test]
  public void ForceHold_PullsBodiesToNearestSegmentPointAndDampsVelocityUntilDurationExpires()
  {
    CreateCamera(new Vector3(0f, 1f, -2f), Vector3.forward);
    _raycastHits = true;
    _raycastHitPoint = new Vector3(0f, 1f, 10f); // segment from (0,1,0) to (0,1,10)

    var spells = CreateCaster<GravityForceSpells>(out _, out _, out _);
    SetPrivateField(spells, "holdDuration", 0.04f);

    var (midRb, midCol) = CreateTarget("Mid", new Vector3(0f, 3f, 5f)); // projects to (0,1,5)
    var (beforeRb, beforeCol) = CreateTarget("Before", new Vector3(0f, 1f, -3f)); // clamps to (0,1,0)
    var (afterRb, afterCol) = CreateTarget("After", new Vector3(0f, 1f, 14f)); // clamps to (0,1,10)
    RbLinearVelocity[midRb] = new Vector3(10f, 0f, 0f);
    _sphereCastColliders = new Collider[] { midCol, beforeCol, afterCol };

    spells.ForceHold();
    // First segment ran synchronously inside StartCoroutine; step one more frame, then destroy one body, then finish.
    Assert.That(RecordedForces, Has.Count.EqualTo(3));
    Assert.That(RecordedForces[0].Mode, Is.EqualTo(ForceMode.Acceleration));
    Assert.That(RecordedForces[0].Force.y, Is.LessThan(0f)); // pulls down toward segment y=1
    Assert.That(RecordedForces[1].Force.z, Is.GreaterThan(0f)); // pulls +Z toward start
    Assert.That(RecordedForces[2].Force.z, Is.LessThan(0f)); // pulls -Z toward end
    Assert.That(RbLinearVelocity[midRb].x, Is.EqualTo(9.6f).Within(0.01f));

    UnityEngine.Object.Destroy(afterRb);
    _unity.StepUpdate(0.025f); // time now 0.0416 > 0.04 -> skips destroyed afterRb
    _unity.StepUpdate(0.025f); // coroutine should now be finished
    var countAfterDone = RecordedForces.Count;
    _unity.StepUpdate(0.025f);
    Assert.That(RecordedForces, Has.Count.EqualTo(countAfterDone));
  }

  [Test]
  public void ForcePull_CoversFarSoftZoneRingBoundaryPdHoldClampAndFallbackDirection()
  {
    CreateCamera(new Vector3(0f, 1f, -2f), Vector3.forward);
    _raycastHits = true;
    _raycastHitPoint = new Vector3(0f, 1f, 20f);

    // No self colliders -> fallback bounds center = (0,0,0), extents = (0.25,0.25,0.25), mag ≈ 0.433
    // stopRadius ≈ 0.433 + 0.5 = 0.933, ringOuter ≈ 2.933
    var spells = CreateCaster<GravityForceSpells>(out _, out _, out _, origin: Vector3.zero, withColliders: false);
    var stopRadius = new Vector3(0.25f, 0.25f, 0.25f).magnitude + 0.5f;
    var ringOuter = stopRadius + 2.0f;

    var (farRb, farCol) = CreateTarget("Far", new Vector3(0f, 0f, 10f));
    var (softRb, softCol) = CreateTarget("Soft", new Vector3(0f, 0f, stopRadius + 1.0f));
    var (outerEdgeRb, outerEdgeCol) = CreateTarget("OuterEdge", new Vector3(0f, 0f, ringOuter));
    var (insideRb, insideCol) = CreateTarget("Inside", new Vector3(0f, 0f, 0.2f));
    var (originRb, originCol) = CreateTarget("AtOrigin", Vector3.zero);
    RbLinearVelocity[insideRb] = new Vector3(0f, 0f, -100f); // triggers pullMaxAccel clamp

    _sphereCastColliders = new Collider[] { farCol, softCol, outerEdgeCol, insideCol, originCol };
    spells.ForcePull();

    // Far: single base pull impulse
    var farForces = RecordedForces.FindAll(f => ReferenceEquals(f.Body, farRb));
    Assert.That(farForces, Has.Count.EqualTo(1));
    Assert.That(farForces[0].Mode, Is.EqualTo(ForceMode.Impulse));
    Assert.That(farForces[0].Force.z, Is.EqualTo(-1500f).Within(0.01f));

    // Soft zone: blended impulse + PD acceleration
    var softForces = RecordedForces.FindAll(f => ReferenceEquals(f.Body, softRb));
    Assert.That(softForces, Has.Count.EqualTo(2));
    Assert.That(softForces[0].Mode, Is.EqualTo(ForceMode.Impulse));
    Assert.That(softForces[1].Mode, Is.EqualTo(ForceMode.Acceleration));

    // Exact ringOuter: t=1 => impulse pullForce, ApplyPDHold(strengthScale=0) early-returns
    var edgeForces = RecordedForces.FindAll(f => ReferenceEquals(f.Body, outerEdgeRb));
    Assert.That(edgeForces, Has.Count.EqualTo(1));
    Assert.That(edgeForces[0].Mode, Is.EqualTo(ForceMode.Impulse));
    Assert.That(edgeForces[0].Force.z, Is.EqualTo(-1500f).Within(0.01f));

    // Inside ring: clamped PD hold acceleration
    var insideForces = RecordedForces.FindAll(f => ReferenceEquals(f.Body, insideRb));
    Assert.That(insideForces, Has.Count.EqualTo(1));
    Assert.That(insideForces[0].Mode, Is.EqualTo(ForceMode.Acceleration));
    Assert.That(insideForces[0].Force.magnitude, Is.EqualTo(60f).Within(0.01f));

    // Exact playerCenter (r <= 1e-4f fallback direction): still executes PD hold cleanly
    var originForces = RecordedForces.FindAll(f => ReferenceEquals(f.Body, originRb));
    Assert.That(originForces, Has.Count.EqualTo(1));
    Assert.That(originForces[0].Mode, Is.EqualTo(ForceMode.Acceleration));
  }

  [Test]
  public void ForcePull_PersistsWhenCameraLost_CapsLocks_DropsFarKinematicAndDestroyedBodies()
  {
    CreateCamera(new Vector3(0f, 1f, -2f), Vector3.forward);
    _raycastHits = true;
    _raycastHitPoint = new Vector3(0f, 1f, 20f);

    var spells = CreateCaster<GravityForceSpells>(out _, out _, out var childCol);
    SetPrivateField(spells, "pullMaxLockedTargets", 3);
    SetPrivateField(spells, "pullDropDistance", 15f);

    var (rb1, col1) = CreateTarget("T1", new Vector3(0f, 1.5f, 8f));
    var (rb2, col2) = CreateTarget("T2", new Vector3(0f, 1.5f, 9f));
    var (rb3, col3) = CreateTarget("T3", new Vector3(0f, 1.5f, 10f));
    var (rb4, col4) = CreateTarget("T4", new Vector3(0f, 1.5f, 11f));
    var (kinRb, kinCol) = CreateTarget("Kin", new Vector3(0f, 1.5f, 12f), isKinematic: true);

    _sphereCastColliders = new Collider[] { col1, col2, col3, col4, kinCol, col1 };
    spells.ForcePull();
    Assert.That(GetActivePullCount(spells), Is.EqualTo(3));

    // Destroy one self collider to verify GetPlayerCombinedBounds skips fake-null colliders
    UnityEngine.Object.Destroy(childCol);

    // Lose camera so TryGetAimPath fails -> fallback playerPos path must still pull locked bodies
    _mainCamera = null;
    var camField = typeof(GravityForceSpells).GetField("_cam", BindingFlags.Instance | BindingFlags.NonPublic)!;
    camField.SetValue(spells, null);

    RecordedForces.Clear();
    _sphereCastColliders = Array.Empty<Collider>();
    spells.ForcePull();
    Assert.That(GetActivePullCount(spells), Is.EqualTo(3));
    Assert.That(RecordedForces, Has.Count.EqualTo(3));

    // Move remaining bodies so we exercise drop-distance, kinematic-removal, and destroyed-removal
    var setField = typeof(GravityForceSpells).GetField("_activePullSet", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var locked = new List<Rigidbody>((HashSet<Rigidbody>)setField.GetValue(spells)!);
    RbWorldCenters[locked[0]] = new Vector3(0f, 1.5f, 50f); // beyond pullDropDistance=15
    RbKinematic[locked[1]] = true;
    UnityEngine.Object.Destroy(locked[2]);

    RecordedForces.Clear();
    spells.ForcePull();

    Assert.That(GetActivePullCount(spells), Is.EqualTo(0));
    Assert.That(RecordedForces, Is.Empty);

    // Suppress unused warnings
    Assert.That(kinRb, Is.Not.Null);
    Assert.That(rb1 != null || rb2 != null || rb3 != null || rb4 != null, Is.True);
  }

  [Test]
  public void Update_DispatchesAllSpellHotkeysAndClearsPullSetOnRelease()
  {
    CreateCamera(new Vector3(0f, 1f, -2f), Vector3.forward);
    _raycastHits = true;
    _raycastHitPoint = new Vector3(0f, 1f, 15f);

    var spells = CreateCaster<GravityForceSpells>(out _, out _, out _);
    var (_, col) = CreateTarget("Target", new Vector3(0f, 1.5f, 10f));
    _sphereCastColliders = new Collider[] { col };
    _overlapSphereColliders = Array.Empty<Collider>();

    // Pull held
    HeldKeys.Add(KeyCode.E);
    _unity.StepUpdate();
    Assert.That(GetActivePullCount(spells), Is.EqualTo(1));

    // Pull released clears lock set
    HeldKeys.Clear();
    _unity.StepUpdate();
    Assert.That(GetActivePullCount(spells), Is.EqualTo(0));

    // Trigger Q, F, C, R, T via Update
    RecordedForces.Clear();
    DownKeys.Add(KeyCode.Q);
    DownKeys.Add(KeyCode.F);
    DownKeys.Add(KeyCode.C);
    DownKeys.Add(KeyCode.R);
    DownKeys.Add(KeyCode.T);
    _unity.StepUpdate();

    // Expect: blast (1 impulse) + hold initial tick (1 accel) + crush (1 impulse) + push (1 impulse) + throw (1 impulse)
    // + hold coroutine advancing 1 tick at the end of StepUpdate (1 accel)
    Assert.That(RecordedForces, Has.Count.EqualTo(6));
  }
}
