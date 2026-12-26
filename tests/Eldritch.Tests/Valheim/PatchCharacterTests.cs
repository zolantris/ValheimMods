using Eldritch.Core;
using Eldritch.Valheim;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;

namespace Eldritch.Tests.Valheim;

[TestFixture]
[NonParallelizable]
public class PatchCharacterTests
{
  private EldritchValheimTestScope _scope = null!;

  [SetUp]
  public void SetUp()
  {
    _scope = new EldritchValheimTestScope("zolantris.eldritch.tests.patchcharacter");
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), "Awake"), prefix: new HarmonyMethod(typeof(PatchCharacterTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(Character), "OnEnable"), prefix: new HarmonyMethod(typeof(PatchCharacterTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAnimationController), "Awake"), prefix: new HarmonyMethod(typeof(PatchCharacterTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAnimationController), "OnEnable"), prefix: new HarmonyMethod(typeof(PatchCharacterTests), nameof(Skip)));
  }

  [TearDown]
  public void TearDown()
  {
    _scope.Dispose();
  }

  [Test]
  public void AwakePostfix_NullInstance_DoesNotThrow()
  {
    Assert.DoesNotThrow(() => Patch_Character.Patch_Character_SetLevel_NoScaleForXeno_Awake(null!));
  }

  [Test]
  public void SetLevelPostfix_NullInstance_DoesNotThrow()
  {
    Assert.DoesNotThrow(() => Patch_Character.Patch_Character_SetLevel_NoScaleForXeno(null!));
  }

  [Test]
  public void AwakeAndSetLevelPostfixes_NonXeno_PreservesScale()
  {
    var go = new GameObject("Boar");
    var ch = go.AddComponent<Character>();
    var scaled = new Vector3(1.4f, 1.4f, 1.4f);
    go.transform.localScale = scaled;

    Patch_Character.Patch_Character_SetLevel_NoScaleForXeno_Awake(ch);
    Assert.That(go.transform.localScale, Is.EqualTo(scaled));

    Patch_Character.Patch_Character_SetLevel_NoScaleForXeno(ch);
    Assert.That(go.transform.localScale, Is.EqualTo(scaled));
  }

  [Test]
  public void AwakeAndSetLevelPostfixes_XenoByComponent_ResetsScaleToOne()
  {
    var go = new GameObject("CustomCreature");
    var ch = go.AddComponent<Character>();
    go.AddComponent<XenoAnimationController>();

    go.transform.localScale = new Vector3(2.2f, 2.2f, 2.2f);
    Patch_Character.Patch_Character_SetLevel_NoScaleForXeno_Awake(ch);
    Assert.That(go.transform.localScale, Is.EqualTo(Vector3.one));

    go.transform.localScale = new Vector3(1.8f, 1.8f, 1.8f);
    Patch_Character.Patch_Character_SetLevel_NoScaleForXeno(ch);
    Assert.That(go.transform.localScale, Is.EqualTo(Vector3.one));
  }

  [TestCase("Eldritch_XenoAdult_Creature(Clone)")]
  [TestCase("eldritch_xeno_variant")]
  [TestCase("xenomorph-drone-v1(Clone)")]
  public void AwakeAndSetLevelPostfixes_XenoByName_ResetsScaleToOne(string name)
  {
    var go = new GameObject(name);
    var ch = go.AddComponent<Character>();

    go.transform.localScale = new Vector3(1.6f, 1.6f, 1.6f);
    Patch_Character.Patch_Character_SetLevel_NoScaleForXeno_Awake(ch);
    Assert.That(go.transform.localScale, Is.EqualTo(Vector3.one));

    go.transform.localScale = new Vector3(1.9f, 1.9f, 1.9f);
    Patch_Character.Patch_Character_SetLevel_NoScaleForXeno(ch);
    Assert.That(go.transform.localScale, Is.EqualTo(Vector3.one));
  }

  private static bool Skip() => false;
}
