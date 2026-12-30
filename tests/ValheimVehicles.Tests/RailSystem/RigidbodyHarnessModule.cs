using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnity;
using UnityEngine;

namespace ValheimVehicles.Tests.RailSystem;

/// <summary>
/// Faithful headless Unity PhysX <see cref="Rigidbody"/> module for <see cref="UnityTestHarness"/>.
/// Models Unity's real deferred kinematic semantics:
/// <c>position</c>/<c>rotation</c> setters apply immediately, while <c>MovePosition</c>,
/// <c>MoveRotation</c>, and <c>Move</c> queue a pending pose committed only on <see cref="SimulateStep"/>.
/// </summary>
public sealed class RigidbodyHarnessModule : IUnityHarnessModule
{
  public sealed class BodyState
  {
    public Vector3 PreviousPosition;
    public Quaternion PreviousRotation = Quaternion.identity;
    public Vector3 Position;
    public Quaternion Rotation = Quaternion.identity;
    public bool HasPendingPosition;
    public Vector3 PendingPosition;
    public bool HasPendingRotation;
    public Quaternion PendingRotation = Quaternion.identity;
    public bool IsKinematic;
    public bool UseGravity = true;
    public bool DetectCollisions = true;
    public RigidbodyInterpolation Interpolation = RigidbodyInterpolation.None;
    public Vector3 LinearVelocity;
    public Vector3 AngularVelocity;
    public int MovePositionCalls;
    public int MoveRotationCalls;
    public int MoveCalls;
    public int DirectPositionSetCalls;
    public int DirectRotationSetCalls;
  }

  public int SyncTransformsCalls { get; private set; }

  private sealed class RefEq : IEqualityComparer<Rigidbody>
  {
    public static readonly RefEq Instance = new();
    public bool Equals(Rigidbody? x, Rigidbody? y) => ReferenceEquals(x, y);
    public int GetHashCode(Rigidbody obj) => RuntimeHelpers.GetHashCode(obj);
  }

  private static bool _patched;
  private static RigidbodyHarnessModule? _active;
  private readonly Dictionary<Rigidbody, BodyState> _bodies = new(RefEq.Instance);
  private UnityObjectRegistry? _registry;

  public BodyState GetOrCreateState(Rigidbody body)
  {
    if (!_bodies.TryGetValue(body, out var state))
    {
      state = new BodyState();
      if (_registry != null && _registry.TryGetOwner(body, out var go) && _registry.TryGetTransform(go, out var tr))
      {
        state.Position = tr.position;
        state.Rotation = tr.rotation;
        state.PreviousPosition = tr.position;
        state.PreviousRotation = tr.rotation;
      }
      _bodies[body] = state;
    }
    return state;
  }

  public void ResetCounters()
  {
    SyncTransformsCalls = 0;
    foreach (var state in _bodies.Values)
    {
      state.MovePositionCalls = 0;
      state.MoveRotationCalls = 0;
      state.MoveCalls = 0;
      state.DirectPositionSetCalls = 0;
      state.DirectRotationSetCalls = 0;
    }
  }

  /// <summary>
  /// Simulates Unity render-frame <c>RigidbodyInterpolation.Interpolate</c> between
  /// the previous and current physics poses at fractional <paramref name="alpha"/> in [0, 1].
  /// </summary>
  public void ApplyInterpolation(float alpha)
  {
    var clamped = Mathf.Clamp01(alpha);
    foreach (var kvp in _bodies)
    {
      var body = kvp.Key;
      var state = kvp.Value;
      if (state.Interpolation != RigidbodyInterpolation.Interpolate) continue;
      if (_registry != null && _registry.TryGetOwner(body, out var go) && _registry.TryGetTransform(go, out var tr))
      {
        tr.position = Vector3.Lerp(state.PreviousPosition, state.Position, clamped);
        tr.rotation = global::ValheimVehicles.Services.CharacterVehicleSyncCore.SlerpQuaternion(
          state.PreviousRotation, state.Rotation, clamped);
      }
    }
  }

  /// <summary>
  /// Commits all queued <c>MovePosition</c>, <c>MoveRotation</c>, and <c>Move</c> calls,
  /// matching Unity PhysX stepping at the end of a <c>FixedUpdate</c> tick.
  /// </summary>
  public void SimulateStep()
  {
    foreach (var kvp in _bodies)
    {
      var body = kvp.Key;
      var state = kvp.Value;
      state.PreviousPosition = state.Position;
      state.PreviousRotation = state.Rotation;
      var changed = false;

      if (state.HasPendingPosition)
      {
        state.Position = state.PendingPosition;
        state.HasPendingPosition = false;
        changed = true;
      }

      if (state.HasPendingRotation)
      {
        state.Rotation = state.PendingRotation;
        state.HasPendingRotation = false;
        changed = true;
      }

      if (changed && _registry != null && _registry.TryGetOwner(body, out var go) && _registry.TryGetTransform(go, out var tr))
      {
        tr.position = state.Position;
        tr.rotation = state.Rotation;
      }
    }
  }

