using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Eldritch.Core;
using Eldritch.Core.Nav;
using HarmonyLib;
using NUnity;
using UnityEngine;
using UnityEngine.Audio;
using Zolantris.ModUtils;

namespace Eldritch.Tests.Core;

internal sealed class FakeRigidbodyState
{
  public Vector3 LinearVelocity;
  public Vector3 AngularVelocity;
  public Vector3 Position;
  public Quaternion Rotation = Quaternion.identity;
  public Vector3 WorldCenterOfMass;
  public bool IsKinematic;
  public bool UseGravity = true;
  public RigidbodyInterpolation Interpolation;
  public CollisionDetectionMode CollisionDetectionMode;
  public RigidbodyConstraints Constraints;
  public Vector3 BoundsExtents = new(0.5f, 1f, 0.5f);
  public readonly List<(Vector3 Force, ForceMode Mode)> Forces = new();
  public readonly List<Vector3> MovePositions = new();
  public readonly List<Quaternion> MoveRotations = new();
}

internal sealed class FakeColliderState
{
  public bool Enabled = true;
  public bool IsTrigger;
  public Bounds Bounds = new(Vector3.zero, Vector3.one);
  public Rigidbody? AttachedRigidbody;
}

internal sealed class FakeAnimatorState
{
  public bool Enabled = true;
  public int LayerCount = 2;
  public readonly Dictionary<int, float> Floats = new();
  public readonly Dictionary<int, bool> Bools = new();
  public readonly Dictionary<int, int> Ints = new();
  public readonly List<int> Triggers = new();
  public readonly Dictionary<int, float> LayerWeights = new();
  public readonly Dictionary<int, AnimatorStateInfo> CurrentStates = new();
  public readonly Dictionary<int, AnimatorStateInfo> NextStates = new();
  public readonly Dictionary<int, bool> InTransition = new();
}

internal sealed class FakeParticleSystemState
{
  public bool IsPlaying;
  public int PlayCount;
  public int StopCount;
  public ParticleSystemStopBehavior? LastStopBehavior;
}

internal sealed class RefIdentityComparer<T> : IEqualityComparer<T> where T : class
{
  public static readonly RefIdentityComparer<T> Instance = new();
  public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
  public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
}

internal sealed class XenoCoreRigScope : IDisposable
{
  private static readonly FieldInfo PathfindingShimField =
    AccessTools.Field(typeof(Eldritch.Core.Nav.Pathfinding), "_shim")!;

  private static readonly FieldInfo AnimatorStateNameField =
    AccessTools.Field(typeof(AnimatorStateInfo), "m_Name")!;

  private static readonly FieldInfo AnimatorStatePathField =
    AccessTools.Field(typeof(AnimatorStateInfo), "m_Path")!;

  private static readonly FieldInfo AnimatorStateNormTimeField =
    AccessTools.Field(typeof(AnimatorStateInfo), "m_NormalizedTime")!;

  private static XenoCoreRigScope? _active;

  public UnityTestHarness Unity { get; }
  public UnityRenderingHarnessModule Rendering { get; }
  public UnityMathAndHierarchyModule MathHierarchy { get; }
  public Harmony Harmony { get; }

  // Per-test component backing stores
  private readonly Dictionary<Rigidbody, FakeRigidbodyState> _rigidbodies = new(RefIdentityComparer<Rigidbody>.Instance);
  private readonly Dictionary<Collider, FakeColliderState> _colliders = new(RefIdentityComparer<Collider>.Instance);
  private readonly Dictionary<SphereCollider, float> _sphereRadii = new(RefIdentityComparer<SphereCollider>.Instance);
  private readonly Dictionary<AudioSource, bool> _audioPlaying = new(RefIdentityComparer<AudioSource>.Instance);
  private readonly Dictionary<Animator, FakeAnimatorState> _animators = new(RefIdentityComparer<Animator>.Instance);
  private readonly Dictionary<ParticleSystem, FakeParticleSystemState> _particles = new(RefIdentityComparer<ParticleSystem>.Instance);

  // Recorded Invoke calls
  public readonly List<(MonoBehaviour Target, string MethodName, float Delay)> InvokedCalls = new();

  // Configurable physics delegates
  public delegate bool RaycastHandler(Vector3 origin, Vector3 direction, float maxDistance, int layerMask, out RaycastHit hit);
  public delegate bool SphereCastHandler(Vector3 origin, float radius, Vector3 direction, float maxDistance, int layerMask, out RaycastHit hit);
  public delegate bool CapsuleCastHandler(Vector3 p1, Vector3 p2, float radius, Vector3 direction, float maxDistance, int layerMask, out RaycastHit hit);
  public delegate bool LinecastHandler(Vector3 start, Vector3 end, int layerMask);
  public delegate bool CheckSphereHandler(Vector3 position, float radius, int layerMask);

  public Vector3 Gravity = new(0f, -9.81f, 0f);
  public RaycastHandler? OnRaycast;
  public SphereCastHandler? OnSphereCast;
  public CapsuleCastHandler? OnCapsuleCast;
  public LinecastHandler? OnLinecast;
  public CheckSphereHandler? OnCheckSphere;

  // Configurable Random state
  public float RandomValue = 0.5f;
  public Func<float, float, float>? OnRandomRangeFloat;
  public Func<int, int, int>? OnRandomRangeInt;

  // Saved global statics
  private readonly object? _prevPathfindingShim;
  private readonly HashSet<GameObject> _prevActiveEnemies;
  private readonly HashSet<XenoDroneAI> _prevXenoInstances;
  private readonly bool _prevCanInfuseBlood;
  private readonly bool _prevAttackRangeSkipLos;
  private readonly float _prevRepeatHitDelay;
  private readonly bool _prevCanPlayBloodOnTailHit;
  private readonly float _prevChanceToTail;
  private readonly float _prevChanceToArm;
  private readonly int _prevTerrainLayer;
  private readonly LayerMask _prevGroundLayers;
  private readonly LayerMask _prevPieceLayerMask;
  private readonly XenoHuntBehaviorConfig _prevHuntConfigSnapshot;

