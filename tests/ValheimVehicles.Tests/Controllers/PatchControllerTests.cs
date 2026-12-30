using System;
using System.Collections.Generic;
using HarmonyLib;
using NUnit.Framework;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Patches;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Controllers;

[TestFixture]
[NonParallelizable]
public class PatchControllerTests
{
  private List<Type> _patchedTypes = null!;

  [SetUp]
  public void SetUp()
  {
    _patchedTypes = new List<Type>();
    HarmonyHelper.PatchAllOverride = (_, type) => _patchedTypes.Add(type);
  }

  [TearDown]
  public void TearDown()
  {
    HarmonyHelper.PatchAllOverride = null;
    PatchController.UnpatchSelf();
  }

  [Test]
  public void CorePatchTypes_ExcludesExtractedModulePatchesAndHasNoDuplicates()
  {
    Assert.That(PatchController.CorePatchTypes, Does.Not.Contain(typeof(RailNetwork_Patches)),
      "RailNetwork_Patches moved into VehicleRails.");
    Assert.That(PatchController.CorePatchTypes, Does.Not.Contain(typeof(HarnessFallDamagePatch)),
      "HarnessFallDamagePatch moved into VehicleTools.");
    Assert.That(PatchController.CorePatchTypes, Does.Not.Contain(typeof(WaterVolume_WaterPatches)),
      "Water patches moved into VehicleUnderwater.");
    Assert.That(PatchController.CorePatchTypes, Does.Not.Contain(typeof(GameCamera_WaterPatches)));
    Assert.That(PatchController.CorePatchTypes, Does.Not.Contain(typeof(Character_WaterPatches)));
    Assert.That(PatchController.CorePatchTypes, Does.Not.Contain(typeof(Fireplace_WaterPatches)));
    Assert.That(PatchController.CorePatchTypes, Does.Contain(typeof(ZSyncTransform_VehiclePatches)),
      "ZSyncTransform_VehiclePatches must be registered so remote players and creatures sync in vehicle-local space without visual jitter.");
    Assert.That(PatchController.CorePatchTypes, Does.Contain(typeof(RPCManager_Patches)));
    Assert.That(PatchController.CorePatchTypes, Does.Contain(typeof(ZNet_WorldSession_Patches)));
#if DEBUG
    Assert.That(PatchController.CorePatchTypes, Does.Not.Contain(typeof(VehicleRails.Patches.RailJitterDebugMarkerPatches)));
#endif

    var seen = new HashSet<Type>();
    foreach (var patchType in PatchController.CorePatchTypes)
    {
      Assert.That(seen.Add(patchType), Is.True, $"Duplicate patch type detected in CorePatchTypes: {patchType.Name}");
    }
  }

  [Test]
  public void ApplyCorePatches_InvokesHarmonyHelperForEveryCorePatchType()
  {
    PatchController.ApplyCorePatches(null!);

    Assert.That(_patchedTypes, Is.EqualTo(PatchController.CorePatchTypes));
    Assert.That(_patchedTypes, Does.Not.Contain(typeof(RailNetwork_Patches)));
  }

  private static int DummyTarget() => 1;
  private static bool DummyPrefix(ref int __result)
  {
    __result = 42;
    return false;
  }

  [Test]
  public void UnpatchSelf_WhenNotApplied_DoesNotThrow()
  {
    Assert.DoesNotThrow(PatchController.UnpatchSelf);
  }

  [Test]
  public void UnpatchSelf_WhenHarmonyInstanceExists_UnpatchesTrackedMethods()
  {
    var harmonyField = typeof(PatchController).GetField("_harmonyInstance",
      System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
    var harmony = new Harmony("com.valheimvehicles.tests.patchcontroller.unpatch");
    var target = typeof(PatchControllerTests).GetMethod(nameof(DummyTarget),
      System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
    var prefix = typeof(PatchControllerTests).GetMethod(nameof(DummyPrefix),
      System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;

    try
    {
      harmony.Patch(target, prefix: new HarmonyMethod(prefix));
      Assert.That(DummyTarget(), Is.EqualTo(42));

      harmonyField.SetValue(null, harmony);
      PatchController.UnpatchSelf();

      Assert.That(DummyTarget(), Is.EqualTo(1));
    }
    finally
    {
      harmony.UnpatchAll(harmony.Id);
      harmonyField.SetValue(null, null);
    }
  }
}
