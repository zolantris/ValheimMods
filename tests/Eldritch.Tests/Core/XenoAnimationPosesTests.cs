using System;
using System.Collections.Generic;
using Eldritch.Core;
using NUnit.Framework;
using UnityEngine;
using Zolantris.ModUtils;

namespace Eldritch.Tests.Core;

[TestFixture]
public class XenoAnimationPosesTests
{
  private static IEnumerable<TestCaseData> AllPoseDictionaries()
  {
    yield return new TestCaseData(nameof(XenoAnimationPoses.CrouchHeadRight), XenoAnimationPoses.CrouchHeadRight, 2);
    yield return new TestCaseData(nameof(XenoAnimationPoses.Crouch), XenoAnimationPoses.Crouch, 100);
    yield return new TestCaseData(nameof(XenoAnimationPoses.TailAttack_PierceSwing1), XenoAnimationPoses.TailAttack_PierceSwing1, 100);
    yield return new TestCaseData(nameof(XenoAnimationPoses.TailAttack_PierceSwing2), XenoAnimationPoses.TailAttack_PierceSwing2, 100);
    yield return new TestCaseData(nameof(XenoAnimationPoses.TailAttack_ChargeTail), XenoAnimationPoses.TailAttack_ChargeTail, 100);
    yield return new TestCaseData(nameof(XenoAnimationPoses.TailAttack_HitPierce_ToGround), XenoAnimationPoses.TailAttack_HitPierce_ToGround, 100);
    yield return new TestCaseData(nameof(XenoAnimationPoses.TailAttack_HitPierce), XenoAnimationPoses.TailAttack_HitPierce, 100);
    yield return new TestCaseData(nameof(XenoAnimationPoses.Idle), XenoAnimationPoses.Idle, 100);
  }

  [TestCaseSource(nameof(AllPoseDictionaries))]
  public void PoseDictionary_ContainsValidFiniteTransformsAndUnitQuaternions(
    string poseName,
    Dictionary<string, JointPose> pose,
    int minExpectedCount)
  {
    Assert.That(pose, Is.Not.Null, poseName);
    Assert.That(pose.Count, Is.GreaterThanOrEqualTo(minExpectedCount), $"{poseName} count");

    foreach (var kvp in pose)
    {
      Assert.That(string.IsNullOrWhiteSpace(kvp.Key), Is.False, $"{poseName} has blank joint key");

      var pos = kvp.Value.Position;
      Assert.That(float.IsFinite(pos.x) && float.IsFinite(pos.y) && float.IsFinite(pos.z), Is.True,
        $"{poseName}[{kvp.Key}] position must be finite");

      var rot = kvp.Value.Rotation;
      Assert.That(float.IsFinite(rot.x) && float.IsFinite(rot.y) && float.IsFinite(rot.z) && float.IsFinite(rot.w), Is.True,
        $"{poseName}[{kvp.Key}] rotation must be finite");

      var magSq = rot.x * rot.x + rot.y * rot.y + rot.z * rot.z + rot.w * rot.w;
      Assert.That(magSq, Is.EqualTo(1f).Within(1e-3f),
        $"{poseName}[{kvp.Key}] rotation quaternion must be unit length");
    }
  }

  [Test]
  public void FullBodyPoses_IncludeCoreSkeletonJoints()
  {
    var fullPoses = new[]
    {
      XenoAnimationPoses.Crouch,
      XenoAnimationPoses.Idle,
      XenoAnimationPoses.TailAttack_ChargeTail,
      XenoAnimationPoses.TailAttack_PierceSwing1,
      XenoAnimationPoses.TailAttack_PierceSwing2,
      XenoAnimationPoses.TailAttack_HitPierce_ToGround,
      XenoAnimationPoses.TailAttack_HitPierce
    };

    var requiredJoints = new[]
    {
      "XenosBiped_ROOTSHJnt",
      "XenosBiped_Spine_01SHJnt",
      "XenosBiped_Neck_TopSHJnt",
      "XenosBiped_Head_JawSHJnt",
      "XenosBiped_TailRoot_SHJnt",
      "XenosBiped_TailBlade_SHJnt"
    };

    foreach (var pose in fullPoses)
    {
      foreach (var joint in requiredJoints)
      {
        Assert.That(pose.ContainsKey(joint), Is.True, $"Missing core joint {joint}");
      }
    }
  }

  [Test]
  public void CrouchHeadRight_OnlyOverridesNeckAndJaw()
  {
    Assert.That(XenoAnimationPoses.CrouchHeadRight.Keys,
      Is.EquivalentTo(new[] { "XenosBiped_Neck_TopSHJnt", "XenosBiped_Head_JawSHJnt" }));
    Assert.That(XenoAnimationPoses.CrouchHeadRight["XenosBiped_Head_JawSHJnt"].Rotation,
      Is.Not.EqualTo(XenoAnimationPoses.Crouch["XenosBiped_Head_JawSHJnt"].Rotation));
  }

  [Test]
  public void GetPose_ReturnsExpectedDictionaryForEachVariant()
  {
    Assert.That(XenoAnimationPoses.GetPose(XenoAnimationPoses.Variants.Crouch), Is.SameAs(XenoAnimationPoses.Crouch));
    Assert.That(XenoAnimationPoses.GetPose(XenoAnimationPoses.Variants.Idle), Is.SameAs(XenoAnimationPoses.Idle));
    Assert.That(XenoAnimationPoses.GetPose(XenoAnimationPoses.Variants.TailFullAttack), Is.SameAs(XenoAnimationPoses.TailAttack_PierceSwing1));
    Assert.That(XenoAnimationPoses.GetPose(XenoAnimationPoses.Variants.TailFullAttackExtended), Is.SameAs(XenoAnimationPoses.TailAttack_HitPierce));
  }

  [Test]
  public void GetPose_UnknownVariant_ThrowsArgumentException()
  {
    var invalid = (XenoAnimationPoses.Variants)999;
    var ex = Assert.Throws<ArgumentException>(() => XenoAnimationPoses.GetPose(invalid));
    Assert.That(ex!.Message, Does.Contain("Unknown pose variant"));
  }

  [Test]
  public void DistinctTailAttackAndCrouchPoses_DifferFromIdleRootOrTailPose()
  {
    var idleRoot = XenoAnimationPoses.Idle["XenosBiped_ROOTSHJnt"].Rotation;
    Assert.That(XenoAnimationPoses.Crouch["XenosBiped_ROOTSHJnt"].Rotation, Is.Not.EqualTo(idleRoot));
    Assert.That(XenoAnimationPoses.TailAttack_PierceSwing1["XenosBiped_ROOTSHJnt"].Rotation, Is.Not.EqualTo(idleRoot));
    Assert.That(XenoAnimationPoses.TailAttack_HitPierce["XenosBiped_ROOTSHJnt"].Rotation, Is.Not.EqualTo(idleRoot));
  }
}
