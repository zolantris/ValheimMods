using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Shared;

[TestFixture]
public class SharedPureUtilitiesTests
{
  private string _tempDir = null!;

  [SetUp]
  public void SetUp()
  {
    _tempDir = Path.Combine(Path.GetTempPath(), "vv-shared-pure-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(_tempDir);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_tempDir))
      Directory.Delete(_tempDir, true);
  }

  // -------------------- JointPose --------------------

  [Test]
  public void JointPose_StoresValues_AndFormatsToString()
  {
    var pos = new Vector3(1.5f, -2f, 3.25f);
    var rot = new Quaternion(0.1f, 0.2f, 0.3f, 0.9f);
    var pose = new JointPose(pos, rot);

    Assert.That(pose.Position, Is.EqualTo(pos));
    Assert.That(pose.Rotation, Is.EqualTo(rot));
    Assert.That(pose.transform, Is.Null);

    var str = pose.ToString();
    Assert.That(str, Does.StartWith("new JointPose(new Vector3("));
    Assert.That(str, Does.Contain("1.5f"));
    Assert.That(str, Does.Contain("-2f"));
    Assert.That(str, Does.Contain("3.25f"));
    Assert.That(str, Does.Contain("0.9f"));
  }

  // -------------------- JointPoseDumpUtility --------------------

  [Test]
  public void ComputeDeltaPose_ReturnsOnlyChangedOrAddedJoints()
  {
    var basePose = new Dictionary<string, JointPose>
    {
      ["SameBone"] = new JointPose(new Vector3(1f, 2f, 3f), Quaternion.identity),
      ["PosMovedBone"] = new JointPose(new Vector3(0f, 0f, 0f), Quaternion.identity),
      ["RotMovedBone"] = new JointPose(new Vector3(0f, 0f, 0f), Quaternion.identity),
      ["WithinEpsilonBone"] = new JointPose(new Vector3(0f, 0f, 0f), Quaternion.identity)
    };

    var otherPose = new Dictionary<string, JointPose>
    {
      ["SameBone"] = new JointPose(new Vector3(1f, 2f, 3f), Quaternion.identity),
      ["PosMovedBone"] = new JointPose(new Vector3(0.5f, 0f, 0f), Quaternion.identity),
      ["RotMovedBone"] = new JointPose(new Vector3(0f, 0f, 0f), new Quaternion(0f, 0.38268343f, 0f, 0.92387953f)),
      ["WithinEpsilonBone"] = new JointPose(new Vector3(0.001f, 0f, 0f), Quaternion.identity),
      ["NewBone"] = new JointPose(new Vector3(5f, 6f, 7f), Quaternion.identity)
    };

    var delta = JointPoseDumpUtility.ComputeDeltaPose(basePose, otherPose, positionEpsilon: 0.01f, rotationEpsilon: 0.5f);

    Assert.That(delta.Keys, Is.EquivalentTo(new[] { "PosMovedBone", "RotMovedBone", "NewBone" }));
    Assert.That(delta["PosMovedBone"].Position, Is.EqualTo(new Vector3(0.5f, 0f, 0f)));
    Assert.That(delta["NewBone"].Position, Is.EqualTo(new Vector3(5f, 6f, 7f)));
  }

  [Test]
  public void DumpPoseToFile_WritesSanitizedCSharpSnapshot()
  {
    var pose = new Dictionary<string, JointPose>
    {
      ["LeftArm"] = new JointPose(new Vector3(1f, 2f, 3f), Quaternion.identity)
    };

    JointPoseDumpUtility.DumpPoseToFile(pose, "My Model-01", _tempDir);

    var expectedPath = Path.Combine(_tempDir, "unity-model-poses-export", "My_Model_01.cs");
    Assert.That(File.Exists(expectedPath), Is.True);

    var content = File.ReadAllText(expectedPath);
    Assert.That(content, Does.Contain("public static class CustomAnimationPoses"));
    Assert.That(content, Does.Contain("ModelJointPoseSnapshot_My_Model_01_"));
    Assert.That(content, Does.Contain("[\"LeftArm\"] = new JointPose(new Vector3(1f, 2f, 3f)"));
  }

  [Test]
  public void DumpDeltaPoseToFile_WritesOnlyChangedBones()
  {
    var basePose = new Dictionary<string, JointPose>
    {
      ["Unchanged"] = new JointPose(Vector3.zero, Quaternion.identity),
      ["Changed"] = new JointPose(Vector3.zero, Quaternion.identity)
    };
    var otherPose = new Dictionary<string, JointPose>
    {
      ["Unchanged"] = new JointPose(Vector3.zero, Quaternion.identity),
      ["Changed"] = new JointPose(new Vector3(2f, 0f, 0f), Quaternion.identity)
    };

    JointPoseDumpUtility.DumpDeltaPoseToFile(basePose, otherPose, "Delta-Test", _tempDir);

    var expectedPath = Path.Combine(_tempDir, "unity-model-poses-export", "Delta_Test.cs");
    Assert.That(File.Exists(expectedPath), Is.True);

    var content = File.ReadAllText(expectedPath);
    Assert.That(content, Does.Contain("[\"Changed\"]"));
    Assert.That(content, Does.Not.Contain("[\"Unchanged\"]"));
  }

  // -------------------- HarmonyHelper --------------------

  private static class HarmonyTarget
  {
    public static int Compute(int x) => x + 1;
  }

  [HarmonyPatch(typeof(HarmonyTarget), nameof(HarmonyTarget.Compute))]
  private static class HarmonyTargetPatch
  {
    public static void Postfix(ref int __result)
    {
      __result *= 10;
    }
  }

  [Test]
  public void HarmonyHelper_TryPatchAll_PatchesValidType_AndCatchesErrors()
  {
    var patchedTypes = new List<Type>();
    var logs = new List<(LogLevel Level, string Message)>();
    LoggerProvider.ResetForTesting();
    LoggerProvider.FallbackLogSink = (lvl, msg) => logs.Add((lvl, msg));
    HarmonyHelper.PatchAllOverride = (_, type) =>
    {
      if (type == typeof(HarmonyTarget))
        throw new InvalidOperationException("patch failed");
      patchedTypes.Add(type);
    };

    try
    {
      HarmonyHelper.TryPatchAll(null!, new[] { typeof(HarmonyTargetPatch), typeof(HarmonyTarget) });

      Assert.That(patchedTypes, Is.EqualTo(new[] { typeof(HarmonyTargetPatch) }));
      Assert.That(logs, Has.Some.Matches<(LogLevel Level, string Message)>(
        l => l.Level == LogLevel.Error && l.Message.Contains("Failed to patch: HarmonyTarget")));

      // Also exercise default non-override branch with null harmony (catches NullReferenceException)
      HarmonyHelper.PatchAllOverride = null;
      Assert.DoesNotThrow(() => HarmonyHelper.TryPatchAll(null!, typeof(HarmonyTargetPatch)));
    }
    finally
    {
      HarmonyHelper.PatchAllOverride = null;
      LoggerProvider.ResetForTesting();
    }
  }

  private sealed class HarmonyXShape
  {
    public readonly List<Type> Patched = new();
    public void PatchAll(Type type) => Patched.Add(type);
  }

  private sealed class LibHarmonyShape
  {
  }

  [Test]
  public void HarmonyHelper_ResolveClassPatcher_PrefersPatchAllByType_SoUnannotatedPatchClassesAreNotSkipped()
  {
    var harmonyX = new HarmonyXShape();
    var fallbackTypes = new List<Type>();

    HarmonyHelper.ResolveClassPatcher<HarmonyXShape>((_, type) => fallbackTypes.Add(type))(harmonyX, typeof(HarmonyTarget));

    Assert.That(harmonyX.Patched, Is.EqualTo(new[] { typeof(HarmonyTarget) }));
    Assert.That(fallbackTypes, Is.Empty);

    HarmonyHelper.ResolveClassPatcher<LibHarmonyShape>((_, type) => fallbackTypes.Add(type))(new LibHarmonyShape(), typeof(HarmonyTarget));

    Assert.That(fallbackTypes, Is.EqualTo(new[] { typeof(HarmonyTarget) }));
  }

  // -------------------- ConditionalImporter --------------------

  public sealed class DummyModIntegration : Zolantris.ModUtils.ModIntegrations.IModIntegrationApi
  {
    public static int RunCount;
    public void RunIntegration() => RunCount++;
  }

  [Test]
  public void ConditionalImporter_RunsTargetIntegration_WhenTypeExists_AndReturnsFalseWhenMissing()
  {
    DummyModIntegration.RunCount = 0;

    var found = Zolantris.ModUtils.ModIntegrations.ConditionalImporter.ImportConditionally(
      "test.mod",
      typeof(DummyModIntegration).AssemblyQualifiedName!);
    Assert.That(found, Is.True);
    Assert.That(DummyModIntegration.RunCount, Is.EqualTo(1));

    var missing = Zolantris.ModUtils.ModIntegrations.ConditionalImporter.ImportConditionally(
      "test.mod",
      "NonExistent.Namespace.MissingIntegrationType");
    Assert.That(missing, Is.False);
    Assert.That(DummyModIntegration.RunCount, Is.EqualTo(1));
  }
}
