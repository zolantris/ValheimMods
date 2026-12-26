using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Structs;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
[NonParallelizable]
public class CannonControllerCoverageTests
{
  private const string HarmonyId = "com.valheimvehicles.tests.cannoncontroller.coverage";
  private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private Action<LogLevel, string>? _previousLogSink;

  private GameObject? _origSolidPrefab;
  private GameObject? _origExplosivePrefab;
  private float _origBarrelSupplyDistance;
  private float _origCannonAimSpeed;
  private float _origFireAudioVol;
  private float _origReloadAudioVol;
  private bool _origHasFireAudio;
  private bool _origHasReloadAudio;
  private float _origAimCenterOffsetY;
  private LayerMask _origSightBlockingMask;
  private float _origMaxRotYOverride;
  private float _origMaxPitchOverride;
  private float _origMinPitchOverride;
  private float _origReloadTimeOverride;
  private float _origHandHeldReloadTime;
  private float _origCannonballSpeed;
  private float _origRecoilUp;
  private float _origRecoilReturn;
  private float _origLastBarrelPlaceTime;
  private float _origCannonVolume;
  private Func<float>? _origGetEffectsVolume;
  private Func<float>? _origGetMasterVolume;
  private Func<float>? _origGetTime;

  private sealed class FakeRbState
  {
    public bool IsKinematic = true;
    public bool UseGravity;
    public Vector3 LinearVelocity;
    public Vector3 AngularVelocity;
    public Vector3 LastMovePosition;
    public int MovePositionCount;
  }

  private static readonly Type AudioSourceType =
    Type.GetType("UnityEngine.AudioSource, UnityEngine.AudioModule") ?? AccessTools.TypeByName("UnityEngine.AudioSource");

  private sealed class FakeAudioState
  {
    public bool IsPlaying;
    public float Volume = 1f;
    public float Pitch = 1f;
    public float Time;
    public object? Clip;
    public int PlayCount;
    public int StopCount;
  }

  private static readonly Dictionary<Rigidbody, FakeRbState> RbMap = new();
  private static readonly Dictionary<object, FakeAudioState> AudioMap = new();
  private static readonly Dictionary<Collider, bool> ColliderEnabledMap = new();
  private static readonly Dictionary<Collider, Bounds> ColliderBoundsMap = new();
  private static readonly Dictionary<ParticleSystem, int> PsPlayCounts = new();
  private static readonly List<(Collider A, Collider B, bool Ignore)> IgnoreCollisionCalls = new();
  private static readonly List<(Cannonball Ball, CannonFireData Data, CannonController Controller, Vector3 Velocity, int Index)> FiredBalls = new();
  private static readonly List<GameObject> IgnoredVehicleObjects = new();
  private static readonly Dictionary<int, Collider> RaycastHitColliders = new();
  private static readonly FieldInfo RaycastHitColliderField =
    typeof(RaycastHit).GetField("m_Collider", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static Collider[] _overlapSphereResult = Array.Empty<Collider>();
  private static Queue<(bool Hit, Collider? Col, Vector3 Point)> _raycastQueue = new();
  private static Func<GameObject, Vector3, Quaternion, GameObject>? _instantiateFactory;
  private static float _audioTime;
  private static int _nextRaycastHandle = 1;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());