  public XenoCoreRigScope(string harmonyId)
  {
    _active = this;

    Rendering = new UnityRenderingHarnessModule();
    MathHierarchy = new UnityMathAndHierarchyModule();
    Unity = new UnityTestHarness()
      .UseModule(Rendering)
      .UseModule(MathHierarchy);
    Harmony = new Harmony(harmonyId);

    // Save global statics
    _prevPathfindingShim = PathfindingShimField.GetValue(null);
    _prevActiveEnemies = new HashSet<GameObject>(EnemyRegistry.ActiveEnemies);
    EnemyRegistry.ActiveEnemies.Clear();

    _prevXenoInstances = new HashSet<XenoDroneAI>(XenoDroneAI.Instances);
    XenoDroneAI.Instances.Clear();

    _prevCanInfuseBlood = XenoDroneAI.CanInfuseBloodIntoTailAttack;
    _prevAttackRangeSkipLos = XenoDroneAI.AttackRangeCanSkipLOS;
    _prevRepeatHitDelay = XenoDroneAI.repeatHitDelayTime;

    _prevCanPlayBloodOnTailHit = XenoAnimationController.CanPlayBloodAttackOnTailHit;
    _prevChanceToTail = XenoAnimationController.ChanceToTailAttack;
    _prevChanceToArm = XenoAnimationController.ChanceToArmAttack;

    _prevTerrainLayer = LayerHelpers.TerrainLayer;
    _prevGroundLayers = LayerHelpers.GroundLayers;
    _prevPieceLayerMask = LayerHelpers.PieceLayerMask;

    _prevHuntConfigSnapshot = CloneHuntConfig(XenoDroneConfig.xenoHuntBehaviorConfig);

    // Ensure consistent known layer indices for tests
    Rendering.SetLayerMapping("Default", 0);
    Rendering.SetLayerMapping("piece", 10);
    Rendering.SetLayerMapping("terrain", 11);
    Rendering.SetLayerMapping("static_solid", 12);
    Rendering.SetLayerMapping("Default_small", 14);
    LayerHelpers.TerrainLayer = 11;
    LayerHelpers.GroundLayers = (1 << 0) | (1 << 10) | (1 << 11) | (1 << 12) | (1 << 14);
    LayerHelpers.PieceLayerMask = 1 << 10;

    ApplyPatches();
  }