  public void Apply(Harmony harmony, UnityObjectRegistry registry)
  {
    _registry = registry;
    _active = this;

    var setPosTarget = AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.position));
    var existingInfo = setPosTarget != null ? Harmony.GetPatchInfo(setPosTarget) : null;
    if (_patched && existingInfo != null && existingInfo.Prefixes.Count > 0)
    {
      return;
    }
    _patched = true;

    Patch(harmony, AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.position)), nameof(GetPosition));
    Patch(harmony, AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.worldCenterOfMass)), nameof(GetPosition));
    Patch(harmony, AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.position)), nameof(SetPosition));
    Patch(harmony, AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.rotation)), nameof(GetRotation));
    Patch(harmony, AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.rotation)), nameof(SetRotation));
    Patch(harmony, AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)), nameof(GetIsKinematic));
    Patch(harmony, AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)), nameof(SetIsKinematic));
    Patch(harmony, AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.useGravity)), nameof(GetUseGravity));
    Patch(harmony, AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.useGravity)), nameof(SetUseGravity));
    Patch(harmony, AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.detectCollisions)), nameof(GetDetectCollisions));
    Patch(harmony, AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.detectCollisions)), nameof(SetDetectCollisions));
    Patch(harmony, AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.interpolation)), nameof(GetInterpolation));
    Patch(harmony, AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.interpolation)), nameof(SetInterpolation));
    Patch(harmony, AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.linearVelocity)), nameof(GetLinearVelocity));
    Patch(harmony, AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.linearVelocity)), nameof(SetLinearVelocity));
    Patch(harmony, AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.angularVelocity)), nameof(GetAngularVelocity));
    Patch(harmony, AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.angularVelocity)), nameof(SetAngularVelocity));
    Patch(harmony, AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.MovePosition), new[] { typeof(Vector3) }), nameof(MovePosition));
    Patch(harmony, AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.MoveRotation), new[] { typeof(Quaternion) }), nameof(MoveRotation));
    Patch(harmony, AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.Move), new[] { typeof(Vector3), typeof(Quaternion) }), nameof(Move));
    Patch(harmony, AccessTools.Method(typeof(Physics), nameof(Physics.SyncTransforms)), nameof(SyncTransforms));
    Patch(harmony, AccessTools.PropertySetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.dynamicFriction)), nameof(NoOpFloatSetter));
    Patch(harmony, AccessTools.PropertySetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.staticFriction)), nameof(NoOpFloatSetter));
    Patch(harmony, AccessTools.PropertySetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.bounciness)), nameof(NoOpFloatSetter));
    Patch(harmony, AccessTools.PropertySetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.frictionCombine)), nameof(NoOpCombineSetter));
  }

  public void Reset()
  {
    _bodies.Clear();
    SyncTransformsCalls = 0;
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
      prefix: new HarmonyMethod(typeof(RigidbodyHarnessModule), prefixName),
      transpiler: new HarmonyMethod(typeof(RigidbodyHarnessModule), nameof(StripOriginalBody)));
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
        if (mi.ReturnType == typeof(bool) || mi.ReturnType == typeof(int) || mi.ReturnType == typeof(byte) || mi.ReturnType == typeof(short))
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

  private static bool GetPosition(Rigidbody __instance, ref Vector3 __result)
  {
    __result = _active?.GetOrCreateState(__instance).Position ?? Vector3.zero;
    return false;
  }

  private static bool SetPosition(Rigidbody __instance, Vector3 value)
  {
    if (_active == null) return false;
    var state = _active.GetOrCreateState(__instance);
    state.Position = value;
    state.PreviousPosition = value;
    state.HasPendingPosition = false;
    state.DirectPositionSetCalls++;
    if (_active._registry != null && _active._registry.TryGetOwner(__instance, out var go) && _active._registry.TryGetTransform(go, out var tr))
    {
      tr.position = value;
    }
    return false;
  }

  private static bool GetRotation(Rigidbody __instance, ref Quaternion __result)
  {
    __result = _active?.GetOrCreateState(__instance).Rotation ?? Quaternion.identity;
    return false;
  }

  private static bool SetRotation(Rigidbody __instance, Quaternion value)
  {
    if (_active == null) return false;
    var state = _active.GetOrCreateState(__instance);
    state.Rotation = value;
    state.PreviousRotation = value;
    state.HasPendingRotation = false;
    state.DirectRotationSetCalls++;
    if (_active._registry != null && _active._registry.TryGetOwner(__instance, out var go) && _active._registry.TryGetTransform(go, out var tr))
    {
      tr.rotation = value;
    }
    return false;
  }

  private static bool GetIsKinematic(Rigidbody __instance, ref bool __result)
  {
    __result = _active?.GetOrCreateState(__instance).IsKinematic ?? false;
    return false;
  }

  private static bool SetIsKinematic(Rigidbody __instance, bool value)
  {
    if (_active != null) _active.GetOrCreateState(__instance).IsKinematic = value;
    return false;
  }

  private static bool GetUseGravity(Rigidbody __instance, ref bool __result)
  {
    __result = _active?.GetOrCreateState(__instance).UseGravity ?? false;
    return false;
  }

  private static bool SetUseGravity(Rigidbody __instance, bool value)
  {
    if (_active != null) _active.GetOrCreateState(__instance).UseGravity = value;
    return false;
  }

  private static bool GetDetectCollisions(Rigidbody __instance, ref bool __result)
  {
    __result = _active?.GetOrCreateState(__instance).DetectCollisions ?? true;
    return false;
  }

  private static bool SetDetectCollisions(Rigidbody __instance, bool value)
  {
    if (_active != null) _active.GetOrCreateState(__instance).DetectCollisions = value;
    return false;
  }

  private static bool GetInterpolation(Rigidbody __instance, ref RigidbodyInterpolation __result)
  {
    __result = _active?.GetOrCreateState(__instance).Interpolation ?? RigidbodyInterpolation.None;
    return false;
  }

  private static bool SetInterpolation(Rigidbody __instance, RigidbodyInterpolation value)
  {
    if (_active != null) _active.GetOrCreateState(__instance).Interpolation = value;
    return false;
  }

  private static bool GetLinearVelocity(Rigidbody __instance, ref Vector3 __result)
  {
    __result = _active?.GetOrCreateState(__instance).LinearVelocity ?? Vector3.zero;
    return false;
  }

  private static bool SetLinearVelocity(Rigidbody __instance, Vector3 value)
  {
    if (_active != null) _active.GetOrCreateState(__instance).LinearVelocity = value;
    return false;
  }

  private static bool GetAngularVelocity(Rigidbody __instance, ref Vector3 __result)
  {
    __result = _active?.GetOrCreateState(__instance).AngularVelocity ?? Vector3.zero;
    return false;
  }

  private static bool SetAngularVelocity(Rigidbody __instance, Vector3 value)
  {
    if (_active != null) _active.GetOrCreateState(__instance).AngularVelocity = value;
    return false;
  }

  private static bool MovePosition(Rigidbody __instance, Vector3 position)
  {
    if (_active == null) return false;
    var state = _active.GetOrCreateState(__instance);
    state.HasPendingPosition = true;
    state.PendingPosition = position;
    state.MovePositionCalls++;
    return false;
  }

  private static bool MoveRotation(Rigidbody __instance, Quaternion rot)
  {
    if (_active == null) return false;
    var state = _active.GetOrCreateState(__instance);
    state.HasPendingRotation = true;
    state.PendingRotation = rot;
    state.MoveRotationCalls++;
    return false;
  }

  private static bool NoOpFloatSetter() => false;
  private static bool NoOpCombineSetter() => false;

  private static bool Move(Rigidbody __instance, Vector3 position, Quaternion rotation)
  {
    if (_active == null) return false;
    var state = _active.GetOrCreateState(__instance);
    state.HasPendingPosition = true;
    state.PendingPosition = position;
    state.HasPendingRotation = true;
    state.PendingRotation = rotation;
    state.MoveCalls++;
    return false;
  }

  private static bool SyncTransforms()
  {
    if (_active == null) return false;
    _active.SyncTransformsCalls++;
    if (_active._registry == null) return false;

    foreach (var kvp in _active._bodies)
    {
      var body = kvp.Key;
      var state = kvp.Value;
      if (_active._registry.TryGetOwner(body, out var go) && _active._registry.TryGetTransform(go, out var tr))
      {
        // Real Unity PhysX behavior: SyncTransforms copies current Transform pose
        // (including mid-frame interpolated Transform pose) back into PhysX Rigidbody state.
        state.Position = tr.position;
        state.Rotation = tr.rotation;
        state.PreviousPosition = tr.position;
        state.PreviousRotation = tr.rotation;
      }
    }

    return false;
  }
}
