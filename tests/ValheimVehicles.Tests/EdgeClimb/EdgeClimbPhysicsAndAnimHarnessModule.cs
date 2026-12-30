using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using HarmonyLib;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;

namespace ValheimVehicles.Tests.EdgeClimb;

internal static class EdgeClimbTestConfigHelper
{
  private static ConfigFile? _sharedConfigFile;
  private static string? _sharedConfigPath;

  public static void EnsureBoundAndReset()
  {
    if (EdgeClimbConfig.EnableVehicleEdgeClimb == null)
    {
      _sharedConfigPath = Path.Combine(Path.GetTempPath(), $"vv-edgeclimb-shared-{Guid.NewGuid():N}.cfg");
      _sharedConfigFile = new ConfigFile(_sharedConfigPath, false) { SaveOnConfigSet = false };
      new EdgeClimbConfig().OnBindConfig(_sharedConfigFile);
    }

    EdgeClimbConfig.EnableVehicleEdgeClimb.Value = true;
    EdgeClimbConfig.EdgeGrabDetectDistance.Value = 2.5f;
    EdgeClimbConfig.ClimbVerticalSpeed.Value = 2.2f;
    EdgeClimbConfig.ClimbHorizontalSpeed.Value = 2.0f;
    EdgeClimbConfig.ClimbRunSpeedMultiplier.Value = 1.5f;
    EdgeClimbConfig.CancelClimbOnDamage.Value = true;
    EdgeClimbConfig.MaxRelativeGrabSpeed.Value = 12.0f;
    EdgeClimbConfig.UseCameraAlignedTraversal.Value = true;
    EdgeClimbConfig.ShowEdgeClimbHints.Value = true;
    EdgeClimbConfig.EnablePieceSurfaceClimbMode.Value = true;
    EdgeClimbConfig.JumpForwardHorizontalSpeed.Value = 3.2f;
    EdgeClimbConfig.JumpForwardVerticalSpeed.Value = 5.5f;
  }
}

/// <summary>
/// Faithful headless Unity PhysX collider, raycast, capsule-clearance, and Animator IK
/// module for <see cref="UnityTestHarness"/>. Supports real box-shaped convex hull
/// <see cref="MeshCollider"/> closest-point and ray-vs-AABB surface queries in transform space.
/// </summary>
public sealed class EdgeClimbPhysicsAndAnimHarnessModule : IUnityHarnessModule
{
  public sealed class ColliderState
  {
    public bool Enabled = true;
    public bool Convex = true;
    public Mesh? SharedMesh;
    public Bounds LocalBounds = new(Vector3.zero, Vector3.one * 2f);
    public Rigidbody? AttachedRigidbody;
  }

  public sealed class AnimatorIKState
  {
    public readonly Dictionary<AvatarIKGoal, Vector3> Positions = new();
    public readonly Dictionary<AvatarIKGoal, float> PositionWeights = new();
    public readonly Dictionary<AvatarIKGoal, float> RotationWeights = new();
    public readonly Dictionary<string, bool> Bools = new();
    public readonly Dictionary<string, float> Floats = new();
  }

  private sealed class RefEq<T> : IEqualityComparer<T> where T : class
  {
    public static readonly RefEq<T> Instance = new();
    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
    public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
  }

  private static readonly FieldInfo RaycastHitColliderField =
    AccessTools.Field(typeof(RaycastHit), "m_Collider")!;
  private static readonly FieldInfo RaycastHitPointField =
    AccessTools.Field(typeof(RaycastHit), "m_Point")!;
  private static readonly FieldInfo RaycastHitNormalField =
    AccessTools.Field(typeof(RaycastHit), "m_Normal")!;
  private static readonly FieldInfo RaycastHitDistanceField =
    AccessTools.Field(typeof(RaycastHit), "m_Distance")!;

  private static EdgeClimbPhysicsAndAnimHarnessModule? _active;
  private static bool _patched;

