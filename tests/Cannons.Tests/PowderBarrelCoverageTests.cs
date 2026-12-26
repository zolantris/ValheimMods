using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
[NonParallelizable]
public class PowderBarrelCoverageTests
{
  private const string HarmonyId = "com.valheimvehicles.tests.powderbarrel.coverage";

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private Action<LogLevel, string>? _previousLogSink;

  private float _origChainDelay;
  private float _origLastBarrelPlaceTime;
  private float _origBarrelSupplyDistance;
  private float _origExplosionAudioVolume;
  private float _origCannonVolume;
  private Func<float>? _origGetEffectsVolume;
  private Func<float>? _origGetMasterVolume;
  private Func<float>? _origGetTime;

  // Test doubles backing Unity / Valheim native methods
  private static readonly List<WearNTear> DestroyedWearNTears = new();
  private static readonly List<(MonoBehaviour Target, string MethodName, float Time)> InvokedMethods = new();
  private static readonly List<(Collider Col, Vector3 HitPoint, Vector3 Dir, Vector3 Vel, float Force, bool IsExplosion)> QueuedDamages = new();

  private static Collider[] _overlapSphereResult = Array.Empty<Collider>();
  private static Collider[] _overlapSphereNonAllocResult = Array.Empty<Collider>();
  private static readonly Dictionary<Collider, Bounds> ColliderBoundsMap = new();

  private static readonly Dictionary<ParticleSystem, bool> PsIsPlaying = new();
  private static readonly Dictionary<ParticleSystem, int> PsPlayCounts = new();
  private static readonly Dictionary<ParticleSystem, float> PsTotalTime = new();

  private static readonly Type AudioSourceType =
    Type.GetType("UnityEngine.AudioSource, UnityEngine.AudioModule") ?? AccessTools.TypeByName("UnityEngine.AudioSource");
  private static readonly Type AudioClipType =
    Type.GetType("UnityEngine.AudioClip, UnityEngine.AudioModule") ?? AccessTools.TypeByName("UnityEngine.AudioClip");

  private static readonly Dictionary<object, bool> AudioIsPlaying = new();
  private static readonly Dictionary<object, int> AudioPlayCounts = new();
  private static readonly Dictionary<object, float> AudioVolumes = new();
  private static readonly Dictionary<object, object?> AudioClips = new();
  private static readonly Dictionary<object, float> ClipLengths = new();

