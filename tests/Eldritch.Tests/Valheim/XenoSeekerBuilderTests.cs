using System;
using System.Collections.Generic;
using Eldritch.Core;
using Eldritch.Valheim;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;

namespace Eldritch.Tests.Valheim;

[TestFixture]
[NonParallelizable]
public class XenoSeekerBuilderTests
{
  private static readonly Dictionary<CapsuleCollider, Vector3> CapsuleCenters = new();
  private static readonly Dictionary<CapsuleCollider, float> CapsuleRadii = new();
  private static readonly Dictionary<CapsuleCollider, float> CapsuleHeights = new();
  private static int _rebindCalls;
  private static int _updateCalls;

  private EldritchValheimTestScope _scope = null!;
  private Type _animatorType = null!;

  [SetUp]
  public void SetUp()
  {
    CapsuleCenters.Clear();
    CapsuleRadii.Clear();
    CapsuleHeights.Clear();
    _rebindCalls = 0;
    _updateCalls = 0;

    _scope = new EldritchValheimTestScope("zolantris.eldritch.tests.builder");
    _scope.BindFreshXenoConfig();
    _animatorType = EldritchValheimTestScope.AnimatorType;

    _scope.PatchStrip(
      AccessTools.Method(_animatorType, "Rebind", Type.EmptyTypes),
      new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(PatchRebind)));
    _scope.PatchStrip(
      AccessTools.Method(_animatorType, "Update", new[] { typeof(float) }),
      new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(PatchUpdate)));
    _scope.PatchStrip(
      AccessTools.PropertySetter(_animatorType, "cullingMode"),
      new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(Skip)));
    _scope.PatchStrip(
      AccessTools.PropertySetter(typeof(CapsuleCollider), nameof(CapsuleCollider.center)),
      new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(SetCapsuleCenter)));
    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(CapsuleCollider), nameof(CapsuleCollider.center)),
      new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(GetCapsuleCenter)));
    _scope.PatchStrip(
      AccessTools.PropertySetter(typeof(CapsuleCollider), nameof(CapsuleCollider.radius)),
      new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(SetCapsuleRadius)));
    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(CapsuleCollider), nameof(CapsuleCollider.radius)),
      new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(GetCapsuleRadius)));
    _scope.PatchStrip(
      AccessTools.PropertySetter(typeof(CapsuleCollider), nameof(CapsuleCollider.height)),
      new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(SetCapsuleHeight)));
    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(CapsuleCollider), nameof(CapsuleCollider.height)),
      new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(GetCapsuleHeight)));
    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.includeLayers)),
      new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(GetEmptyLayerMask)));

    // Keep Valheim / Eldritch.Core MonoBehaviour lifecycle hooks from touching external subsystems.
    _scope.Harmony.Patch(AccessTools.Method(typeof(ZNetView), "Awake"), prefix: new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), "Awake"), prefix: new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), "OnEnable"), prefix: new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(ZSyncTransform), "Awake"), prefix: new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(ZSyncAnimation), "Awake"), prefix: new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(MonsterAI), "Awake"), prefix: new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(BaseAI), "OnEnable"), prefix: new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(CharacterAnimEvent), "Awake"), prefix: new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDrone_MonsterAI), nameof(XenoDrone_MonsterAI.SetupXeno)), prefix: new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneAI), "Awake"), prefix: new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneAI), "OnEnable"), prefix: new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAIMovementController), nameof(XenoAIMovementController.Awake)), prefix: new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(AbilityManager), "Awake"), prefix: new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(AbilityManager), "OnEnable"), prefix: new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAudioController), "Awake"), prefix: new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAudioController), "OnEnable"), prefix: new HarmonyMethod(typeof(XenoSeekerBuilderTests), nameof(Skip)));
  }

  [TearDown]
  public void TearDown()
  {
    _scope.Dispose();
  }

  [Test]
  public void BuildXenoFromSeeker_NullInputs_ReturnsFalse()
  {
    var go = new GameObject("go");
    Assert.That(XenoFromSeekerBuilder.BuildXenoFromSeeker(null!, go, go), Is.False);
    Assert.That(XenoFromSeekerBuilder.BuildXenoFromSeeker(go, null!, go), Is.False);
    Assert.That(XenoFromSeekerBuilder.BuildXenoFromSeeker(go, go, null!), Is.False);
  }

  [Test]
  public void BuildXenoFromSeeker_VisualWithoutAnimator_ReturnsFalseAndAddsDefaultCapsule()
  {
    var seeker = new GameObject("seeker");
    var visualNoAnim = new GameObject("visual_no_anim");
    var template = new GameObject("template");

    var ok = XenoFromSeekerBuilder.BuildXenoFromSeeker(seeker, visualNoAnim, template);

    Assert.That(ok, Is.False);
    var cap = seeker.GetComponent<CapsuleCollider>();
    Assert.That(cap != null, Is.True);
    Assert.That(cap.center, Is.EqualTo(new Vector3(0f, 1.5f, 0f)));
    Assert.That(cap.radius, Is.EqualTo(0.7f).Within(1e-5f));
    Assert.That(cap.height, Is.EqualTo(3.0f).Within(1e-5f));
  }

  [Test]
  public void BuildXenoFromSeeker_WithSourceAIAndTemplateApis_MigratesAndGraftsComponents()
  {
    var seeker = new GameObject("seeker");
    seeker.AddComponent<CapsuleCollider>();
    var srcAI = seeker.AddComponent<MonsterAI>();
    srcAI.m_viewRange = 77f;
    srcAI.m_alertRange = 22f;

    var visual = new GameObject("xeno_visual");
    visual.AddComponent(_animatorType);

    var template = new GameObject("template");
    template.AddComponent<CapsuleCollider>();
    var tplDroneAI = template.AddComponent<XenoDroneAI>();
    tplDroneAI.MaxHealth = 555f;
    var tplMove = template.AddComponent<XenoAIMovementController>();
    tplMove.closeMoveSpeed = 12.5f;
    var tplAbility = template.AddComponent<AbilityManager>();
    var tplAudio = template.AddComponent<XenoAudioController>();
    tplAudio.voiceVolume = 0.42f;
    Assert.That(tplAbility != null, Is.True);

    var ok = XenoFromSeekerBuilder.BuildXenoFromSeeker(seeker, visual, template);

    Assert.That(ok, Is.True);
    Assert.That(seeker.GetComponent<ZNetView>() != null, Is.True);
    Assert.That(seeker.GetComponent<Character>() != null, Is.True);
    Assert.That(seeker.GetComponent<ZSyncTransform>() != null, Is.True);
    Assert.That(seeker.GetComponent<ZSyncAnimation>() != null, Is.True);

    var xenoAI = seeker.GetComponent<XenoDrone_MonsterAI>();
    Assert.That(xenoAI != null, Is.True);
    Assert.That(xenoAI.m_viewRange, Is.EqualTo(77f));
    Assert.That(xenoAI.m_alertRange, Is.EqualTo(22f));
    Assert.That(EldritchValheimTestScope.GetField<Character>(xenoAI, "m_character"), Is.SameAs(seeker.GetComponent<Character>()));
    Assert.That(srcAI == null, Is.True);

    var graftedAI = seeker.GetComponent<XenoDroneAI>();
    var graftedMove = seeker.GetComponent<XenoAIMovementController>();
    var graftedAbility = seeker.GetComponent<AbilityManager>();
    var graftedAudio = seeker.GetComponent<XenoAudioController>();
    Assert.That(graftedAI != null && graftedAI.MaxHealth == 555f, Is.True);
    Assert.That(graftedMove != null && graftedMove.closeMoveSpeed == 12.5f, Is.True);
    Assert.That(graftedAbility != null, Is.True);
    Assert.That(graftedAudio != null && graftedAudio.voiceVolume == 0.42f, Is.True);

    var animEvent = seeker.GetComponentInChildren<CharacterAnimEvent>(true);
    Assert.That(animEvent != null, Is.True);
    Assert.That(EldritchValheimTestScope.GetField<ZNetView>(animEvent, "m_nview"), Is.SameAs(seeker.GetComponent<ZNetView>()));

    Assert.That(_rebindCalls, Is.GreaterThanOrEqualTo(2));
    Assert.That(_updateCalls, Is.GreaterThanOrEqualTo(2));
  }

  [Test]
  public void BuildXenoFromSeeker_WithoutSourceAIOrSeekerCapsule_TemplateHasCapsule_AddsCapsuleAndWiresCharacter()
  {
    var seeker = new GameObject("seeker_bare");
    var visual = new GameObject("xeno_visual");
    visual.AddComponent(_animatorType);

    var template = new GameObject("template_with_cap");
    template.AddComponent<CapsuleCollider>();

    var ok = XenoFromSeekerBuilder.BuildXenoFromSeeker(seeker, visual, template);

    Assert.That(ok, Is.True);
    Assert.That(seeker.GetComponent<CapsuleCollider>() != null, Is.True);
    var xenoAI = seeker.GetComponent<XenoDrone_MonsterAI>();
    Assert.That(xenoAI != null, Is.True);
    Assert.That(EldritchValheimTestScope.GetField<Character>(xenoAI, "m_character"), Is.SameAs(seeker.GetComponent<Character>()));
    Assert.That(seeker.GetComponent<XenoDroneAI>() != null, Is.True);
    Assert.That(seeker.GetComponent<XenoAIMovementController>() != null, Is.True);
    Assert.That(seeker.GetComponent<AbilityManager>() != null, Is.True);
    Assert.That(seeker.GetComponent<XenoAudioController>() != null, Is.True);
  }

  private static bool Skip() => false;

  private static bool PatchRebind()
  {
    _rebindCalls++;
    return false;
  }

  private static bool PatchUpdate()
  {
    _updateCalls++;
    return false;
  }

  private static bool GetEmptyLayerMask(ref LayerMask __result)
  {
    __result = default;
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
