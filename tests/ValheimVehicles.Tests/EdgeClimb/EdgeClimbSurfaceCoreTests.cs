using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.SharedScripts.EdgeClimb;

namespace ValheimVehicles.Tests.EdgeClimb;

[TestFixture]
public class EdgeClimbSurfaceCoreTests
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
  public void IsClimbableNormal_ClassifiesVerticalFlaredOverhangTopAndKeel()
  {
    var cfg = EdgeClimbConfigSnapshot.CreateDefault();

    // Vertical hull wall
    Assert.That(EdgeClimbSurfaceCore.IsClimbableNormal(Vector3.forward, cfg.MinClimbableNormalUpDot, cfg.MaxClimbableNormalUpDot), Is.True);
    // Flared bow (~30 deg upward tilt, upDot = 0.5)
    Assert.That(EdgeClimbSurfaceCore.IsClimbableNormal(new Vector3(0f, 0.5f, 0.866f), cfg.MinClimbableNormalUpDot, cfg.MaxClimbableNormalUpDot), Is.True);
    // Steep overhang (~20 deg downward tilt, upDot = -0.342)
    Assert.That(EdgeClimbSurfaceCore.IsClimbableNormal(new Vector3(0f, -0.342f, 0.94f), cfg.MinClimbableNormalUpDot, cfg.MaxClimbableNormalUpDot), Is.True);

    // Top deck face (upDot = 1.0 > 0.55)
    Assert.That(EdgeClimbSurfaceCore.IsClimbableNormal(Vector3.up, cfg.MinClimbableNormalUpDot, cfg.MaxClimbableNormalUpDot), Is.False);
    Assert.That(EdgeClimbSurfaceCore.IsTopDeckNormal(Vector3.up, cfg.MaxClimbableNormalUpDot), Is.True);
    Assert.That(EdgeClimbSurfaceCore.IsTopDeckNormal(Vector3.zero, cfg.MaxClimbableNormalUpDot), Is.False);

    // Underside keel face (upDot = -1.0 < -0.45)
    Assert.That(EdgeClimbSurfaceCore.IsClimbableNormal(Vector3.down, cfg.MinClimbableNormalUpDot, cfg.MaxClimbableNormalUpDot), Is.False);
    Assert.That(EdgeClimbSurfaceCore.IsUndersideNormal(Vector3.down, cfg.MinClimbableNormalUpDot), Is.True);
    Assert.That(EdgeClimbSurfaceCore.IsUndersideNormal(new Vector3(float.NaN, 0f, 0f), cfg.MinClimbableNormalUpDot), Is.False);

    // Degenerate / NaN / Infinity
    Assert.That(EdgeClimbSurfaceCore.IsClimbableNormal(Vector3.zero, cfg.MinClimbableNormalUpDot, cfg.MaxClimbableNormalUpDot), Is.False);
    Assert.That(EdgeClimbSurfaceCore.IsClimbableNormal(new Vector3(float.PositiveInfinity, 0f, 0f), cfg.MinClimbableNormalUpDot, cfg.MaxClimbableNormalUpDot), Is.False);
    Assert.That(EdgeClimbSurfaceCore.IsFinite(new Vector2(float.NaN, 1f)), Is.False);
  }

  [Test]
  public void CanInitiateGrab_EnforcesSwimmingPriorityCooldownDistanceSpeedAndNormal()
  {
    var cfg = EdgeClimbConfigSnapshot.CreateDefault();

    bool Call(
      bool enabled = true,
      bool swimming = true,
      bool competing = false,
      bool dead = false,
      bool attached = false,
      bool sitting = false,
      bool dodging = false,
      bool uiBlocking = false,
      float sinceDetach = 1.0f,
      float dist = 1.5f,
      Vector3? normal = null,
      float relSpeed = 2.0f,
      float maxSpeed = 12.0f)
    {
      return EdgeClimbSurfaceCore.CanInitiateGrab(
        enabled,
        swimming,
        competing,
        dead,
        attached,
        sitting,
        dodging,
        uiBlocking,
        sinceDetach,
        cfg.RegrabCooldownSeconds,
        dist,
        cfg.DetectDistance,
        normal ?? Vector3.forward,
        cfg.MinClimbableNormalUpDot,
        cfg.MaxClimbableNormalUpDot,
        relSpeed,
        maxSpeed);
    }

    Assert.That(Call(), Is.True);
    Assert.That(Call(enabled: false), Is.False);
    Assert.That(Call(swimming: false), Is.False);
    Assert.That(Call(competing: true), Is.False);
    Assert.That(Call(dead: true), Is.False);
    Assert.That(Call(attached: true), Is.False);
    Assert.That(Call(sitting: true), Is.False);
    Assert.That(Call(dodging: true), Is.False);
    Assert.That(Call(uiBlocking: true), Is.False);
    Assert.That(Call(sinceDetach: 0.2f), Is.False);
    Assert.That(Call(sinceDetach: float.NaN), Is.False);
    Assert.That(Call(dist: 2.6f), Is.False);
    Assert.That(Call(dist: -0.1f), Is.False);
    Assert.That(Call(dist: float.NaN), Is.False);
    Assert.That(Call(normal: Vector3.up), Is.False);
    Assert.That(Call(normal: Vector3.down), Is.False);
    Assert.That(Call(relSpeed: 15f, maxSpeed: 12f), Is.False);
    Assert.That(Call(relSpeed: float.NaN, maxSpeed: 12f), Is.False);
    // MaxRelativeGrabSpeed <= 0 disables speed cap
    Assert.That(Call(relSpeed: 50f, maxSpeed: 0f), Is.True);
  }

  [Test]
  public void BuildTangentFrame_ProducesOrthonormalBasisInUnityLeftHandedCoords()
  {
    var frameZ = EdgeClimbSurfaceCore.BuildTangentFrame(Vector3.forward);
    Assert.That(frameZ.IsValid, Is.True);
    Assert.That(Vector3.Dot(frameZ.Normal, frameZ.UpTangent), Is.EqualTo(0f).Within(1e-4f));
    Assert.That(Vector3.Dot(frameZ.Normal, frameZ.RightTangent), Is.EqualTo(0f).Within(1e-4f));
    Assert.That(Vector3.Dot(frameZ.UpTangent, frameZ.RightTangent), Is.EqualTo(0f).Within(1e-4f));
    // Facing -Z (into +Z normal), player's right is -X
    Assert.That(frameZ.RightTangent.x, Is.EqualTo(-1f).Within(1e-4f));
    Assert.That(frameZ.UpTangent.y, Is.EqualTo(1f).Within(1e-4f));

    // Sloped bow normal
    var sloped = EdgeClimbSurfaceCore.BuildTangentFrame(new Vector3(0.4f, 0.45f, 0.8f));
    Assert.That(sloped.IsValid, Is.True);
    Assert.That(sloped.UpTangent.magnitude, Is.EqualTo(1f).Within(1e-4f));
    Assert.That(sloped.RightTangent.magnitude, Is.EqualTo(1f).Within(1e-4f));
    Assert.That(Vector3.Dot(sloped.Normal, sloped.UpTangent), Is.EqualTo(0f).Within(1e-4f));
    Assert.That(Vector3.Dot(sloped.Normal, sloped.RightTangent), Is.EqualTo(0f).Within(1e-4f));

    // Nearly vertical top normal still produces valid fallback orthonormal frame
    var topFrame = EdgeClimbSurfaceCore.BuildTangentFrame(Vector3.up);
    Assert.That(topFrame.IsValid, Is.True);
    Assert.That(Vector3.Dot(topFrame.Normal, topFrame.UpTangent), Is.EqualTo(0f).Within(1e-4f));

    // Invalid / zero normal
    Assert.That(EdgeClimbSurfaceCore.BuildTangentFrame(Vector3.zero).IsValid, Is.False);
    Assert.That(EdgeClimbSurfaceCore.BuildTangentFrame(new Vector3(float.NaN, 0f, 0f)).IsValid, Is.False);
  }

  [Test]
  public void ComputeFacingAndStandOff_RotatesTowardHullAndOffsetsOutward()
  {
    var rot = EdgeClimbSurfaceCore.ComputeFacingRotation(Vector3.forward);
    var forward = rot * Vector3.forward;
    Assert.That(forward.z, Is.EqualTo(-1f).Within(1e-4f));

    Assert.That(EdgeClimbSurfaceCore.ComputeFacingRotation(Vector3.zero), Is.EqualTo(Quaternion.identity));
    var topRot = EdgeClimbSurfaceCore.ComputeFacingRotation(Vector3.up);
    Assert.That(float.IsNaN(topRot.x), Is.False);

    // SmoothFacingRotation steps smoothly and respects non-positive dt
    var startRot = EdgeClimbSurfaceCore.ComputeFacingRotation(Vector3.forward);
    Assert.That(EdgeClimbSurfaceCore.SmoothFacingRotation(startRot, Vector3.right, 540f, 0f), Is.EqualTo(startRot));

    var stepped = EdgeClimbSurfaceCore.SmoothFacingRotation(startRot, Vector3.right, 90f, 0.5f);
    var target = EdgeClimbSurfaceCore.ComputeFacingRotation(Vector3.right);
    Assert.That(Quaternion.Angle(startRot, stepped), Is.EqualTo(45f).Within(1.5f));
    var snapped = EdgeClimbSurfaceCore.SmoothFacingRotation(target, Vector3.right, 540f, 0.02f);
    Assert.That(Quaternion.Angle(snapped, target), Is.LessThan(0.1f));

    // Stand-off offset
    var standOff = EdgeClimbSurfaceCore.ComputeStandOffPosition(new Vector3(1f, 2f, 3f), Vector3.right * 3f, 0.38f);
    Assert.That(standOff.x, Is.EqualTo(1.38f).Within(1e-4f));
    Assert.That(EdgeClimbSurfaceCore.ComputeStandOffPosition(new Vector3(1f, 2f, 3f), Vector3.zero, 0.38f), Is.EqualTo(new Vector3(1f, 2f, 3f)));
    Assert.That(EdgeClimbSurfaceCore.ComputeStandOffPosition(new Vector3(float.NaN, 0f, 0f), Vector3.right, 0.38f), Is.EqualTo(Vector3.zero));
  }
}