  private readonly Dictionary<Collider, ColliderState> _colliders = new(RefEq<Collider>.Instance);
  private readonly Dictionary<int, Collider> _collidersById = new();
  private readonly Dictionary<Animator, AnimatorIKState> _animators = new(RefEq<Animator>.Instance);
  private int _nextColliderId = 100;

  private UnityObjectRegistry? _registry;

  public Func<Vector3, Vector3, float, int, QueryTriggerInteraction, bool>? CheckCapsuleOverride;
  public Func<Vector3, Vector3, RaycastHit[], float, int, QueryTriggerInteraction, int>? RaycastNonAllocOverride;
  public Func<Vector3, float, Collider[], int, QueryTriggerInteraction, int>? OverlapSphereNonAllocOverride;

  public static Mesh CreateStubMesh()
  {
    var mesh = (Mesh)FormatterServices.GetUninitializedObject(typeof(Mesh));
    if (UnityTestHarness.Current != null)
    {
      UnityTestHarness.Current.Registry.SetName(mesh, "StubHullMesh");
    }

    return mesh;
  }

  public ColliderState ConfigureMeshCollider(
    MeshCollider collider,
    Bounds localBounds,
    bool enabled = true,
    bool withMesh = true)
  {
    var state = GetOrCreateColliderState(collider);
    state.LocalBounds = localBounds;
    state.Enabled = enabled;
    state.SharedMesh = withMesh ? CreateStubMesh() : null;
    return state;
  }

  public ColliderState GetOrCreateColliderState(Collider collider)
  {
    if (!_colliders.TryGetValue(collider, out var state))
    {
      state = new ColliderState();
      _colliders[collider] = state;
      var id = _nextColliderId++;
      _collidersById[id] = collider;
    }

    return state;
  }

  public int GetColliderHitId(Collider collider)
  {
    GetOrCreateColliderState(collider);
    foreach (var kvp in _collidersById)
    {
      if (ReferenceEquals(kvp.Value, collider))
      {
        return kvp.Key;
      }
    }

    return 0;
  }

  public RaycastHit CreateRaycastHit(Collider collider, Vector3 point, Vector3 normal, float distance)
  {
    object boxed = default(RaycastHit);
    RaycastHitColliderField.SetValue(boxed, GetColliderHitId(collider));
    RaycastHitPointField.SetValue(boxed, point);
    RaycastHitNormalField.SetValue(boxed, normal);
    RaycastHitDistanceField.SetValue(boxed, distance);
    return (RaycastHit)boxed;
  }

  public AnimatorIKState GetOrCreateAnimatorState(Animator animator)
  {
    if (!_animators.TryGetValue(animator, out var state))
    {
      state = new AnimatorIKState();
      _animators[animator] = state;
    }

    return state;
  }

