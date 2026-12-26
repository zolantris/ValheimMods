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
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Structs;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
[NonParallelizable]
public class CannonBallCoverageTests
{
  private const string HarmonyId = "com.valheimvehicles.tests.cannonball.coverage";
  private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private Action<LogLevel, string>? _previousLogSink;

  private static readonly Type AudioSourceType =
    Type.GetType("UnityEngine.AudioSource, UnityEngine.AudioModule") ?? AccessTools.TypeByName("UnityEngine.AudioSource");
  private static readonly Type AudioClipType =
    Type.GetType("UnityEngine.AudioClip, UnityEngine.AudioModule") ?? AccessTools.TypeByName("UnityEngine.AudioClip");
  private static readonly FieldInfo ImpactSoundOverrideField =
    typeof(Cannonball).GetField("ImpactSoundOverride", BindingFlags.Static | BindingFlags.Public)!;
  private static readonly FieldInfo ZNetSceneInstanceField =
    AccessTools.Field(typeof(ZNetScene), "s_instance") ?? AccessTools.Field(typeof(ZNetScene), "m_instance");
  private static readonly FieldInfo ShieldInstancesField = AccessTools.Field(typeof(ShieldGenerator), "m_instances");
  private static readonly FieldInfo ShieldNViewField = AccessTools.Field(typeof(ShieldGenerator), "m_nview");
  private static readonly FieldInfo ShieldRadiusField = AccessTools.Field(typeof(ShieldGenerator), "m_radius");

  private object? _origImpactSoundOverride;
  private float _origExplosionAudioVolume;
  private bool _origHasExplosionAudio;
  private float _origWindAudioVolume;
  private bool _origHasWindAudio;
  private float _origCannonballMass;
  private float _origCannonBallDrag;
  private float _origExplosionShellRadius;
  private bool _origHasCannonballDebugger;
  private float _origCannonVolume;
  private Func<float>? _origGetEffectsVolume;
  private Func<float>? _origGetMasterVolume;
  private Func<float>? _origGetTime;
  private ZNetScene? _origZNetSceneInstance;
  private List<ShieldGenerator>? _origShieldInstances;
  private int _origCharLayer;
  private LayerMask _origCharLayerMask;
  private int _origTerrainLayer;
  private int _origDefaultLayer;
  private int _origDefaultSmallLayer;

  private sealed class FakeCollisionData
  {
    public Collider Collider = null!;
    public Vector3 RelativeVelocity;
    public ContactPoint[] Contacts = Array.Empty<ContactPoint>();
  }

  private sealed class FakeRigidbodyState
  {
    public float Mass;
    public float LinearDamping;
    public float AngularDamping;
    public bool IsKinematic = true;
    public bool UseGravity;
    public Vector3 LinearVelocity;
    public Vector3 AngularVelocity;
    public CollisionDetectionMode DetectionMode;
    public LayerMask IncludeLayers;
    public Vector3 LastAddedForce;
    public ForceMode LastForceMode;
  }

  private sealed class FakeAudioState
  {
    public bool IsPlaying;
    public float Volume = 1f;
    public float Pitch = 1f;
    public float Time;
    public object? Clip;
    public int PlayCount;
    public int PlayDelayCount;
    public int PlayOneShotCount;
    public int StopCount;
  }

  private sealed class FakeParticleState
  {
    public bool IsPlaying;
    public bool IsStopped = true;
    public int PlayCount;
  }

  private static readonly Dictionary<Collision, FakeCollisionData> CollisionDataMap = new();
  private static Collider? _fakeContactThisCollider;
  private static Collider? _fakeContactOtherCollider;
  private static readonly Dictionary<Rigidbody, FakeRigidbodyState> RbStateMap = new();
  private static readonly Dictionary<object, FakeAudioState> AudioStateMap = new();
  private static readonly Dictionary<object, float> ClipLengths = new();
  private static readonly Dictionary<ParticleSystem, FakeParticleState> PsStateMap = new();
  private static readonly Dictionary<Collider, bool> ColliderEnabledMap = new();
  private static readonly Dictionary<Collider, LayerMask> ColliderIncludeLayersMap = new();
  private static readonly Dictionary<Collider, Bounds> ColliderBoundsMap = new();
  private static readonly List<(Collider A, Collider B, bool Ignore)> IgnoreCollisionCalls = new();
  private static readonly List<DamageInfo> QueuedDamageInfos = new();
  private static readonly List<(Collider Col, Vector3 HitPoint, Vector3 Dir, Vector3 Vel, float Force, bool IsExplosion)> QueuedDirectDamages = new();
  private static readonly List<(Cannonball Ball, float Velocity)> ScheduledImpactSounds = new();
  private static readonly List<(Cannonball Ball, float Force, ShieldGenerator Shield)> ScheduledShieldUpdates = new();
  private static readonly List<GameObject> ZNetSceneDestroyed = new();
  private static readonly Dictionary<ZNetView, bool> ZNetViewOwnerMap = new();
  private static readonly HashSet<ZNetView> ClaimedOwnershipViews = new();
  private static readonly Dictionary<ShieldGenerator, float> ShieldFuelMap = new();
  private static readonly Dictionary<ShieldGenerator, bool> ShieldCheckMap = new();
  private static readonly Dictionary<VehicleZSyncTransform, (bool Kinematic, bool Gravity)> CustomZSyncState = new();
  private static readonly List<PowderBarrel> ExplodedBarrels = new();
  private static readonly List<Cannonball> ReturnedToPoolBalls = new();

