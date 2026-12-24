using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
[NonParallelizable]
public class SwivelPoseCoreTests
{
  private UnityTestHarness _unity = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
  }

  [TearDown]
  public void TearDown()
  {
    _unity.Dispose();
  }
  [Test]
  public void SanitizeFloat_And_SanitizeVector_ReplaceNonFiniteValuesWithZero()
  {
    Assert.Multiple(() =>
    {
      Assert.That(SwivelPoseCore.SanitizeFloat(float.NaN), Is.EqualTo(0f));
      Assert.That(SwivelPoseCore.SanitizeFloat(float.PositiveInfinity, 5f), Is.EqualTo(5f));
      Assert.That(SwivelPoseCore.SanitizeFloat(float.NegativeInfinity, -2f), Is.EqualTo(-2f));
      Assert.That(SwivelPoseCore.SanitizeFloat(12.5f), Is.EqualTo(12.5f));
      Assert.That(
        SwivelPoseCore.SanitizeVector(new Vector3(float.NaN, float.PositiveInfinity, -3.5f)),
        Is.EqualTo(new Vector3(0f, 0f, -3.5f)));
    });
  }

  [Test]
  public void EvaluatePosition_UsesCustomStartPositionAndOffset()
  {
    var start = new Vector3(1f, 2f, -3f);
    var offset = new Vector3(4f, -6f, 8f);

    Assert.Multiple(() =>
    {
      Assert.That(SwivelPoseCore.GetStartLocalPosition(start), Is.EqualTo(start));
      Assert.That(SwivelPoseCore.GetTargetLocalPosition(start, offset), Is.EqualTo(new Vector3(5f, -4f, 5f)));
      Assert.That(SwivelPoseCore.EvaluatePosition(start, offset, 0f), Is.EqualTo(start));
      Assert.That(SwivelPoseCore.EvaluatePosition(start, offset, 0.5f), Is.EqualTo(new Vector3(3f, -1f, 1f)));
      Assert.That(SwivelPoseCore.EvaluatePosition(start, offset, 1f), Is.EqualTo(new Vector3(5f, -4f, 5f)));
      Assert.That(SwivelPoseCore.EvaluatePosition(start, offset, -5f), Is.EqualTo(start));
      Assert.That(SwivelPoseCore.EvaluatePosition(start, offset, 5f), Is.EqualTo(new Vector3(5f, -4f, 5f)));
    });
  }

  [Test]
  public void EvaluateRotation_AppliesCustomStartEulerInsteadOfZeroIdentity()
  {
    var startEuler = new Vector3(15f, 90f, -30f);
    var startRot = SwivelPoseCore.EvaluateRotation(startEuler, HingeAxis.Y, new Vector3(0f, 45f, 0f), 0f);
    var expectedStart = Quaternion.Euler(startEuler);

    Assert.That(Quaternion.Angle(startRot, expectedStart), Is.LessThan(0.01f));

    var endRot = SwivelPoseCore.EvaluateRotation(startEuler, HingeAxis.Y, new Vector3(0f, 45f, 0f), 1f);
    var expectedEnd = expectedStart * Quaternion.Euler(0f, 45f, 0f);

    Assert.That(Quaternion.Angle(endRot, expectedEnd), Is.LessThan(0.01f));
  }

  [TestCase(180f)]
  [TestCase(270f)]
  [TestCase(350f)]
  [TestCase(360f)]
  public void EvaluateRotation_LargeAnglesAndReturnSweep_NeverTakeShortestPathShortcut(float targetYawDegrees)
  {
    // Regression test for rotational looping bug:
    // Quaternion.Slerp between start (0 deg) and target (e.g. 270 deg or 360 deg)
    // would rotate -90 deg or 0 deg instead of sweeping +270/+360 forward and unwinding
    // back in the exact opposite direction on return.
    var startEuler = new Vector3(0f, 25f, 0f);
    var maxEuler = new Vector3(0f, targetYawDegrees, 0f);

    var forwardSamples = new Quaternion[5];
    float[] samplePoints = [0f, 0.25f, 0.5f, 0.75f, 1f];

    for (var i = 0; i < samplePoints.Length; i++)
    {
      var p = SwivelPoseCore.EvaluateProgress(0f, 1f, samplePoints[i]);
      forwardSamples[i] = SwivelPoseCore.EvaluateRotation(startEuler, HingeAxis.Y, maxEuler, p);

      // Verify exact expected signed yaw angle from start along the positive sweep.
      var expected = Quaternion.Euler(startEuler) * Quaternion.Euler(0f, targetYawDegrees * p, 0f);
      Assert.That(Quaternion.Angle(forwardSamples[i], expected), Is.LessThan(0.01f),
        $"Forward sample {i} (p={p}) deviated from expected directional rotation.");
    }

    // Return sweep: progress 1 -> 0 MUST hit the exact same orientations in reverse order.
    for (var i = 0; i < samplePoints.Length; i++)
    {
      var p = SwivelPoseCore.EvaluateProgress(1f, 0f, samplePoints[i]);
      var returnRot = SwivelPoseCore.EvaluateRotation(startEuler, HingeAxis.Y, maxEuler, p);
      var matchingForwardIndex = samplePoints.Length - 1 - i;

      Assert.That(Quaternion.Angle(returnRot, forwardSamples[matchingForwardIndex]), Is.LessThan(0.01f),
        $"Return sample {i} (p={p}) did not unwind along the exact reverse path.");
    }
  }

  [Test]
  public void EvaluateRotation_MidMotionReversal_UnwindsInExactOppositeDirection()
  {
    var startEuler = new Vector3(0f, 10f, 0f);
    var maxEuler = new Vector3(0f, 270f, 0f);

    // Reversing from progress 0.6 back to 0.0 at t=0.5 must be at progress 0.3 (+81 deg), never crossing 180->360.
    var midProgress = SwivelPoseCore.EvaluateProgress(0.6f, 0f, 0.5f);
    Assert.That(midProgress, Is.EqualTo(0.3f).Within(1e-4f));

    var rot = SwivelPoseCore.EvaluateRotation(startEuler, HingeAxis.Y, maxEuler, midProgress);
    var expected = Quaternion.Euler(startEuler) * Quaternion.Euler(0f, 270f * 0.3f, 0f);
    Assert.That(Quaternion.Angle(rot, expected), Is.LessThan(0.01f));
  }

  [Test]
  public void ComputeHingeDeltaEuler_RespectsHingeAxesAndBackwardDirections()
  {
    var delta = SwivelPoseCore.ComputeHingeDeltaEuler(
      HingeAxis.X | HingeAxis.Z,
      new Vector3(30f, 90f, 45f),
      SwivelComponent.HingeDirection.Backward,
      SwivelComponent.HingeDirection.Forward,
      SwivelComponent.HingeDirection.Backward);

    Assert.That(delta, Is.EqualTo(new Vector3(-30f, 0f, -45f)));
  }

  [Test]
  public void ComputeMotionDuration_UsesFullAngularTravelForLargeRotationsAndCustomStartPositions()
  {
    var rot90 = new SwivelCustomConfig
    {
      Mode = SwivelMode.Rotate,
      InterpolationSpeed = 10f,
      HingeAxes = HingeAxis.Y,
      StartEuler = new Vector3(0f, 45f, 0f),
      MaxEuler = new Vector3(0f, 90f, 0f)
    };
    var rot270 = new SwivelCustomConfig
    {
      Mode = SwivelMode.Rotate,
      InterpolationSpeed = 10f,
      HingeAxes = HingeAxis.Y,
      StartEuler = new Vector3(0f, 45f, 0f),
      MaxEuler = new Vector3(0f, 270f, 0f)
    };
    var rot360 = new SwivelCustomConfig
    {
      Mode = SwivelMode.Rotate,
      InterpolationSpeed = 10f,
      HingeAxes = HingeAxis.Y,
      StartEuler = new Vector3(0f, 45f, 0f),
      MaxEuler = new Vector3(0f, 360f, 0f)
    };

    var dur90 = SwivelPoseCore.ComputeMotionDuration(rot90, MotionState.ToTarget);
    var dur270 = SwivelPoseCore.ComputeMotionDuration(rot270, MotionState.ToTarget);
    var dur360 = SwivelPoseCore.ComputeMotionDuration(rot360, MotionState.ToStart);

    Assert.Multiple(() =>
    {
      Assert.That(dur90, Is.EqualTo(3f).Within(0.01f));
      Assert.That(dur270, Is.EqualTo(9f).Within(0.01f));
      Assert.That(dur360, Is.EqualTo(12f).Within(0.01f));
      Assert.That(SwivelPoseCore.ComputeMotionDuration(null, MotionState.ToTarget), Is.EqualTo(SwivelPoseCore.MinDurationSeconds));
    });

    var moveWithStart = new SwivelCustomConfig
    {
      Mode = SwivelMode.Move,
      InterpolationSpeed = 10f,
      StartPosition = new Vector3(5f, 10f, -2f),
      MovementOffset = new Vector3(0f, 10f, 0f)
    };
    Assert.That(SwivelPoseCore.ComputeMotionDuration(moveWithStart, MotionState.ToTarget), Is.EqualTo(5f).Within(0.01f));
    Assert.That(SwivelPoseCore.ComputeMotionDuration(moveWithStart, MotionState.ToStart), Is.EqualTo(5f).Within(0.01f));
  }

  [TestCase(MotionState.AtStart, 0f)]
  [TestCase(MotionState.ToStart, 0f)]
  [TestCase(MotionState.AtTarget, 1f)]
  [TestCase(MotionState.ToTarget, 1f)]
  public void GetRestProgress_MapsMotionStatesCorrectly(MotionState state, float expected)
  {
    Assert.That(SwivelPoseCore.GetRestProgress(state), Is.EqualTo(expected));
  }

  [Test]
  public void NormalizeSwivelName_TrimsNullWhitespaceAndClampsLength()
  {
    var longName = new string('A', 80);
    Assert.Multiple(() =>
    {
      Assert.That(SwivelPoseCore.NormalizeSwivelName(null), Is.EqualTo(string.Empty));
      Assert.That(SwivelPoseCore.NormalizeSwivelName("   "), Is.EqualTo(string.Empty));
      Assert.That(SwivelPoseCore.NormalizeSwivelName("  Cargo Ramp  "), Is.EqualTo("Cargo Ramp"));
      Assert.That(SwivelPoseCore.NormalizeSwivelName(longName).Length, Is.EqualTo(SwivelPoseCore.MaxSwivelNameLength));
    });
  }
}
