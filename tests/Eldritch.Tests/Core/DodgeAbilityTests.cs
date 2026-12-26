using System.Collections.Generic;
using Eldritch.Core.Abilities;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;

namespace Eldritch.Tests.Core;

[TestFixture]
[NonParallelizable]
public class DodgeAbilityTests
{
  private sealed class DummyHost : MonoBehaviour
  {
  }

  private static readonly Dictionary<Rigidbody, Vector3> RbPositions = new();
  private static readonly Dictionary<Rigidbody, bool> RbKinematic = new();
  private static readonly Dictionary<Rigidbody, Vector3> RbCom = new();
  private static readonly Dictionary<Rigidbody, Bounds> RbBounds = new();
  private static readonly Dictionary<Collider, bool> ColEnabled = new();
  private static readonly Dictionary<Collider, Bounds> ColBounds = new();
  private static readonly List<Vector3> MovePositions = new();
  private static bool _checkSphereHit;

  private EldritchCoreTestScope _scope = null!;

  [SetUp]
  public void SetUp()
  {
    RbPositions.Clear();
    RbKinematic.Clear();
    RbCom.Clear();
    RbBounds.Clear();
    ColEnabled.Clear();
    ColBounds.Clear();
    MovePositions.Clear();
    _checkSphereHit = false;

    _scope = new EldritchCoreTestScope("zolantris.eldritch.tests.core.dodge");

    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.position)),
      new HarmonyMethod(typeof(DodgeAbilityTests), nameof(GetRbPos)));
    _scope.PatchStrip(
      AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.position)),
      new HarmonyMethod(typeof(DodgeAbilityTests), nameof(SetRbPos)));
    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)),
      new HarmonyMethod(typeof(DodgeAbilityTests), nameof(GetRbKinematic)));
    _scope.PatchStrip(
      AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)),
      new HarmonyMethod(typeof(DodgeAbilityTests), nameof(SetRbKinematic)));
    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.worldCenterOfMass)),
      new HarmonyMethod(typeof(DodgeAbilityTests), nameof(GetRbCom)));
    _scope.PatchStrip(
      AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.MovePosition), new[] { typeof(Vector3) }),
      new HarmonyMethod(typeof(DodgeAbilityTests), nameof(PatchMovePosition)));
    _scope.PatchStrip(
      AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.ClosestPointOnBounds), new[] { typeof(Vector3) }),
      new HarmonyMethod(typeof(DodgeAbilityTests), nameof(PatchClosestPointOnBounds)));

    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.enabled)),
      new HarmonyMethod(typeof(DodgeAbilityTests), nameof(GetColEnabled)));
    _scope.PatchStrip(
      AccessTools.PropertySetter(typeof(Collider), nameof(Collider.enabled)),
      new HarmonyMethod(typeof(DodgeAbilityTests), nameof(SetColEnabled)));
    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)),
      new HarmonyMethod(typeof(DodgeAbilityTests), nameof(GetColBounds)));

    _scope.PatchStrip(
      AccessTools.Method(typeof(Physics), nameof(Physics.CheckSphere),
        new[] { typeof(Vector3), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }),
      new HarmonyMethod(typeof(DodgeAbilityTests), nameof(PatchCheckSphere)));
  }

  [TearDown]
  public void TearDown()
  {
    _scope.Dispose();
  }

  private static (DodgeAbility Ability, Transform Self, Rigidbody Rb, DodgeAbilityConfig Config) CreateRig(
    DodgeAbilityConfig? cfg = null,
    Vector3? startPos = null,
    bool initialKinematic = false)
  {
    var go = new GameObject("xeno_dodge");
    var host = go.AddComponent<DummyHost>();
    var rb = go.AddComponent<Rigidbody>();
    var pos = startPos ?? Vector3.zero;
    RbPositions[rb] = pos;
    RbCom[rb] = pos;
    RbKinematic[rb] = initialKinematic;
    RbBounds[rb] = new Bounds(pos, new Vector3(1f, 2f, 1f));

    var config = cfg ?? new DodgeAbilityConfig
    {
      forwardDistance = 6f,
      backwardDistance = 3f,
      sideDistance = 4f,
      jumpHeight = 1.5f,
      dodgeDuration = 0.1f,
      cooldown = 0.2f,
      minGapFromTarget = 0.5f,
      landingClearanceProbe = 0.4f
    };

    var ability = new DodgeAbility(host, config, go.transform, rb);
    return (ability, go.transform, rb, config);
  }

  [Test]
  public void TryDodge_AllDirections_FollowsApexArcAndRestoresKinematic()
  {
    var (ability, _, rb, _) = CreateRig(initialKinematic: false);

    Assert.That(ability.CanDodge, Is.True);
    Assert.That(ability.TryDodge(new Vector2(0f, 1f)), Is.True);
    Assert.That(ability.IsDodging, Is.True);
    Assert.That(ability.CanDodge, Is.False);
    Assert.That(RbKinematic[rb], Is.True);

    // Blocked while dodging
    Assert.That(ability.TryDodge(new Vector2(1f, 0f)), Is.False);

    _scope.Unity.StepUpdate(0.05f);
    _scope.Unity.StepFixedUpdate(0.02f);
    Assert.That(MovePositions.Count, Is.GreaterThanOrEqualTo(1));
    Assert.That(MovePositions[^1].y, Is.GreaterThan(0.5f)); // apex arc raised Y

    _scope.Unity.StepUpdate(0.08f);
    _scope.Unity.StepFixedUpdate(0.02f);
    Assert.That(ability.IsDodging, Is.False);
    Assert.That(RbPositions[rb], Is.EqualTo(new Vector3(0f, 0f, 6f)));
    Assert.That(RbKinematic[rb], Is.False);

    // Still on cooldown until Time.time >= 0.2
    Assert.That(ability.CanDodge, Is.False);
    _scope.Unity.StepUpdate(0.15f);
    Assert.That(ability.CanDodge, Is.True);

    // Backward
    Assert.That(ability.TryDodge(new Vector2(0f, -1f)), Is.True);
    _scope.Unity.StepUpdate(0.25f);
    _scope.Unity.StepFixedUpdate(0.02f);
    Assert.That(RbPositions[rb], Is.EqualTo(new Vector3(0f, 0f, 3f)));

    // Right
    Assert.That(ability.TryDodge(new Vector2(1f, 0f)), Is.True);
    _scope.Unity.StepUpdate(0.25f);
    _scope.Unity.StepFixedUpdate(0.02f);
    Assert.That(RbPositions[rb], Is.EqualTo(new Vector3(4f, 0f, 3f)));

    // Left
    Assert.That(ability.TryDodge(new Vector2(-1f, 0f)), Is.True);
    _scope.Unity.StepUpdate(0.25f);
    _scope.Unity.StepFixedUpdate(0.02f);
    Assert.That(RbPositions[rb], Is.EqualTo(new Vector3(0f, 0f, 3f)));
  }

  [Test]
  public void TryLeapAtRigidbody_HandlesNullSelfCoincidentTargetNormalAndClearanceBackoff()
  {
    var (ability, _, selfRb, _) = CreateRig(startPos: Vector3.zero);
    var targetGo = new GameObject("target");
    var targetRb = targetGo.AddComponent<Rigidbody>();
    RbPositions[targetRb] = Vector3.zero;
    RbBounds[targetRb] = new Bounds(Vector3.zero, new Vector3(1f, 2f, 1f));

    Assert.That(ability.TryLeapAt(targetRb, null!), Is.False);
    Assert.That(ability.TryLeapAt(targetRb, selfRb), Is.False); // coincident

    RbPositions[targetRb] = new Vector3(0f, 0f, 5f);
    RbBounds[targetRb] = new Bounds(new Vector3(0f, 0f, 5f), new Vector3(1f, 2f, 1f));
    _checkSphereHit = false;

    Assert.That(ability.TryLeapAt(targetRb, selfRb), Is.True);
    _scope.Unity.StepUpdate(0.25f);
    _scope.Unity.StepFixedUpdate(0.02f);
    // Distance between bounds along Z: targetClosest=4.5, fromClosest=0.5 -> travel=4.0
    Assert.That(RbPositions[selfRb].z, Is.EqualTo(4f).Within(1e-4f));

    // CheckSphere hit triggers -0.25 backoff
    RbPositions[selfRb] = Vector3.zero;
    RbBounds[selfRb] = new Bounds(Vector3.zero, new Vector3(1f, 2f, 1f));
    _checkSphereHit = true;

    Assert.That(ability.TryLeapAt(targetRb, selfRb), Is.True);
    _scope.Unity.StepUpdate(0.25f);
    _scope.Unity.StepFixedUpdate(0.02f);
    Assert.That(RbPositions[selfRb].z, Is.EqualTo(3.75f).Within(1e-4f));
  }

  [Test]
  public void TryLeapAtPoint_HandlesGuardsExtentOverrideClampingAndBackoff()
  {
    var (ability, _, selfRb, _) = CreateRig(startPos: Vector3.zero);
    var col = selfRb.gameObject.AddComponent<BoxCollider>();
    ColEnabled[col] = true;
    ColBounds[col] = new Bounds(Vector3.zero, new Vector3(2f, 2f, 2f)); // half-extent XZ corner = sqrt(2)
    ability.RecomputeSelfExtent();
    var expectedExtent = Mathf.Sqrt(2f);
    Assert.That(EldritchCoreTestScope.GetField<float>(ability, "_selfHalfExtentXZ"), Is.EqualTo(expectedExtent).Within(1e-4f));

    Assert.That(ability.TryLeapAt(new Vector3(0f, 0f, 10f), null!), Is.False);
    Assert.That(ability.TryLeapAt(new Vector3(0f, 5f, 0f), selfRb), Is.False); // zero XZ dir

    // Point far away clamps to forwardDistance (6f)
    Assert.That(ability.TryLeapAt(new Vector3(0f, 0f, 20f), selfRb), Is.True);
    _scope.Unity.StepUpdate(0.25f);
    _scope.Unity.StepFixedUpdate(0.02f);
    Assert.That(RbPositions[selfRb].z, Is.EqualTo(6f).Within(1e-4f));

    // Closer point with minGapOverride and clearance backoff
    RbPositions[selfRb] = Vector3.zero;
    _checkSphereHit = true;
    Assert.That(ability.TryLeapAt(new Vector3(0f, 0f, 4f), selfRb, minGapOverride: 0.5f), Is.True);
    _scope.Unity.StepUpdate(0.25f);
    _scope.Unity.StepFixedUpdate(0.02f);
    var expectedEndZ = 4f - (expectedExtent + 0.5f) - 0.25f;
    Assert.That(RbPositions[selfRb].z, Is.EqualTo(expectedEndZ).Within(1e-4f));
  }

  [Test]
  public void RecomputeSelfExtent_HandlesDisabledCollidersAndNullRigidbody()
  {
    var (ability, _, selfRb, _) = CreateRig(startPos: Vector3.zero);
    var col = selfRb.gameObject.AddComponent<BoxCollider>();
    ColEnabled[col] = false;
    ColBounds[col] = new Bounds(Vector3.zero, new Vector3(10f, 10f, 10f));

    ability.RecomputeSelfExtent();
    Assert.That(EldritchCoreTestScope.GetField<float>(ability, "_selfHalfExtentXZ"), Is.EqualTo(0.25f).Within(1e-4f));

    // Null host RB falls back to 0.4f
    var compute = AccessTools.Method(typeof(DodgeAbility), "ComputeSelfHalfExtentXZ", new[] { typeof(Rigidbody) });
    Assert.That(compute.Invoke(null, new object?[] { null }), Is.EqualTo(0.4f));

    // Fallback when _selfHalfExtentXZ <= 0 uses 0.4f in TryLeapAt(Vector3, ...)
    EldritchCoreTestScope.SetField(ability, "_selfHalfExtentXZ", -1f);
    Assert.That(ability.TryLeapAt(new Vector3(0f, 0f, 3f), selfRb, minGapOverride: 0.5f), Is.True);
    _scope.Unity.StepUpdate(0.25f);
    _scope.Unity.StepFixedUpdate(0.02f);
    Assert.That(RbPositions[selfRb].z, Is.EqualTo(3f - 0.9f).Within(1e-4f));
  }

  private static bool GetRbPos(Rigidbody __instance, ref Vector3 __result)
  {
    __result = RbPositions.TryGetValue(__instance, out var v) ? v : Vector3.zero;
    return false;
  }

  private static bool SetRbPos(Rigidbody __instance, Vector3 value)
  {
    RbPositions[__instance] = value;
    return false;
  }

  private static bool GetRbKinematic(Rigidbody __instance, ref bool __result)
  {
    __result = RbKinematic.TryGetValue(__instance, out var v) && v;
    return false;
  }

  private static bool SetRbKinematic(Rigidbody __instance, bool value)
  {
    RbKinematic[__instance] = value;
    return false;
  }

  private static bool GetRbCom(Rigidbody __instance, ref Vector3 __result)
  {
    __result = RbCom.TryGetValue(__instance, out var v) ? v : Vector3.zero;
    return false;
  }

  private static bool PatchMovePosition(Rigidbody __instance, Vector3 position)
  {
    RbPositions[__instance] = position;
    MovePositions.Add(position);
    return false;
  }

  private static bool PatchClosestPointOnBounds(Rigidbody __instance, Vector3 position, ref Vector3 __result)
  {
    if (RbBounds.TryGetValue(__instance, out var b))
    {
      var min = b.min;
      var max = b.max;
      __result = new Vector3(
        Mathf.Clamp(position.x, min.x, max.x),
        Mathf.Clamp(position.y, min.y, max.y),
        Mathf.Clamp(position.z, min.z, max.z));
    }
    else
    {
      __result = position;
    }
    return false;
  }

  private static bool GetColEnabled(Collider __instance, ref bool __result)
  {
    __result = !ColEnabled.TryGetValue(__instance, out var v) || v;
    return false;
  }

  private static bool SetColEnabled(Collider __instance, bool value)
  {
    ColEnabled[__instance] = value;
    return false;
  }

  private static bool GetColBounds(Collider __instance, ref Bounds __result)
  {
    __result = ColBounds.TryGetValue(__instance, out var b) ? b : new Bounds(Vector3.zero, Vector3.zero);
    return false;
  }

  private static bool PatchCheckSphere(ref bool __result)
  {
    __result = _checkSphereHit;
    return false;
  }
}
