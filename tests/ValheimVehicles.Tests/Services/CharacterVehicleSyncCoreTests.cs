using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class CharacterVehicleSyncCoreTests
{
  [Test]
  public void IsFinite_ValidatesVectorsAndQuaternions()
  {
    Assert.That(CharacterVehicleSyncCore.IsFinite(new Vector3(1f, -2f, 3f)), Is.True);
    Assert.That(CharacterVehicleSyncCore.IsFinite(new Vector3(float.NaN, 0f, 0f)), Is.False);
    Assert.That(CharacterVehicleSyncCore.IsFinite(new Vector3(0f, float.PositiveInfinity, 0f)), Is.False);
    Assert.That(CharacterVehicleSyncCore.IsFinite(new Vector3(0f, 0f, float.NegativeInfinity)), Is.False);

    Assert.That(CharacterVehicleSyncCore.IsFinite(Quaternion.identity), Is.True);
    Assert.That(CharacterVehicleSyncCore.IsFinite(new Quaternion(0f, 0f, 0f, 0f)), Is.False);
    Assert.That(CharacterVehicleSyncCore.IsFinite(new Quaternion(float.NaN, 0f, 0f, 1f)), Is.False);
    Assert.That(CharacterVehicleSyncCore.IsFinite(new Quaternion(0f, float.PositiveInfinity, 0f, 1f)), Is.False);
  }

  [Test]
  public void ShouldUseVehicleRelativeObserverSync_RequiresAllConditions()
  {
    Assert.That(
      CharacterVehicleSyncCore.ShouldUseVehicleRelativeObserverSync(true, true, true, false, true),
      Is.True);
    Assert.That(
      CharacterVehicleSyncCore.ShouldUseVehicleRelativeObserverSync(false, true, true, false, true),
      Is.False);
    Assert.That(
      CharacterVehicleSyncCore.ShouldUseVehicleRelativeObserverSync(true, false, true, false, true),
      Is.False);
    Assert.That(
      CharacterVehicleSyncCore.ShouldUseVehicleRelativeObserverSync(true, true, false, false, true),
      Is.False);
    Assert.That(
      CharacterVehicleSyncCore.ShouldUseVehicleRelativeObserverSync(true, true, true, true, true),
      Is.False);
    Assert.That(
      CharacterVehicleSyncCore.ShouldUseVehicleRelativeObserverSync(true, true, true, false, false),
      Is.False);
  }

  [Test]
  public void ComputeOwnerLocalPose_AndComputeWorldPoseFromAnchor_RoundTripAccuratelyUnderRotation()
  {
    var anchorPos = new Vector3(120f, 15f, -40f);
    var anchorRot = RailSplineEvaluator.CreateYawPitchQuaternion(90f, 10f);
    var expectedLocalPos = new Vector3(2.5f, 1.2f, -3.75f);
    var expectedLocalRot = RailSplineEvaluator.CreateYawPitchQuaternion(45f, 0f);

    Assert.That(
      CharacterVehicleSyncCore.ComputeWorldPoseFromAnchor(
        anchorPos, anchorRot, expectedLocalPos, expectedLocalRot,
        out var worldPos, out var worldRot),
      Is.True);

    Assert.That(
      CharacterVehicleSyncCore.ComputeOwnerLocalPose(
        anchorPos, anchorRot, worldPos, worldRot,
        out var actualLocalPos, out var actualLocalRot),
      Is.True);

    Assert.That(Vector3.Distance(actualLocalPos, expectedLocalPos), Is.LessThan(0.0001f));
    Assert.That(Quaternion.Angle(actualLocalRot, expectedLocalRot), Is.LessThan(0.01f));

    // Non-finite guards
    Assert.That(
      CharacterVehicleSyncCore.ComputeOwnerLocalPose(
        new Vector3(float.NaN, 0f, 0f), anchorRot, worldPos, worldRot, out var badLocalPos, out var badLocalRot),
      Is.False);
    Assert.That(badLocalPos, Is.EqualTo(Vector3.zero));
    Assert.That(badLocalRot, Is.EqualTo(Quaternion.identity));

    Assert.That(
      CharacterVehicleSyncCore.ComputeWorldPoseFromAnchor(
        anchorPos, new Quaternion(0f, 0f, 0f, 0f), expectedLocalPos, expectedLocalRot, out var badWorldPos, out var badWorldRot),
      Is.False);
    Assert.That(badWorldPos, Is.EqualTo(anchorPos));
    Assert.That(badWorldRot, Is.EqualTo(Quaternion.identity));
  }

  [Test]
  public void ComputeOwnerLocalVelocity_StationaryReturnsZero_WalkingConverges_AndResetsOnAnchorOrInvalidInputs()
  {
    var state = default(CharacterVehicleOwnerVelocityState);
    const int anchorA = 101;
    const int anchorB = 202;

    // First sample seeds state with zero velocity.
    var v0 = CharacterVehicleSyncCore.ComputeOwnerLocalVelocity(ref state, anchorA, new Vector3(1f, 0f, 2f), 0.02f);
    Assert.That(v0, Is.EqualTo(Vector3.zero));

    // Stationary on deck -> zero velocity regardless of how fast the vehicle moves in world space.
    for (var i = 0; i < 10; i++)
    {
      var vStill = CharacterVehicleSyncCore.ComputeOwnerLocalVelocity(ref state, anchorA, new Vector3(1f, 0f, 2f), 0.02f);
      Assert.That(vStill, Is.EqualTo(Vector3.zero));
    }

    // Walking across deck at 4 m/s along +X -> filtered local velocity converges smoothly toward (4, 0, 0).
    var localX = 1f;
    var lastVel = Vector3.zero;
    for (var i = 0; i < 20; i++)
    {
      localX += 4f * 0.02f;
      lastVel = CharacterVehicleSyncCore.ComputeOwnerLocalVelocity(ref state, anchorA, new Vector3(localX, 0f, 2f), 0.02f);
    }
    Assert.That(lastVel.x, Is.EqualTo(4f).Within(0.05f));
    Assert.That(Mathf.Abs(lastVel.y), Is.LessThan(0.001f));
    Assert.That(Mathf.Abs(lastVel.z), Is.LessThan(0.001f));

    // Huge single-frame spike is clamped to MaxOwnerLocalSpeed.
    var spikeVel = CharacterVehicleSyncCore.ComputeOwnerLocalVelocity(ref state, anchorA, new Vector3(localX + 50f, 0f, 2f), 0.02f);
    Assert.That(spikeVel.magnitude, Is.LessThanOrEqualTo(CharacterVehicleSyncCore.MaxOwnerLocalSpeed + 0.001f));

    // Switching anchor resets velocity cleanly.
    var switchVel = CharacterVehicleSyncCore.ComputeOwnerLocalVelocity(ref state, anchorB, Vector3.zero, 0.02f);
    Assert.That(switchVel, Is.EqualTo(Vector3.zero));
    Assert.That(state.LastAnchorInstanceId, Is.EqualTo(anchorB));

    // Stale dt (> OwnerMaxSampleDeltaTime) or invalid dt resets cleanly.
    Assert.That(CharacterVehicleSyncCore.ComputeOwnerLocalVelocity(ref state, anchorB, Vector3.one, 1.0f), Is.EqualTo(Vector3.zero));
    Assert.That(CharacterVehicleSyncCore.ComputeOwnerLocalVelocity(ref state, anchorB, Vector3.one, 0f), Is.EqualTo(Vector3.zero));
    Assert.That(CharacterVehicleSyncCore.ComputeOwnerLocalVelocity(ref state, anchorB, Vector3.one, float.NaN), Is.EqualTo(Vector3.zero));

    // Non-finite position resets HasSample and returns zero.
    Assert.That(
      CharacterVehicleSyncCore.ComputeOwnerLocalVelocity(ref state, anchorB, new Vector3(float.NaN, 0f, 0f), 0.02f),
      Is.EqualTo(Vector3.zero));
    Assert.That(state.HasSample, Is.False);

    // Stopping after walking decays cleanly back to exact Vector3.zero below stationary threshold.
    CharacterVehicleSyncCore.ComputeOwnerLocalVelocity(ref state, anchorA, Vector3.zero, 0.02f);
    CharacterVehicleSyncCore.ComputeOwnerLocalVelocity(ref state, anchorA, new Vector3(0.02f, 0f, 0f), 0.02f);
    for (var i = 0; i < 40; i++)
    {
      lastVel = CharacterVehicleSyncCore.ComputeOwnerLocalVelocity(ref state, anchorA, new Vector3(0.02f, 0f, 0f), 0.02f);
    }
    Assert.That(lastVel, Is.EqualTo(Vector3.zero));
  }

  [Test]
  public void IngestAndStepRenderPose_BlendsSmoothlyOnBoard_BoundsExtrapolation_AndSnapsOnTeleport()
  {
    var state = default(RemoteCharacterVehicleState);

    // Uninitialized state returns zero / false safely.
    Assert.That(CharacterVehicleSyncCore.ComputePredictedLocalTarget(in state), Is.EqualTo(Vector3.zero));
    Assert.That(CharacterVehicleSyncCore.StepRenderPose(ref state, 1f / 60f), Is.False);

    // Non-finite incoming position is ignored cleanly.
    CharacterVehicleSyncCore.IngestNetworkSample(
      ref state, 1u, new Vector3(float.NaN, 0f, 0f), Quaternion.identity, Vector3.zero, Vector3.zero, Quaternion.identity, true);
    Assert.That(state.HasPose, Is.False);

    // First board within 5m blends smoothly from current local pose (no visual pop).
    var targetRot = RailSplineEvaluator.CreateYawPitchQuaternion(90f, 0f);
    CharacterVehicleSyncCore.IngestNetworkSample(
      ref state, 1u, new Vector3(1.0f, 0f, 0f), targetRot, new Vector3(2f, 0f, 0f),
      currentLocalPosition: new Vector3(0.6f, 0f, 0f), currentLocalRotation: Quaternion.identity, isFirstBoardFrame: true);
    Assert.That(state.HasPose, Is.True);
    Assert.That(state.SmoothedLocalPosition.x, Is.EqualTo(0.6f).Within(0.0001f));

    // Invalid / non-positive dt preserves current pose safely.
    Assert.That(CharacterVehicleSyncCore.StepRenderPose(ref state, 0f), Is.True);
    Assert.That(CharacterVehicleSyncCore.StepRenderPose(ref state, float.NaN), Is.True);
    Assert.That(state.SmoothedLocalPosition.x, Is.EqualTo(0.6f).Within(0.0001f));

    // Invalid smoothing rates fall back to defaults cleanly, and rotation smoothly slerps toward targetRot.
    Assert.That(CharacterVehicleSyncCore.StepRenderPose(ref state, 1f / 60f, float.NaN, -5f), Is.True);
    Assert.That(state.SmoothedLocalPosition.x, Is.GreaterThan(0.6f));
    Assert.That(state.SmoothedLocalPosition.x, Is.LessThan(1.1f));
    var rotAngleAfterOneFrame = Quaternion.Angle(state.SmoothedLocalRotation, targetRot);
    Assert.That(rotAngleAfterOneFrame, Is.LessThan(90f));
    Assert.That(rotAngleAfterOneFrame, Is.GreaterThan(10f));

    // Also test SlerpQuaternion hemisphere flip (negative dot), nearly identical quaternions, and degenerate inputs.
    var negTarget = new Quaternion(-targetRot.x, -targetRot.y, -targetRot.z, -targetRot.w);
    var slerpMid = CharacterVehicleSyncCore.SlerpQuaternion(Quaternion.identity, negTarget, 0.5f);
    Assert.That(Quaternion.Angle(slerpMid, RailSplineEvaluator.CreateYawPitchQuaternion(45f, 0f)), Is.LessThan(0.1f));
    var nearIdent = CharacterVehicleSyncCore.SlerpQuaternion(Quaternion.identity, Quaternion.identity, 0.5f);
    Assert.That(Quaternion.Angle(nearIdent, Quaternion.identity), Is.LessThan(0.01f));
    Assert.That(CharacterVehicleSyncCore.SlerpQuaternion(new Quaternion(0f, 0f, 0f, 0f), new Quaternion(0f, 0f, 0f, 0f), 0.5f), Is.EqualTo(Quaternion.identity));
    Assert.That(CharacterVehicleSyncCore.InvertQuaternion(new Quaternion(0f, 0f, 0f, 0f)), Is.EqualTo(Quaternion.identity));

    // Extrapolation stays strictly bounded even if no new packet arrives for 1.5 seconds.
    for (var i = 0; i < 90; i++)
    {
      CharacterVehicleSyncCore.StepRenderPose(ref state, 1f / 60f);
    }
    var predicted = CharacterVehicleSyncCore.ComputePredictedLocalTarget(in state);
    Assert.That(predicted.x - state.TargetLocalPosition.x,
      Is.LessThanOrEqualTo(CharacterVehicleSyncCore.MaxLocalExtrapolationDistance + 0.001f));
    Assert.That(predicted.x - state.TargetLocalPosition.x,
      Is.EqualTo(2f * CharacterVehicleSyncCore.MaxLocalExtrapolationSeconds).Within(0.001f));

    // Extreme velocity gets clamped to MaxOwnerLocalSpeed and extrapolation distance capped at MaxLocalExtrapolationDistance.
    CharacterVehicleSyncCore.IngestNetworkSample(
      ref state, 2u, new Vector3(1.5f, 0f, 0f), new Quaternion(0f, 0f, 0f, 0f), new Vector3(200f, 0f, 0f),
      state.SmoothedLocalPosition, state.SmoothedLocalRotation, isFirstBoardFrame: false);
    Assert.That(state.PacketAgeSeconds, Is.EqualTo(0f));
    Assert.That(state.TargetLocalRotation, Is.EqualTo(Quaternion.identity));
    Assert.That(state.TargetLocalVelocity.magnitude, Is.EqualTo(CharacterVehicleSyncCore.MaxOwnerLocalSpeed).Within(0.001f));

    // Same data revision preserves PacketAgeSeconds; after 0.2s, offset is capped at MaxLocalExtrapolationDistance (0.75m).
    CharacterVehicleSyncCore.StepRenderPose(ref state, 0.2f);
    CharacterVehicleSyncCore.IngestNetworkSample(
      ref state, 2u, new Vector3(1.5f, 0f, 0f), targetRot, new Vector3(float.NaN, 0f, 0f),
      state.SmoothedLocalPosition, state.SmoothedLocalRotation, isFirstBoardFrame: false);
    Assert.That(state.PacketAgeSeconds, Is.EqualTo(0.2f).Within(0.001f));
    Assert.That(state.TargetLocalVelocity, Is.EqualTo(Vector3.zero));
    Assert.That(CharacterVehicleSyncCore.ComputePredictedLocalTarget(in state), Is.EqualTo(new Vector3(1.5f, 0f, 0f)));

    // Extreme velocity cap check on predicted offset (> 0.75m -> clamped to 0.75m).
    state.TargetLocalVelocity = new Vector3(25f, 0f, 0f);
    var cappedTarget = CharacterVehicleSyncCore.ComputePredictedLocalTarget(in state);
    Assert.That(cappedTarget.x - state.TargetLocalPosition.x,
      Is.EqualTo(CharacterVehicleSyncCore.MaxLocalExtrapolationDistance).Within(0.001f));

    // Large local jump (>= TeleportSnapDistance) snaps cleanly to TargetLocalPosition.
    CharacterVehicleSyncCore.IngestNetworkSample(
      ref state, 3u, new Vector3(20f, 0f, 0f), targetRot, Vector3.zero,
      state.SmoothedLocalPosition, state.SmoothedLocalRotation, isFirstBoardFrame: false);
    CharacterVehicleSyncCore.StepRenderPose(ref state, 1f / 60f);
    Assert.That(state.SmoothedLocalPosition, Is.EqualTo(new Vector3(20f, 0f, 0f)));
    Assert.That(Quaternion.Angle(state.SmoothedLocalRotation, targetRot), Is.LessThan(0.01f));

    // First board farther than TeleportSnapDistance snaps immediately on ingest.
    var farState = default(RemoteCharacterVehicleState);
    CharacterVehicleSyncCore.IngestNetworkSample(
      ref farState, 1u, new Vector3(12f, 0f, 0f), targetRot, Vector3.zero,
      currentLocalPosition: Vector3.zero, currentLocalRotation: Quaternion.identity, isFirstBoardFrame: true);
    Assert.That(farState.SmoothedLocalPosition, Is.EqualTo(new Vector3(12f, 0f, 0f)));
  }
}