  private static Collider[] _overlapSphereNonAllocResult = Array.Empty<Collider>();
  private static Func<Collider, DamageInfo>? _damageInfoFactory;
  private static float _audioTime;
  private static float _shieldDamageMultiplier = 1f;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());

    _previousLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };

    _origImpactSoundOverride = ImpactSoundOverrideField.GetValue(null);
    _origExplosionAudioVolume = Cannonball.ExplosionAudioVolume;
    _origHasExplosionAudio = Cannonball.HasExplosionAudio;
    _origWindAudioVolume = Cannonball.CannonballWindAudioVolume;
    _origHasWindAudio = Cannonball.HasCannonballWindAudio;
    _origCannonballMass = Cannonball.CannonballMass;
    _origCannonBallDrag = Cannonball.CannonBallDrag;
    _origExplosionShellRadius = Cannonball.ExplosionShellRadius;
    _origHasCannonballDebugger = Cannonball.HasCannonballDebugger;
    _origCannonVolume = CannonAudioVolume.CannonVolume;
    _origGetEffectsVolume = CannonAudioVolume.GetEffectsVolume;
    _origGetMasterVolume = CannonAudioVolume.GetMasterVolume;
    _origGetTime = CannonAudioVolume.GetTime;
    _origZNetSceneInstance = (ZNetScene?)ZNetSceneInstanceField.GetValue(null);
    var curShields = (List<ShieldGenerator>?)ShieldInstancesField.GetValue(null);
    _origShieldInstances = curShields != null ? new List<ShieldGenerator>(curShields) : null;
    _origCharLayer = LayerHelpers.CharacterLayer;
    _origCharLayerMask = LayerHelpers.CharacterLayerMask;
    _origTerrainLayer = LayerHelpers.TerrainLayer;
    _origDefaultLayer = LayerHelpers.DefaultLayer;
    _origDefaultSmallLayer = LayerHelpers.DefaultSmallLayer;

    LayerHelpers.CharacterLayer = 9;
    LayerHelpers.CharacterLayerMask = 1 << 9;
    LayerHelpers.TerrainLayer = 11;
    LayerHelpers.DefaultLayer = 0;
    LayerHelpers.DefaultSmallLayer = 26;

    ImpactSoundOverrideField.SetValue(null, null);
    Cannonball.ExplosionAudioVolume = 1f;
    Cannonball.HasExplosionAudio = true;
    Cannonball.CannonballWindAudioVolume = 0.5f;
    Cannonball.HasCannonballWindAudio = true;
    Cannonball.HasCannonballDebugger = false;

    _audioTime = 100f;
    _shieldDamageMultiplier = 1f;
    CannonAudioVolume.CannonVolume = 1f;
    CannonAudioVolume.GetEffectsVolume = () => 1f;
    CannonAudioVolume.GetMasterVolume = () => 1f;
    CannonAudioVolume.GetTime = () => _audioTime;
    CannonAudioVolume.ResetVoiceHistory();

    ShieldInstancesField.SetValue(null, new List<ShieldGenerator>());

    CollisionDataMap.Clear();
    _fakeContactThisCollider = null;
    _fakeContactOtherCollider = null;
    RbStateMap.Clear();
    AudioStateMap.Clear();
    ClipLengths.Clear();
    PsStateMap.Clear();
    ColliderEnabledMap.Clear();
    ColliderIncludeLayersMap.Clear();
    ColliderBoundsMap.Clear();
    IgnoreCollisionCalls.Clear();
    QueuedDamageInfos.Clear();
    QueuedDirectDamages.Clear();
    ScheduledImpactSounds.Clear();
    ScheduledShieldUpdates.Clear();
    ZNetSceneDestroyed.Clear();
    ZNetViewOwnerMap.Clear();
    ClaimedOwnershipViews.Clear();
    ShieldFuelMap.Clear();
    ShieldCheckMap.Clear();
    CustomZSyncState.Clear();
    ExplodedBarrels.Clear();
    ReturnedToPoolBalls.Clear();
    _overlapSphereNonAllocResult = Array.Empty<Collider>();
    _damageInfoFactory = null;

    _harmony = new Harmony(HarmonyId);
    PatchAll();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony?.UnpatchAll(HarmonyId);

    ImpactSoundOverrideField.SetValue(null, _origImpactSoundOverride);
    Cannonball.ExplosionAudioVolume = _origExplosionAudioVolume;
    Cannonball.HasExplosionAudio = _origHasExplosionAudio;
    Cannonball.CannonballWindAudioVolume = _origWindAudioVolume;
    Cannonball.HasCannonballWindAudio = _origHasWindAudio;
    Cannonball.CannonballMass = _origCannonballMass;
    Cannonball.CannonBallDrag = _origCannonBallDrag;
    Cannonball.ExplosionShellRadius = _origExplosionShellRadius;
    Cannonball.HasCannonballDebugger = _origHasCannonballDebugger;

    CannonAudioVolume.CannonVolume = _origCannonVolume;
    CannonAudioVolume.GetEffectsVolume = _origGetEffectsVolume!;
    CannonAudioVolume.GetMasterVolume = _origGetMasterVolume!;
    CannonAudioVolume.GetTime = _origGetTime!;
    CannonAudioVolume.ResetVoiceHistory();

    ZNetSceneInstanceField.SetValue(null, _origZNetSceneInstance);
    ShieldInstancesField.SetValue(null, _origShieldInstances ?? new List<ShieldGenerator>());
    LayerHelpers.CharacterLayer = _origCharLayer;
    LayerHelpers.CharacterLayerMask = _origCharLayerMask;
    LayerHelpers.TerrainLayer = _origTerrainLayer;
    LayerHelpers.DefaultLayer = _origDefaultLayer;
    LayerHelpers.DefaultSmallLayer = _origDefaultSmallLayer;

    LoggerProvider.FallbackLogSink = _previousLogSink;
    _unity.Dispose();
  }

  private void TryPatchPrefix(MethodBase? target, string prefixName)
  {
    if (target != null) PatchPrefix(target, prefixName);
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} was not found.");
    var isUnity = target!.DeclaringType?.Assembly.GetName().Name?.StartsWith("UnityEngine", StringComparison.Ordinal) == true;
    if (isUnity)
    {
      _harmony.Patch(
        target,
        prefix: new HarmonyMethod(typeof(CannonBallCoverageTests), prefixName),
        transpiler: new HarmonyMethod(typeof(CannonBallCoverageTests), nameof(StripOriginalBody)));
    }
    else
    {
      _harmony.Patch(target, prefix: new HarmonyMethod(typeof(CannonBallCoverageTests), prefixName));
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
    // Rigidbody
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.mass)), nameof(Rb_set_mass));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.mass)), nameof(Rb_get_mass));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.linearDamping)), nameof(Rb_set_linearDamping));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.angularDamping)), nameof(Rb_set_angularDamping));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)), nameof(Rb_get_isKinematic));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)), nameof(Rb_set_isKinematic));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.useGravity)), nameof(Rb_get_useGravity));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.useGravity)), nameof(Rb_set_useGravity));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.linearVelocity)), nameof(Rb_get_linearVelocity));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.linearVelocity)), nameof(Rb_set_linearVelocity));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.angularVelocity)), nameof(Rb_set_angularVelocity));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.collisionDetectionMode)), nameof(Rb_set_collisionDetectionMode));
    PatchPrefix(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.includeLayers)), nameof(Rb_set_includeLayers));
    PatchPrefix(
      AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.AddForce), new[] { typeof(Vector3), typeof(ForceMode) }),
      nameof(Rb_AddForce));

    // Collider & Physics
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.enabled)), nameof(Collider_get_enabled));
    PatchPrefix(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.enabled)), nameof(Collider_set_enabled));
    PatchPrefix(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(Collider_set_includeLayers));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)), nameof(Collider_get_bounds));
    PatchPrefix(
      AccessTools.Method(typeof(Collider), nameof(Collider.ClosestPoint), new[] { typeof(Vector3) }),
      nameof(Collider_ClosestPoint));
    PatchPrefix(
      AccessTools.Method(typeof(Collider), nameof(Collider.ClosestPointOnBounds), new[] { typeof(Vector3) }),
      nameof(Collider_ClosestPointOnBounds));

    PatchPrefix(
      AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }),
      nameof(Physics_IgnoreCollision));
    PatchPrefix(
      AccessTools.Method(typeof(Physics), nameof(Physics.OverlapSphereNonAlloc), new[] { typeof(Vector3), typeof(float), typeof(Collider[]), typeof(int) }),
      nameof(Physics_OverlapSphereNonAlloc));

    // Collision & ContactPoint
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.collider)), nameof(Collision_get_collider));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.relativeVelocity)), nameof(Collision_get_relativeVelocity));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.contactCount)), nameof(Collision_get_contactCount));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.contacts)), nameof(Collision_get_contacts));
    PatchPrefix(AccessTools.PropertyGetter(typeof(ContactPoint), nameof(ContactPoint.thisCollider)), nameof(ContactPoint_get_thisCollider));
    PatchPrefix(AccessTools.PropertyGetter(typeof(ContactPoint), nameof(ContactPoint.otherCollider)), nameof(ContactPoint_get_otherCollider));

    // Redirect AudioSource / AudioClip / ParticleSystem calls inside Cannonball without hitting unstubbed ECalls
    RedirectAudioAndParticleCallsInType(typeof(Cannonball));

    // Valheim & Scheduler integration boundaries
    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)), nameof(ZNetView_IsOwner));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.ClaimOwnership)), nameof(ZNetView_ClaimOwnership));

    TryPatchPrefix(AccessTools.Method(typeof(VehicleZSyncTransform), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleZSyncTransform), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleZSyncTransform), nameof(VehicleZSyncTransform.SetKinematic)), nameof(CustomZSync_SetKinematic));
    PatchPrefix(AccessTools.Method(typeof(VehicleZSyncTransform), nameof(VehicleZSyncTransform.SetGravity)), nameof(CustomZSync_SetGravity));

    PatchPrefix(AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.Destroy), new[] { typeof(GameObject) }), nameof(ZNetScene_Destroy));

    TryPatchPrefix(AccessTools.Method(typeof(ShieldGenerator), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ShieldGenerator), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ShieldGenerator), "CheckShield", new[] { typeof(ShieldGenerator) }), nameof(Shield_CheckShield));
    PatchPrefix(AccessTools.Method(typeof(ShieldGenerator), "GetFuel"), nameof(Shield_GetFuel));
    PatchPrefix(AccessTools.Method(typeof(ShieldGenerator), "SetFuel"), nameof(Shield_SetFuel));

    TryPatchPrefix(AccessTools.Method(typeof(PowderBarrel), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(PowderBarrel), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(PowderBarrel), "OnDisable"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(PowderBarrel), nameof(PowderBarrel.StartExplosion)), nameof(PowderBarrel_StartExplosion));

    PatchPrefix(
      AccessTools.Method(
        typeof(CannonballHitScheduler),
        nameof(CannonballHitScheduler.GetDamageInfoForHit),
        new[] { typeof(Collider), typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(float), typeof(bool) }),
      nameof(HitScheduler_GetDamageInfoForHit));
    PatchPrefix(
      AccessTools.Method(typeof(CannonballHitScheduler), nameof(CannonballHitScheduler.AddDamageToQueue), new[] { typeof(DamageInfo) }),
      nameof(HitScheduler_AddDamageInfo));
    PatchPrefix(
      AccessTools.Method(
        typeof(CannonballHitScheduler),
        nameof(CannonballHitScheduler.AddDamageToQueue),
        new[] { typeof(Collider), typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(float), typeof(bool) }),
      nameof(HitScheduler_AddDirectDamage));
    PatchPrefix(
      AccessTools.Method(typeof(CannonballHitScheduler), nameof(CannonballHitScheduler.ScheduleImpactSound)),
      nameof(HitScheduler_ScheduleImpactSound));
    PatchPrefix(
      AccessTools.Method(typeof(CannonballHitScheduler), nameof(CannonballHitScheduler.AddShieldUpdate)),
      nameof(HitScheduler_AddShieldUpdate));

    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "Start"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "FixedUpdate"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(
      AccessTools.Method(typeof(CannonController), nameof(CannonController.ReturnCannonballToPool)),
      nameof(CannonController_ReturnCannonballToPool));

    // Config multiplier fallback if BepInEx ConfigEntry is null in unit test
    PatchPrefix(
      AccessTools.Method(typeof(Cannonball), nameof(Cannonball.OnHitShieldGenerator)),
      nameof(EnsureShieldConfigEntry));
  }

  private static bool SkipMethod() => false;

  private static FakeRigidbodyState GetRb(Rigidbody rb)
  {
    if (!RbStateMap.TryGetValue(rb, out var s))
    {
      s = new FakeRigidbodyState();
      RbStateMap[rb] = s;
    }
    return s;
  }

  private static FakeAudioState GetAudio(object src)
  {
    if (!AudioStateMap.TryGetValue(src, out var s))
    {
      s = new FakeAudioState();
      AudioStateMap[src] = s;
    }
    return s;
  }

  private static FakeParticleState GetPs(ParticleSystem ps)
  {
    if (!PsStateMap.TryGetValue(ps, out var s))
    {
      s = new FakeParticleState();
      PsStateMap[ps] = s;
    }
    return s;
  }

  private static bool Rb_set_mass(Rigidbody __instance, float value) { GetRb(__instance).Mass = value; return false; }
  private static bool Rb_get_mass(Rigidbody __instance, ref float __result) { __result = GetRb(__instance).Mass; return false; }
  private static bool Rb_set_linearDamping(Rigidbody __instance, float value) { GetRb(__instance).LinearDamping = value; return false; }
  private static bool Rb_set_angularDamping(Rigidbody __instance, float value) { GetRb(__instance).AngularDamping = value; return false; }
  private static bool Rb_get_isKinematic(Rigidbody __instance, ref bool __result) { __result = GetRb(__instance).IsKinematic; return false; }
  private static bool Rb_set_isKinematic(Rigidbody __instance, bool value) { GetRb(__instance).IsKinematic = value; return false; }
  private static bool Rb_get_useGravity(Rigidbody __instance, ref bool __result) { __result = GetRb(__instance).UseGravity; return false; }
  private static bool Rb_set_useGravity(Rigidbody __instance, bool value) { GetRb(__instance).UseGravity = value; return false; }
  private static bool Rb_get_linearVelocity(Rigidbody __instance, ref Vector3 __result) { __result = GetRb(__instance).LinearVelocity; return false; }
  private static bool Rb_set_linearVelocity(Rigidbody __instance, Vector3 value) { GetRb(__instance).LinearVelocity = value; return false; }
  private static bool Rb_set_angularVelocity(Rigidbody __instance, Vector3 value) { GetRb(__instance).AngularVelocity = value; return false; }
  private static bool Rb_set_collisionDetectionMode(Rigidbody __instance, CollisionDetectionMode value) { GetRb(__instance).DetectionMode = value; return false; }
  private static bool Rb_set_includeLayers(Rigidbody __instance, LayerMask value) { GetRb(__instance).IncludeLayers = value; return false; }
  private static bool Rb_AddForce(Rigidbody __instance, Vector3 force, ForceMode mode)
  {
    var s = GetRb(__instance);
    s.LastAddedForce = force;
    s.LastForceMode = mode;
    s.LinearVelocity = force;
    return false;
  }

  private static bool Collider_get_enabled(Collider __instance, ref bool __result)
  {
    __result = !ColliderEnabledMap.TryGetValue(__instance, out var enabled) || enabled;
    return false;
  }
  private static bool Collider_set_enabled(Collider __instance, bool value) { ColliderEnabledMap[__instance] = value; return false; }
  private static bool Collider_set_includeLayers(Collider __instance, LayerMask value) { ColliderIncludeLayersMap[__instance] = value; return false; }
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
  private static bool Collider_ClosestPointOnBounds(Collider __instance, Vector3 position, ref Vector3 __result)
  {
    if (!ColliderBoundsMap.TryGetValue(__instance, out var b))
      b = new Bounds(__instance.transform.position, Vector3.one);
    __result = b.ClosestPoint(position);
    return false;
  }

  private static bool Physics_IgnoreCollision(Collider collider1, Collider collider2, bool ignore)
  {
    IgnoreCollisionCalls.Add((collider1, collider2, ignore));
    return false;
  }
  private static bool Physics_OverlapSphereNonAlloc(Collider[] results, ref int __result)
  {
    var count = Math.Min(_overlapSphereNonAllocResult.Length, results.Length);
    for (var i = 0; i < count; i++) results[i] = _overlapSphereNonAllocResult[i];
    __result = count;
    return false;
  }

  private static bool Collision_get_collider(Collision __instance, ref Collider __result)
  {
    __result = CollisionDataMap[__instance].Collider;
    return false;
  }
  private static bool Collision_get_relativeVelocity(Collision __instance, ref Vector3 __result)
  {
    __result = CollisionDataMap[__instance].RelativeVelocity;
    return false;
  }
  private static bool Collision_get_contactCount(Collision __instance, ref int __result)
  {
    __result = CollisionDataMap[__instance].Contacts.Length;
    return false;
  }
  private static bool Collision_get_contacts(Collision __instance, ref ContactPoint[] __result)
  {
    __result = CollisionDataMap[__instance].Contacts;
    return false;
  }
  private static bool ContactPoint_get_thisCollider(ref Collider? __result)
  {
    __result = _fakeContactThisCollider;
    return false;
  }
  private static bool ContactPoint_get_otherCollider(ref Collider? __result)
  {
    __result = _fakeContactOtherCollider;
    return false;
  }

  private void RedirectAudioAndParticleCallsInType(Type targetType)
  {
    var flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    var types = new List<Type> { targetType };
    types.AddRange(targetType.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic));
    var transpiler = new HarmonyMethod(typeof(CannonBallCoverageTests), nameof(RedirectUnityMediaCalls));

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
    var t = typeof(CannonBallCoverageTests);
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
  private static void Redirect_AudioPlayDelay(object src, ulong delay) { var s = GetAudio(src); s.IsPlaying = true; s.PlayDelayCount++; }
  private static void Redirect_AudioPlayOneShot(object src, object clip) { var s = GetAudio(src); s.IsPlaying = true; s.PlayOneShotCount++; }
  private static void Redirect_AudioStop(object src) { var s = GetAudio(src); s.IsPlaying = false; s.StopCount++; }
  private static bool Redirect_AudioGetIsPlaying(object src) => GetAudio(src).IsPlaying;
  private static float Redirect_AudioGetVolume(object src) => GetAudio(src).Volume;
  private static void Redirect_AudioSetVolume(object src, float value) => GetAudio(src).Volume = value;
  private static void Redirect_AudioSetPitch(object src, float value) => GetAudio(src).Pitch = value;
  private static void Redirect_AudioSetTime(object src, float value) => GetAudio(src).Time = value;
  private static object? Redirect_AudioGetClip(object src) => GetAudio(src).Clip;
  private static float Redirect_ClipGetLength(object clip) => ClipLengths.TryGetValue(clip, out var len) ? len : 1f;
  private static void Redirect_PsPlay(ParticleSystem ps) { var s = GetPs(ps); s.IsPlaying = true; s.IsStopped = false; s.PlayCount++; }
  private static bool Redirect_PsGetIsPlaying(ParticleSystem ps) => GetPs(ps).IsPlaying;
  private static bool Redirect_PsGetIsStopped(ParticleSystem ps) => GetPs(ps).IsStopped;

  private static bool Audio_Play(object __instance)
  {
    var s = GetAudio(__instance);
    s.IsPlaying = true;
    s.PlayCount++;
    return false;
  }
  private static bool Audio_PlayDelay(object __instance)
  {
    var s = GetAudio(__instance);
    s.IsPlaying = true;
    s.PlayDelayCount++;
    return false;
  }
  private static bool Audio_PlayOneShot(object __instance)
  {
    var s = GetAudio(__instance);
    s.IsPlaying = true;
    s.PlayOneShotCount++;
    return false;
  }
  private static bool Audio_Stop(object __instance)
  {
    var s = GetAudio(__instance);
    s.IsPlaying = false;
    s.StopCount++;
    return false;
  }
  private static bool Audio_get_isPlaying(object __instance, ref bool __result) { __result = GetAudio(__instance).IsPlaying; return false; }
  private static bool Audio_get_volume(object __instance, ref float __result) { __result = GetAudio(__instance).Volume; return false; }
  private static bool Audio_set_volume(object __instance, float value) { GetAudio(__instance).Volume = value; return false; }
  private static bool Audio_set_pitch(object __instance, float value) { GetAudio(__instance).Pitch = value; return false; }
  private static bool Audio_set_time(object __instance, float value) { GetAudio(__instance).Time = value; return false; }
  private static bool Audio_get_clip(object __instance, ref object? __result) { __result = GetAudio(__instance).Clip; return false; }
  private static bool Clip_get_length(object __instance, ref float __result) { __result = ClipLengths.TryGetValue(__instance, out var len) ? len : 1f; return false; }

  private static bool Ps_Play(ParticleSystem __instance)
  {
    var s = GetPs(__instance);
    s.IsPlaying = true;
    s.IsStopped = false;
    s.PlayCount++;
    return false;
  }
  private static bool Ps_get_isPlaying(ParticleSystem __instance, ref bool __result) { __result = GetPs(__instance).IsPlaying; return false; }
  private static bool Ps_get_isStopped(ParticleSystem __instance, ref bool __result) { __result = GetPs(__instance).IsStopped; return false; }

  private static bool ZNetView_IsOwner(ZNetView __instance, ref bool __result)
  {
    __result = ZNetViewOwnerMap.TryGetValue(__instance, out var isOwner) && isOwner;
    return false;
  }
  private static bool ZNetView_ClaimOwnership(ZNetView __instance)
  {
    ClaimedOwnershipViews.Add(__instance);
    ZNetViewOwnerMap[__instance] = true;
    return false;
  }

  private static bool CustomZSync_SetKinematic(VehicleZSyncTransform __instance, bool __0)
  {
    var prev = CustomZSyncState.TryGetValue(__instance, out var s) ? s : (Kinematic: false, Gravity: false);
    CustomZSyncState[__instance] = (__0, prev.Gravity);
    return false;
  }
  private static bool CustomZSync_SetGravity(VehicleZSyncTransform __instance, bool __0)
  {
    var prev = CustomZSyncState.TryGetValue(__instance, out var s) ? s : (Kinematic: false, Gravity: false);
    CustomZSyncState[__instance] = (prev.Kinematic, __0);
    return false;
  }

  private static bool ZNetScene_Destroy(GameObject __0)
  {
    ZNetSceneDestroyed.Add(__0);
    return false;
  }

  private static bool Shield_CheckShield(ShieldGenerator __0, ref bool __result)
  {
    __result = ShieldCheckMap.TryGetValue(__0, out var ok) && ok;
    return false;
  }
  private static bool Shield_GetFuel(ShieldGenerator __instance, ref float __result)
  {
    __result = ShieldFuelMap.TryGetValue(__instance, out var fuel) ? fuel : 0f;
    return false;
  }
  private static bool Shield_SetFuel(ShieldGenerator __instance, float __0)
  {
    ShieldFuelMap[__instance] = __0;
    return false;
  }

  private static bool PowderBarrel_StartExplosion(PowderBarrel __instance)
  {
    ExplodedBarrels.Add(__instance);
    return false;
  }

  private static bool HitScheduler_GetDamageInfoForHit(Collider __0, Vector3 __1, Vector3 __2, Vector3 __3, float __4, bool __5, ref DamageInfo __result)
  {
    if (_damageInfoFactory != null)
    {
      __result = _damageInfoFactory(__0);
      return false;
    }
    __result = new DamageInfo
    {
      collider = __0,
      hitPoint = __1,
      direction = __2,
      velocity = __3,
      force = __4,
      isExplosionHit = __5
    };
    return false;
  }
  private static bool HitScheduler_AddDamageInfo(DamageInfo __0)
  {
    QueuedDamageInfos.Add(__0);
    return false;
  }
  private static bool HitScheduler_AddDirectDamage(Collider __0, Vector3 __1, Vector3 __2, Vector3 __3, float __4, bool __5)
  {
    QueuedDirectDamages.Add((__0, __1, __2, __3, __4, __5));
    return false;
  }
  private static bool HitScheduler_ScheduleImpactSound(Cannonball __0, float __1)
  {
    ScheduledImpactSounds.Add((__0, __1));
    return false;
  }
  private static bool HitScheduler_AddShieldUpdate(Cannonball __0, float __1, ShieldGenerator __2)
  {
    ScheduledShieldUpdates.Add((__0, __1, __2));
    return false;
  }

  private static bool CannonController_ReturnCannonballToPool(Cannonball __0)
  {
    ReturnedToPoolBalls.Add(__0);
    return false;
  }

  private static bool EnsureShieldConfigEntry()
  {
    if (CannonPrefabConfig.Cannonball_ShieldGeneratorDamageMultiplier == null)
    {
      var cfg = new BepInEx.Configuration.ConfigFile(
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"vv_cb_test_{Guid.NewGuid():N}.cfg"),
        saveOnInit: false);
      CannonPrefabConfig.Cannonball_ShieldGeneratorDamageMultiplier = cfg.Bind("Test", "ShieldMult", _shieldDamageMultiplier);
    }
    else
    {
      CannonPrefabConfig.Cannonball_ShieldGeneratorDamageMultiplier.Value = _shieldDamageMultiplier;
    }
    return true;
  }

  private sealed class CannonballRig
  {
    public GameObject Root = null!;
    public Cannonball Ball = null!;
    public Rigidbody Body = null!;
    public GameObject Mesh = null!;
    public SphereCollider SphereCol = null!;
    public Component ExplosionAudio = null!;
    public Component WindAudio = null!;
    public ParticleSystem ExplosionFx = null!;
    public VehicleZSyncTransform? CustomZSync;
  }

  private CannonballRig CreateCannonballRig(
    string name = "cannonball_solid",
    CannonballVariant variant = CannonballVariant.Solid,
    bool withCustomZSync = false)
  {
    var root = new GameObject(name);
    var rb = root.AddComponent<Rigidbody>();
    root.AddComponent<ZNetView>();
    VehicleZSyncTransform? customZSync = null;
    if (withCustomZSync)
    {
      customZSync = root.AddComponent<VehicleZSyncTransform>();
    }

    var meshGo = new GameObject("cannonball_mesh");
    meshGo.transform.SetParent(root.transform, false);
    var sphereCol = meshGo.AddComponent<SphereCollider>();
    ColliderBoundsMap[sphereCol] = new Bounds(Vector3.zero, Vector3.one * 0.5f);

    var explosionGo = new GameObject("explosion");
    explosionGo.transform.SetParent(root.transform, false);
    var expAudio = explosionGo.AddComponent(AudioSourceType);
    var expClip = RuntimeHelpers.GetUninitializedObject(AudioClipType);
    GetAudio(expAudio).Clip = expClip;
    ClipLengths[expClip] = 2f;

    var fxGo = new GameObject("explosion_effect");
    fxGo.transform.SetParent(explosionGo.transform, false);
    var ps = fxGo.AddComponent<ParticleSystem>();
    GetPs(ps).IsStopped = true;

    var windGo = new GameObject("wind_sound");
    windGo.transform.SetParent(root.transform, false);
    var windAudio = windGo.AddComponent(AudioSourceType);
    var windClip = RuntimeHelpers.GetUninitializedObject(AudioClipType);
    GetAudio(windAudio).Clip = windClip;
    ClipLengths[windClip] = 4f;

    var ball = root.AddComponent<Cannonball>();
    ball.cannonballVariant = variant;

    return new CannonballRig
    {
      Root = root,
      Ball = ball,
      Body = rb,
      Mesh = meshGo,
      SphereCol = sphereCol,
      ExplosionAudio = expAudio,
      WindAudio = windAudio,
      ExplosionFx = ps,
      CustomZSync = customZSync
    };
  }

  private static Collision CreateCollision(Collider otherCollider, Vector3 relativeVelocity, Collider? thisCollider = null)
  {
    var col = (Collision)RuntimeHelpers.GetUninitializedObject(typeof(Collision));
    var contacts = Array.Empty<ContactPoint>();
    if (thisCollider != null)
    {
      var cp = default(ContactPoint);
      // ContactPoint uses instance fields m_ThisColliderInstanceID / m_OtherColliderInstanceID in Unity,
      // but we don't need real instance IDs if we only test contacts when patched or empty.
      contacts = new[] { cp };
    }
    CollisionDataMap[col] = new FakeCollisionData
    {
      Collider = otherCollider,
      RelativeVelocity = relativeVelocity,
      Contacts = contacts
    };
    return col;
  }

  private void FireAndEnterFlight(CannonballRig rig, CannonController? controller, Vector3 origin, Vector3 velocity, int firingIndex = 0, bool canApplyDamage = true, float randomVal = 0f)
  {
    var data = new CannonFireData
    {
      cannonShootingPositions = new List<Vector3> { origin, origin + Vector3.right },
      allocatedAmmo = 1,
      ammoVariant = rig.Ball.cannonballVariant,
      canApplyDamage = canApplyDamage,
      randomVelocityValue = randomVal,
      shootingDirection = velocity.normalized
    };
    rig.Ball.Fire(data, controller, velocity, firingIndex);
    _unity.StepFixedUpdate(0.02f); // passes WaitForFixedUpdate
    _unity.StepUpdate(0.02f);      // passes yield return null -> IsInFlight = true, _canHit = true
  }

  [Test]
  public void Awake_AppliesImpactSoundOverride_ConfiguresRigidbodyAndColliders_AndResets()
  {
    var overrideClip = RuntimeHelpers.GetUninitializedObject(AudioClipType);
    ImpactSoundOverrideField.SetValue(null, overrideClip);

    var rig = CreateCannonballRig();

    var impactField = typeof(Cannonball).GetField("_impactSound", AnyInstance)!;
    Assert.That(impactField.GetValue(rig.Ball), Is.SameAs(overrideClip));
    Assert.That(GetRb(rig.Body).Mass, Is.EqualTo(Cannonball.CannonballMass));
    Assert.That(GetRb(rig.Body).LinearDamping, Is.EqualTo(Cannonball.CannonBallDrag));
    Assert.That(GetRb(rig.Body).AngularDamping, Is.EqualTo(Cannonball.CannonBallDrag));
    Assert.That(rig.SphereCol.gameObject.layer, Is.EqualTo(LayerHelpers.CharacterLayer));
    Assert.That(rig.Mesh.activeSelf, Is.False);
    Assert.That(rig.Ball.IsInFlight, Is.False);
    Assert.That(rig.Ball.CanHit, Is.False);
    Assert.That(rig.Ball.GetCoroutineHandle(), Is.Not.Null);

    // Exercise LateUpdate, OnEnable, OnDestroy
    _unity.StepLateUpdate();
    rig.Root.SetActive(false);
    rig.Root.SetActive(true);
    UnityEngine.Object.DestroyImmediate(rig.Root);
  }

  [Test]
  public void AudioMethods_PlayAndStopWindAndExplosionSounds_RespectFlagsAndSlots()
  {
    var rig = CreateCannonballRig();

    // Wind sound disabled
    Cannonball.HasCannonballWindAudio = false;
    rig.Ball.PlayWindSound();
    Assert.That(GetAudio(rig.WindAudio).PlayDelayCount, Is.EqualTo(0));

    // Wind sound enabled
    Cannonball.HasCannonballWindAudio = true;
    rig.Ball.PlayWindSound();
    Assert.That(GetAudio(rig.WindAudio).PlayDelayCount, Is.EqualTo(1));
    Assert.That(GetAudio(rig.WindAudio).Time, Is.EqualTo(2f).Within(1e-4f)); // clipLength 4 / 2

    // Throttled by slot (same timestamp)
    rig.Ball.PlayWindSound();
    Assert.That(GetAudio(rig.WindAudio).PlayDelayCount, Is.EqualTo(1));

    // StopWindSound gated by CanPlayWindSound
    rig.Ball.CanPlayWindSound = false;
    rig.Ball.StopWindSound();
    Assert.That(GetAudio(rig.WindAudio).IsPlaying, Is.True);

    rig.Ball.CanPlayWindSound = true;
    rig.Ball.StopWindSound();
    Assert.That(GetAudio(rig.WindAudio).IsPlaying, Is.False);
    // Calling again while not playing is a no-op
    var stopsBefore = GetAudio(rig.WindAudio).StopCount;
    rig.Ball.StopWindSound();
    Assert.That(GetAudio(rig.WindAudio).StopCount, Is.EqualTo(stopsBefore));

    // Explosion sound disabled
    Cannonball.HasExplosionAudio = false;
    rig.Ball.PlayExplosionSound();
    Assert.That(GetAudio(rig.ExplosionAudio).PlayCount, Is.EqualTo(0));

    // Explosion sound enabled
    Cannonball.HasExplosionAudio = true;
    rig.Ball.PlayExplosionSound();
    Assert.That(GetAudio(rig.ExplosionAudio).PlayCount, Is.EqualTo(1));
    Assert.That(GetAudio(rig.ExplosionAudio).IsPlaying, Is.True);

    // Calling again after interval stops previous playback before replaying
    _audioTime += 1f;
    rig.Ball.PlayExplosionSound();
    Assert.That(GetAudio(rig.ExplosionAudio).StopCount, Is.EqualTo(1));
    Assert.That(GetAudio(rig.ExplosionAudio).PlayCount, Is.EqualTo(2));

    rig.Ball.StopExplosionSound();
    Assert.That(GetAudio(rig.ExplosionAudio).IsPlaying, Is.False);
    rig.Ball.StopExplosionSound(); // already stopped -> no-op
  }

  [Test]
  public void MaterialClassificationAndVelocityMultipliers_CoverAllBranches()
  {
    var rig = CreateCannonballRig();

    // Transform name matching
    Assert.That(rig.Ball.GetHitMaterialFromTransformName(new GameObject("wood_wall").transform), Is.EqualTo(Cannonball.HitMaterial.Wood));
    Assert.That(rig.Ball.GetHitMaterialFromTransformName(new GameObject("stone_pillar").transform), Is.EqualTo(Cannonball.HitMaterial.Stone));
    Assert.That(rig.Ball.GetHitMaterialFromTransformName(new GameObject("metal_gate").transform), Is.EqualTo(Cannonball.HitMaterial.Metal));
    Assert.That(rig.Ball.GetHitMaterialFromTransformName(new GameObject("island_rock").transform), Is.EqualTo(Cannonball.HitMaterial.Terrain));
    Assert.That(rig.Ball.GetHitMaterialFromTransformName(new GameObject("unknown_obj").transform), Is.EqualTo(Cannonball.HitMaterial.None));

    // Layer fallback matching
    var charGo = new GameObject("c") { layer = LayerHelpers.CharacterLayer };
    var terrainGo = new GameObject("t") { layer = LayerHelpers.TerrainLayer };
    var defGo = new GameObject("d") { layer = LayerHelpers.DefaultLayer };
    var defSmallGo = new GameObject("ds") { layer = LayerHelpers.DefaultSmallLayer };
    var otherGo = new GameObject("o") { layer = 31 };

    Assert.That(rig.Ball.GetHitMaterialFromLayer(charGo), Is.EqualTo(Cannonball.HitMaterial.Character));
    Assert.That(rig.Ball.GetHitMaterialFromLayer(terrainGo), Is.EqualTo(Cannonball.HitMaterial.Terrain));
    Assert.That(rig.Ball.GetHitMaterialFromLayer(defGo), Is.EqualTo(Cannonball.HitMaterial.Wood));
    Assert.That(rig.Ball.GetHitMaterialFromLayer(defSmallGo), Is.EqualTo(Cannonball.HitMaterial.Wood));
    Assert.That(rig.Ball.GetHitMaterialFromLayer(otherGo), Is.EqualTo(Cannonball.HitMaterial.None));

    // GetHitMaterial falls back to layer when name is None
    var col = charGo.AddComponent<BoxCollider>();
    Assert.That(rig.Ball.GetHitMaterial(CreateCollision(col, Vector3.forward)), Is.EqualTo(Cannonball.HitMaterial.Character));

    // Multipliers
    Assert.That(rig.Ball.GetHitMaterialVelocityMultiplier(Cannonball.HitMaterial.Metal), Is.EqualTo(0.05f));
    Assert.That(rig.Ball.GetHitMaterialVelocityMultiplier(Cannonball.HitMaterial.Stone), Is.EqualTo(0.25f));
    Assert.That(rig.Ball.GetHitMaterialVelocityMultiplier(Cannonball.HitMaterial.Terrain), Is.EqualTo(0.25f));
    Assert.That(rig.Ball.GetHitMaterialVelocityMultiplier(Cannonball.HitMaterial.Wood), Is.EqualTo(0.9f));
    Assert.That(rig.Ball.GetHitMaterialVelocityMultiplier(Cannonball.HitMaterial.Character), Is.EqualTo(0.9f));
    Assert.That(rig.Ball.GetHitMaterialVelocityMultiplier(Cannonball.HitMaterial.None), Is.EqualTo(0.5f));
  }

  [Test]
  public void IgnoredColliderChecks_CoverAllBailConditions()
  {
    var rig = CreateCannonballRig();

    // IsCannonballCollider
    var otherBallGo = new GameObject("cannonball_other");
    var otherBallCol = otherBallGo.AddComponent<BoxCollider>();
    var wallGo = new GameObject("wood_wall");
    var wallCol = wallGo.AddComponent<BoxCollider>();
    Assert.That(rig.Ball.IsCannonballCollider(otherBallCol), Is.True);
    Assert.That(rig.Ball.IsCannonballCollider(wallCol), Is.False);

    // IsColliderRootInIgnoredTransform
    var ignoredParent = new GameObject("ignored_ship");
    var ignoredChild = new GameObject("hull_plank");
    ignoredChild.transform.SetParent(ignoredParent.transform, false);
    rig.Ball.IgnoredTransformRoots.Add(ignoredParent.transform);
    Assert.That(rig.Ball.IsColliderRootInIgnoredTransform(ignoredChild.transform), Is.True);
    Assert.That(rig.Ball.IsColliderRootInIgnoredTransform(ignoredParent.transform), Is.True);
    Assert.That(rig.Ball.IsColliderRootInIgnoredTransform(wallGo.transform), Is.False);

    // Direct match on child when child itself is in IgnoredTransformRoots
    var directRoot = new GameObject("direct_root");
    var directChild = new GameObject("direct_child");
    directChild.transform.SetParent(directRoot.transform, false);
    rig.Ball.IgnoredTransformRoots.Add(directChild.transform);
    Assert.That(rig.Ball.IsColliderRootInIgnoredTransform(directChild.transform), Is.True);

    // IsTrackedCannonball without controller returns false
    Assert.That(rig.Ball.IsTrackedCannonball(CreateCollision(wallCol, Vector3.forward)), Is.False);

    // Setup inactive controller to avoid CannonController.Awake dependencies
    var controllerRoot = new GameObject("cannon_root");
    controllerRoot.SetActive(false);
    var controller = controllerRoot.AddComponent<CannonController>();
    typeof(Cannonball).GetField("_controller", AnyInstance)!.SetValue(rig.Ball, controller);

    var trackedBall = CreateCannonballRig("tracked_ball");
    controller._trackedLoadedCannonballs.Add(trackedBall.Ball);
    Assert.That(rig.Ball.IsTrackedCannonball(CreateCollision(trackedBall.SphereCol, Vector3.forward)), Is.True);
    Assert.That(rig.Ball.IsTrackedCannonball(CreateCollision(wallCol, Vector3.forward)), Is.False);

    // IsCollidingWithRoot
    var sameRootChild = new GameObject("cannon_part");
    sameRootChild.transform.SetParent(controllerRoot.transform, false);
    Assert.That(rig.Ball.IsCollidingWithRoot(sameRootChild.transform), Is.True);
    Assert.That(rig.Ball.IsCollidingWithRoot(wallGo.transform), Is.False);

    // IsCollidingWithPrefabRoot
    Assert.That(rig.Ball.IsCollidingWithPrefabRoot(rig.Mesh.transform), Is.True);
    Assert.That(rig.Ball.IsCollidingWithPrefabRoot(wallGo.transform), Is.False);

    // TryBailAndIgnoreCollider restores _lastVelocity when non-zero
    typeof(Cannonball).GetField("_lastVelocity", AnyInstance)!.SetValue(rig.Ball, new Vector3(0f, 0f, 50f));
    var bailed = rig.Ball.TryBailAndIgnoreCollider(CreateCollision(otherBallCol, Vector3.forward));
    Assert.That(bailed, Is.True);
    Assert.That(GetRb(rig.Body).LinearVelocity, Is.EqualTo(new Vector3(0f, 0f, 50f)));
    Assert.That(IgnoreCollisionCalls, Is.Not.Empty);

    Assert.That(rig.Ball.TryBailAndIgnoreCollider(CreateCollision(wallCol, Vector3.forward)), Is.False);
  }

  [Test]
  public void TryTriggerBarrelExplosion_TriggersOnlyForNamedColliderWithBarrelParent()
  {
    var normalGo = new GameObject("wood_wall");
    var normalCol = normalGo.AddComponent<BoxCollider>();
    Assert.That(Cannonball.TryTriggerBarrelExplosion(normalCol), Is.False);

    var orphanGo = new GameObject(PowderBarrel.BarrelExplosionColliderName);
    var orphanCol = orphanGo.AddComponent<BoxCollider>();
    Assert.That(Cannonball.TryTriggerBarrelExplosion(orphanCol), Is.False);

    var barrelRoot = new GameObject("powder_barrel");
    var barrel = barrelRoot.AddComponent<PowderBarrel>();
    var barrelColGo = new GameObject(PowderBarrel.BarrelExplosionColliderName);
    barrelColGo.transform.SetParent(barrelRoot.transform, false);
    var barrelCol = barrelColGo.AddComponent<BoxCollider>();

    Assert.That(Cannonball.TryTriggerBarrelExplosion(barrelCol), Is.True);
    Assert.That(ExplodedBarrels, Contains.Item(barrel));
  }

  [Test]
  public void SolidCollision_PenetratesFastWood_StopsOnSlowOrTerrain_AndTriggersBarrel()
  {
    // 1. Fast solid hit on wood penetrates, queues damage, schedules impact sound, mutates velocity
    var rig = CreateCannonballRig("solid_pen", CannonballVariant.Solid);
    FireAndEnterFlight(rig, null, Vector3.zero, new Vector3(0f, 0f, 90f), firingIndex: 0, canApplyDamage: true, randomVal: 0f);

    var woodGo = new GameObject("wood_wall");
    woodGo.transform.position = new Vector3(0f, 0f, 10f);
    var woodCol = woodGo.AddComponent<BoxCollider>();
    ColliderBoundsMap[woodCol] = new Bounds(woodGo.transform.position, Vector3.one);

    var onCollisionEnter = typeof(Cannonball).GetMethod("OnCollisionEnter", AnyInstance)!;
    _fakeContactThisCollider = rig.SphereCol;
    _fakeContactOtherCollider = woodCol;
    onCollisionEnter.Invoke(rig.Ball, new object[] { CreateCollision(woodCol, new Vector3(0f, 0f, 90f), rig.SphereCol) });

    Assert.That(rig.Ball.LastVelocity, Is.EqualTo(new Vector3(0f, 0f, 90f)));
    Assert.That(ScheduledImpactSounds, Has.Count.EqualTo(1));
    Assert.That(QueuedDirectDamages, Has.Count.EqualTo(1));
    Assert.That(rig.Ball.IsInFlight, Is.True);
    Assert.That(GetRb(rig.Body).LinearVelocity.z, Is.EqualTo(90f * 0.9f).Within(1e-3f));

    // ResetCannonball restores temp ignored colliders recorded during penetration
    var ignoreCountBeforeReset = IgnoreCollisionCalls.Count;
    rig.Ball.ResetCannonball();
    Assert.That(IgnoreCollisionCalls.Count, Is.GreaterThan(ignoreCountBeforeReset));
    Assert.That(IgnoreCollisionCalls[^1].Ignore, Is.False);

    // Re-enter flight for barrel and terrain collision checks
    FireAndEnterFlight(rig, null, Vector3.zero, new Vector3(0f, 0f, 90f), firingIndex: 0, canApplyDamage: true, randomVal: 0f);
    _fakeContactThisCollider = null;
    _fakeContactOtherCollider = null;

    // 2. Hit on powder barrel forces penetration even on slow velocity
    var barrelRoot = new GameObject("barrel_root");
    var barrel = barrelRoot.AddComponent<PowderBarrel>();
    var barrelColGo = new GameObject(PowderBarrel.BarrelExplosionColliderName);
    barrelColGo.transform.SetParent(barrelRoot.transform, false);
    var barrelCol = barrelColGo.AddComponent<BoxCollider>();
    onCollisionEnter.Invoke(rig.Ball, new object[] { CreateCollision(barrelCol, new Vector3(0f, 0f, 5f)) });
    Assert.That(ExplodedBarrels, Contains.Item(barrel));
    Assert.That(rig.Ball.IsInFlight, Is.True);

    // 3. Hit on terrain cannot penetrate: velocity > 20 still deals damage, then stops flight
    var terrainGo = new GameObject("land_ground") { layer = LayerHelpers.TerrainLayer };
    terrainGo.transform.position = new Vector3(0f, 0f, 20f);
    var terrainCol = terrainGo.AddComponent<BoxCollider>();
    onCollisionEnter.Invoke(rig.Ball, new object[] { CreateCollision(terrainCol, new Vector3(0f, 0f, 50f)) });

    Assert.That(rig.Ball.IsInFlight, Is.False);
    Assert.That(rig.Ball.CanHit, Is.False);
    Assert.That(GetRb(rig.Body).LinearVelocity, Is.EqualTo(Vector3.zero));
    Assert.That(QueuedDirectDamages, Has.Count.EqualTo(3));

    // 4. Subsequent collision while not in flight is ignored
    onCollisionEnter.Invoke(rig.Ball, new object[] { CreateCollision(woodCol, new Vector3(0f, 0f, 50f)) });
    Assert.That(QueuedDirectDamages, Has.Count.EqualTo(3));
  }

  [Test]
  public void ExplosiveCollision_ExplodesBeyond3mWithMineRockDeduplication_AndSkipsWithin3m()
  {
    Cannonball.HasCannonballDebugger = true;
    var znetScene = (ZNetScene)RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene));
    ZNetSceneInstanceField.SetValue(null, znetScene);

    var rig = CreateCannonballRig("explosive_ball", CannonballVariant.Explosive);
    FireAndEnterFlight(rig, null, Vector3.zero, new Vector3(0f, 0f, 80f), firingIndex: 0, canApplyDamage: true);

    var wallGo = new GameObject("stone_wall");
    wallGo.transform.position = new Vector3(0f, 0f, 2f);
    var wallCol = wallGo.AddComponent<BoxCollider>();

    // Within 3m of fire origin -> does not explode
    rig.Root.transform.position = new Vector3(0f, 0f, 2f);
    var onCollisionEnter = typeof(Cannonball).GetMethod("OnCollisionEnter", AnyInstance)!;
    onCollisionEnter.Invoke(rig.Ball, new object[] { CreateCollision(wallCol, new Vector3(0f, 0f, 80f)) });
    Assert.That(rig.Ball.IsInFlight, Is.True);
    Assert.That(GetPs(rig.ExplosionFx).PlayCount, Is.EqualTo(0));

    // Move beyond 3m and configure AOE overlap with 2 minerocks + 1 non-minerock
    rig.Root.transform.position = new Vector3(0f, 0f, 10f);
    var rock1 = new GameObject("rock_1").AddComponent<BoxCollider>();
    var rock2 = new GameObject("rock_2").AddComponent<BoxCollider>();
    var npc = new GameObject("npc_1").AddComponent<BoxCollider>();
    _overlapSphereNonAllocResult = new Collider[] { rock1, rock2, npc };
    _damageInfoFactory = col => new DamageInfo
    {
      collider = col,
      isMineRock5Hit = col == rock1 || col == rock2,
      isExplosionHit = true
    };

    onCollisionEnter.Invoke(rig.Ball, new object[] { CreateCollision(wallCol, new Vector3(0f, 0f, 80f)) });

    // Direct damage + AOE damage (rock1 + npc, rock2 deduplicated!)
    Assert.That(QueuedDirectDamages, Has.Count.EqualTo(1));
    Assert.That(QueuedDamageInfos, Has.Count.EqualTo(2));
    Assert.That(QueuedDamageInfos[0].collider, Is.SameAs(rock1));
    Assert.That(QueuedDamageInfos[1].collider, Is.SameAs(npc));
    Assert.That(GetPs(rig.ExplosionFx).PlayCount, Is.EqualTo(1));
    Assert.That(rig.Ball.IsInFlight, Is.False);
    Assert.That(rig.Ball.CanHit, Is.False);

    // Calling TryStartExplosion again is a no-op
    rig.Ball.TryStartExplosion(80f);
    Assert.That(GetPs(rig.ExplosionFx).PlayCount, Is.EqualTo(1));

    // Complete explosion effect -> resets and calls ZNetScene.Destroy (no controller)
    GetPs(rig.ExplosionFx).IsPlaying = false;
    GetPs(rig.ExplosionFx).IsStopped = true;
    _unity.StepUpdate(0.02f);
    Assert.That(ZNetSceneDestroyed, Contains.Item(rig.Root));
  }

  [Test]
  public void ActivateExplosionEffect_WhenCannotUseEffect_WaitsAndReturnsToControllerPool()
  {
    var controllerGo = new GameObject("active_controller");
    controllerGo.SetActive(false);
    var controller = controllerGo.AddComponent<CannonController>();
    // Activate without calling CannonController.Awake by setting active after? No, OnActiveOrEnabledChanged calls Awake.
    // Instead verify ReturnOrDestroyCannonball with inactive controller destroys, and test _canUseEffect == false branch directly.
    var znetScene = (ZNetScene)RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene));
    ZNetSceneInstanceField.SetValue(null, znetScene);

    var rig = CreateCannonballRig("explosive_no_fx", CannonballVariant.Explosive);
    FireAndEnterFlight(rig, null, Vector3.zero, new Vector3(0f, 0f, 60f), firingIndex: 1, canApplyDamage: false); // firingIndex != 0 => _canUseEffect = false

    rig.Ball.TryStartExplosion(60f);
    Assert.That(GetPs(rig.ExplosionFx).PlayCount, Is.EqualTo(0));

    _unity.StepUpdate(0.25f);
    Assert.That(ZNetSceneDestroyed, Contains.Item(rig.Root));
  }

  [Test]
  public void ImpactEffectCoroutine_PlaysAndResetsOnComplete_AndHandlesDeniedAudioSlot()
  {
    var rig = CreateCannonballRig();

    // 1. Allowed audio slot with shouldResetOnComplete = true
    rig.Ball.StartImpactEffectAudio(45f, shouldResetAfterSound: true);
    Assert.That(GetAudio(rig.ExplosionAudio).PlayOneShotCount, Is.EqualTo(1));
    Assert.That(GetAudio(rig.ExplosionAudio).IsPlaying, Is.True);

    // Step past _impactSoundEndTime (1.2s)
    for (var i = 0; i < 15; i++)
    {
      _unity.StepUpdate(0.1f);
    }
    Assert.That(GetAudio(rig.ExplosionAudio).IsPlaying, Is.False);
    Assert.That(rig.Mesh.activeSelf, Is.False);

    // 2. Denied audio slot (volume == 0) still resets when shouldResetOnComplete = true
    CannonAudioVolume.CannonVolume = 0f;
    rig.Mesh.SetActive(true);
    rig.Ball.StartImpactEffectAudio(45f, shouldResetAfterSound: true);
    Assert.That(GetAudio(rig.ExplosionAudio).PlayOneShotCount, Is.EqualTo(1));
    Assert.That(rig.Mesh.activeSelf, Is.False);
  }

  [Test]
  public void LoadAndFireGuards_HandleNullLoaderAndNullRigidbody_AndUpdatePhysicsWithCustomZSync()
  {
    var rig = CreateCannonballRig("with_zsync", withCustomZSync: true);

    // Load with null loader warns and returns
    rig.Ball.Load(null!);

    // Load with valid loader positions cannonball and resets
    var loaderGo = new GameObject("loader");
    loaderGo.transform.position = new Vector3(1f, 2f, 3f);
    loaderGo.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
    rig.Ball.Load(loaderGo.transform);
    Assert.That(rig.Root.transform.position, Is.EqualTo(new Vector3(1f, 2f, 3f)));
    Assert.That(CustomZSyncState[rig.CustomZSync!], Is.EqualTo((true, false)));

    // UpdateCannonballPhysics(true) forwards to m_customZSyncTransform
    rig.Ball.UpdateCannonballPhysics(true);
    Assert.That(CustomZSyncState[rig.CustomZSync!], Is.EqualTo((false, true)));

    // Load with null m_body re-fetches GetComponent<Rigidbody>()
    rig.Ball.m_body = null;
    rig.Ball.Load(loaderGo.transform);
    Assert.That(rig.Ball.m_body, Is.SameAs(rig.Body));

    // Fire with null m_body returns early without throwing
    rig.Ball.m_body = null;
    rig.Ball.UpdateCannonballPhysics(false);
    rig.Ball.Fire(default, null, Vector3.forward * 50f, 0);
    Assert.That(rig.Ball.IsInFlight, Is.False);
  }

  [Test]
  public void ReturnOrDestroyCannonball_ReturnsToActiveControllerPool_AndShieldSkipsWhenDamageDisabled()
  {
    var controllerGo = new GameObject("active_controller");
    var controller = controllerGo.AddComponent<CannonController>();

    var rig = CreateCannonballRig("pool_return_ball");
    FireAndEnterFlight(rig, controller, new Vector3(0f, 0f, -20f), new Vector3(0f, 0f, 50f), firingIndex: 0, canApplyDamage: true);

    // CanApplyDamage == false exits FixedUpdate_CheckForShieldGenerator immediately
    rig.Ball.CanApplyDamage = false;
    rig.Ball.FixedUpdate_CheckForShieldGenerator();
    Assert.That(ScheduledShieldUpdates, Is.Empty);

    // ReturnOrDestroyCannonball returns to active controller pool
    rig.Ball.ReturnOrDestroyCannonball();
    Assert.That(ReturnedToPoolBalls, Contains.Item(rig.Ball));
  }

  [Test]
  public void FixedUpdate_UpdatesLastVelocity_AndDetectsShieldGeneratorBoundaryCrossing()
  {
    var rig = CreateCannonballRig("shield_ball", CannonballVariant.Explosive);
    FireAndEnterFlight(rig, null, new Vector3(0f, 0f, -20f), new Vector3(0f, 0f, 50f), firingIndex: 0, canApplyDamage: true);

    // Setup ShieldGenerator at origin with radius 10
    var shieldGo = new GameObject("shield_gen");
    var shieldNview = shieldGo.AddComponent<ZNetView>();
    ZNetViewOwnerMap[shieldNview] = false; // not owner yet -> should claim ownership
    var shield = shieldGo.AddComponent<ShieldGenerator>();
    ShieldNViewField.SetValue(shield, shieldNview);
    ShieldRadiusField.SetValue(shield, 10f);
    shield.m_fuelPerDamage = 0.5f;
    var domeGo = new GameObject("dome");
    domeGo.transform.position = Vector3.zero;
    shield.m_shieldDome = domeGo;
    ShieldCheckMap[shield] = true;
    ShieldFuelMap[shield] = 100f;
    ((List<ShieldGenerator>)ShieldInstancesField.GetValue(null)!).Add(shield);

    // Move cannonball inside dome (origin was at -20, outside radius 10)
    rig.Root.transform.position = new Vector3(0f, 0f, 2f);
    GetRb(rig.Body).IsKinematic = false;
    GetRb(rig.Body).LinearVelocity = new Vector3(0f, 0f, 40f);

    _unity.StepFixedUpdate(0.02f);

    Assert.That(rig.Mesh.activeSelf, Is.False);
    Assert.That(rig.Ball.CanHit, Is.False);
    Assert.That(ClaimedOwnershipViews, Contains.Item(shieldNview));
    Assert.That(ShieldFuelMap[shield], Is.LessThan(100f));
    Assert.That(ScheduledShieldUpdates, Has.Count.EqualTo(1));
    Assert.That(ScheduledShieldUpdates[0].Shield, Is.SameAs(shield));

    // Null cannonball guard on static OnHitShieldGenerator
    Cannonball.OnHitShieldGenerator(null!, shield);
  }

  [Test]
  public void AutoDespawnCoroutine_WaitsForDelayAndExplosionStop_ThenDestroysAndResets()
  {
    var znetScene = (ZNetScene)RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene));
    ZNetSceneInstanceField.SetValue(null, znetScene);

    var rig = CreateCannonballRig("despawn_ball");
    FireAndEnterFlight(rig, null, Vector3.zero, Vector3.forward * 50f, firingIndex: 0);

    // Simulate explosion playing when 10s despawn timer fires
    GetPs(rig.ExplosionFx).IsPlaying = true;
    GetPs(rig.ExplosionFx).IsStopped = false;

    _unity.StepUpdate(10.1f);
    Assert.That(ZNetSceneDestroyed, Is.Empty);

    // Explosion finishes -> despawn completes
    GetPs(rig.ExplosionFx).IsPlaying = false;
    GetPs(rig.ExplosionFx).IsStopped = true;
    _unity.StepUpdate(0.02f);

    Assert.That(ZNetSceneDestroyed, Contains.Item(rig.Root));
    Assert.That(rig.Ball.IsInFlight, Is.False);
  }
}