  private void ApplyPatches()
  {
    // Animator (Behaviour.enabled is already patched by NUnity)
    PatchStrip(AccessTools.Method(typeof(Animator), nameof(Animator.StringToHash), new[] { typeof(string) }), nameof(Anim_StringToHash));
    PatchStrip(AccessTools.PropertyGetter(typeof(Animator), nameof(Animator.layerCount)), nameof(Anim_GetLayerCount));
    PatchStrip(AccessTools.Method(typeof(Animator), nameof(Animator.SetFloat), new[] { typeof(int), typeof(float) }), nameof(Anim_SetFloat));
    PatchStrip(AccessTools.Method(typeof(Animator), nameof(Animator.GetFloat), new[] { typeof(int) }), nameof(Anim_GetFloat));
    PatchStrip(AccessTools.Method(typeof(Animator), nameof(Animator.SetBool), new[] { typeof(int), typeof(bool) }), nameof(Anim_SetBool));
    PatchStrip(AccessTools.Method(typeof(Animator), nameof(Animator.GetBool), new[] { typeof(int) }), nameof(Anim_GetBool));
    PatchStrip(AccessTools.Method(typeof(Animator), nameof(Animator.SetInteger), new[] { typeof(int), typeof(int) }), nameof(Anim_SetInteger));
    PatchStrip(AccessTools.Method(typeof(Animator), nameof(Animator.GetInteger), new[] { typeof(int) }), nameof(Anim_GetInteger));
    PatchStrip(AccessTools.Method(typeof(Animator), nameof(Animator.SetTrigger), new[] { typeof(int) }), nameof(Anim_SetTrigger));
    PatchStrip(AccessTools.Method(typeof(Animator), nameof(Animator.GetLayerWeight), new[] { typeof(int) }), nameof(Anim_GetLayerWeight));
    PatchStrip(AccessTools.Method(typeof(Animator), nameof(Animator.SetLayerWeight), new[] { typeof(int), typeof(float) }), nameof(Anim_SetLayerWeight));
    PatchStrip(AccessTools.Method(typeof(Animator), nameof(Animator.GetCurrentAnimatorStateInfo), new[] { typeof(int) }), nameof(Anim_GetCurrentState));
    PatchStrip(AccessTools.Method(typeof(Animator), nameof(Animator.GetNextAnimatorStateInfo), new[] { typeof(int) }), nameof(Anim_GetNextState));
    PatchStrip(AccessTools.Method(typeof(Animator), nameof(Animator.IsInTransition), new[] { typeof(int) }), nameof(Anim_IsInTransition));
    PatchStrip(AccessTools.Method(typeof(AnimatorStateInfo), nameof(AnimatorStateInfo.IsName), new[] { typeof(string) }), nameof(AnimState_IsName));

    // ParticleSystem
    PatchStrip(AccessTools.PropertyGetter(typeof(ParticleSystem), nameof(ParticleSystem.isPlaying)), nameof(Ps_GetIsPlaying));
    PatchStrip(AccessTools.Method(typeof(ParticleSystem), nameof(ParticleSystem.Play), Type.EmptyTypes), nameof(Ps_Play));
    PatchStrip(AccessTools.Method(typeof(ParticleSystem), nameof(ParticleSystem.Stop), Type.EmptyTypes), nameof(Ps_Stop0));
    PatchStrip(AccessTools.Method(typeof(ParticleSystem), nameof(ParticleSystem.Stop), new[] { typeof(bool), typeof(ParticleSystemStopBehavior) }), nameof(Ps_Stop2));

    // Rigidbody
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.linearVelocity)), nameof(Rb_GetLinearVelocity));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.linearVelocity)), nameof(Rb_SetLinearVelocity));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.angularVelocity)), nameof(Rb_GetAngularVelocity));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.angularVelocity)), nameof(Rb_SetAngularVelocity));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.position)), nameof(Rb_GetPosition));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.position)), nameof(Rb_SetPosition));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.rotation)), nameof(Rb_GetRotation));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.rotation)), nameof(Rb_SetRotation));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.worldCenterOfMass)), nameof(Rb_GetWorldCenterOfMass));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)), nameof(Rb_GetIsKinematic));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)), nameof(Rb_SetIsKinematic));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.useGravity)), nameof(Rb_GetUseGravity));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.useGravity)), nameof(Rb_SetUseGravity));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.interpolation)), nameof(Rb_GetInterpolation));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.interpolation)), nameof(Rb_SetInterpolation));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.collisionDetectionMode)), nameof(Rb_GetCollisionDetectionMode));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.collisionDetectionMode)), nameof(Rb_SetCollisionDetectionMode));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.constraints)), nameof(Rb_GetConstraints));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.constraints)), nameof(Rb_SetConstraints));
    PatchStrip(AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.AddForce), new[] { typeof(Vector3), typeof(ForceMode) }), nameof(Rb_AddForce));
    PatchStrip(AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.MovePosition), new[] { typeof(Vector3) }), nameof(Rb_MovePosition));
    PatchStrip(AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.MoveRotation), new[] { typeof(Quaternion) }), nameof(Rb_MoveRotation));
    PatchStrip(AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.ClosestPointOnBounds), new[] { typeof(Vector3) }), nameof(Rb_ClosestPointOnBounds));

    // Collider & SphereCollider
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.enabled)), nameof(Col_GetEnabled));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.enabled)), nameof(Col_SetEnabled));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.isTrigger)), nameof(Col_GetIsTrigger));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.isTrigger)), nameof(Col_SetIsTrigger));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)), nameof(Col_GetBounds));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.attachedRigidbody)), nameof(Col_GetAttachedRigidbody));
    PatchStrip(AccessTools.Method(typeof(Collider), nameof(Collider.ClosestPoint), new[] { typeof(Vector3) }), nameof(Col_ClosestPoint));
    PatchStrip(AccessTools.PropertyGetter(typeof(SphereCollider), nameof(SphereCollider.radius)), nameof(SphereCol_GetRadius));
    PatchStrip(AccessTools.PropertySetter(typeof(SphereCollider), nameof(SphereCollider.radius)), nameof(SphereCol_SetRadius));

    // AudioSource (used by XenoAudioController.Awake / OnEnable)
    PatchStrip(AccessTools.PropertySetter(typeof(AudioSource), nameof(AudioSource.playOnAwake)), nameof(Skip));
    PatchStrip(AccessTools.PropertySetter(typeof(AudioSource), nameof(AudioSource.loop)), nameof(Skip));
    PatchStrip(AccessTools.PropertySetter(typeof(AudioSource), nameof(AudioSource.spatialBlend)), nameof(Skip));
    PatchStrip(AccessTools.PropertySetter(typeof(AudioSource), nameof(AudioSource.minDistance)), nameof(Skip));
    PatchStrip(AccessTools.PropertySetter(typeof(AudioSource), nameof(AudioSource.maxDistance)), nameof(Skip));
    PatchStrip(AccessTools.PropertySetter(typeof(AudioSource), nameof(AudioSource.rolloffMode)), nameof(Skip));
    PatchStrip(AccessTools.PropertySetter(typeof(AudioSource), nameof(AudioSource.volume)), nameof(Skip));
    PatchStrip(AccessTools.PropertySetter(typeof(AudioSource), nameof(AudioSource.pitch)), nameof(Skip));
    PatchStrip(AccessTools.PropertySetter(typeof(AudioSource), nameof(AudioSource.clip)), nameof(Skip));
    PatchStrip(AccessTools.PropertyGetter(typeof(AudioSource), nameof(AudioSource.clip)), nameof(Audio_GetClip));
    PatchStrip(AccessTools.PropertySetter(typeof(AudioSource), nameof(AudioSource.outputAudioMixerGroup)), nameof(Skip));
    PatchStrip(AccessTools.PropertyGetter(typeof(AudioSource), nameof(AudioSource.isPlaying)), nameof(Audio_GetIsPlaying));
    PatchStrip(AccessTools.Method(typeof(AudioSource), nameof(AudioSource.Play), Type.EmptyTypes), nameof(Audio_Play));
    PatchStrip(AccessTools.Method(typeof(AudioSource), nameof(AudioSource.Stop), Type.EmptyTypes), nameof(Audio_Stop));
    PatchStrip(AccessTools.Method(typeof(AudioSource), nameof(AudioSource.PlayOneShot), new[] { typeof(AudioClip), typeof(float) }), nameof(Skip));
    PatchStrip(AccessTools.Method(typeof(AudioSource), nameof(AudioSource.SetCustomCurve), new[] { typeof(AudioSourceCurveType), typeof(AnimationCurve) }), nameof(Skip));

    // Physics
    PatchStrip(AccessTools.PropertyGetter(typeof(Physics), nameof(Physics.gravity)), nameof(Phys_GetGravity));
    PatchStrip(AccessTools.Method(typeof(Physics), nameof(Physics.Raycast),
      new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int) }), nameof(Phys_Raycast5));
    PatchStrip(AccessTools.Method(typeof(Physics), nameof(Physics.Raycast),
      new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }), nameof(Phys_Raycast6));
    PatchStrip(AccessTools.Method(typeof(Physics), nameof(Physics.Raycast),
      new[] { typeof(Ray), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int) }), nameof(Phys_RaycastRay4));
    PatchStrip(AccessTools.Method(typeof(Physics), nameof(Physics.SphereCast),
      new[] { typeof(Vector3), typeof(float), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int) }), nameof(Phys_SphereCast6));
    PatchStrip(AccessTools.Method(typeof(Physics), nameof(Physics.CapsuleCast),
      new[] { typeof(Vector3), typeof(Vector3), typeof(float), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }), nameof(Phys_CapsuleCast8));
    PatchStrip(AccessTools.Method(typeof(Physics), nameof(Physics.Linecast),
      new[] { typeof(Vector3), typeof(Vector3), typeof(int) }), nameof(Phys_Linecast3));
    PatchStrip(AccessTools.Method(typeof(Physics), nameof(Physics.CheckSphere),
      new[] { typeof(Vector3), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }), nameof(Phys_CheckSphere4));

    // Math / Random / Curves / Debug / LayerMask / Invoke
    PatchStrip(AccessTools.Method(typeof(Quaternion), nameof(Quaternion.SlerpUnclamped), new[] { typeof(Quaternion), typeof(Quaternion), typeof(float) }), nameof(Quat_SlerpUnclamped));
    PatchStrip(AccessTools.PropertyGetter(typeof(UnityEngine.Random), nameof(UnityEngine.Random.value)), nameof(Rand_GetValue));
    PatchStrip(AccessTools.Method(typeof(UnityEngine.Random), nameof(UnityEngine.Random.Range), new[] { typeof(float), typeof(float) }), nameof(Rand_RangeFloat));
    PatchStrip(AccessTools.Method(typeof(UnityEngine.Random), nameof(UnityEngine.Random.Range), new[] { typeof(int), typeof(int) }), nameof(Rand_RangeInt));
    PatchStrip(AccessTools.Method(typeof(AnimationCurve), nameof(AnimationCurve.Evaluate), new[] { typeof(float) }), nameof(Curve_Evaluate));
    PatchStrip(AccessTools.Method(typeof(Debug), nameof(Debug.DrawRay), new[] { typeof(Vector3), typeof(Vector3), typeof(Color), typeof(float) }), nameof(Skip));
    PatchStrip(AccessTools.Method(typeof(Debug), nameof(Debug.DrawLine), new[] { typeof(Vector3), typeof(Vector3), typeof(Color) }), nameof(Skip));
    PatchStrip(AccessTools.Method(typeof(Debug), nameof(Debug.DrawLine), new[] { typeof(Vector3), typeof(Vector3), typeof(Color), typeof(float) }), nameof(Skip));
    PatchStrip(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.GetMask), new[] { typeof(string[]) }), nameof(LayerMask_GetMask));
    PatchStrip(AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.Invoke), new[] { typeof(string), typeof(float) }), nameof(MB_Invoke));
  }

  public void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    Harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(XenoCoreRigScope), prefixName),
      transpiler: new HarmonyMethod(typeof(XenoCoreRigScope), nameof(StripOriginalBody)));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
    IEnumerable<CodeInstruction> instructions,
    MethodBase original,
    System.Reflection.Emit.ILGenerator il)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void))
    {
      if (mi.ReturnType.IsValueType)
      {
        var local = il.DeclareLocal(mi.ReturnType);
        yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ldloca, local);
        yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Initobj, mi.ReturnType);
        yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ldloc, local);
      }
      else
      {
        yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ldnull);
      }
    }
    yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ret);
  }

  public FakeRigidbodyState Rb(Rigidbody rb)
  {
    if (!_rigidbodies.TryGetValue(rb, out var state))
    {
      state = new FakeRigidbodyState();
      _rigidbodies[rb] = state;
    }
    return state;
  }

  public FakeColliderState Col(Collider col)
  {
    if (!_colliders.TryGetValue(col, out var state))
    {
      state = new FakeColliderState();
      _colliders[col] = state;
    }
    return state;
  }

  public FakeAnimatorState Anim(Animator anim)
  {
    if (!_animators.TryGetValue(anim, out var state))
    {
      state = new FakeAnimatorState();
      _animators[anim] = state;
    }
    return state;
  }

  public FakeParticleSystemState Ps(ParticleSystem ps)
  {
    if (!_particles.TryGetValue(ps, out var state))
    {
      state = new FakeParticleSystemState();
      _particles[ps] = state;
    }
    return state;
  }

  public static AnimatorStateInfo MakeStateInfo(string shortName, string fullPath = "", float normalizedTime = 0f)
  {
    object boxed = default(AnimatorStateInfo);
    AnimatorStateNameField?.SetValue(boxed, DeterministicHash(shortName));
    AnimatorStatePathField?.SetValue(boxed, string.IsNullOrEmpty(fullPath) ? 0 : DeterministicHash(fullPath));
    AnimatorStateNormTimeField?.SetValue(boxed, normalizedTime);
    return (AnimatorStateInfo)boxed;
  }

  public static int DeterministicHash(string? name)
  {
    if (string.IsNullOrEmpty(name)) return 0;
    unchecked
    {
      var hash = (int)2166136261;
      for (var i = 0; i < name.Length; i++)
      {
        hash ^= name[i];
        hash *= 16777619;
      }
      return hash == 0 ? 1 : hash;
    }
  }

  public static void SetField(object target, string fieldName, object? value)
  {
    var field = AccessTools.Field(target.GetType(), fieldName)
      ?? throw new InvalidOperationException($"Field '{fieldName}' not found on {target.GetType().Name}.");
    field.SetValue(target, value);
  }

  public static T? GetField<T>(object target, string fieldName)
  {
    var field = AccessTools.Field(target.GetType(), fieldName)
      ?? throw new InvalidOperationException($"Field '{fieldName}' not found on {target.GetType().Name}.");
    return (T?)field.GetValue(target);
  }

  public static void InvokeMethod(object target, string methodName, params object?[] args)
  {
    var method = AccessTools.Method(target.GetType(), methodName)
      ?? throw new InvalidOperationException($"Method '{methodName}' not found on {target.GetType().Name}.");
    method.Invoke(target, args);
  }

  public static T? InvokeMethod<T>(object target, string methodName, params object?[] args)
  {
    var method = AccessTools.Method(target.GetType(), methodName)
      ?? throw new InvalidOperationException($"Method '{methodName}' not found on {target.GetType().Name}.");
    return (T?)method.Invoke(target, args);
  }

  public static void ResetHuntConfigDefaults()
  {
    CopyHuntConfig(new XenoHuntBehaviorConfig(), XenoDroneConfig.xenoHuntBehaviorConfig);
  }

  private static XenoHuntBehaviorConfig CloneHuntConfig(XenoHuntBehaviorConfig src)
  {
    var dst = new XenoHuntBehaviorConfig();
    CopyHuntConfig(src, dst);
    return dst;
  }

  private static void CopyHuntConfig(XenoHuntBehaviorConfig src, XenoHuntBehaviorConfig dst)
  {
    dst.enableCircling = src.enableCircling;
    dst.enableCreeping = src.enableCreeping;
    dst.enableAttack = src.enableAttack;
    dst.enableLeaping = src.enableLeaping;
    dst.enableRetreating = src.enableRetreating;
    dst.enableRandomCamouflage = src.enableRandomCamouflage;
    dst.FORCE_Circling = src.FORCE_Circling;
    dst.FORCE_Creeping = src.FORCE_Creeping;
    dst.maxTargetDistance = src.maxTargetDistance;
    dst.minHuntDistance = src.minHuntDistance;
    dst.minCreepDistance = src.minCreepDistance;
    dst.attackStartChaseDistance = src.attackStartChaseDistance;
    dst.attackExitChaseDistance = src.attackExitChaseDistance;
    dst.circleMoveSpeed = src.circleMoveSpeed;
    dst.creepingMoveSpeed = src.creepingMoveSpeed;
    dst.movingSpeedFlux = src.movingSpeedFlux;
    dst.minCircleRadius = src.minCircleRadius;
    dst.maxCircleRadius = src.maxCircleRadius;
    dst.circleRadiusFactor = src.circleRadiusFactor;
    dst.leapingCooldown = src.leapingCooldown;
    dst.probCircling = src.probCircling;
    dst.probMovingAway = src.probMovingAway;
    dst.probPausing = src.probPausing;
    dst.probCreeping = src.probCreeping;
    dst.probCamouflage = src.probCamouflage;
    dst.probAttackInRange = src.probAttackInRange;
    dst.probLeapRetreat = src.probLeapRetreat;
    dst.circlingTimeRange = src.circlingTimeRange;
    dst.movingAwayTimeRange = src.movingAwayTimeRange;
    dst.chasingTimeRange = src.chasingTimeRange;
    dst.pausingTimeRange = src.pausingTimeRange;
    dst.creepingTimeRange = src.creepingTimeRange;
  }

  public static Transform BuildXenoSkeleton(GameObject root)
  {
    Transform AddChild(Transform parent, string name)
    {
      var child = new GameObject(name);
      child.transform.SetParent(parent, false);
      return child.transform;
    }

    var effects = AddChild(root.transform, "Effects");
    AddChild(effects, "TailBloodSprayEffect").gameObject.AddComponent<ParticleSystem>();

    var visual = AddChild(root.transform, "Visual");
    var offset = AddChild(visual, "drone_parent_offset");
    AddChild(offset, "alien_xenos_drone_SK_Xenos_Drone").gameObject.AddComponent<SkinnedMeshRenderer>();

    var skel = AddChild(offset, "alien_xenos_drone_SK_Xenos_Drone_skeleton");
    var traj = AddChild(skel, "XenosBiped_TrajectorySHJnt");
    var xenoRoot = AddChild(traj, "XenosBiped_ROOTSHJnt");
    AddChild(xenoRoot, "BloodSprayEffect").gameObject.AddComponent<ParticleSystem>();

    var spine01 = AddChild(xenoRoot, "XenosBiped_Spine_01SHJnt");
    var spine02 = AddChild(spine01, "XenosBiped_Spine_02SHJnt");
    var spine03 = AddChild(spine02, "XenosBiped_Spine_03SHJnt");
    var spineTop = AddChild(spine03, "XenosBiped_Spine_TopSHJnt");
    var neckUpDown = AddChild(spineTop, "XenosBiped_Neck_01SHJnt");
    AddChild(neckUpDown, "XenosBiped_Neck_TopSHJnt");

    var lHip = AddChild(xenoRoot, "XenosBiped_l_Leg_HipSHJnt");
    var lKnee1 = AddChild(lHip, "XenosBiped_l_Leg_Knee1SHJnt");
    var lKnee2 = AddChild(lKnee1, "XenosBiped_l_Leg_Knee2_CurveSHJnt");
    var lAnkle = AddChild(lKnee2, "XenosBiped_l_Leg_AnkleSHJnt");
    AddChild(lAnkle, "XenosBiped_l_Toe02_Base_SHJnt");

    var rHip = AddChild(xenoRoot, "XenosBiped_r_Leg_HipSHJnt");
    var rKnee1 = AddChild(rHip, "XenosBiped_r_Leg_Knee1SHJnt");
    var rKnee2 = AddChild(rKnee1, "XenosBiped_r_Leg_Knee2_CurveSHJnt");
    var rAnkle = AddChild(rKnee2, "XenosBiped_r_Leg_AnkleSHJnt");
    AddChild(rAnkle, "XenosBiped_r_Toe02_Base_SHJnt");

    AddChild(xenoRoot, "XenosBiped_TailRoot_SHJnt");

    var lClav = AddChild(spine03, "XenosBiped_l_Arm_ClavicleSHJnt");
    AddChild(lClav, "XenosBiped_l_Arm_ShoulderSHJnt");
    var rClav = AddChild(spine03, "XenosBiped_r_Arm_ClavicleSHJnt");
    AddChild(rClav, "XenosBiped_r_Arm_ShoulderSHJnt");

    return visual;
  }

  public static RaycastHit MakeHit(Vector3 point, Vector3 normal, float distance = 1f)
  {
    var hit = default(RaycastHit);
    hit.point = point;
    hit.normal = normal;
    hit.distance = distance;
    return hit;
  }

  public void Dispose()
  {
    Harmony.UnpatchAll(Harmony.Id);

    PathfindingShimField.SetValue(null, _prevPathfindingShim);

    EnemyRegistry.ActiveEnemies.Clear();
    foreach (var go in _prevActiveEnemies) EnemyRegistry.ActiveEnemies.Add(go);

    XenoDroneAI.Instances.Clear();
    foreach (var inst in _prevXenoInstances) XenoDroneAI.Instances.Add(inst);

    XenoDroneAI.CanInfuseBloodIntoTailAttack = _prevCanInfuseBlood;
    XenoDroneAI.AttackRangeCanSkipLOS = _prevAttackRangeSkipLos;
    XenoDroneAI.repeatHitDelayTime = _prevRepeatHitDelay;

    XenoAnimationController.CanPlayBloodAttackOnTailHit = _prevCanPlayBloodOnTailHit;
    XenoAnimationController.ChanceToTailAttack = _prevChanceToTail;
    XenoAnimationController.ChanceToArmAttack = _prevChanceToArm;

    LayerHelpers.TerrainLayer = _prevTerrainLayer;
    LayerHelpers.GroundLayers = _prevGroundLayers;
    LayerHelpers.PieceLayerMask = _prevPieceLayerMask;

    CopyHuntConfig(_prevHuntConfigSnapshot, XenoDroneConfig.xenoHuntBehaviorConfig);

    if (ReferenceEquals(_active, this))
    {
      _active = null;
    }

    Unity.Dispose();
  }

  // ==================== Harmony Prefixes ====================

  private static bool Skip() => false;
  private static bool Audio_GetClip(AudioSource __instance, ref AudioClip? __result) { __result = null; return false; }

  private static bool SphereCol_GetRadius(SphereCollider __instance, ref float __result)
  {
    __result = _active != null && _active._sphereRadii.TryGetValue(__instance, out var r) ? r : 0.5f;
    return false;
  }
  private static bool SphereCol_SetRadius(SphereCollider __instance, float value)
  {
    if (_active != null) _active._sphereRadii[__instance] = value;
    return false;
  }
  private static bool Audio_GetIsPlaying(AudioSource __instance, ref bool __result)
  {
    __result = _active != null && _active._audioPlaying.TryGetValue(__instance, out var p) && p;
    return false;
  }
  private static bool Audio_Play(AudioSource __instance)
  {
    if (_active != null) _active._audioPlaying[__instance] = true;
    return false;
  }
  private static bool Audio_Stop(AudioSource __instance)
  {
    if (_active != null) _active._audioPlaying[__instance] = false;
    return false;
  }

  // Animator
  private static bool Anim_StringToHash(string name, ref int __result)
  {
    __result = DeterministicHash(name);
    return false;
  }
  private static bool Anim_GetEnabled(Animator __instance, ref bool __result)
  {
    __result = _active != null && _active.Anim(__instance).Enabled;
    return false;
  }
  private static bool Anim_SetEnabled(Animator __instance, bool value)
  {
    if (_active != null) _active.Anim(__instance).Enabled = value;
    return false;
  }
  private static bool Anim_GetLayerCount(Animator __instance, ref int __result)
  {
    __result = _active != null ? _active.Anim(__instance).LayerCount : 0;
    return false;
  }
  private static bool Anim_SetFloat(Animator __instance, int id, float value)
  {
    if (_active != null) _active.Anim(__instance).Floats[id] = value;
    return false;
  }
  private static bool Anim_GetFloat(Animator __instance, int id, ref float __result)
  {
    __result = _active != null && _active.Anim(__instance).Floats.TryGetValue(id, out var v) ? v : 0f;
    return false;
  }
  private static bool Anim_SetBool(Animator __instance, int id, bool value)
  {
    if (_active != null) _active.Anim(__instance).Bools[id] = value;
    return false;
  }
  private static bool Anim_GetBool(Animator __instance, int id, ref bool __result)
  {
    __result = _active != null && _active.Anim(__instance).Bools.TryGetValue(id, out var v) && v;
    return false;
  }
  private static bool Anim_SetInteger(Animator __instance, int id, int value)
  {
    if (_active != null) _active.Anim(__instance).Ints[id] = value;
    return false;
  }
  private static bool Anim_GetInteger(Animator __instance, int id, ref int __result)
  {
    __result = _active != null && _active.Anim(__instance).Ints.TryGetValue(id, out var v) ? v : 0;
    return false;
  }
  private static bool Anim_SetTrigger(Animator __instance, int id)
  {
    if (_active != null) _active.Anim(__instance).Triggers.Add(id);
    return false;
  }
  private static bool Anim_GetLayerWeight(Animator __instance, int layerIndex, ref float __result)
  {
    __result = _active != null && _active.Anim(__instance).LayerWeights.TryGetValue(layerIndex, out var v) ? v : 0f;
    return false;
  }
  private static bool Anim_SetLayerWeight(Animator __instance, int layerIndex, float weight)
  {
    if (_active != null) _active.Anim(__instance).LayerWeights[layerIndex] = weight;
    return false;
  }
  private static bool Anim_GetCurrentState(Animator __instance, int layerIndex, ref AnimatorStateInfo __result)
  {
    __result = _active != null && _active.Anim(__instance).CurrentStates.TryGetValue(layerIndex, out var s)
      ? s
      : default;
    return false;
  }
  private static bool Anim_GetNextState(Animator __instance, int layerIndex, ref AnimatorStateInfo __result)
  {
    __result = _active != null && _active.Anim(__instance).NextStates.TryGetValue(layerIndex, out var s)
      ? s
      : default;
    return false;
  }
  private static bool Anim_IsInTransition(Animator __instance, int layerIndex, ref bool __result)
  {
    __result = _active != null && _active.Anim(__instance).InTransition.TryGetValue(layerIndex, out var v) && v;
    return false;
  }
  private static bool AnimState_IsName(ref AnimatorStateInfo __instance, string name, ref bool __result)
  {
    var h = DeterministicHash(name);
    var shortH = AnimatorStateNameField != null ? (int)AnimatorStateNameField.GetValue(__instance)! : 0;
    var pathH = AnimatorStatePathField != null ? (int)AnimatorStatePathField.GetValue(__instance)! : 0;
    __result = h != 0 && (shortH == h || pathH == h);
    return false;
  }

  // ParticleSystem
  private static bool Ps_GetIsPlaying(ParticleSystem __instance, ref bool __result)
  {
    __result = _active != null && _active.Ps(__instance).IsPlaying;
    return false;
  }
  private static bool Ps_Play(ParticleSystem __instance)
  {
    if (_active != null)
    {
      var s = _active.Ps(__instance);
      s.IsPlaying = true;
      s.PlayCount++;
    }
    return false;
  }
  private static bool Ps_Stop0(ParticleSystem __instance)
  {
    if (_active != null)
    {
      var s = _active.Ps(__instance);
      s.IsPlaying = false;
      s.StopCount++;
    }
    return false;
  }
  private static bool Ps_Stop2(ParticleSystem __instance, bool withChildren, ParticleSystemStopBehavior stopBehavior)
  {
    if (_active != null)
    {
      var s = _active.Ps(__instance);
      s.IsPlaying = false;
      s.StopCount++;
      s.LastStopBehavior = stopBehavior;
    }
    return false;
  }

  // Rigidbody
  private static bool Rb_GetLinearVelocity(Rigidbody __instance, ref Vector3 __result)
  {
    __result = _active != null ? _active.Rb(__instance).LinearVelocity : Vector3.zero;
    return false;
  }
  private static bool Rb_SetLinearVelocity(Rigidbody __instance, Vector3 value)
  {
    if (_active != null) _active.Rb(__instance).LinearVelocity = value;
    return false;
  }
  private static bool Rb_GetAngularVelocity(Rigidbody __instance, ref Vector3 __result)
  {
    __result = _active != null ? _active.Rb(__instance).AngularVelocity : Vector3.zero;
    return false;
  }
  private static bool Rb_SetAngularVelocity(Rigidbody __instance, Vector3 value)
  {
    if (_active != null) _active.Rb(__instance).AngularVelocity = value;
    return false;
  }
  private static bool Rb_GetPosition(Rigidbody __instance, ref Vector3 __result)
  {
    __result = _active != null ? _active.Rb(__instance).Position : Vector3.zero;
    return false;
  }
  private static bool Rb_SetPosition(Rigidbody __instance, Vector3 value)
  {
    if (_active != null) _active.Rb(__instance).Position = value;
    return false;
  }
  private static bool Rb_GetRotation(Rigidbody __instance, ref Quaternion __result)
  {
    __result = _active != null ? _active.Rb(__instance).Rotation : Quaternion.identity;
    return false;
  }
  private static bool Rb_SetRotation(Rigidbody __instance, Quaternion value)
  {
    if (_active != null) _active.Rb(__instance).Rotation = value;
    return false;
  }
  private static bool Rb_GetWorldCenterOfMass(Rigidbody __instance, ref Vector3 __result)
  {
    __result = _active != null ? _active.Rb(__instance).WorldCenterOfMass : Vector3.zero;
    return false;
  }
  private static bool Rb_GetIsKinematic(Rigidbody __instance, ref bool __result)
  {
    __result = _active != null && _active.Rb(__instance).IsKinematic;
    return false;
  }
  private static bool Rb_SetIsKinematic(Rigidbody __instance, bool value)
  {
    if (_active != null) _active.Rb(__instance).IsKinematic = value;
    return false;
  }
  private static bool Rb_GetUseGravity(Rigidbody __instance, ref bool __result)
  {
    __result = _active == null || _active.Rb(__instance).UseGravity;
    return false;
  }
  private static bool Rb_SetUseGravity(Rigidbody __instance, bool value)
  {
    if (_active != null) _active.Rb(__instance).UseGravity = value;
    return false;
  }
  private static bool Rb_GetInterpolation(Rigidbody __instance, ref RigidbodyInterpolation __result)
  {
    __result = _active != null ? _active.Rb(__instance).Interpolation : RigidbodyInterpolation.None;
    return false;
  }
  private static bool Rb_SetInterpolation(Rigidbody __instance, RigidbodyInterpolation value)
  {
    if (_active != null) _active.Rb(__instance).Interpolation = value;
    return false;
  }
  private static bool Rb_GetCollisionDetectionMode(Rigidbody __instance, ref CollisionDetectionMode __result)
  {
    __result = _active != null ? _active.Rb(__instance).CollisionDetectionMode : CollisionDetectionMode.Discrete;
    return false;
  }
  private static bool Rb_SetCollisionDetectionMode(Rigidbody __instance, CollisionDetectionMode value)
  {
    if (_active != null) _active.Rb(__instance).CollisionDetectionMode = value;
    return false;
  }
  private static bool Rb_GetConstraints(Rigidbody __instance, ref RigidbodyConstraints __result)
  {
    __result = _active != null ? _active.Rb(__instance).Constraints : RigidbodyConstraints.None;
    return false;
  }
  private static bool Rb_SetConstraints(Rigidbody __instance, RigidbodyConstraints value)
  {
    if (_active != null) _active.Rb(__instance).Constraints = value;
    return false;
  }
  private static bool Rb_AddForce(Rigidbody __instance, Vector3 force, ForceMode mode)
  {
    if (_active != null)
    {
      var s = _active.Rb(__instance);
      s.Forces.Add((force, mode));
      if (mode == ForceMode.VelocityChange)
      {
        s.LinearVelocity += force;
      }
      else if (mode == ForceMode.Acceleration)
      {
        s.LinearVelocity += force * Time.fixedDeltaTime;
      }
    }
    return false;
  }
  private static bool Rb_MovePosition(Rigidbody __instance, Vector3 position)
  {
    if (_active != null)
    {
      var s = _active.Rb(__instance);
      s.Position = position;
      s.MovePositions.Add(position);
    }
    return false;
  }
  private static bool Rb_MoveRotation(Rigidbody __instance, Quaternion rot)
  {
    if (_active != null)
    {
      var s = _active.Rb(__instance);
      s.Rotation = rot;
      s.MoveRotations.Add(rot);
    }
    return false;
  }
  private static bool Rb_ClosestPointOnBounds(Rigidbody __instance, Vector3 position, ref Vector3 __result)
  {
    if (_active == null)
    {
      __result = position;
      return false;
    }
    var s = _active.Rb(__instance);
    var center = __instance != null ? __instance.transform.position : s.Position;
    var bounds = new Bounds(center, s.BoundsExtents * 2f);
    __result = bounds.ClosestPoint(position);
    return false;
  }

  // Collider
  private static bool Col_GetEnabled(Collider __instance, ref bool __result)
  {
    __result = _active != null && _active.Col(__instance).Enabled;
    return false;
  }
  private static bool Col_SetEnabled(Collider __instance, bool value)
  {
    if (_active != null) _active.Col(__instance).Enabled = value;
    return false;
  }
  private static bool Col_GetIsTrigger(Collider __instance, ref bool __result)
  {
    __result = _active != null && _active.Col(__instance).IsTrigger;
    return false;
  }
  private static bool Col_SetIsTrigger(Collider __instance, bool value)
  {
    if (_active != null) _active.Col(__instance).IsTrigger = value;
    return false;
  }
  private static bool Col_GetBounds(Collider __instance, ref Bounds __result)
  {
    __result = _active != null ? _active.Col(__instance).Bounds : new Bounds(Vector3.zero, Vector3.one);
    return false;
  }
  private static bool Col_GetAttachedRigidbody(Collider __instance, ref Rigidbody? __result)
  {
    __result = _active != null ? _active.Col(__instance).AttachedRigidbody : null;
    return false;
  }
  private static bool Col_ClosestPoint(Collider __instance, Vector3 position, ref Vector3 __result)
  {
    __result = _active != null ? _active.Col(__instance).Bounds.ClosestPoint(position) : position;
    return false;
  }

  // Physics
  private static bool Phys_GetGravity(ref Vector3 __result)
  {
    __result = _active != null ? _active.Gravity : new Vector3(0f, -9.81f, 0f);
    return false;
  }
  private static bool Phys_Raycast5(Vector3 origin, Vector3 direction, out RaycastHit hitInfo, float maxDistance, int layerMask, ref bool __result)
  {
    if (_active?.OnRaycast != null)
    {
      __result = _active.OnRaycast(origin, direction, maxDistance, layerMask, out hitInfo);
      return false;
    }
    hitInfo = default;
    __result = false;
    return false;
  }
  private static bool Phys_Raycast6(Vector3 origin, Vector3 direction, out RaycastHit hitInfo, float maxDistance, int layerMask, QueryTriggerInteraction queryTriggerInteraction, ref bool __result)
  {
    return Phys_Raycast5(origin, direction, out hitInfo, maxDistance, layerMask, ref __result);
  }
  private static bool Phys_RaycastRay4(Ray ray, out RaycastHit hitInfo, float maxDistance, int layerMask, ref bool __result)
  {
    return Phys_Raycast5(ray.origin, ray.direction, out hitInfo, maxDistance, layerMask, ref __result);
  }
  private static bool Phys_SphereCast6(Vector3 origin, float radius, Vector3 direction, out RaycastHit hitInfo, float maxDistance, int layerMask, ref bool __result)
  {
    if (_active?.OnSphereCast != null)
    {
      __result = _active.OnSphereCast(origin, radius, direction, maxDistance, layerMask, out hitInfo);
      return false;
    }
    hitInfo = default;
    __result = false;
    return false;
  }
  private static bool Phys_CapsuleCast8(Vector3 point1, Vector3 point2, float radius, Vector3 direction, out RaycastHit hitInfo, float maxDistance, int layerMask, QueryTriggerInteraction queryTriggerInteraction, ref bool __result)
  {
    if (_active?.OnCapsuleCast != null)
    {
      __result = _active.OnCapsuleCast(point1, point2, radius, direction, maxDistance, layerMask, out hitInfo);
      return false;
    }
    hitInfo = default;
    __result = false;
    return false;
  }
  private static bool Phys_Linecast3(Vector3 start, Vector3 end, int layerMask, ref bool __result)
  {
    __result = _active?.OnLinecast != null && _active.OnLinecast(start, end, layerMask);
    return false;
  }
  private static bool Phys_CheckSphere4(Vector3 position, float radius, int layerMask, QueryTriggerInteraction queryTriggerInteraction, ref bool __result)
  {
    __result = _active?.OnCheckSphere != null && _active.OnCheckSphere(position, radius, layerMask);
    return false;
  }

  // Math / Random / Curves / LayerMask / Invoke
  private static bool Quat_SlerpUnclamped(Quaternion a, Quaternion b, float t, ref Quaternion __result)
  {
    var qa = new System.Numerics.Quaternion(a.x, a.y, a.z, a.w);
    var qb = new System.Numerics.Quaternion(b.x, b.y, b.z, b.w);
    qa = qa.LengthSquared() > 1e-12f ? System.Numerics.Quaternion.Normalize(qa) : System.Numerics.Quaternion.Identity;
    qb = qb.LengthSquared() > 1e-12f ? System.Numerics.Quaternion.Normalize(qb) : System.Numerics.Quaternion.Identity;
    var dot = System.Numerics.Quaternion.Dot(qa, qb);
    if (dot < 0f)
    {
      qb = -qb;
      dot = -dot;
    }
    if (dot > 0.9995f)
    {
      var lin = System.Numerics.Quaternion.Normalize(qa + (qb - qa) * t);
      __result = new Quaternion(lin.X, lin.Y, lin.Z, lin.W);
      return false;
    }
    var theta0 = Math.Acos(Math.Clamp(dot, -1.0, 1.0));
    var sinTheta0 = Math.Sin(theta0);
    var theta = theta0 * t;
    var s0 = (float)(Math.Cos(theta) - dot * Math.Sin(theta) / sinTheta0);
    var s1 = (float)(Math.Sin(theta) / sinTheta0);
    var res = System.Numerics.Quaternion.Normalize(qa * s0 + qb * s1);
    __result = new Quaternion(res.X, res.Y, res.Z, res.W);
    return false;
  }
  private static bool Rand_GetValue(ref float __result)
  {
    __result = _active != null ? _active.RandomValue : 0.5f;
    return false;
  }
  private static bool Rand_RangeFloat(float minInclusive, float maxInclusive, ref float __result)
  {
    if (_active?.OnRandomRangeFloat != null)
    {
      __result = _active.OnRandomRangeFloat(minInclusive, maxInclusive);
      return false;
    }
    var t = _active != null ? _active.RandomValue : 0.5f;
    __result = Mathf.Lerp(minInclusive, maxInclusive, t);
    return false;
  }
  private static bool Rand_RangeInt(int minInclusive, int maxExclusive, ref int __result)
  {
    if (_active?.OnRandomRangeInt != null)
    {
      __result = _active.OnRandomRangeInt(minInclusive, maxExclusive);
      return false;
    }
    __result = minInclusive;
    return false;
  }
  private static bool Curve_Evaluate(float time, ref float __result)
  {
    __result = Mathf.Clamp01(time);
    return false;
  }
  private static bool LayerMask_GetMask(string[] layerNames, ref int __result)
  {
    var mask = 0;
    if (layerNames != null)
    {
      foreach (var name in layerNames)
      {
        var idx = LayerMask.NameToLayer(name);
        if (idx >= 0 && idx < 32) mask |= 1 << idx;
      }
    }
    __result = mask;
    return false;
  }
  private static bool MB_Invoke(MonoBehaviour __instance, string methodName, float time)
  {
    _active?.InvokedCalls.Add((__instance, methodName, time));
    return false;
  }
}