    _previousLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };

    _origSolidPrefab = CannonController.CannonballSolidPrefab;
    _origExplosivePrefab = CannonController.CannonballExplosivePrefab;
    _origBarrelSupplyDistance = CannonController.BarrelSupplyDistance;
    _origCannonAimSpeed = CannonController.CannonAimSpeed;
    _origFireAudioVol = CannonController.CannonFireAudioVolume;
    _origReloadAudioVol = CannonController.CannonReloadAudioVolume;
    _origHasFireAudio = CannonController.HasFireAudio;
    _origHasReloadAudio = CannonController.HasReloadAudio;
    _origAimCenterOffsetY = CannonController.CannonAimingCenterOffsetY;
    _origSightBlockingMask = CannonController.SightBlockingMask;
    _origMaxRotYOverride = CannonController.MaxFiringRotationYOverride;
    _origMaxPitchOverride = CannonController.MaxFiringPitchOverride;
    _origMinPitchOverride = CannonController.MinFiringPitchOverride;
    _origReloadTimeOverride = CannonController.ReloadTimeOverride;
    _origHandHeldReloadTime = CannonController.CannonHandHeld_ReloadTime;
    _origCannonballSpeed = CannonController.cannonballSpeed;
    _origRecoilUp = CannonController.recoilUpwardAnimationDuration;
    _origRecoilReturn = CannonController.recoilReturnAnimationDuration;
    _origLastBarrelPlaceTime = PowderBarrel.LastBarrelPlaceTime;
    _origCannonVolume = CannonAudioVolume.CannonVolume;
    _origGetEffectsVolume = CannonAudioVolume.GetEffectsVolume;
    _origGetMasterVolume = CannonAudioVolume.GetMasterVolume;
    _origGetTime = CannonAudioVolume.GetTime;

    CannonController.Instances.Clear();
    CannonController.CannonballSolidPrefab = null;
    CannonController.CannonballExplosivePrefab = null;
    CannonController.CannonAimSpeed = 0f;
    CannonController.CannonFireAudioVolume = 1f;
    CannonController.CannonReloadAudioVolume = 0.5f;
    CannonController.HasFireAudio = true;
    CannonController.HasReloadAudio = true;
    CannonController.CannonAimingCenterOffsetY = 0f;
    CannonController.MaxFiringRotationYOverride = 0f;
    CannonController.MaxFiringPitchOverride = 0f;
    CannonController.MinFiringPitchOverride = 0f;
    CannonController.ReloadTimeOverride = 0f;
    CannonController.CannonHandHeld_ReloadTime = 0.2f;
    CannonController.cannonballSpeed = 90f;
    CannonController.recoilUpwardAnimationDuration = 0.1f;
    CannonController.recoilReturnAnimationDuration = 0.1f;
    PowderBarrel.LastBarrelPlaceTime = 0f;

    _audioTime = 100f;
    CannonAudioVolume.CannonVolume = 1f;
    CannonAudioVolume.GetEffectsVolume = () => 1f;
    CannonAudioVolume.GetMasterVolume = () => 1f;
    CannonAudioVolume.GetTime = () => _audioTime;
    CannonAudioVolume.ResetVoiceHistory();

    RbMap.Clear();
    AudioMap.Clear();
    ColliderEnabledMap.Clear();
    ColliderBoundsMap.Clear();
    PsPlayCounts.Clear();
    IgnoreCollisionCalls.Clear();
    FiredBalls.Clear();
    IgnoredVehicleObjects.Clear();
    RaycastHitColliders.Clear();
    _overlapSphereResult = Array.Empty<Collider>();
    _raycastQueue = new Queue<(bool, Collider?, Vector3)>();
    _instantiateFactory = (orig, pos, rot) => CreateCannonballGameObject(orig.name + "_clone", pos, rot);
    _nextRaycastHandle = 1;

    _harmony = new Harmony(HarmonyId);
    PatchAll();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(HarmonyId);

    CannonController.Instances.Clear();
    CannonController.CannonballSolidPrefab = _origSolidPrefab;
    CannonController.CannonballExplosivePrefab = _origExplosivePrefab;
    CannonController.BarrelSupplyDistance = _origBarrelSupplyDistance;
    CannonController.CannonAimSpeed = _origCannonAimSpeed;
    CannonController.CannonFireAudioVolume = _origFireAudioVol;
    CannonController.CannonReloadAudioVolume = _origReloadAudioVol;
    CannonController.HasFireAudio = _origHasFireAudio;
    CannonController.HasReloadAudio = _origHasReloadAudio;
    CannonController.CannonAimingCenterOffsetY = _origAimCenterOffsetY;
    CannonController.SightBlockingMask = _origSightBlockingMask;
    CannonController.MaxFiringRotationYOverride = _origMaxRotYOverride;
    CannonController.MaxFiringPitchOverride = _origMaxPitchOverride;
    CannonController.MinFiringPitchOverride = _origMinPitchOverride;
    CannonController.ReloadTimeOverride = _origReloadTimeOverride;
    CannonController.CannonHandHeld_ReloadTime = _origHandHeldReloadTime;
    CannonController.cannonballSpeed = _origCannonballSpeed;
    CannonController.recoilUpwardAnimationDuration = _origRecoilUp;
    CannonController.recoilReturnAnimationDuration = _origRecoilReturn;
    PowderBarrel.LastBarrelPlaceTime = _origLastBarrelPlaceTime;

    CannonAudioVolume.CannonVolume = _origCannonVolume;
    CannonAudioVolume.GetEffectsVolume = _origGetEffectsVolume!;
    CannonAudioVolume.GetMasterVolume = _origGetMasterVolume!;
    CannonAudioVolume.GetTime = _origGetTime!;
    CannonAudioVolume.ResetVoiceHistory();

    LoggerProvider.FallbackLogSink = _previousLogSink;
    _unity.Dispose();
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} was not found.");
    var isUnity = target!.DeclaringType?.Assembly.GetName().Name?.StartsWith("UnityEngine", StringComparison.Ordinal) == true;
    if (isUnity)
    {
      _harmony.Patch(
        target,
        prefix: new HarmonyMethod(typeof(CannonControllerCoverageTests), prefixName),
        transpiler: new HarmonyMethod(typeof(CannonControllerCoverageTests), nameof(StripOriginalBody)));
    }
    else
    {
      _harmony.Patch(target, prefix: new HarmonyMethod(typeof(CannonControllerCoverageTests), prefixName));
    }
  }

  private void TryPatchPrefix(MethodBase? target, string prefixName)
  {
    if (target != null)
    {
      PatchPrefix(target, prefixName);
    }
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

  private void PatchAll()
  {
    // Non-generic UnityEngine.Object instantiate hooks (never patch generic Object.Instantiate<T>)
    TryPatchPrefix(
      AccessTools.Method(typeof(UnityEngine.Object), "Internal_CloneSingle", new[] { typeof(UnityEngine.Object) }),
      nameof(Object_InternalCloneSingle));
    TryPatchPrefix(
      AccessTools.Method(typeof(UnityEngine.Object), "Internal_InstantiateSingle", new[] { typeof(UnityEngine.Object), typeof(Vector3), typeof(Quaternion) }),
      nameof(Object_InternalInstantiateSingle));
    TryPatchPrefix(
      AccessTools.Method(typeof(UnityEngine.Object), "Internal_InstantiateSingleWithParent", new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(Vector3), typeof(Quaternion) }),
      nameof(Object_InternalInstantiateSingleWithParent));

    // LayerMask, Physics, Random, Debug, Quaternion.Lerp
    PatchPrefix(
      AccessTools.Method(typeof(Quaternion), nameof(Quaternion.Lerp), new[] { typeof(Quaternion), typeof(Quaternion), typeof(float) }),
      nameof(Quaternion_Lerp));
    PatchPrefix(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.GetMask), new[] { typeof(string[]) }), nameof(LayerMask_GetMask));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Physics), nameof(Physics.gravity)), nameof(Physics_get_gravity));
    PatchPrefix(
      AccessTools.Method(typeof(Physics), nameof(Physics.OverlapSphere), new[] { typeof(Vector3), typeof(float), typeof(int) }),
      nameof(Physics_OverlapSphere));
    PatchPrefix(
      AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }),
      nameof(Physics_IgnoreCollision));
    PatchPrefix(
      AccessTools.Method(
        typeof(Physics),
        nameof(Physics.Raycast),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int) }),
      nameof(Physics_Raycast));
    PatchPrefix(AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.collider)), nameof(RaycastHit_get_collider));
    PatchPrefix(AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.transform)), nameof(RaycastHit_get_transform));

    PatchPrefix(AccessTools.PropertyGetter(typeof(UnityEngine.Random), nameof(UnityEngine.Random.value)), nameof(Random_get_value));
    PatchPrefix(
      AccessTools.Method(typeof(UnityEngine.Random), nameof(UnityEngine.Random.Range), new[] { typeof(float), typeof(float) }),
      nameof(Random_RangeFloat));
    PatchPrefix(
      AccessTools.Method(typeof(RuntimeDebugLineDrawer), nameof(RuntimeDebugLineDrawer.DrawLine)),
      nameof(SkipMethod));
    PatchPrefix(
      AccessTools.Method(typeof(Debug), nameof(Debug.LogError), new[] { typeof(object) }),
      nameof(SkipMethod));

    // Rigidbody
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.mass)), nameof(SkipMethod));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.linearDamping)), nameof(SkipMethod));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.angularDamping)), nameof(SkipMethod));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)), nameof(Rb_get_isKinematic));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)), nameof(Rb_set_isKinematic));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.useGravity)), nameof(Rb_set_useGravity));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.linearVelocity)), nameof(Rb_get_linearVelocity));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.linearVelocity)), nameof(Rb_set_linearVelocity));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.angularVelocity)), nameof(Rb_set_angularVelocity));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.collisionDetectionMode)), nameof(SkipMethod));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.includeLayers)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.MovePosition)), nameof(Rb_MovePosition));

    // Collider
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.enabled)), nameof(Collider_get_enabled));
    PatchPrefix(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.enabled)), nameof(Collider_set_enabled));
    PatchPrefix(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(SkipMethod));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)), nameof(Collider_get_bounds));
    PatchPrefix(AccessTools.Method(typeof(Collider), nameof(Collider.ClosestPoint), new[] { typeof(Vector3) }), nameof(Collider_ClosestPoint));

    // Redirect AudioSource / ParticleSystem calls inside CannonController and Cannonball without hitting unstubbed ECalls
    RedirectAudioAndParticleCallsInType(typeof(CannonController));
    RedirectAudioAndParticleCallsInType(typeof(Cannonball));

    // Valheim component lifecycle guards
    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "Start"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "Update"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "FixedUpdate"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "LateUpdate"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(PowderBarrel), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(PowderBarrel), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(PowderBarrel), "OnDisable"), nameof(SkipMethod));
    PatchPrefix(
      AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.IgnoreAllVehicleCollidersForGameObjectChildren)),
      nameof(PiecesController_IgnoreVehicleColliders));

    // Intercept Cannonball.Fire so controller tests verify fire arguments directly
    PatchPrefix(
      AccessTools.Method(typeof(Cannonball), nameof(Cannonball.Fire)),
      nameof(Cannonball_Fire));
  }

  private static bool SkipMethod() => false;

  private static FakeRbState GetRb(Rigidbody rb)
  {
    if (!RbMap.TryGetValue(rb, out var s)) { s = new FakeRbState(); RbMap[rb] = s; }
    return s;
  }

  private static FakeAudioState GetAudio(object src)
  {
    if (!AudioMap.TryGetValue(src, out var s)) { s = new FakeAudioState(); AudioMap[src] = s; }
    return s;
  }

  private static bool Object_InternalCloneSingle(UnityEngine.Object data, ref UnityEngine.Object __result)
  {
    if (data is GameObject go && _instantiateFactory != null)
    {
      __result = _instantiateFactory(go, go.transform.position, go.transform.rotation);
      return false;
    }
    return true;
  }

  private static bool Object_InternalInstantiateSingle(UnityEngine.Object data, Vector3 pos, Quaternion rot, ref UnityEngine.Object __result)
  {
    if (data is GameObject go && _instantiateFactory != null)
    {
      __result = _instantiateFactory(go, pos, rot);
      return false;
    }
    return true;
  }

  private static bool Object_InternalInstantiateSingleWithParent(UnityEngine.Object data, Transform parent, Vector3 pos, Quaternion rot, ref UnityEngine.Object __result)
  {
    if (data is GameObject go && _instantiateFactory != null)
    {
      var created = _instantiateFactory(go, pos, rot);
      if (parent != null) created.transform.SetParent(parent, false);
      __result = created;
      return false;
    }
    return true;
  }

  private static bool Quaternion_Lerp(Quaternion a, Quaternion b, float t, ref Quaternion __result)
  {
    var qa = new System.Numerics.Quaternion(a.x, a.y, a.z, a.w);
    var qb = new System.Numerics.Quaternion(b.x, b.y, b.z, b.w);
    var r = System.Numerics.Quaternion.Lerp(qa, qb, Mathf.Clamp01(t));
    __result = new Quaternion(r.X, r.Y, r.Z, r.W);
    return false;
  }

  private static bool LayerMask_GetMask(ref int __result) { __result = 1 << LayerHelpers.TerrainLayer; return false; }
  private static bool Physics_get_gravity(ref Vector3 __result) { __result = new Vector3(0f, -9.81f, 0f); return false; }
  private static bool Physics_OverlapSphere(ref Collider[] __result) { __result = _overlapSphereResult; return false; }
  private static bool Physics_IgnoreCollision(Collider collider1, Collider collider2, bool ignore)
  {
    IgnoreCollisionCalls.Add((collider1, collider2, ignore));
    return false;
  }
  private static bool Physics_Raycast(out RaycastHit hitInfo, ref bool __result)
  {
    hitInfo = default;
    if (_raycastQueue.Count == 0)
    {
      __result = false;
      return false;
    }

    var next = _raycastQueue.Dequeue();
    __result = next.Hit;
    if (next.Hit && next.Col != null)
    {
      var handle = _nextRaycastHandle++;
      RaycastHitColliders[handle] = next.Col;
      object boxed = hitInfo;
      RaycastHitColliderField.SetValue(boxed, handle);
      hitInfo = (RaycastHit)boxed;
      hitInfo.point = next.Point;
    }
    return false;
  }
  private static bool RaycastHit_get_collider(ref RaycastHit __instance, ref Collider? __result)
  {
    var handle = (int)RaycastHitColliderField.GetValue(__instance)!;
    __result = RaycastHitColliders.TryGetValue(handle, out var col) ? col : null;
    return false;
  }
  private static bool RaycastHit_get_transform(ref RaycastHit __instance, ref Transform? __result)
  {
    var handle = (int)RaycastHitColliderField.GetValue(__instance)!;
    __result = RaycastHitColliders.TryGetValue(handle, out var col) && col != null ? col.transform : null;
    return false;
  }

  private static bool Random_get_value(ref float __result) { __result = 0.25f; return false; }
  private static bool Random_RangeFloat(float minInclusive, float maxInclusive, ref float __result)
  {
    __result = (minInclusive + maxInclusive) * 0.5f;
    return false;
  }

  private static bool Rb_get_isKinematic(Rigidbody __instance, ref bool __result) { __result = GetRb(__instance).IsKinematic; return false; }
  private static bool Rb_set_isKinematic(Rigidbody __instance, bool value) { GetRb(__instance).IsKinematic = value; return false; }
  private static bool Rb_set_useGravity(Rigidbody __instance, bool value) { GetRb(__instance).UseGravity = value; return false; }
  private static bool Rb_get_linearVelocity(Rigidbody __instance, ref Vector3 __result) { __result = GetRb(__instance).LinearVelocity; return false; }
  private static bool Rb_set_linearVelocity(Rigidbody __instance, Vector3 value) { GetRb(__instance).LinearVelocity = value; return false; }
  private static bool Rb_set_angularVelocity(Rigidbody __instance, Vector3 value) { GetRb(__instance).AngularVelocity = value; return false; }
  private static bool Rb_MovePosition(Rigidbody __instance, Vector3 position)
  {
    var s = GetRb(__instance);
    s.LastMovePosition = position;
    s.MovePositionCount++;
    return false;
  }

  private static bool Collider_get_enabled(Collider __instance, ref bool __result)
  {
    __result = !ColliderEnabledMap.TryGetValue(__instance, out var e) || e;
    return false;
  }
  private static bool Collider_set_enabled(Collider __instance, bool value) { ColliderEnabledMap[__instance] = value; return false; }
  private static bool Collider_get_bounds(Collider __instance, ref Bounds __result)
  {
    if (!ColliderBoundsMap.TryGetValue(__instance, out __result))
      __result = new Bounds(__instance.transform.position, Vector3.one);
    return false;
  }
  private static bool Collider_ClosestPoint(Collider __instance, Vector3 position, ref Vector3 __result)
  {
    if (!ColliderBoundsMap.TryGetValue(__instance, out var b))
      b = new Bounds(__instance.transform.position, Vector3.one);
    __result = b.ClosestPoint(position);
    return false;
  }

  private void RedirectAudioAndParticleCallsInType(Type targetType)
  {
    var flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    var types = new List<Type> { targetType };
    types.AddRange(targetType.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic));
    var transpiler = new HarmonyMethod(typeof(CannonControllerCoverageTests), nameof(RedirectUnityMediaCalls));

    foreach (var t in types)
    {
      foreach (var m in t.GetMethods(flags))
      {
        if (m.IsAbstract || m.IsGenericMethod || m.GetMethodBody() == null) continue;
        var instrs = PatchProcessor.GetCurrentInstructions(m);
        var needsRedirect = false;
        foreach (var ins in instrs)
        {
          if (ins.operand is MethodInfo mi && IsRedirectedMediaMethod(mi))
          {
            needsRedirect = true;
            break;
          }
        }
        if (needsRedirect)
        {
          _harmony.Patch(m, transpiler: transpiler);
        }
      }
    }
  }

  private static bool IsRedirectedMediaMethod(MethodInfo mi)
  {
    var dt = mi.DeclaringType?.FullName;
    return dt == "UnityEngine.AudioSource" || dt == "UnityEngine.AudioClip" || dt == "UnityEngine.ParticleSystem";
  }

  private static IEnumerable<CodeInstruction> RedirectUnityMediaCalls(IEnumerable<CodeInstruction> instructions)
  {
    foreach (var ins in instructions)
    {
      if ((ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt) && ins.operand is MethodInfo mi && IsRedirectedMediaMethod(mi))
      {
        var replacement = ResolveMediaRedirect(mi);
        if (replacement != null)
        {
          yield return new CodeInstruction(OpCodes.Call, replacement) { labels = ins.labels, blocks = ins.blocks };
          continue;
        }
      }
      yield return ins;
    }
  }

  private static MethodInfo? ResolveMediaRedirect(MethodInfo mi)
  {
    var key = $"{mi.DeclaringType?.Name}.{mi.Name}";
    var t = typeof(CannonControllerCoverageTests);
    const BindingFlags sf = BindingFlags.Static | BindingFlags.NonPublic;
    if (key == "AudioSource.Play")
    {
      return mi.GetParameters().Length == 0
        ? t.GetMethod(nameof(Redirect_AudioPlay), sf)
        : t.GetMethod(nameof(Redirect_AudioPlayDelay), sf);
    }
    return key switch
    {
      "AudioSource.PlayOneShot" => t.GetMethod(nameof(Redirect_AudioPlayOneShot), sf),
      "AudioSource.Stop" => t.GetMethod(nameof(Redirect_AudioStop), sf),
      "AudioSource.get_isPlaying" => t.GetMethod(nameof(Redirect_AudioGetIsPlaying), sf),
      "AudioSource.get_volume" => t.GetMethod(nameof(Redirect_AudioGetVolume), sf),
      "AudioSource.set_volume" => t.GetMethod(nameof(Redirect_AudioSetVolume), sf),
      "AudioSource.set_pitch" => t.GetMethod(nameof(Redirect_AudioSetPitch), sf),
      "AudioSource.set_time" => t.GetMethod(nameof(Redirect_AudioSetTime), sf),
      "AudioSource.get_clip" => t.GetMethod(nameof(Redirect_AudioGetClip), sf),
      "AudioClip.get_length" => t.GetMethod(nameof(Redirect_ClipGetLength), sf),
      "ParticleSystem.Play" => t.GetMethod(nameof(Redirect_PsPlay), sf),
      "ParticleSystem.get_isPlaying" => t.GetMethod(nameof(Redirect_PsGetIsPlaying), sf),
      "ParticleSystem.get_isStopped" => t.GetMethod(nameof(Redirect_PsGetIsStopped), sf),
      _ => null
    };
  }

  private static void Redirect_AudioPlay(object src) { var s = GetAudio(src); s.IsPlaying = true; s.PlayCount++; }
  private static void Redirect_AudioPlayDelay(object src, ulong delay) { var s = GetAudio(src); s.IsPlaying = true; s.PlayCount++; }
  private static void Redirect_AudioPlayOneShot(object src, object clip) { var s = GetAudio(src); s.IsPlaying = true; s.PlayCount++; }
  private static void Redirect_AudioStop(object src) { var s = GetAudio(src); s.IsPlaying = false; s.StopCount++; }
  private static bool Redirect_AudioGetIsPlaying(object src) => GetAudio(src).IsPlaying;
  private static float Redirect_AudioGetVolume(object src) => GetAudio(src).Volume;
  private static void Redirect_AudioSetVolume(object src, float value) => GetAudio(src).Volume = value;
  private static void Redirect_AudioSetPitch(object src, float value) => GetAudio(src).Pitch = value;
  private static void Redirect_AudioSetTime(object src, float value) => GetAudio(src).Time = value;
  private static object? Redirect_AudioGetClip(object src) => GetAudio(src).Clip;
  private static float Redirect_ClipGetLength(object clip) => 1f;
  private static void Redirect_PsPlay(ParticleSystem ps) { PsPlayCounts[ps] = PsPlayCounts.TryGetValue(ps, out var c) ? c + 1 : 1; }
  private static bool Redirect_PsGetIsPlaying(ParticleSystem ps) => false;
  private static bool Redirect_PsGetIsStopped(ParticleSystem ps) => true;

  private static bool Audio_Play(object __instance) { var s = GetAudio(__instance); s.IsPlaying = true; s.PlayCount++; return false; }
  private static bool Audio_Stop(object __instance) { var s = GetAudio(__instance); s.IsPlaying = false; s.StopCount++; return false; }
  private static bool Audio_get_isPlaying(object __instance, ref bool __result) { __result = GetAudio(__instance).IsPlaying; return false; }
  private static bool Audio_get_volume(object __instance, ref float __result) { __result = GetAudio(__instance).Volume; return false; }
  private static bool Audio_set_volume(object __instance, float value) { GetAudio(__instance).Volume = value; return false; }
  private static bool Audio_set_pitch(object __instance, float value) { GetAudio(__instance).Pitch = value; return false; }
  private static bool Audio_set_time(object __instance, float value) { GetAudio(__instance).Time = value; return false; }
  private static bool Ps_Play(ParticleSystem __instance)
  {
    PsPlayCounts[__instance] = PsPlayCounts.TryGetValue(__instance, out var c) ? c + 1 : 1;
    return false;
  }
  private static bool PiecesController_IgnoreVehicleColliders(GameObject __0)
  {
    IgnoredVehicleObjects.Add(__0);
    return false;
  }
  private static bool Cannonball_Fire(Cannonball __instance, CannonFireData __0, CannonController __1, Vector3 __2, int __3)
  {
    FiredBalls.Add((__instance, __0, __1, __2, __3));
    return false;
  }

  private static GameObject CreateCannonballGameObject(string name, Vector3 pos, Quaternion rot)
  {
    var root = new GameObject(name);
    root.transform.position = pos;
    root.transform.rotation = rot;
    root.AddComponent<Rigidbody>();

    var meshGo = new GameObject("cannonball_mesh");
    meshGo.transform.SetParent(root.transform, false);
    meshGo.AddComponent<SphereCollider>();

    var explosionGo = new GameObject("explosion");
    explosionGo.transform.SetParent(root.transform, false);
    explosionGo.AddComponent(AudioSourceType);

    var fxGo = new GameObject("explosion_effect");
    fxGo.transform.SetParent(explosionGo.transform, false);
    fxGo.AddComponent<ParticleSystem>();

    var windGo = new GameObject("wind_sound");
    windGo.transform.SetParent(root.transform, false);
    windGo.AddComponent(AudioSourceType);

    root.AddComponent<Cannonball>();
    return root;
  }

  private sealed class CannonRig
  {
    public GameObject Root = null!;
    public CannonController Controller = null!;
    public Transform Rotational = null!;
    public Transform Shooter = null!;
    public Transform AimPoint = null!;
    public Component FireAudio = null!;
    public Component ReloadAudio = null!;
    public List<ParticleSystem> MuzzleFlashes = new();
  }

  private CannonRig CreateCannonRig(
    string name = "cannon_turret_auto",
    int barrelCount = 1,
    bool assignStaticPrefabs = true,
    bool hasLoaded = true,
    Transform? parent = null,
    bool withOwnZNetView = true)
  {
    if (assignStaticPrefabs)
    {
      CannonController.CannonballSolidPrefab ??= new GameObject("solid_prefab_template");
      CannonController.CannonballExplosivePrefab ??= new GameObject("explosive_prefab_template");
    }

    var root = new GameObject(name);
    if (parent != null)
    {
      root.transform.SetParent(parent, false);
    }
    if (withOwnZNetView)
    {
      root.AddComponent<ZNetView>();
    }
    root.AddComponent<BoxCollider>();

    var rotational = new GameObject("rotational");
    rotational.transform.SetParent(root.transform, false);

    var shooter = new GameObject("cannon_shooter");
    shooter.transform.SetParent(rotational.transform, false);

    var shotAudioGo = new GameObject("cannon_shot_audio");
    shotAudioGo.transform.SetParent(shooter.transform, false);
    var fireAudio = shotAudioGo.AddComponent(AudioSourceType);

    var reloadAudioGo = new GameObject("cannon_reload_audio");
    reloadAudioGo.transform.SetParent(shooter.transform, false);
    var reloadAudio = reloadAudioGo.AddComponent(AudioSourceType);

    var aimPointGo = new GameObject("shooter_aim_point");
    aimPointGo.transform.SetParent(shooter.transform, false);

    var flashes = new List<ParticleSystem>();
    for (var i = 0; i < barrelCount; i++)
    {
      var partGo = new GameObject($"cannon_shooter_part_{i}");
      partGo.transform.SetParent(shooter.transform, false);
      partGo.transform.localPosition = new Vector3(i * 0.5f, 0f, 0f);

      var pointsGo = new GameObject("points");
      pointsGo.transform.SetParent(partGo.transform, false);

      var muzzleExit = new GameObject("muzzle_exit_point");
      muzzleExit.transform.SetParent(pointsGo.transform, false);

      var loader = new GameObject("projectile_loader");
      loader.transform.SetParent(pointsGo.transform, false);
      loader.transform.localPosition = new Vector3(0f, 0f, 1f);

      var flashGo = new GameObject("muzzle_flash_effect");
      flashGo.transform.SetParent(partGo.transform, false);
      flashes.Add(flashGo.AddComponent<ParticleSystem>());
    }

    // Set inactive first if we want to configure hasLoaded before Awake
    if (!hasLoaded)
    {
      root.SetActive(false);
    }

    var controller = root.AddComponent<CannonController>();
    if (!hasLoaded)
    {
      controller.hasLoaded = false;
      root.SetActive(true);
    }

    return new CannonRig
    {
      Root = root,
      Controller = controller,
      Rotational = rotational.transform,
      Shooter = shooter.transform,
      AimPoint = aimPointGo.transform,
      FireAudio = fireAudio,
      ReloadAudio = reloadAudio,
      MuzzleFlashes = flashes
    };
  }

  [Test]
  public void Awake_ClassifiesAllVariants_ResolvesParentZNetView_AndHandlesZeroBarrels()
  {
    var parentGo = new GameObject("vehicle_parent");
    var parentNview = parentGo.AddComponent<ZNetView>();

    var fixedRig = CreateCannonRig("cannon_fixed_t1", barrelCount: 1, parent: parentGo.transform, withOwnZNetView: false);
    fixedRig.Controller.PiecesController = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    // First call drains initial pool, second call instantiates a new cannonball and invokes IgnoreVehicleColliders
    fixedRig.Controller.GetPooledCannonball(fixedRig.Controller.shootingBarrelParts[0]);
    fixedRig.Controller.GetPooledCannonball(fixedRig.Controller.shootingBarrelParts[0]);
    Assert.That(fixedRig.Controller.cannonVariant, Is.EqualTo(CannonVariant.Fixed));
    Assert.That(fixedRig.Controller.m_nview, Is.SameAs(parentNview));
    Assert.That(fixedRig.Controller.GetBarrelCount(), Is.EqualTo(1));
    Assert.That(fixedRig.Controller.MinPoolSize, Is.EqualTo(1));
    Assert.That(IgnoredVehicleObjects, Is.Not.Empty);

    var turretRig = CreateCannonRig("cannon_turret_auto", barrelCount: 2);
    Assert.That(turretRig.Controller.cannonVariant, Is.EqualTo(CannonVariant.Turret));
    Assert.That(turretRig.Controller.GetBarrelCount(), Is.EqualTo(2));
    Assert.That(CannonController.Instances, Contains.Item(turretRig.Controller));

    var playerGo = new GameObject("player_root");
    playerGo.AddComponent<Player>();
    playerGo.AddComponent<BoxCollider>();
    var handHeldRig = CreateCannonRig("cannon_handheld_item", barrelCount: 1, parent: playerGo.transform);
    Assert.That(handHeldRig.Controller.cannonVariant, Is.EqualTo(CannonVariant.HandHeld));
    Assert.That(handHeldRig.Controller.IsHandHeldCannon, Is.True);

    var unknownRig = CreateCannonRig("mystery_cannon", barrelCount: 0, hasLoaded: false);
    Assert.That(unknownRig.Controller.cannonVariant, Is.EqualTo(CannonVariant.Unknown));
    Assert.That(unknownRig.Controller.GetBarrelCount(), Is.EqualTo(0));

    // Lifecycle: Start, OnDisable, OnDestroy
    _unity.StepFixedUpdate(0.02f);
    turretRig.Root.SetActive(false);
    Assert.That(CannonController.Instances, Does.Not.Contain(turretRig.Controller));
    UnityEngine.Object.DestroyImmediate(fixedRig.Root);
  }

  [Test]
  public void PropertiesAndSetters_RespectOverridesAndTokens()
  {
    var rig = CreateCannonRig("cannon_turret_auto", barrelCount: 1);
    var c = rig.Controller;

    // Default vs override properties
    Assert.That(c.aimingSpeed, Is.EqualTo(c._aimingSpeed));
    CannonController.CannonAimSpeed = 25f;
    Assert.That(c.aimingSpeed, Is.EqualTo(25f));

    Assert.That(c.ReloadTime, Is.EqualTo(0.5f).Within(1e-4f));
    CannonController.ReloadTimeOverride = 2.5f;
    Assert.That(c.ReloadTime, Is.EqualTo(2.5f));
    c.cannonVariant = CannonVariant.HandHeld;
    Assert.That(c.ReloadTime, Is.EqualTo(CannonController.CannonHandHeld_ReloadTime));
    c.cannonVariant = CannonVariant.Turret;

    Assert.That(c.FiringRotationMaxY, Is.EqualTo(c.maxFiringRotationY));
    CannonController.MaxFiringRotationYOverride = 45f;
    Assert.That(c.FiringRotationMaxY, Is.EqualTo(45f));

    Assert.That(c.BarrelPitchMaxAngle, Is.EqualTo(c.maxFiringPitch));
    CannonController.MaxFiringPitchOverride = 35f;
    Assert.That(c.BarrelPitchMaxAngle, Is.EqualTo(35f));

    Assert.That(c.BarrelPitchMinAngle, Is.EqualTo(c.minFiringPitch));
    CannonController.MinFiringPitchOverride = 5f;
    Assert.That(c.BarrelPitchMinAngle, Is.EqualTo(5f));

    // Firing mode & manual tilt
    c.CannonFiringMode = CannonFiringMode.Manual;
    Assert.That(c.CannonFiringMode, Is.EqualTo(CannonFiringMode.Manual));
    c.SetFiringMode(CannonFiringMode.Manual);
    Assert.That(c.GetFiringMode(), Is.EqualTo(CannonFiringMode.Manual));

    Assert.That(c.GetTiltTransformForPrefab(), Is.SameAs(rig.Rotational));
    c.SetManualTilt(12f);
    Assert.That(rig.Rotational.localEulerAngles.x, Is.EqualTo(12f).Within(0.01f));

    var fixedRig = CreateCannonRig("cannon_fixed_t1", barrelCount: 1);
    Assert.That(fixedRig.Controller.GetTiltTransformForPrefab(), Is.SameAs(fixedRig.Shooter));
    fixedRig.Controller.SetManualTilt(8f);
    Assert.That(fixedRig.Shooter.localEulerAngles.x, Is.EqualTo(8f).Within(0.01f));

    // AmmoVariant setters & token lookup
    c.SetAmmoVariant(CannonballVariant.Explosive);
    Assert.That(c.AmmoVariant, Is.EqualTo(CannonballVariant.Explosive));
    c.SetAmmoVariantFromToken("$valheim_vehicles_cannon_solid_ammo");
    Assert.That(c.AmmoVariant, Is.EqualTo(CannonballVariant.Solid));
    c.OnAmmoVariantUpdate(CannonballVariant.Explosive);
    Assert.That(c.AmmoVariant, Is.EqualTo(CannonballVariant.Explosive));

    // SelectCannonballType
    Assert.That(CannonController.SelectCannonballType(CannonballVariant.Solid), Is.SameAs(CannonController.CannonballSolidPrefab));
    Assert.That(CannonController.SelectCannonballType(CannonballVariant.Explosive), Is.SameAs(CannonController.CannonballExplosivePrefab));
    Assert.Throws<ArgumentOutOfRangeException>(() => CannonController.SelectCannonballType((CannonballVariant)99));

    // Static random helpers & AddIgnoredTransforms
    Assert.That(CannonController.GetRandomCannonVelocity, Is.EqualTo(0.25f));
    Assert.That(CannonController.GetRandomCannonArc, Is.EqualTo(0f));

    var t1 = new GameObject("ign1").transform;
    c.AddIgnoredTransforms(new[] { t1 });
    Assert.That(c.IgnoredTransformRoots, Contains.Item(t1));
  }

  [Test]
  public void InitCannonballPrefabAssets_InstantiatesLocalOverridesAndWarnsWhenMissing()
  {
    // Both static prefabs null and local prefabs null -> warns cleanly
    var rigNoPrefabs = CreateCannonRig("cannon_turret_noprefab", barrelCount: 1, assignStaticPrefabs: false, hasLoaded: false);
    Assert.That(CannonController.CannonballSolidPrefab, Is.Null);
    Assert.That(CannonController.CannonballExplosivePrefab, Is.Null);
    Assert.That(rigNoPrefabs.Controller.GetPooledCannonball(rigNoPrefabs.Controller.shootingBarrelParts[0]), Is.Null);

    // Assign local prefab assets and invoke SetupCannonballPrefab
    var localSolid = new GameObject("local_solid");
    var localExplosive = new GameObject("local_explosive");
    typeof(CannonController).GetField("CannonballSolidPrefabAssetLocal", AnyInstance)!.SetValue(rigNoPrefabs.Controller, localSolid);
    typeof(CannonController).GetField("CannonballExplosivePrefabAssetLocal", AnyInstance)!.SetValue(rigNoPrefabs.Controller, localExplosive);

    rigNoPrefabs.Controller.SetupCannonballPrefab();
    Assert.That(CannonController.CannonballSolidPrefab, Is.Not.Null);
    Assert.That(CannonController.CannonballExplosivePrefab, Is.Not.Null);
  }

  [Test]
  public void PoolLifecycle_ReturnCleanupAndSyncLoadedCannonballs_WorkCorrectly()
  {
    var rig = CreateCannonRig("cannon_turret_pool", barrelCount: 1);
    var c = rig.Controller;
    var barrel = c.shootingBarrelParts[0];

    var b1 = c.GetPooledCannonball(barrel);
    var b2 = c.GetPooledCannonball(barrel);
    Assert.That(b1, Is.Not.Null);
    Assert.That(b2, Is.Not.Null);

    // SyncLoadedCannonballs moves kinematic not-in-flight balls to shooter / lastFireTransform
    b1.lastFireTransform = barrel.projectileLoader;
    b2.lastFireTransform = null;
    c.SyncLoadedCannonballs();
    Assert.That(GetRb(b1.m_body).MovePositionCount, Is.GreaterThanOrEqualTo(1));
    Assert.That(GetRb(b2.m_body).MovePositionCount, Is.GreaterThanOrEqualTo(1));

    // Return both balls -> pool has 2 > MinPoolSize(1) -> cleanup after 10s trims to MinPoolSize
    c.ReturnCannonballToPool(b1);
    c.ReturnCannonballToPool(b2);
    Assert.That(b1.gameObject.activeSelf, Is.False);
    Assert.That(b2.gameObject.activeSelf, Is.False);

    // Return null is a no-op
    c.ReturnCannonballToPool(null!);

    _unity.StepUpdate(10.5f);
    // One extra ball was destroyed, one remains in pool
    var reacquired = c.GetPooledCannonball(barrel);
    Assert.That(reacquired, Is.Not.Null);
    Assert.That(reacquired.gameObject.activeSelf, Is.True);

    // Return when inactive is a no-op
    rig.Root.SetActive(false);
    c.ReturnCannonballToPool(reacquired);
  }

  [Test]
  public void CalculateBallisticAim_HandlesCloseVerticalNormalAndUnreachableTargets()
  {
    // 1. Very close target (< 0.5m)
    Assert.That(
      CannonController.CalculateBallisticAim(Vector3.zero, new Vector3(0.1f, 0.1f, 0.1f), 90f, 0.47f, out var dirClose, out var angleClose),
      Is.True);
    Assert.That(angleClose, Is.EqualTo(0f));
    Assert.That(dirClose.magnitude, Is.EqualTo(1f).Within(1e-4f));

    // 2. Nearly vertical shot (xzDist < 1.0f, delta >= 0.5m)
    Assert.That(
      CannonController.CalculateBallisticAim(Vector3.zero, new Vector3(0.2f, 10f, 0f), 90f, 0.47f, out var dirUp, out var angleUp),
      Is.True);
    Assert.That(angleUp, Is.EqualTo(90f));
    Assert.That(dirUp.y, Is.GreaterThan(0.9f));

    // 3. Normal reachable range (30m forward)
    Assert.That(
      CannonController.CalculateBallisticAim(Vector3.zero, new Vector3(0f, 0f, 30f), 90f, 0.47f, out var dirNormal, out var angleNormal),
      Is.True);
    Assert.That(angleNormal, Is.GreaterThan(0f));
    Assert.That(dirNormal.z, Is.GreaterThan(0.5f));

    // 4. Unreachable target (high drag + extreme distance) falls back to direct aim
    Assert.That(
      CannonController.CalculateBallisticAim(Vector3.zero, new Vector3(0f, 100f, 5000f), 20f, 2f, out var dirFallback, out _, maxIterations: 15),
      Is.True);
    Assert.That(dirFallback.magnitude, Is.EqualTo(1f).Within(1e-4f));
  }

  [Test]
  public void LineOfSightCanAimAtAndCanHitTargetCollider_VerifyAllBranches()
  {
    var rig = CreateCannonRig("cannon_turret_los", barrelCount: 1);
    var c = rig.Controller;

    // 1. Clear line of sight
    Assert.That(c.HasLineOfSightToTarget(new Vector3(0f, 0f, 30f), 1, raycastDebugDraw: true), Is.True);

    // 2. Hit self then clear -> skips self and returns true
    var selfCol = rig.Root.GetComponent<BoxCollider>();
    _raycastQueue.Enqueue((true, selfCol, new Vector3(0f, 0f, 1f)));
    Assert.That(c.HasLineOfSightToTarget(new Vector3(0f, 0f, 30f), 1, raycastDebugDraw: true), Is.True);

    // 3. Hit external blocker -> returns false
    var blockerGo = new GameObject("rock_blocker");
    var blockerCol = blockerGo.AddComponent<BoxCollider>();
    _raycastQueue.Enqueue((true, blockerCol, new Vector3(0f, 0f, 10f)));
    Assert.That(c.HasLineOfSightToTarget(new Vector3(0f, 0f, 30f), 1, raycastDebugDraw: true), Is.False);

    // 4. Exceed 8 self-skips -> returns false fail-safe
    for (var i = 0; i < 9; i++)
      _raycastQueue.Enqueue((true, selfCol, new Vector3(0f, 0f, 1f)));
    Assert.That(c.HasLineOfSightToTarget(new Vector3(0f, 0f, 30f), 1), Is.False);
    _raycastQueue.Clear();

    // CanAimAt checks (configure symmetric pitch range like the Unity prefab)
    c.minFiringPitch = -25f;
    Assert.That(c.CanAimAt(new Vector3(0f, 0f, 30f)), Is.True);
    Assert.That(c.CanAimAt(Vector3.zero), Is.False); // too close
    Assert.That(c.CanAimAt(new Vector3(0f, 0f, -30f)), Is.False); // behind (exceeds yaw)
    Assert.That(c.CanAimAt(new Vector3(0f, 10f, 0f)), Is.False); // xzDist < 0.01

    // CanHitTargetCollider: no character colliders -> false
    var targetGo = new GameObject("enemy");
    targetGo.transform.position = new Vector3(0f, 0f, 25f);
    Assert.That(c.CanHitTargetCollider(targetGo.transform, out _), Is.False);

    // Add zero-size collider, small collider, and large collider on CharacterLayer
    var zeroGo = new GameObject("zero_col") { layer = LayerHelpers.CharacterLayer };
    zeroGo.transform.SetParent(targetGo.transform, false);
    var zeroCol = zeroGo.AddComponent<BoxCollider>();
    ColliderBoundsMap[zeroCol] = new Bounds(targetGo.transform.position, Vector3.zero);

    var largeGo = new GameObject("body_col") { layer = LayerHelpers.CharacterLayer };
    largeGo.transform.SetParent(targetGo.transform, false);
    var largeCol = largeGo.AddComponent<BoxCollider>();
    ColliderBoundsMap[largeCol] = new Bounds(targetGo.transform.position, new Vector3(2f, 2f, 2f));

    var smallGo = new GameObject("head_col") { layer = LayerHelpers.CharacterLayer };
    smallGo.transform.SetParent(targetGo.transform, false);
    var smallCol = smallGo.AddComponent<BoxCollider>();
    ColliderBoundsMap[smallCol] = new Bounds(targetGo.transform.position + Vector3.up, new Vector3(0.5f, 0.5f, 0.5f));

    Assert.That(c.CanHitTargetCollider(targetGo.transform, out var aimPoint), Is.True);
    Assert.That(aimPoint, Is.EqualTo(targetGo.transform.position));

    // When target is behind cannon, CanAimAt returns false -> CanHitTargetCollider returns false
    targetGo.transform.position = new Vector3(0f, 0f, -25f);
    ColliderBoundsMap[largeCol] = new Bounds(targetGo.transform.position, new Vector3(2f, 2f, 2f));
    Assert.That(c.CanHitTargetCollider(targetGo.transform, out _), Is.False);
  }

  [Test]
  public void AdjustFiringAngleAndRotateTowardsOrigin_AlignsAndSetsCanAutoFire()
  {
    var rig = CreateCannonRig("cannon_turret_aim", barrelCount: 1);
    var c = rig.Controller;
    c.cannonFiringMode = CannonFiringMode.Auto;
    c.hasNearbyPowderBarrel = true;

    // RotateTowardsOrigin when _lastAllowedYaw is NaN -> snaps to identity
    rig.Rotational.localRotation = Quaternion.Euler(0f, 20f, 0f);
    c.RotateTowardsOrigin();
    Assert.That(Quaternion.Angle(rig.Rotational.localRotation, Quaternion.identity), Is.LessThan(0.01f));

    // No target -> _canAutoFire stays false
    c.firingTarget = null;
    c.currentAimPoint = null;
    c.AdjustFiringAngle();
    Assert.That(c.CanFire(isManualFiring: false, remainingAmmo: 5), Is.False);

    // Target too close -> _canAutoFire stays false
    var targetGo = new GameObject("target");
    c.firingTarget = targetGo.transform;
    c.currentAimPoint = Vector3.zero;
    c.AdjustFiringAngle();
    Assert.That(c.CanFire(isManualFiring: false, remainingAmmo: 5), Is.False);

    // Target outside yaw range -> _canAutoFire false
    c.currentAimPoint = new Vector3(0f, 0f, -30f);
    c.AdjustFiringAngle();
    Assert.That(c.CanFire(isManualFiring: false, remainingAmmo: 5), Is.False);

    // Target directly ahead within yaw range -> converges over FixedUpdate steps
    PowderBarrel.LastBarrelPlaceTime = -100f;
    c.LastBarrelCheckTime = 100f;
    c.hasNearbyPowderBarrel = true;
    c.currentAimPoint = new Vector3(0f, 0f, 30f);
    CannonController.CannonAimSpeed = 100f;
    for (var i = 0; i < 10; i++)
    {
      _unity.StepFixedUpdate(0.02f);
    }
    var canAutoFire = (bool)typeof(CannonController).GetField("_canAutoFire", AnyInstance)!.GetValue(c)!;
    Assert.That(
      c.CanFire(isManualFiring: false, remainingAmmo: 5),
      Is.True,
      $"canAutoFire={canAutoFire}, hasBarrel={c.hasNearbyPowderBarrel}, isReloading={c.IsReloading}, isFiring={c.IsFiring}, active={c.isActiveAndEnabled}, rotY={rig.Rotational.rotation.eulerAngles.y}, shooterRot={rig.Shooter.localRotation.eulerAngles}");

    // Now _lastAllowedYaw is finite -> RotateTowardsOrigin lerps towards identity
    c.RotateTowardsOrigin();
  }

  [Test]
  public void FireRecoilReloadAndAudio_ExecuteFullShotCycleAndRespectGuards()
  {
    var rig = CreateCannonRig("cannon_turret_fire", barrelCount: 2);
    var c = rig.Controller;
    c.hasNearbyPowderBarrel = false;

    // CanFire guards
    Assert.That(c.CanFire(isManualFiring: true, remainingAmmo: 0), Is.False);
    Assert.That(c.CanFire(isManualFiring: true, remainingAmmo: 5), Is.False); // no nearby powder barrel

    c.hasNearbyPowderBarrel = true;
    Assert.That(c.CanFire(isManualFiring: false, remainingAmmo: 5), Is.False); // !_canAutoFire
    Assert.That(c.CanFire(isManualFiring: true, remainingAmmo: 5), Is.True);

    // Fire with empty shooting positions fails and resets IsFiring
    var emptyData = new CannonFireData
    {
      cannonShootingPositions = new List<Vector3>(),
      allocatedAmmo = 2,
      ammoVariant = CannonballVariant.Solid,
      canApplyDamage = true,
      shootingDirection = Vector3.zero // also tests degenerate direction later
    };
    Assert.That(c.Fire(emptyData, remainingAmmo: 5, isManualFiring: true), Is.False);
    Assert.That(c.IsFiring, Is.False);

    // Full fire across 2 barrels with degenerate direction (zero) -> falls back to forward
    var firedEventCount = 0;
    var reloadedEventCount = 0;
    c.OnFired += () => firedEventCount++;
    c.OnReloaded += () => reloadedEventCount++;

    var fireData = new CannonFireData
    {
      cannonShootingPositions = new List<Vector3>
      {
        c.shootingBarrelParts[0].projectileLoader.position,
        c.shootingBarrelParts[1].projectileLoader.position
      },
      allocatedAmmo = 2,
      ammoVariant = CannonballVariant.Solid,
      canApplyDamage = true,
      randomVelocityValue = 1f,
      randomArcValue = 0f,
      shootingDirection = Vector3.zero
    };

    Assert.That(c.Fire(fireData, remainingAmmo: 5, isManualFiring: true), Is.True);
    Assert.That(firedEventCount, Is.EqualTo(1));
    Assert.That(FiredBalls, Has.Count.EqualTo(2));
    Assert.That(PsPlayCounts[rig.MuzzleFlashes[0]], Is.EqualTo(1));
    Assert.That(PsPlayCounts[rig.MuzzleFlashes[1]], Is.EqualTo(1));
    Assert.That(GetAudio(rig.FireAudio).PlayCount, Is.EqualTo(1));
    Assert.That(c.IsFiring, Is.True);
    Assert.That(c.IsReloading, Is.True);
    Assert.That(c.IsBarrelLoaded(c.shootingBarrelParts[0]), Is.False);

    // Step through RecoilCoroutine (0.2s) and ReloadCoroutine (0.5s)
    for (var i = 0; i < 15; i++)
    {
      _unity.StepFixedUpdate(0.02f);
      _unity.StepUpdate(0.05f);
    }
    // Finish reload audio so WaitUntil(!isPlaying) completes
    GetAudio(rig.ReloadAudio).IsPlaying = false;
    _unity.StepUpdate(0.05f);
    _unity.StepFixedUpdate(0.02f);

    Assert.That(c.IsFiring, Is.False);
    Assert.That(c.IsReloading, Is.False);
    Assert.That(reloadedEventCount, Is.EqualTo(1));
    Assert.That(c.IsAnyBarrelLoaded, Is.True);
    Assert.That(c.IsLoaded, Is.False); // reloadQuantity is 1 on a 2-barrel cannon
  }

  [Test]
  public void FireSingleAutoModeAndEdgeCases_PoolDestroyedEntry_AudioSlotDenied_AndOnDestroyCleanup()
  {
    var rig = CreateCannonRig("cannon_turret_edges", barrelCount: 1);
    var c = rig.Controller;
    var barrel = c.shootingBarrelParts[0];

    // 1. Fire returns false when CanFire is false
    c.hasNearbyPowderBarrel = false;
    Assert.That(c.Fire(new CannonFireData { allocatedAmmo = 1, cannonShootingPositions = new List<Vector3> { Vector3.zero } }, 5, true), Is.False);

    // 2. FireSingle direct edge cases: null positions, out-of-range index, position mismatch fallback to index
    var fireSingleIdx = typeof(CannonController).GetMethod("FireSingle", AnyInstance, null, new[] { typeof(CannonFireData), typeof(bool), typeof(int) }, null)!;
    Assert.That(fireSingleIdx.Invoke(c, new object[] { new CannonFireData { cannonShootingPositions = null }, true, 0 }), Is.False);
    Assert.That(fireSingleIdx.Invoke(c, new object[] { new CannonFireData { cannonShootingPositions = new List<Vector3> { Vector3.zero } }, true, 5 }), Is.False);

    // Auto-fire mode (!isManualFiring): null aim point -> false, out of range -> false, in range -> true
    c.firingTarget = null;
    c.currentAimPoint = null;
    var farPosData = new CannonFireData
    {
      cannonShootingPositions = new List<Vector3> { new Vector3(99f, 99f, 99f) }, // does not match loader pos -> falls back to ElementAtOrDefault(0)
      allocatedAmmo = 1,
      ammoVariant = CannonballVariant.Solid,
      canApplyDamage = true,
      shootingDirection = Vector3.forward
    };
    Assert.That(fireSingleIdx.Invoke(c, new object[] { farPosData, false, 0 }), Is.False);

    var targetGo = new GameObject("target");
    c.firingTarget = targetGo.transform;
    c.currentAimPoint = new Vector3(0f, 0f, 500f); // beyond maxFiringRange (150f)
    Assert.That(fireSingleIdx.Invoke(c, new object[] { farPosData, false, 0 }), Is.False);

    c.currentAimPoint = new Vector3(0f, 0f, 30f); // within range -> fires!
    Assert.That(fireSingleIdx.Invoke(c, new object[] { farPosData, false, 0 }), Is.True);

    // FireSingle when no cannonball prefab is available -> returns false
    var origSolid = CannonController.CannonballSolidPrefab;
    CannonController.CannonballSolidPrefab = null;
    c.SetupCannonballPrefab(); // clears pool and loaded dict
    Assert.That(fireSingleIdx.Invoke(c, new object[] { farPosData, true, 0 }), Is.False);
    CannonController.CannonballSolidPrefab = origSolid;

    // FireSingle when shootingBarrelParts is empty -> returns false
    var emptyRig = CreateCannonRig("cannon_turret_empty_barrels", barrelCount: 0, hasLoaded: false);
    Assert.That(fireSingleIdx.Invoke(emptyRig.Controller, new object[] { farPosData, true, 0 }), Is.False);

    // 3. GetPooledCannonball skips destroyed/null entries in queue
    var b1 = c.GetPooledCannonball(barrel);
    var b2 = c.GetPooledCannonball(barrel);
    c.ReturnCannonballToPool(b1);
    c.ReturnCannonballToPool(b2);
    UnityEngine.Object.DestroyImmediate(b1.gameObject);
    var reacquired = c.GetPooledCannonball(barrel);
    Assert.That(reacquired, Is.SameAs(b2));

    // 4. PlayFireClip & PlayReloadClip when CannonAudioVolume denies slot (volume == 0)
    CannonAudioVolume.CannonVolume = 0f;
    CannonController.HasFireAudio = true;
    CannonController.HasReloadAudio = true;
    GetAudio(rig.FireAudio).IsPlaying = false;
    GetAudio(rig.ReloadAudio).IsPlaying = false;
    var playFire = typeof(CannonController).GetMethod("PlayFireClip", AnyInstance)!;
    var playReload = typeof(CannonController).GetMethod("PlayReloadClip", AnyInstance)!;
    var fireBefore = GetAudio(rig.FireAudio).PlayCount;
    var reloadBefore = GetAudio(rig.ReloadAudio).PlayCount;
    playFire.Invoke(c, null);
    playReload.Invoke(c, null);
    Assert.That(GetAudio(rig.FireAudio).PlayCount, Is.EqualTo(fireBefore));
    Assert.That(GetAudio(rig.ReloadAudio).PlayCount, Is.EqualTo(reloadBefore));

    // 5. CleanupPool and OnDestroy with populated _loadedCannonballs and _cannonballPool
    var loadedBall = c.GetPooledCannonball(barrel);
    var pooledBall = c.GetPooledCannonball(barrel);
    var loadedDict = (Dictionary<CannonController.BarrelPart, Cannonball>)typeof(CannonController).GetField("_loadedCannonballs", AnyInstance)!.GetValue(c)!;
    loadedDict[barrel] = loadedBall;
    c.ReturnCannonballToPool(pooledBall);

    // Exercise OnDestroy directly while both collections are non-empty
    typeof(CannonController).GetMethod("OnDestroy", AnyInstance)!.Invoke(c, null);

    // Also exercise CleanupPool with a populated loaded cannonball
    var loadedBall2 = c.GetPooledCannonball(barrel);
    loadedDict[barrel] = loadedBall2;
    typeof(CannonController).GetMethod("CleanupPool", AnyInstance)!.Invoke(c, null);
    Assert.That(loadedDict, Is.Empty);
  }

  [Test]
  public void AudioEdgeCases_HandHeldFireTime_AlreadyPlaying_AndLogMessageHandler()
  {
    var rig = CreateCannonRig("cannon_handheld_audio", barrelCount: 1);
    var c = rig.Controller;

    // Fire audio already playing + HandHeld start time
    GetAudio(rig.FireAudio).IsPlaying = true;
    var playFire = typeof(CannonController).GetMethod("PlayFireClip", AnyInstance)!;
    playFire.Invoke(c, null);
    Assert.That(GetAudio(rig.FireAudio).StopCount, Is.EqualTo(1));
    Assert.That(GetAudio(rig.FireAudio).Time, Is.EqualTo(CannonController.CannonHandheld_FireAudioStartTime));

    // Fire audio throttled / disabled
    CannonController.HasFireAudio = false;
    var prevFireCount = GetAudio(rig.FireAudio).PlayCount;
    playFire.Invoke(c, null);
    Assert.That(GetAudio(rig.FireAudio).PlayCount, Is.EqualTo(prevFireCount));

    // Reload audio already playing -> returns without replaying
    var playReload = typeof(CannonController).GetMethod("PlayReloadClip", AnyInstance)!;
    GetAudio(rig.ReloadAudio).IsPlaying = true;
    playReload.Invoke(c, null);
    Assert.That(GetAudio(rig.ReloadAudio).PlayCount, Is.EqualTo(0));

    // Reload audio disabled
    GetAudio(rig.ReloadAudio).IsPlaying = false;
    CannonController.HasReloadAudio = false;
    playReload.Invoke(c, null);
    Assert.That(GetAudio(rig.ReloadAudio).PlayCount, Is.EqualTo(0));

    // UpdateNearbyBarrels detects nearby powder barrel collider
    var barrelRoot = new GameObject("barrel_supply");
    barrelRoot.AddComponent<PowderBarrel>();
    var barrelColGo = new GameObject(PowderBarrel.BarrelExplosionColliderName);
    barrelColGo.transform.SetParent(barrelRoot.transform, false);
    var barrelCol = barrelColGo.AddComponent<BoxCollider>();
    _overlapSphereResult = new Collider[] { barrelCol };
    c.LastBarrelCheckTime = 0f;
    c.UpdateNearbyBarrels();
    Assert.That(c.hasNearbyPowderBarrel, Is.True);

    // OnLogMessageReceived handles matching and non-matching messages
    var onLog = typeof(CannonController).GetMethod("OnLogMessageReceived", AnyInstance)!;
    onLog.Invoke(c, new object[] { "Look rotation viewing vector is zero", "stack", LogType.Warning });
    onLog.Invoke(c, new object[] { "Some other log", "stack", LogType.Log });
  }
}
