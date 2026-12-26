using System.Collections.Generic;
using Eldritch.Core;
using Eldritch.Core.Abilities;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;

namespace Eldritch.Tests.Core;

[TestFixture]
[NonParallelizable]
public class CamouflageAbilityTests
{
  private sealed class DummyHost : MonoBehaviour
  {
  }

  private static readonly Dictionary<Renderer, Material[]> RendererMaterials = new();

  private EldritchCoreTestScope _scope = null!;

  [SetUp]
  public void SetUp()
  {
    RendererMaterials.Clear();
    _scope = new EldritchCoreTestScope("zolantris.eldritch.tests.core.camouflage");

    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAnimationController), "Awake"), prefix: new HarmonyMethod(typeof(CamouflageAbilityTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAnimationController), "OnEnable"), prefix: new HarmonyMethod(typeof(CamouflageAbilityTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAnimationController), "LateUpdate"), prefix: new HarmonyMethod(typeof(CamouflageAbilityTests), nameof(Skip)));

    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.materials)),
      new HarmonyMethod(typeof(CamouflageAbilityTests), nameof(GetMaterials)));
    _scope.PatchStrip(
      AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.materials)),
      new HarmonyMethod(typeof(CamouflageAbilityTests), nameof(SetMaterials)));
  }

  [TearDown]
  public void TearDown()
  {
    RendererMaterials.Clear();
    _scope.Dispose();
  }

  private (CamouflageAbility Ability, SkinnedMeshRenderer Smr, Material Body, Material Head, Material Camo) CreateRig(
    float duration = 0.1f,
    float cooldown = 0.2f,
    bool withRenderer = true,
    bool withCamoMat = true,
    int matCount = 2)
  {
    var go = new GameObject("xeno_camo");
    var host = go.AddComponent<DummyHost>();
    var anim = go.AddComponent<XenoAnimationController>();

    var body = EldritchCoreTestScope.CreateUninitialized<Material>();
    var head = EldritchCoreTestScope.CreateUninitialized<Material>();
    var camo = EldritchCoreTestScope.CreateUninitialized<Material>();
    EldritchCoreTestScope.MarkNativeAlive(body);
    EldritchCoreTestScope.MarkNativeAlive(head);
    EldritchCoreTestScope.MarkNativeAlive(camo);

    SkinnedMeshRenderer? smr = null;
    if (withRenderer)
    {
      smr = go.AddComponent<SkinnedMeshRenderer>();
      var mats = new Material[matCount];
      if (matCount > 0) mats[0] = body;
      if (matCount > 1) mats[1] = head;
      for (var i = 2; i < matCount; i++)
      {
        var extra = EldritchCoreTestScope.CreateUninitialized<Material>();
        EldritchCoreTestScope.MarkNativeAlive(extra);
        mats[i] = extra;
      }
      RendererMaterials[smr] = mats;
      anim.xenoSkinnedMeshRenderer = smr;
    }

    var config = new CamouflageAbilityConfig { duration = duration, cooldown = cooldown };
    var ability = new CamouflageAbility(host, config, withCamoMat ? camo : null!, anim);
    return (ability, smr!, body, head, camo);
  }

  [Test]
  public void Activate_SwapsBothMaterialsAndRestoresAfterDuration()
  {
    var (ability, smr, body, head, camo) = CreateRig(duration: 0.06f, cooldown: 0.12f);

    Assert.That(ability.IsActive, Is.False);

    ability.Activate();

    Assert.That(ability.IsActive, Is.True);
    Assert.That(smr.materials, Is.EqualTo(new[] { camo, camo }));

    // Re-activating while coroutine is running should be ignored (first synchronous step already consumed 0.02s).
    ability.Activate();
    Assert.That(EldritchCoreTestScope.GetField<float>(ability, "currentDuration"), Is.EqualTo(0.04f).Within(1e-5f));

    // Tick through duration (0.06s total; 0.02s consumed synchronously on Start).
    // Step 1: 0.04 -> 0.02 (still active). Step 2: 0.02 -> 0.00 (yields before OnDeactivate).
    // Step 3: exits loop and calls OnDeactivate(), restoring original materials.
    _scope.Unity.StepFixedUpdate(0.02f);
    Assert.That(ability.IsActive, Is.True);
    _scope.Unity.StepFixedUpdate(0.02f);
    Assert.That(ability.IsActive, Is.False);
    _scope.Unity.StepFixedUpdate(0.02f);

    // Duration expired -> materials restored, still on cooldown
    Assert.That(ability.IsActive, Is.False);
    Assert.That(smr.materials, Is.EqualTo(new[] { body, head }));
    Assert.That(EldritchCoreTestScope.GetField<float>(ability, "currentCooldown"), Is.GreaterThan(0f));

    // Finish cooldown ticks
    for (var i = 0; i < 6; i++)
    {
      _scope.Unity.StepFixedUpdate(0.02f);
    }
    Assert.That(EldritchCoreTestScope.GetField<float>(ability, "currentCooldown"), Is.EqualTo(0f));
  }

  [Test]
  public void Deactivate_WhileRunning_ClearsDurationAndRestoresMaterialsWithoutClearingCooldown()
  {
    var (ability, smr, body, head, camo) = CreateRig(duration: 0.2f, cooldown: 0.5f);

    ability.Activate();
    Assert.That(smr.materials, Is.EqualTo(new[] { camo, camo }));

    ability.Deactivate();

    Assert.That(ability.IsActive, Is.False);
    Assert.That(smr.materials, Is.EqualTo(new[] { body, head }));
    Assert.That(EldritchCoreTestScope.GetField<float>(ability, "currentCooldown"), Is.GreaterThan(0f));

    // Complete cooldown exit (note: CamouflageAbility decrements without clamping to 0)
    _scope.Unity.StepFixedUpdate(0.6f);
    Assert.That(EldritchCoreTestScope.GetField<float>(ability, "currentCooldown"), Is.LessThanOrEqualTo(0f));
  }

  [Test]
  public void Deactivate_WhenNotRunning_ResetsCooldownAndHandlesRepeatedCall()
  {
    var (ability, _, _, _, _) = CreateRig();
    EldritchCoreTestScope.SetField(ability, "currentCooldown", 4f);
    EldritchCoreTestScope.SetField(ability, "currentDuration", 2f);

    ability.Deactivate();

    Assert.That(ability.IsActive, Is.False);
    Assert.That(EldritchCoreTestScope.GetField<float>(ability, "currentCooldown"), Is.EqualTo(0f));
  }

  [Test]
  public void Activate_WithNullRenderer_RunsTimerWithoutThrowing()
  {
    var (ability, _, _, _, _) = CreateRig(duration: 0.04f, cooldown: 0.08f, withRenderer: false);

    Assert.DoesNotThrow(() => ability.Activate());
    Assert.That(ability.IsActive, Is.True);

    _scope.Unity.StepFixedUpdate(0.05f);
    Assert.That(ability.IsActive, Is.False);
    _scope.Unity.StepFixedUpdate(0.05f);
    Assert.That(EldritchCoreTestScope.GetField<float>(ability, "currentCooldown"), Is.LessThanOrEqualTo(0f));
  }

  [Test]
  public void Activate_WithNullCamouflageMaterial_LeavesMaterialsUnchanged()
  {
    var (ability, smr, body, head, _) = CreateRig(duration: 0.04f, cooldown: 0.08f, withCamoMat: false);

    ability.Activate();
    Assert.That(smr.materials, Is.EqualTo(new[] { body, head }));

    ability.Deactivate();
    Assert.That(smr.materials, Is.EqualTo(new[] { body, head }));
  }

  [Test]
  public void Activate_ThenReActivate_ReusesCachedBodyAndHeadMaterials()
  {
    var (ability, smr, body, head, camo) = CreateRig(duration: 0.02f, cooldown: 0.02f);

    ability.Activate();
    _scope.Unity.StepFixedUpdate(0.03f);
    Assert.That(smr.materials, Is.EqualTo(new[] { body, head }));

    ability.Activate();
    Assert.That(smr.materials, Is.EqualTo(new[] { camo, camo }));
    _scope.Unity.StepFixedUpdate(0.03f);
    Assert.That(smr.materials, Is.EqualTo(new[] { body, head }));
  }

  private static bool Skip() => false;

  private static bool GetMaterials(Renderer __instance, ref Material[] __result)
  {
    __result = RendererMaterials.TryGetValue(__instance, out var mats)
      ? (Material[])mats.Clone()
      : new Material[0];
    return false;
  }

  private static bool SetMaterials(Renderer __instance, Material[] value)
  {
    RendererMaterials[__instance] = value != null ? (Material[])value.Clone() : new Material[0];
    return false;
  }
}
