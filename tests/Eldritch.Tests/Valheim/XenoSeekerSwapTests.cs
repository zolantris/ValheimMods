using System;
using System.Collections.Generic;
using Eldritch.Valheim;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;

namespace Eldritch.Tests.Valheim;

[TestFixture]
[NonParallelizable]
public class XenoSeekerSwapTests
{
  private sealed class RefHolder : MonoBehaviour
  {
    public MonsterAI? targetAi;
  }

  private static readonly Dictionary<CapsuleCollider, Vector3> CapsuleCenters = new();
  private static readonly Dictionary<CapsuleCollider, float> CapsuleRadii = new();
  private static readonly Dictionary<CapsuleCollider, float> CapsuleHeights = new();
  private static int _animatorRebindCount;
  private static int _animatorUpdateCount;

  private EldritchValheimTestScope _scope = null!;
  private Type _animatorType = null!;

  [SetUp]
  public void SetUp()
  {
    CapsuleCenters.Clear();
    CapsuleRadii.Clear();
    CapsuleHeights.Clear();
    _animatorRebindCount = 0;
    _animatorUpdateCount = 0;

    _scope = new EldritchValheimTestScope("zolantris.eldritch.tests.swap");
    _animatorType = EldritchValheimTestScope.AnimatorType;

    _scope.PatchStrip(
      AccessTools.Method(_animatorType, "Rebind", Type.EmptyTypes),
      new HarmonyMethod(typeof(XenoSeekerSwapTests), nameof(PatchAnimatorRebind)));
    _scope.PatchStrip(
      AccessTools.Method(_animatorType, "Update", new[] { typeof(float) }),
      new HarmonyMethod(typeof(XenoSeekerSwapTests), nameof(PatchAnimatorUpdate)));
    _scope.PatchStrip(
      AccessTools.PropertySetter(typeof(CapsuleCollider), nameof(CapsuleCollider.center)),
      new HarmonyMethod(typeof(XenoSeekerSwapTests), nameof(SetCapsuleCenter)));
    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(CapsuleCollider), nameof(CapsuleCollider.center)),
      new HarmonyMethod(typeof(XenoSeekerSwapTests), nameof(GetCapsuleCenter)));
    _scope.PatchStrip(
      AccessTools.PropertySetter(typeof(CapsuleCollider), nameof(CapsuleCollider.radius)),
      new HarmonyMethod(typeof(XenoSeekerSwapTests), nameof(SetCapsuleRadius)));
    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(CapsuleCollider), nameof(CapsuleCollider.radius)),
      new HarmonyMethod(typeof(XenoSeekerSwapTests), nameof(GetCapsuleRadius)));
    _scope.PatchStrip(
      AccessTools.PropertySetter(typeof(CapsuleCollider), nameof(CapsuleCollider.height)),
      new HarmonyMethod(typeof(XenoSeekerSwapTests), nameof(SetCapsuleHeight)));
    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(CapsuleCollider), nameof(CapsuleCollider.height)),
      new HarmonyMethod(typeof(XenoSeekerSwapTests), nameof(GetCapsuleHeight)));

    // Keep ZNetView / Character / MonsterAI / CharacterAnimEvent from hitting Valheim singletons.
    _scope.Harmony.Patch(AccessTools.Method(typeof(ZNetView), "Awake"), prefix: new HarmonyMethod(typeof(XenoSeekerSwapTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), "Awake"), prefix: new HarmonyMethod(typeof(XenoSeekerSwapTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), "OnEnable"), prefix: new HarmonyMethod(typeof(XenoSeekerSwapTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(MonsterAI), "Awake"), prefix: new HarmonyMethod(typeof(XenoSeekerSwapTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(BaseAI), "OnEnable"), prefix: new HarmonyMethod(typeof(XenoSeekerSwapTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(CharacterAnimEvent), "Awake"), prefix: new HarmonyMethod(typeof(XenoSeekerSwapTests), nameof(Skip)));
  }

  [TearDown]
  public void TearDown()
  {
    _scope.Dispose();
  }

  [Test]
  public void SwapToXeno_NullArguments_ReturnsFalse()
  {
    var go = new GameObject("seeker");
    Assert.That(XenoSeekerSwap.SwapToXeno(null!, go), Is.False);
    Assert.That(XenoSeekerSwap.SwapToXeno(go, null!), Is.False);
    Assert.That(XenoSeekerSwap.SwapToXeno(null!, null!), Is.False);
  }

  [Test]
  public void SwapToXeno_MissingSourceMonsterAI_ReturnsFalseAndStillWiresAnimEvent()
  {
    var seeker = new GameObject("seeker");
    var visualPrefab = new GameObject("xeno_visual");
    visualPrefab.AddComponent(_animatorType);

    var ok = XenoSeekerSwap.SwapToXeno(seeker, visualPrefab);

    Assert.That(ok, Is.False);
    var character = seeker.GetComponent<Character>();
    var nview = seeker.GetComponent<ZNetView>();
    Assert.That(character != null, Is.True);
    Assert.That(nview != null, Is.True);
    Assert.That(_animatorRebindCount, Is.EqualTo(1));
    Assert.That(_animatorUpdateCount, Is.EqualTo(1));

    var animEvent = seeker.GetComponentInChildren<CharacterAnimEvent>(true);
    Assert.That(animEvent != null, Is.True);
    Assert.That(EldritchValheimTestScope.GetField<ZNetView>(animEvent, "m_nview"), Is.SameAs(nview));
  }

  [Test]
  public void SwapToXeno_MigratesMonsterAI_CopiesFields_RemapsRefs_AddsDefaultCapsule()
  {
    var seeker = new GameObject("seeker");
    var oldVisual = new GameObject("Visual");
    oldVisual.transform.SetParent(seeker.transform, false);

    var character = seeker.AddComponent<Character>();
    var nview = seeker.AddComponent<ZNetView>();
    var srcAI = seeker.AddComponent<MonsterAI>();
    srcAI.m_alertRange = 33f;
    srcAI.m_viewRange = 45f;

    var refHolder = seeker.AddComponent<RefHolder>();
    refHolder.targetAi = srcAI;

    var visualPrefab = new GameObject("xeno_visual");
    visualPrefab.AddComponent(_animatorType);

    var ok = XenoSeekerSwap.SwapToXeno(seeker, visualPrefab);

    Assert.That(ok, Is.True);

    var dstAI = seeker.GetComponent<Xeno_MonsterAI>();
    Assert.That(dstAI != null, Is.True);
    Assert.That(dstAI.m_alertRange, Is.EqualTo(33f));
    Assert.That(dstAI.m_viewRange, Is.EqualTo(45f));
    Assert.That(EldritchValheimTestScope.GetField<Character>(dstAI, "m_character"), Is.SameAs(character));
    Assert.That(refHolder.targetAi, Is.SameAs(dstAI));

    // Old MonsterAI removed immediately (only Xeno_MonsterAI remains).
    Assert.That(seeker.GetComponent<MonsterAI>(), Is.SameAs(dstAI));
    Assert.That(srcAI == null, Is.True);

    // Default capsule added.
    var cap = seeker.GetComponent<CapsuleCollider>();
    Assert.That(cap != null, Is.True);
    Assert.That(cap.center, Is.EqualTo(new Vector3(0f, 1.0f, 0f)));
    Assert.That(cap.radius, Is.EqualTo(0.45f).Within(1e-5f));
    Assert.That(cap.height, Is.EqualTo(2.0f).Within(1e-5f));

    var animEvent = seeker.GetComponentInChildren<CharacterAnimEvent>(true);
    Assert.That(animEvent != null, Is.True);
    Assert.That(EldritchValheimTestScope.GetField<ZNetView>(animEvent, "m_nview"), Is.SameAs(nview));
  }

  [Test]
  public void SwapToXeno_ExistingXenoAIAndCapsule_ReusesBoth()
  {
    var seeker = new GameObject("seeker");
    seeker.AddComponent<Character>();
    seeker.AddComponent<ZNetView>();
    var srcAI = seeker.AddComponent<MonsterAI>();
    var existingXenoAI = seeker.AddComponent<Xeno_MonsterAI>();
    var existingCap = seeker.AddComponent<CapsuleCollider>();
    existingCap.center = new Vector3(1f, 2f, 3f);
    existingCap.radius = 0.9f;
    existingCap.height = 4.0f;

    var visualPrefab = new GameObject("xeno_visual");
    visualPrefab.AddComponent(_animatorType);

    var ok = XenoSeekerSwap.SwapToXeno(seeker, visualPrefab);

    Assert.That(ok, Is.True);
    Assert.That(srcAI == null, Is.True);
    Assert.That(seeker.GetComponent<Xeno_MonsterAI>(), Is.SameAs(existingXenoAI));
    Assert.That(seeker.GetComponent<CapsuleCollider>(), Is.SameAs(existingCap));
    Assert.That(existingCap.center, Is.EqualTo(new Vector3(1f, 2f, 3f)));
    Assert.That(existingCap.radius, Is.EqualTo(0.9f).Within(1e-5f));
    Assert.That(existingCap.height, Is.EqualTo(4.0f).Within(1e-5f));
  }

  private static bool Skip() => false;

  private static bool PatchAnimatorRebind()
  {
    _animatorRebindCount++;
    return false;
  }

  private static bool PatchAnimatorUpdate()
  {
    _animatorUpdateCount++;
    return false;
  }

  private static bool SetCapsuleCenter(CapsuleCollider __instance, Vector3 value)
  {
    CapsuleCenters[__instance] = value;
    return false;
  }

  private static bool GetCapsuleCenter(CapsuleCollider __instance, ref Vector3 __result)
  {
    __result = CapsuleCenters.TryGetValue(__instance, out var v) ? v : Vector3.zero;
    return false;
  }

  private static bool SetCapsuleRadius(CapsuleCollider __instance, float value)
  {
    CapsuleRadii[__instance] = value;
    return false;
  }

  private static bool GetCapsuleRadius(CapsuleCollider __instance, ref float __result)
  {
    __result = CapsuleRadii.TryGetValue(__instance, out var v) ? v : 0f;
    return false;
  }

  private static bool SetCapsuleHeight(CapsuleCollider __instance, float value)
  {
    CapsuleHeights[__instance] = value;
    return false;
  }

  private static bool GetCapsuleHeight(CapsuleCollider __instance, ref float __result)
  {
    __result = CapsuleHeights.TryGetValue(__instance, out var v) ? v : 0f;
    return false;
  }
}