  private static float _audioTime;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());

    _previousLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };

    _origChainDelay = PowderBarrel.BarrelExplosionChainDelay;
    _origLastBarrelPlaceTime = PowderBarrel.LastBarrelPlaceTime;
    _origBarrelSupplyDistance = CannonController.BarrelSupplyDistance;
    _origExplosionAudioVolume = Cannonball.ExplosionAudioVolume;
    _origCannonVolume = CannonAudioVolume.CannonVolume;
    _origGetEffectsVolume = CannonAudioVolume.GetEffectsVolume;
    _origGetMasterVolume = CannonAudioVolume.GetMasterVolume;
    _origGetTime = CannonAudioVolume.GetTime;

    PowderBarrel.ExplodingBarrels.Clear();
    PowderBarrel.BarrelExplosionChainDelay = 0.05f;
    PowderBarrel.LastBarrelPlaceTime = 0f;
    Cannonball.ExplosionAudioVolume = 1f;

    _audioTime = 100f;
    CannonAudioVolume.CannonVolume = 1f;
    CannonAudioVolume.GetEffectsVolume = () => 1f;
    CannonAudioVolume.GetMasterVolume = () => 1f;
    CannonAudioVolume.GetTime = () => _audioTime;
    CannonAudioVolume.ResetVoiceHistory();

    DestroyedWearNTears.Clear();
    InvokedMethods.Clear();
    QueuedDamages.Clear();
    _overlapSphereResult = Array.Empty<Collider>();
    _overlapSphereNonAllocResult = Array.Empty<Collider>();
    ColliderBoundsMap.Clear();
    PsIsPlaying.Clear();
    PsPlayCounts.Clear();
    PsTotalTime.Clear();
    AudioIsPlaying.Clear();
    AudioPlayCounts.Clear();
    AudioVolumes.Clear();
    AudioClips.Clear();
    ClipLengths.Clear();

    _harmony = new Harmony(HarmonyId);
    PatchAll();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(HarmonyId);

    PowderBarrel.ExplodingBarrels.Clear();
    PowderBarrel.BarrelExplosionChainDelay = _origChainDelay;
    PowderBarrel.LastBarrelPlaceTime = _origLastBarrelPlaceTime;
    CannonController.BarrelSupplyDistance = _origBarrelSupplyDistance;
    Cannonball.ExplosionAudioVolume = _origExplosionAudioVolume;
    CannonAudioVolume.CannonVolume = _origCannonVolume;
    CannonAudioVolume.GetEffectsVolume = _origGetEffectsVolume!;
    CannonAudioVolume.GetMasterVolume = _origGetMasterVolume!;
    CannonAudioVolume.GetTime = _origGetTime!;
    CannonAudioVolume.ResetVoiceHistory();

    LoggerProvider.FallbackLogSink = _previousLogSink;
    _unity.Dispose();
  }

  private void PatchAll()
  {
    PatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(CannonController), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(CannonController), "OnEnable"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(CannonController), "OnDisable"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(CannonController), "OnDestroy"), nameof(SkipMethod));
    PatchPrefix(
      AccessTools.Method(typeof(WearNTear), nameof(WearNTear.Destroy), new[] { typeof(HitData), typeof(bool) }),
      nameof(WearNTear_Destroy));

    PatchPrefix(
      AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.Invoke), new[] { typeof(string), typeof(float) }),
      nameof(MonoBehaviour_Invoke));

    PatchPrefix(
      AccessTools.Method(typeof(Physics), nameof(Physics.OverlapSphere), new[] { typeof(Vector3), typeof(float), typeof(int) }),
      nameof(Physics_OverlapSphere));
    PatchPrefix(
      AccessTools.Method(typeof(Physics), nameof(Physics.OverlapSphereNonAlloc), new[] { typeof(Vector3), typeof(float), typeof(Collider[]), typeof(int) }),
      nameof(Physics_OverlapSphereNonAlloc));

    PatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)), nameof(Collider_get_bounds));
    PatchPrefix(
      AccessTools.Method(typeof(Collider), nameof(Collider.ClosestPointOnBounds), new[] { typeof(Vector3) }),
      nameof(Collider_ClosestPointOnBounds));

    RedirectAudioAndParticleCallsInType(typeof(PowderBarrel));

    PatchPrefix(
      AccessTools.Method(
        typeof(CannonballHitScheduler),
        nameof(CannonballHitScheduler.AddDamageToQueue),
        new[] { typeof(Collider), typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(float), typeof(bool) }),
      nameof(HitScheduler_AddDamageToQueue));
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} was not found.");
    var isUnity = target!.DeclaringType?.Assembly.GetName().Name?.StartsWith("UnityEngine", StringComparison.Ordinal) == true;
    if (isUnity)
    {
      _harmony.Patch(
        target,
        prefix: new HarmonyMethod(typeof(PowderBarrelCoverageTests), prefixName),
        transpiler: new HarmonyMethod(typeof(PowderBarrelCoverageTests), nameof(StripOriginalBody)));
    }
    else
    {
      _harmony.Patch(target, prefix: new HarmonyMethod(typeof(PowderBarrelCoverageTests), prefixName));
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

  private static bool SkipMethod() => false;

  private static bool WearNTear_Destroy(WearNTear __instance)
  {
    DestroyedWearNTears.Add(__instance);
    return false;
  }

  private static bool MonoBehaviour_Invoke(MonoBehaviour __instance, string methodName, float time)
  {
    InvokedMethods.Add((__instance, methodName, time));
    return false;
  }

  private static bool Physics_OverlapSphere(ref Collider[] __result)
  {
    __result = _overlapSphereResult;
    return false;
  }

  private static bool Physics_OverlapSphereNonAlloc(Collider[] results, ref int __result)
  {
    var count = Math.Min(_overlapSphereNonAllocResult.Length, results.Length);
    for (var i = 0; i < count; i++)
    {
      results[i] = _overlapSphereNonAllocResult[i];
    }
    __result = count;
    return false;
  }

  private static bool Collider_get_bounds(Collider __instance, ref Bounds __result)
  {
    if (!ColliderBoundsMap.TryGetValue(__instance, out __result))
    {
      __result = new Bounds(__instance.transform.position, Vector3.one);
    }
    return false;
  }

  private static bool Collider_ClosestPointOnBounds(Collider __instance, Vector3 position, ref Vector3 __result)
  {
    if (!ColliderBoundsMap.TryGetValue(__instance, out var bounds))
    {
      bounds = new Bounds(__instance.transform.position, Vector3.one);
    }
    __result = new Vector3(
      Mathf.Clamp(position.x, bounds.min.x, bounds.max.x),
      Mathf.Clamp(position.y, bounds.min.y, bounds.max.y),
      Mathf.Clamp(position.z, bounds.min.z, bounds.max.z));
    return false;
  }

  private void RedirectAudioAndParticleCallsInType(Type targetType)
  {
    var flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    var types = new List<Type> { targetType };
    types.AddRange(targetType.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic));
    var transpiler = new HarmonyMethod(typeof(PowderBarrelCoverageTests), nameof(RedirectUnityMediaCalls));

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
    var t = typeof(PowderBarrelCoverageTests);
    return key switch
    {
      "ParticleSystem.Play" => t.GetMethod(nameof(Redirect_PsPlay), BindingFlags.Static | BindingFlags.NonPublic),
      "ParticleSystem.get_isPlaying" => t.GetMethod(nameof(Redirect_PsGetIsPlaying), BindingFlags.Static | BindingFlags.NonPublic),
      "ParticleSystem.get_totalTime" => t.GetMethod(nameof(Redirect_PsGetTotalTime), BindingFlags.Static | BindingFlags.NonPublic),
      "AudioSource.Play" => t.GetMethod(nameof(Redirect_AudioPlay), BindingFlags.Static | BindingFlags.NonPublic),
      "AudioSource.get_isPlaying" => t.GetMethod(nameof(Redirect_AudioGetIsPlaying), BindingFlags.Static | BindingFlags.NonPublic),
      "AudioSource.get_volume" => t.GetMethod(nameof(Redirect_AudioGetVolume), BindingFlags.Static | BindingFlags.NonPublic),
      "AudioSource.set_volume" => t.GetMethod(nameof(Redirect_AudioSetVolume), BindingFlags.Static | BindingFlags.NonPublic),
      "AudioSource.get_clip" => t.GetMethod(nameof(Redirect_AudioGetClip), BindingFlags.Static | BindingFlags.NonPublic),
      "AudioClip.get_length" => t.GetMethod(nameof(Redirect_ClipGetLength), BindingFlags.Static | BindingFlags.NonPublic),
      _ => null
    };
  }

  private static void Redirect_PsPlay(ParticleSystem ps)
  {
    PsIsPlaying[ps] = true;
    PsPlayCounts[ps] = PsPlayCounts.TryGetValue(ps, out var count) ? count + 1 : 1;
  }

  private static bool Redirect_PsGetIsPlaying(ParticleSystem ps) => PsIsPlaying.TryGetValue(ps, out var playing) && playing;
  private static float Redirect_PsGetTotalTime(ParticleSystem ps) => PsTotalTime.TryGetValue(ps, out var t) ? t : 0f;

  private static void Redirect_AudioPlay(object src)
  {
    AudioIsPlaying[src] = true;
    AudioPlayCounts[src] = AudioPlayCounts.TryGetValue(src, out var count) ? count + 1 : 1;
  }

  private static bool Redirect_AudioGetIsPlaying(object src) => AudioIsPlaying.TryGetValue(src, out var playing) && playing;
  private static float Redirect_AudioGetVolume(object src) => AudioVolumes.TryGetValue(src, out var v) ? v : 1f;
  private static void Redirect_AudioSetVolume(object src, float value) => AudioVolumes[src] = value;
  private static object? Redirect_AudioGetClip(object src) => AudioClips.TryGetValue(src, out var c) ? c : null;
  private static float Redirect_ClipGetLength(object clip) => ClipLengths.TryGetValue(clip, out var len) ? len : 0f;

  private static bool ParticleSystem_Play(ParticleSystem __instance)
  {
    PsIsPlaying[__instance] = true;
    PsPlayCounts[__instance] = PsPlayCounts.TryGetValue(__instance, out var count) ? count + 1 : 1;
    return false;
  }

  private static bool ParticleSystem_get_isPlaying(ParticleSystem __instance, ref bool __result)
  {
    __result = PsIsPlaying.TryGetValue(__instance, out var playing) && playing;
    return false;
  }

  private static bool ParticleSystem_get_totalTime(ParticleSystem __instance, ref float __result)
  {
    __result = PsTotalTime.TryGetValue(__instance, out var t) ? t : 0f;
    return false;
  }

  private static bool AudioSource_Play(object __instance)
  {
    AudioIsPlaying[__instance] = true;
    AudioPlayCounts[__instance] = AudioPlayCounts.TryGetValue(__instance, out var count) ? count + 1 : 1;
    return false;
  }

  private static bool AudioSource_get_isPlaying(object __instance, ref bool __result)
  {
    __result = AudioIsPlaying.TryGetValue(__instance, out var playing) && playing;
    return false;
  }

  private static bool AudioSource_get_volume(object __instance, ref float __result)
  {
    __result = AudioVolumes.TryGetValue(__instance, out var v) ? v : 1f;
    return false;
  }

  private static bool AudioSource_set_volume(object __instance, float value)
  {
    AudioVolumes[__instance] = value;
    return false;
  }

  private static bool AudioSource_get_clip(object __instance, ref object? __result)
  {
    AudioClips.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool AudioClip_get_length(object __instance, ref float __result)
  {
    __result = ClipLengths.TryGetValue(__instance, out var len) ? len : 0f;
    return false;
  }

  private static bool HitScheduler_AddDamageToQueue(Collider __0, Vector3 __1, Vector3 __2, Vector3 __3, float __4, bool __5)
  {
    QueuedDamages.Add((__0, __1, __2, __3, __4, __5));
    return false;
  }

  private sealed class BarrelRig
  {
    public GameObject Root = null!;
    public PowderBarrel Barrel = null!;
    public WearNTear? WearNTear;
    public GameObject Meshes = null!;
    public BoxCollider ExplosionCollider = null!;
    public Component AudioSource = null!;
    public object Clip = null!;
    public ParticleSystem ParticleSystem = null!;
  }

  private static readonly FieldInfo WearNTearHealthPctField =
    AccessTools.Field(typeof(WearNTear), "m_healthPercentage");

  private BarrelRig CreateBarrelRig(
    string name = "powder_barrel",
    Vector3 position = default,
    bool withWearNTear = true,
    float clipLength = 0.002f,
    float fxTotalTime = 0.002f)
  {
    var root = new GameObject(name);
    root.transform.position = position;

    WearNTear? wnt = null;
    if (withWearNTear)
    {
      wnt = root.AddComponent<WearNTear>();
      WearNTearHealthPctField.SetValue(wnt, 1f);
    }

    var explosionGo = new GameObject("explosion");
    explosionGo.transform.SetParent(root.transform, false);
    var audioSource = explosionGo.AddComponent(AudioSourceType);
    var clip = RuntimeHelpers.GetUninitializedObject(AudioClipType);
    AudioClips[audioSource] = clip;
    ClipLengths[clip] = clipLength;

    var fxGo = new GameObject("explosion_effect");
    fxGo.transform.SetParent(explosionGo.transform, false);
    var ps = fxGo.AddComponent<ParticleSystem>();
    PsTotalTime[ps] = fxTotalTime;

    var meshesGo = new GameObject("meshes");
    meshesGo.transform.SetParent(root.transform, false);

    var colGo = new GameObject(PowderBarrel.BarrelExplosionColliderName);
    colGo.transform.SetParent(root.transform, false);
    var boxCol = colGo.AddComponent<BoxCollider>();
    ColliderBoundsMap[boxCol] = new Bounds(position, Vector3.one);

    var barrel = root.AddComponent<PowderBarrel>();

    return new BarrelRig
    {
      Root = root,
      Barrel = barrel,
      WearNTear = wnt,
      Meshes = meshesGo,
      ExplosionCollider = boxCol,
      AudioSource = audioSource,
      Clip = clip,
      ParticleSystem = ps
    };
  }

  [Test]
  public void Lifecycle_AwakeStartOnEnableOnDisable_WiresWearNTearAndRecordsPlaceTime()
  {
    var rig = CreateBarrelRig(withWearNTear: true);

    Assert.That(rig.Barrel.wearNTear, Is.SameAs(rig.WearNTear));
    Assert.That(rig.WearNTear!.m_onDamaged, Is.Not.Null);

    _unity.StepFixedUpdate(0.5f);
    // Start() runs before FixedTime increments in StepFixedUpdate; check second barrel after fixedTime advances
    var rig2 = CreateBarrelRig("powder_barrel_2", withWearNTear: false);
    _unity.StepFixedUpdate(0.25f);
    Assert.That(PowderBarrel.LastBarrelPlaceTime, Is.EqualTo(0.5f).Within(1e-4f));
    Assert.That(rig2.Barrel.wearNTear, Is.Null);

    // Disable unsubscribes m_onDamaged
    rig.Root.SetActive(false);
    Assert.That(rig.WearNTear.m_onDamaged, Is.Null);

    // Re-enable resubscribes m_onDamaged
    rig.Root.SetActive(true);
    Assert.That(rig.WearNTear.m_onDamaged, Is.Not.Null);

    // OnDisable without WearNTear does not throw
    rig2.Root.SetActive(false);
  }

  [Test]
  public void OnExplodeDestroy_DestroysWearNTearWhenPresent_AndNoOpsWhenNull()
  {
    var rigWithWnt = CreateBarrelRig("with_wnt", withWearNTear: true);
    var rigWithoutWnt = CreateBarrelRig("without_wnt", withWearNTear: false);

    rigWithoutWnt.Barrel.OnExplodeDestroy();
    Assert.That(DestroyedWearNTears, Is.Empty);

    rigWithWnt.Barrel.OnExplodeDestroy();
    Assert.That(DestroyedWearNTears, Has.Count.EqualTo(1));
    Assert.That(DestroyedWearNTears[0], Is.SameAs(rigWithWnt.WearNTear));
  }

  [Test]
  public void OnWearNTearDamage_ExplodesOnlyAtOrBelow75PercentHealth_AndIgnoresWhenNullOrAlreadyRunning()
  {
    var rigNoWnt = CreateBarrelRig("no_wnt", withWearNTear: false);
    rigNoWnt.Barrel.OnWearNTearDamage();
    Assert.That(PsPlayCounts.ContainsKey(rigNoWnt.ParticleSystem), Is.False);

    var rig = CreateBarrelRig("damaged_barrel", withWearNTear: true);
    WearNTearHealthPctField.SetValue(rig.WearNTear!, 0.76f);
    rig.Barrel.OnWearNTearDamage();
    Assert.That(PsPlayCounts.ContainsKey(rig.ParticleSystem), Is.False);

    // Trigger at threshold 0.75f
    WearNTearHealthPctField.SetValue(rig.WearNTear!, 0.75f);
    rig.Barrel.OnWearNTearDamage();
    Assert.That(PsPlayCounts[rig.ParticleSystem], Is.EqualTo(1));

    // Calling OnWearNTearDamage or StartExplosion while already running does not restart explosion
    rig.Barrel.OnWearNTearDamage();
    rig.Barrel.StartExplosion();
    Assert.That(PsPlayCounts[rig.ParticleSystem], Is.EqualTo(1));
  }

  [Test]
  public void StartUpdateNearbyCannonsOnPlace_SchedulesInvokeAfterHalfSecond()
  {
    var rig = CreateBarrelRig();
    rig.Barrel.StartUpdateNearbyCannonsOnPlace();

    Assert.That(InvokedMethods, Has.Count.EqualTo(1));
    Assert.That(InvokedMethods[0].Target, Is.SameAs(rig.Barrel));
    Assert.That(InvokedMethods[0].MethodName, Is.EqualTo(nameof(PowderBarrel.UpdateNearbyCannonsOnPlace)));
    Assert.That(InvokedMethods[0].Time, Is.EqualTo(0.5f).Within(1e-5f));
  }

  [Test]
  public void UpdateNearbyCannonsOnPlace_SetsHasNearbyPowderBarrelOnMatchingParentCannon()
  {
    var cannonGo = new GameObject("cannon_parent");
    var otherGo = new GameObject("other_collider");
    var otherCol = otherGo.AddComponent<BoxCollider>();

    var unmatchedBarrelColGo = new GameObject(PowderBarrel.BarrelExplosionColliderName);
    var unmatchedBarrelCol = unmatchedBarrelColGo.AddComponent<BoxCollider>();

    var cannonComp = cannonGo.AddComponent<CannonController>();
    cannonComp.hasNearbyPowderBarrel = false;
    var matchingColGo = new GameObject(PowderBarrel.BarrelExplosionColliderName);
    matchingColGo.transform.SetParent(cannonGo.transform, false);
    var matchingCol = matchingColGo.AddComponent<BoxCollider>();

    _overlapSphereResult = new Collider[] { otherCol, unmatchedBarrelCol, matchingCol };

    var result = PowderBarrel.UpdateNearbyCannonsOnPlace(Vector3.zero, 5f);

    Assert.That(result, Is.Not.Null);
    Assert.That(cannonComp.hasNearbyPowderBarrel, Is.True);
  }

  [Test]
  public void FindNearbyBarrels_ReturnsOnlyBarrelsWithMatchingExplosionColliderName()
  {
    var rig1 = CreateBarrelRig("barrel_1", new Vector3(1f, 0f, 0f));
    var rig2 = CreateBarrelRig("barrel_2", new Vector3(2f, 0f, 0f));

    var nonBarrelColGo = new GameObject("some_wall");
    var nonBarrelCol = nonBarrelColGo.AddComponent<BoxCollider>();

    var orphanExplosionColGo = new GameObject(PowderBarrel.BarrelExplosionColliderName);
    var orphanExplosionCol = orphanExplosionColGo.AddComponent<BoxCollider>();

    _overlapSphereResult = new Collider[]
    {
      nonBarrelCol,
      rig1.ExplosionCollider,
      orphanExplosionCol,
      rig2.ExplosionCollider
    };

    var found = PowderBarrel.FindNearbyBarrels(Vector3.zero, 10f);

    Assert.That(found, Is.Not.Null);
    Assert.That(found!, Has.Count.EqualTo(2));
    Assert.That(found[0], Is.SameAs(rig1.Barrel));
    Assert.That(found[1], Is.SameAs(rig2.Barrel));
  }

  [Test]
  public void Explode_ImmediateHideMode_HidesMeshImmediatelyPlaysAudioAndDestroys()
  {
    var rig = CreateBarrelRig("immediate_hide", withWearNTear: true, clipLength: 0.001f, fxTotalTime: 0.001f);
    rig.Barrel.shouldHideBarrelMeshImmediatelyOnExplode = true;
    rig.Barrel.CanExplodeMultipleTimes = false;

    rig.Barrel.StartExplosion();

    Assert.That(PsPlayCounts[rig.ParticleSystem], Is.EqualTo(1));
    Assert.That(AudioPlayCounts[rig.AudioSource], Is.EqualTo(1));
    Assert.That(AudioVolumes[rig.AudioSource], Is.EqualTo(1f).Within(1e-4f));

    // Allow Stopwatch to exceed 0.25ms and 1ms
    Thread.Sleep(5);
    PsIsPlaying[rig.ParticleSystem] = false;
    AudioIsPlaying[rig.AudioSource] = false;

    for (var i = 0; i < 6; i++)
    {
      _unity.StepUpdate(0.02f);
    }

    Assert.That(rig.Meshes.activeSelf, Is.False);
    Assert.That(DestroyedWearNTears, Contains.Item(rig.WearNTear));
  }

  [Test]
  public void Explode_DelayedHideMode_FlattensMeshThenHidesHalfwayAndDestroys()
  {
    var rig = CreateBarrelRig("delayed_hide", withWearNTear: true, clipLength: 0.002f, fxTotalTime: 0.002f);
    rig.Barrel.shouldHideBarrelMeshImmediatelyOnExplode = false;
    rig.Barrel.CanExplodeMultipleTimes = false;

    // Mute audio to also cover the TryAcquirePlaySlot == false branch
    CannonAudioVolume.CannonVolume = 0f;

    rig.Barrel.StartExplosion();

    Assert.That(PsPlayCounts[rig.ParticleSystem], Is.EqualTo(1));
    Assert.That(AudioPlayCounts.ContainsKey(rig.AudioSource), Is.False);

    // Wait past destroyDeactivationDelayTimeInMs (0.25ms) and maxEffectsTimeInMs (2ms)
    Thread.Sleep(6);
    PsIsPlaying[rig.ParticleSystem] = false;

    for (var i = 0; i < 8; i++)
    {
      _unity.StepUpdate(0.02f);
    }

    Assert.That(rig.Meshes.transform.localScale, Is.EqualTo(new Vector3(1f, 0.1f, 1f)));
    Assert.That(rig.Meshes.activeSelf, Is.False);
    Assert.That(DestroyedWearNTears, Contains.Item(rig.WearNTear));
  }

  [Test]
  public void FindNearbyBarrelsToExplode_ChainsNearestBarrelFirst_DamagesNonBarrels_AndCleansExplodingSet()
  {
    var origin = CreateBarrelRig("origin", Vector3.zero, clipLength: 0.001f, fxTotalTime: 0.001f);
    var farBarrel = CreateBarrelRig("far", new Vector3(4f, 0f, 0f), clipLength: 0.001f, fxTotalTime: 0.001f);
    var nearBarrel = CreateBarrelRig("near", new Vector3(1.5f, 0f, 0f), clipLength: 0.001f, fxTotalTime: 0.001f);

    var wallGo = new GameObject("wood_wall");
    wallGo.transform.position = new Vector3(2f, 0f, 0f);
    var wallCol = wallGo.AddComponent<BoxCollider>();
    ColliderBoundsMap[wallCol] = new Bounds(wallGo.transform.position, Vector3.one);

    var hitColliders = new List<Collider>();
    // First test default OnHitCollider callback, then attach a recorder as well
    var defaultCallback = origin.Barrel.OnHitCollider;
    origin.Barrel.OnHitCollider = col =>
    {
      defaultCallback?.Invoke(col);
      hitColliders.Add(col);
    };

    // Put farBarrel before nearBarrel to verify distance sorting (near must explode first)
    _overlapSphereNonAllocResult = new Collider[]
    {
      farBarrel.ExplosionCollider,
      wallCol,
      nearBarrel.ExplosionCollider,
      nearBarrel.ExplosionCollider // duplicate should be skipped by ExplodingBarrels.Add
    };

    var loggedErrors = new List<string>();
    LoggerProvider.FallbackLogSink = (lvl, msg) => { if (lvl == LogLevel.Error) loggedErrors.Add(msg); };
    origin.Barrel.StartExplosion();

    // First FixedUpdate resumes WaitForFixedUpdate in FindNearbyBarrelsToExplode
    // Clear overlap results for chained barrels so they don't re-queue extra damage
    _unity.StepFixedUpdate(0.02f);
    _overlapSphereNonAllocResult = Array.Empty<Collider>();
    Assert.That(loggedErrors, Is.Empty, string.Join(" | ", loggedErrors));

    // Non-barrel collider received AOE damage and OnHitCollider callback
    Assert.That(QueuedDamages, Has.Count.EqualTo(1));
    Assert.That(QueuedDamages[0].Col, Is.SameAs(wallCol));
    Assert.That(QueuedDamages[0].Force, Is.EqualTo(90f));
    Assert.That(QueuedDamages[0].IsExplosion, Is.True);
    Assert.That(hitColliders, Is.EqualTo(new[] { wallCol }));

    // Near barrel exploded immediately; far barrel is waiting for BarrelExplosionChainDelay (0.05s)
    Assert.That(PowderBarrel.ExplodingBarrels, Contains.Item(nearBarrel.Barrel), $"ExplodingBarrels count={PowderBarrel.ExplodingBarrels.Count}, PsPlayCounts={PsPlayCounts.Count}");
    Assert.That(PsPlayCounts.TryGetValue(nearBarrel.ParticleSystem, out var nearPlays) ? nearPlays : 0, Is.EqualTo(1), $"nearPlays={nearPlays}, farPlays={(PsPlayCounts.TryGetValue(farBarrel.ParticleSystem, out var fp) ? fp : 0)}, originPlays={(PsPlayCounts.TryGetValue(origin.ParticleSystem, out var op) ? op : 0)}");
    Assert.That(PsPlayCounts.TryGetValue(farBarrel.ParticleSystem, out var farPlays) ? farPlays : 0, Is.EqualTo(0));
    Assert.That(PowderBarrel.ExplodingBarrels, Contains.Item(nearBarrel.Barrel));
    Assert.That(PowderBarrel.ExplodingBarrels, Contains.Item(farBarrel.Barrel));

    // Advance past chain delay for both barrels
    _audioTime += 10f;
    _unity.StepUpdate(0.06f);
    _unity.StepUpdate(0.06f);
    Assert.That(PsPlayCounts.TryGetValue(farBarrel.ParticleSystem, out farPlays) ? farPlays : 0, Is.EqualTo(1));

    _unity.StepUpdate(0.06f);
    _unity.StepUpdate(0.06f);
    Assert.That(PowderBarrel.ExplodingBarrels, Is.Empty);
  }

  [Test]
  public void FindNearbyBarrelsToExplode_ExitsImmediatelyWhenInactive()
  {
    var rig = CreateBarrelRig("inactive_barrel");
    rig.Root.SetActive(false);

    var method = typeof(PowderBarrel).GetMethod("FindNearbyBarrelsToExplode", BindingFlags.Instance | BindingFlags.NonPublic);
    Assert.That(method, Is.Not.Null);
    var enumerator = (System.Collections.IEnumerator)method!.Invoke(rig.Barrel, null)!;
    Assert.That(enumerator.MoveNext(), Is.False);
  }
}
