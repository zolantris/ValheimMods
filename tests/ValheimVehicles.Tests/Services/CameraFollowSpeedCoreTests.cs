using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class CameraFollowSpeedCoreTests
{
  private CameraFollowSpeedCore _core = null!;

  [SetUp]
  public void SetUp()
  {
    _core = new CameraFollowSpeedCore();
  }

  [Test]
  public void NormalSpeed_LeavesVanillaSmoothingUntouched()
  {
    var camPos = Vector3.zero;
    var camVel = Vector3.zero;
    const float dt = 1f / 60f;

    // Seed initial position
    Assert.That(_core.TryApplyHighSpeedFollow(ref camPos, ref camVel, Vector3.zero, 0.2f, dt), Is.False);

    // Move at 10 m/s (below 15 m/s threshold)
    var targetPos = new Vector3(10f * dt, 0f, 0f);
    var applied = _core.TryApplyHighSpeedFollow(ref camPos, ref camVel, targetPos, 0.2f, dt, 10f);

    Assert.That(applied, Is.False);
    Assert.That(camPos, Is.EqualTo(Vector3.zero));
    Assert.That(camVel, Is.EqualTo(Vector3.zero));
  }

  [Test]
  public void HighSpeed_Above50MetersPerSecond_TracksPlayerDirectlyWithoutLag()
  {
    var camPos = Vector3.zero;
    var camVel = Vector3.zero;
    const float dt = 1f / 60f;
    const float speed = 75f; // > 50 m/s

    // Seed initial position
    _core.TryApplyHighSpeedFollow(ref camPos, ref camVel, Vector3.zero, 0.2f, dt);

    for (var frame = 1; frame <= 60; frame++)
    {
      var targetPos = new Vector3(speed * frame * dt, 0f, 0f);
      // Simulate vanilla SmoothDamp lagging behind before our postfix runs
      camPos = Vector3.SmoothDamp(camPos, targetPos, ref camVel, 0.2f, 999f, dt);

      var applied = _core.TryApplyHighSpeedFollow(ref camPos, ref camVel, targetPos, 0.2f, dt);

      Assert.That(applied, Is.True);
      Assert.That(Vector3.Distance(camPos, targetPos), Is.LessThan(0.001f),
        $"Camera lagged behind player at frame {frame} while moving at {speed} m/s");
      Assert.That(camVel.x, Is.EqualTo(speed).Within(0.01f));
    }
  }

  [Test]
  public void TransitionBand_ReducesLagAndClampsMaxDistance()
  {
    var camPos = new Vector3(-10f, 0f, 0f);
    var camVel = Vector3.zero;
    const float dt = 1f / 60f;
    const float speed = 25f; // midpoint between 15 and 35 m/s

    _core.TryApplyHighSpeedFollow(ref camPos, ref camVel, Vector3.zero, 0.2f, dt);

    var targetPos = new Vector3(speed * dt, 0f, 0f);
    var applied = _core.TryApplyHighSpeedFollow(ref camPos, ref camVel, targetPos, 0.2f, dt);

    Assert.That(applied, Is.True);
    Assert.That(Vector3.Distance(camPos, targetPos), Is.LessThanOrEqualTo(CameraFollowSpeedCore.MaxTransitionLagDistance + 0.001f));
  }

  [Test]
  public void TransitionBand_WithinMaxLag_SmoothsWithoutClamping()
  {
    var camPos = Vector3.zero;
    var camVel = Vector3.zero;
    const float dt = 1f / 60f;
    const float speed = 25f;

    _core.TryApplyHighSpeedFollow(ref camPos, ref camVel, Vector3.zero, 0.2f, dt);

    var targetPos = new Vector3(speed * dt, 0f, 0f);
    var applied = _core.TryApplyHighSpeedFollow(ref camPos, ref camVel, targetPos, 0.2f, dt);

    Assert.That(applied, Is.True);
    Assert.That(Vector3.Distance(camPos, targetPos), Is.LessThan(CameraFollowSpeedCore.MaxTransitionLagDistance));
  }

  [Test]
  public void FirstFrame_WithHighReportedSpeed_EngagesDirectFollowImmediately()
  {
    var camPos = new Vector3(-15f, 0f, 0f);
    var camVel = Vector3.zero;
    var targetPos = new Vector3(100f, 5f, 0f);

    var applied = _core.TryApplyHighSpeedFollow(ref camPos, ref camVel, targetPos, 0.2f, 1f / 60f, reportedPlayerSpeed: 60f);

    Assert.That(applied, Is.True);
    Assert.That(camPos, Is.EqualTo(targetPos));
  }

  [Test]
  public void InvalidInputs_AreHandledSafely()
  {
    var camPos = Vector3.zero;
    var camVel = Vector3.zero;

    // Non-finite target
    Assert.That(_core.TryApplyHighSpeedFollow(ref camPos, ref camVel, new Vector3(float.NaN, 0f, 0f), 0.2f, 0.016f, 60f), Is.False);

    // Non-positive or non-finite dt
    Assert.That(_core.TryApplyHighSpeedFollow(ref camPos, ref camVel, Vector3.one, 0.2f, 0f, 60f), Is.False);
    Assert.That(_core.TryApplyHighSpeedFollow(ref camPos, ref camVel, Vector3.one, 0.2f, float.NaN, 60f), Is.False);
    Assert.That(_core.TryApplyHighSpeedFollow(ref camPos, ref camVel, Vector3.one, 0.2f, float.PositiveInfinity, 60f), Is.False);

    // Non-finite camera pos/vel recovers by snapping to target
    var badCamPos = new Vector3(float.PositiveInfinity, 0f, 0f);
    var badCamVel = new Vector3(0f, float.NaN, 0f);
    var target = new Vector3(10f, 0f, 0f);
    Assert.That(_core.TryApplyHighSpeedFollow(ref badCamPos, ref badCamVel, target, 0.2f, 0.016f, 60f), Is.True);
    Assert.That(badCamPos, Is.EqualTo(target));

    // Negative / NaN reported speed and base smoothness
    var normalPos = Vector3.zero;
    var normalVel = Vector3.zero;
    _core.Reset();
    _core.TryApplyHighSpeedFollow(ref normalPos, ref normalVel, Vector3.zero, float.NaN, 0.016f, float.NaN);
    var applied = _core.TryApplyHighSpeedFollow(ref normalPos, ref normalVel, new Vector3(25f * 0.016f, 0f, 0f), -1f, 0.016f, -5f);
    Assert.That(applied, Is.True);
  }

  [TestCase(1f)]
  [TestCase(12f)]
  [TestCase(24f)]
  [TestCase(35f)]
  [TestCase(40f)]
  public void ForceDirectFollow_ForKinematicRailVehicles_Eliminates1To35SpeedBandLag(float speed)
  {
    var camPos = Vector3.zero;
    var camVel = Vector3.zero;
    const float dt = 1f / 60f;

    _core.TryApplyHighSpeedFollow(ref camPos, ref camVel, Vector3.zero, 0.2f, dt, 0f, forceDirectFollow: true);

    for (var frame = 1; frame <= 60; frame++)
    {
      var targetPos = new Vector3(speed * frame * dt, 0f, 0f);
      var applied = _core.TryApplyHighSpeedFollow(ref camPos, ref camVel, targetPos, 0.2f, dt, 0f, forceDirectFollow: true);
      Assert.That(applied, Is.True);
      Assert.That(Vector3.Distance(camPos, targetPos), Is.LessThan(0.0001f));
      Assert.That(camVel.x, Is.EqualTo(speed).Within(0.01f));
    }
  }

  [Test]
  public void TransitionBand_ClampAlignsCameraVelocityToPreventSpringRecoil()
  {
    var camPos = new Vector3(-10f, 0f, 0f);
    var camVel = new Vector3(-50f, 0f, 0f);
    const float dt = 1f / 60f;
    const float speed = 24f;

    _core.TryApplyHighSpeedFollow(ref camPos, ref camVel, Vector3.zero, 0.2f, dt);

    var targetPos = new Vector3(speed * dt, 0f, 0f);
    var applied = _core.TryApplyHighSpeedFollow(ref camPos, ref camVel, targetPos, 0.2f, dt);

    Assert.That(applied, Is.True);
    Assert.That(Vector3.Distance(camPos, targetPos), Is.LessThanOrEqualTo(CameraFollowSpeedCore.MaxTransitionLagDistance + 0.001f));
    Assert.That(camVel.x, Is.EqualTo(speed).Within(0.05f),
      "Clamping lag distance must align camera velocity so SmoothDamp does not recoil backwards.");
  }
}
