using System.Linq;
using System.Reflection;
using Eldritch.Valheim;
using HarmonyLib;
using NUnit.Framework;

namespace Eldritch.Tests.Valheim;

[TestFixture]
[NonParallelizable]
public class PatchControllerTests
{
  private const string TestHarmonyGuid = "zolantris.eldritch.tests.patchcontroller";

  [SetUp]
  public void SetUp()
  {
    EldritchValheimTestScope.ResetPatchController();
  }

  [TearDown]
  public void TearDown()
  {
    EldritchValheimTestScope.ResetPatchController();
  }

  [Test]
  public void UnpatchSelf_WhenNeverApplied_DoesNotThrow()
  {
    Assert.DoesNotThrow(PatchController.UnpatchSelf);
  }

  [Test]
  public void ApplyAndUnpatchSelf_RegistersAndRemovesCharacterAndHumanoidPatches()
  {
    var charAwake = AccessTools.Method(typeof(Character), "Awake");
    var charSetLevel = AccessTools.Method(typeof(Character), nameof(Character.SetLevel));
    var humanoidStartAttack = AccessTools.Method(typeof(Humanoid), nameof(Humanoid.StartAttack));

    PatchController.Apply(TestHarmonyGuid);

    Assert.That(HasOwner(charAwake, TestHarmonyGuid), Is.True);
    Assert.That(HasOwner(charSetLevel, TestHarmonyGuid), Is.True);
    Assert.That(HasOwner(humanoidStartAttack, TestHarmonyGuid), Is.True);

    PatchController.UnpatchSelf();

    Assert.That(HasOwner(charAwake, TestHarmonyGuid), Is.False);
    Assert.That(HasOwner(charSetLevel, TestHarmonyGuid), Is.False);
    Assert.That(HasOwner(humanoidStartAttack, TestHarmonyGuid), Is.False);
  }

  private static bool HasOwner(MethodBase method, string ownerId)
  {
    var info = Harmony.GetPatchInfo(method);
    if (info == null) return false;
    return info.Owners.Contains(ownerId);
  }
}