  public void Apply(Harmony harmony, UnityObjectRegistry registry)
  {
    _registry = registry;
    _active = this;

    var checkTarget = AccessTools.Method(typeof(Collider), nameof(Collider.ClosestPoint), new[] { typeof(Vector3) });
    var existing = checkTarget != null ? Harmony.GetPatchInfo(checkTarget) : null;
    if (_patched && existing != null && existing.Prefixes.Count > 0)
    {
      return;
    }

    _patched = true;

    Patch(harmony, AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.enabled)), nameof(Col_GetEnabled));
    Patch(harmony, AccessTools.PropertySetter(typeof(Collider), nameof(Collider.enabled)), nameof(Col_SetEnabled));
    Patch(harmony, AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)), nameof(Col_GetBounds));
    Patch(harmony, AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.attachedRigidbody)), nameof(Col_GetAttachedRigidbody));
    Patch(harmony, AccessTools.Method(typeof(Collider), nameof(Collider.ClosestPoint), new[] { typeof(Vector3) }), nameof(Col_ClosestPoint));
    Patch(harmony, AccessTools.Method(typeof(Collider), nameof(Collider.Raycast), new[] { typeof(Ray), typeof(RaycastHit).MakeByRefType(), typeof(float) }), nameof(Col_Raycast));
    Patch(harmony, AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(MeshCol_GetSharedMesh));
    Patch(harmony, AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(MeshCol_SetSharedMesh));
    Patch(harmony, AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.convex)), nameof(MeshCol_GetConvex));
    Patch(harmony, AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.convex)), nameof(MeshCol_SetConvex));
    Patch(harmony, AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.collider)), nameof(Hit_GetCollider));

    Patch(
      harmony,
      AccessTools.Method(
        typeof(Physics),
        nameof(Physics.RaycastNonAlloc),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit[]), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }),
      nameof(Phys_RaycastNonAlloc));
    Patch(
      harmony,
      AccessTools.Method(
        typeof(Physics),
        nameof(Physics.OverlapSphereNonAlloc),
        new[] { typeof(Vector3), typeof(float), typeof(Collider[]), typeof(int), typeof(QueryTriggerInteraction) }),
      nameof(Phys_OverlapSphereNonAlloc));
    Patch(
      harmony,
      AccessTools.Method(
        typeof(Physics),
        nameof(Physics.CheckCapsule),
        new[] { typeof(Vector3), typeof(Vector3), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }),
      nameof(Phys_CheckCapsule));

    Patch(harmony, AccessTools.Method(typeof(Animator), nameof(Animator.SetIKPosition), new[] { typeof(AvatarIKGoal), typeof(Vector3) }), nameof(Anim_SetIKPosition));
    Patch(harmony, AccessTools.Method(typeof(Animator), nameof(Animator.SetIKPositionWeight), new[] { typeof(AvatarIKGoal), typeof(float) }), nameof(Anim_SetIKPositionWeight));
    Patch(harmony, AccessTools.Method(typeof(Animator), nameof(Animator.SetIKRotationWeight), new[] { typeof(AvatarIKGoal), typeof(float) }), nameof(Anim_SetIKRotationWeight));
    Patch(harmony, AccessTools.Method(typeof(Animator), nameof(Animator.SetBool), new[] { typeof(string), typeof(bool) }), nameof(Anim_SetBool));
    Patch(harmony, AccessTools.Method(typeof(Animator), nameof(Animator.SetFloat), new[] { typeof(string), typeof(float) }), nameof(Anim_SetFloat));
  }

  public void Reset()
  {
    _colliders.Clear();
    _collidersById.Clear();
    _animators.Clear();
    CheckCapsuleOverride = null;
    RaycastNonAllocOverride = null;
    OverlapSphereNonAllocOverride = null;
    _registry = null;
    if (ReferenceEquals(_active, this))
    {
      _active = null;
    }
  }

  private static void Patch(Harmony harmony, MethodBase? target, string prefixName)
  {
    if (target == null) return;
    harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(EdgeClimbPhysicsAndAnimHarnessModule), prefixName),
      transpiler: new HarmonyMethod(typeof(EdgeClimbPhysicsAndAnimHarnessModule), nameof(StripOriginalBody)));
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
        else if (mi.ReturnType == typeof(float))
        {
          yield return new CodeInstruction(OpCodes.Ldc_R4, 0f);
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

  private static bool Col_GetEnabled(Collider __instance, ref bool __result)
  {
    __result = _active == null || _active.GetOrCreateColliderState(__instance).Enabled;
    return false;
  }

  private static bool Col_SetEnabled(Collider __instance, bool value)
  {
    if (_active != null)
    {
      _active.GetOrCreateColliderState(__instance).Enabled = value;
    }

    return false;
  }

  private static bool Col_GetBounds(Collider __instance, ref Bounds __result)
  {
    if (_active == null)
    {
      __result = new Bounds(Vector3.zero, Vector3.one);
      return false;
    }

    var state = _active.GetOrCreateColliderState(__instance);
    var tr = __instance.transform;
    var centerWorld = tr != null ? tr.TransformPoint(state.LocalBounds.center) : state.LocalBounds.center;
    __result = new Bounds(centerWorld, state.LocalBounds.size);
    return false;
  }

  private static bool Col_GetAttachedRigidbody(Collider __instance, ref Rigidbody? __result)
  {
    __result = _active?.GetOrCreateColliderState(__instance).AttachedRigidbody;
    return false;
  }

  private static bool Col_ClosestPoint(Collider __instance, Vector3 position, ref Vector3 __result)
  {
    if (_active == null)
    {
      __result = position;
      return false;
    }

    var state = _active.GetOrCreateColliderState(__instance);
    var tr = __instance.transform;
    var localPos = tr != null ? tr.InverseTransformPoint(position) : position;
    var min = state.LocalBounds.min;
    var max = state.LocalBounds.max;

    var clampedLocal = new Vector3(
      Mathf.Clamp(localPos.x, min.x, max.x),
      Mathf.Clamp(localPos.y, min.y, max.y),
      Mathf.Clamp(localPos.z, min.z, max.z));

    __result = tr != null ? tr.TransformPoint(clampedLocal) : clampedLocal;
    return false;
  }

  private static bool Col_Raycast(Collider __instance, Ray ray, out RaycastHit hitInfo, float maxDistance, ref bool __result)
  {
    hitInfo = default;
    if (_active == null)
    {
      __result = false;
      return false;
    }

    var state = _active.GetOrCreateColliderState(__instance);
    if (!state.Enabled)
    {
      __result = false;
      return false;
    }

    var tr = __instance.transform;
    var localOrigin = tr != null ? tr.InverseTransformPoint(ray.origin) : ray.origin;
    var localDir = tr != null ? tr.InverseTransformDirection(ray.direction).normalized : ray.direction.normalized;

    if (!IntersectRayAABB(localOrigin, localDir, state.LocalBounds.min, state.LocalBounds.max, maxDistance, out var tHit, out var localNormal))
    {
      __result = false;
      return false;
    }

    var localPoint = localOrigin + localDir * tHit;
    var worldPoint = tr != null ? tr.TransformPoint(localPoint) : localPoint;
    var worldNormal = tr != null ? tr.TransformDirection(localNormal).normalized : localNormal;
    var worldDistance = (worldPoint - ray.origin).magnitude;
    if (worldDistance > maxDistance + 1e-4f)
    {
      __result = false;
      return false;
    }

    hitInfo = _active.CreateRaycastHit(__instance, worldPoint, worldNormal, worldDistance);
    __result = true;
    return false;
  }

  private static bool MeshCol_GetSharedMesh(MeshCollider __instance, ref Mesh? __result)
  {
    __result = _active?.GetOrCreateColliderState(__instance).SharedMesh;
    return false;
  }

  private static bool MeshCol_SetSharedMesh(MeshCollider __instance, Mesh? value)
  {
    if (_active != null)
    {
      _active.GetOrCreateColliderState(__instance).SharedMesh = value;
    }

    return false;
  }

  private static bool MeshCol_GetConvex(MeshCollider __instance, ref bool __result)
  {
    __result = _active == null || _active.GetOrCreateColliderState(__instance).Convex;
    return false;
  }

  private static bool MeshCol_SetConvex(MeshCollider __instance, bool value)
  {
    if (_active != null)
    {
      _active.GetOrCreateColliderState(__instance).Convex = value;
    }

    return false;
  }

  private static bool Hit_GetCollider(ref RaycastHit __instance, ref Collider? __result)
  {
    if (_active == null)
    {
      __result = null;
      return false;
    }

    var id = (int)(RaycastHitColliderField.GetValue(__instance) ?? 0);
    __result = _active._collidersById.TryGetValue(id, out var col) ? col : null;
    return false;
  }

  private static bool Phys_RaycastNonAlloc(
    Vector3 origin,
    Vector3 direction,
    RaycastHit[] results,
    float maxDistance,
    int layerMask,
    QueryTriggerInteraction queryTriggerInteraction,
    ref int __result)
  {
    if (_active?.RaycastNonAllocOverride != null)
    {
      __result = _active.RaycastNonAllocOverride(origin, direction, results, maxDistance, layerMask, queryTriggerInteraction);
      return false;
    }

    __result = 0;
    return false;
  }

  private static bool Phys_OverlapSphereNonAlloc(
    Vector3 position,
    float radius,
    Collider[] results,
    int layerMask,
    QueryTriggerInteraction queryTriggerInteraction,
    ref int __result)
  {
    if (_active?.OverlapSphereNonAllocOverride != null)
    {
      __result = _active.OverlapSphereNonAllocOverride(position, radius, results, layerMask, queryTriggerInteraction);
      return false;
    }

    __result = 0;
    return false;
  }

  private static bool Phys_CheckCapsule(
    Vector3 start,
    Vector3 end,
    float radius,
    int layerMask,
    QueryTriggerInteraction queryTriggerInteraction,
    ref bool __result)
  {
    if (_active?.CheckCapsuleOverride != null)
    {
      __result = _active.CheckCapsuleOverride(start, end, radius, layerMask, queryTriggerInteraction);
      return false;
    }

    __result = false;
    return false;
  }

  private static bool Anim_SetIKPosition(Animator __instance, AvatarIKGoal goal, Vector3 goalPosition)
  {
    if (_active != null)
    {
      _active.GetOrCreateAnimatorState(__instance).Positions[goal] = goalPosition;
    }

    return false;
  }

  private static bool Anim_SetIKPositionWeight(Animator __instance, AvatarIKGoal goal, float value)
  {
    if (_active != null)
    {
      _active.GetOrCreateAnimatorState(__instance).PositionWeights[goal] = value;
    }

    return false;
  }

  private static bool Anim_SetIKRotationWeight(Animator __instance, AvatarIKGoal goal, float value)
  {
    if (_active != null)
    {
      _active.GetOrCreateAnimatorState(__instance).RotationWeights[goal] = value;
    }

    return false;
  }

  private static bool Anim_SetBool(Animator __instance, string name, bool value)
  {
    if (_active != null)
    {
      _active.GetOrCreateAnimatorState(__instance).Bools[name] = value;
    }

    return false;
  }

  private static bool Anim_SetFloat(Animator __instance, string name, float value)
  {
    if (_active != null)
    {
      _active.GetOrCreateAnimatorState(__instance).Floats[name] = value;
    }

    return false;
  }

  private static bool IntersectRayAABB(
    Vector3 origin,
    Vector3 dir,
    Vector3 min,
    Vector3 max,
    float maxDist,
    out float tHit,
    out Vector3 normal)
  {
    tHit = 0f;
    normal = Vector3.up;

    var tMin = 0f;
    var tMax = maxDist;
    var hitAxis = -1;
    var hitSign = 1f;

    for (var axis = 0; axis < 3; axis++)
    {
      var o = axis == 0 ? origin.x : axis == 1 ? origin.y : origin.z;
      var d = axis == 0 ? dir.x : axis == 1 ? dir.y : dir.z;
      var bMin = axis == 0 ? min.x : axis == 1 ? min.y : min.z;
      var bMax = axis == 0 ? max.x : axis == 1 ? max.y : max.z;

      if (Mathf.Abs(d) < 1e-6f)
      {
        if (o < bMin || o > bMax)
        {
          return false;
        }

        continue;
      }

      var invD = 1f / d;
      var t1 = (bMin - o) * invD;
      var t2 = (bMax - o) * invD;
      var sign = -1f;
      if (t1 > t2)
      {
        (t1, t2) = (t2, t1);
        sign = 1f;
      }

      if (t1 > tMin)
      {
        tMin = t1;
        hitAxis = axis;
        hitSign = sign;
      }

      if (t2 < tMax)
      {
        tMax = t2;
      }

      if (tMin > tMax)
      {
        return false;
      }
    }

    if (hitAxis < 0 || tMin < 0f || tMin > maxDist)
    {
      return false;
    }

    tHit = tMin;
    normal = hitAxis == 0
      ? new Vector3(hitSign, 0f, 0f)
      : hitAxis == 1
        ? new Vector3(0f, hitSign, 0f)
        : new Vector3(0f, 0f, hitSign);
    return true;
  }
}
