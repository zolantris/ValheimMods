// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using UnityEngine;

namespace ValheimVehicles.SharedScripts.EdgeClimb
{
  /// <summary>
  /// Pure C# 9.0 distance-driven procedural 4-limb climbing IK pose generator in the hull
  /// tangent plane for both vertical climbing and 360-degree horizontal shimmying, plus vault blend.
  /// </summary>
  public static class EdgeClimbIKCore
  {
    public const float DefaultStrideDistance = 0.45f;
    private const float LateralHandOffset = 0.28f;
    private const float LateralFootOffset = 0.24f;
    private const float BaseHandHeightOffset = 1.35f;
    private const float BaseFootHeightOffset = 0.25f;
    private const float SurfaceInset = 0.02f;
    private const float ReachAmplitude = 0.22f;
    private const float SwingOutwardLift = 0.09f;

    public static void Reset(ref EdgeClimbIKState state)
    {
      state.TravelAccumulator = 0f;
      state.LastMoveDirection = Vector2.up;
      state.IsInitialized = false;
    }

    public static EdgeClimbIKPose AdvanceAndComputePose(
      ref EdgeClimbIKState state,
      EdgeClimbState climbState,
      Vector3 localPoint,
      Vector3 localNormal,
      Vector2 moveInput,
      float travelDelta,
      float vaultNormalizedTime,
      float strideDistance = DefaultStrideDistance)
    {
      if (climbState == EdgeClimbState.Idle || !EdgeClimbSurfaceCore.IsFinite(localPoint))
      {
        return default;
      }

      var frame = EdgeClimbSurfaceCore.BuildTangentFrame(localNormal);
      if (!frame.IsValid)
      {
        return default;
      }

      if (!state.IsInitialized)
      {
        state.LastMoveDirection = Vector2.up;
        state.IsInitialized = true;
      }

      if (EdgeClimbSurfaceCore.IsFinite(travelDelta) && travelDelta > 0f)
      {
        state.TravelAccumulator += travelDelta;
      }

      var normalizedInput = EdgeClimbMovementCore.NormalizeInput(moveInput);
      if (normalizedInput.sqrMagnitude > 0.0001f)
      {
        state.LastMoveDirection = normalizedInput.normalized;
      }

      var safeStride = EdgeClimbSurfaceCore.IsFinite(strideDistance) && strideDistance > 0.05f
        ? strideDistance
        : DefaultStrideDistance;

      if (climbState == EdgeClimbState.Vaulting)
      {
        var vt = EdgeClimbSurfaceCore.IsFinite(vaultNormalizedTime) ? Mathf.Clamp01(vaultNormalizedTime) : 0f;
        var handHeight = Mathf.Lerp(BaseHandHeightOffset * 0.72f, 0.35f, vt);
        var handInward = -frame.Normal * Mathf.Lerp(0.05f, 0.22f, vt);
        var footHeight = Mathf.Lerp(BaseFootHeightOffset, 0.55f, vt);

        return new EdgeClimbIKPose
        {
          IsActive = true,
          LeftHandLocal = localPoint - frame.RightTangent * LateralHandOffset + frame.UpTangent * handHeight + handInward,
          RightHandLocal = localPoint + frame.RightTangent * LateralHandOffset + frame.UpTangent * handHeight + handInward,
          LeftFootLocal = localPoint - frame.RightTangent * LateralFootOffset + frame.UpTangent * footHeight + frame.Normal * SurfaceInset,
          RightFootLocal = localPoint + frame.RightTangent * LateralFootOffset + frame.UpTangent * footHeight + frame.Normal * SurfaceInset,
          HandWeight = Mathf.Lerp(1f, 0.25f, vt),
          FootWeight = Mathf.Lerp(1f, 0f, Mathf.Clamp01(vt * 2f))
        };
      }

      // Compute alternating left/right stride phase along the 2D movement vector on the hull tangent plane.
      var cycle = (state.TravelAccumulator / (safeStride * 2f)) % 1f;

      var leftSwing = EvaluateLimbSwing(cycle, out var leftReach);
      var rightPhase = (cycle + 0.5f) % 1f;
      var rightSwing = EvaluateLimbSwing(rightPhase, out var rightReach);

      var moveTangentDir =
        frame.RightTangent * state.LastMoveDirection.x +
        frame.UpTangent * state.LastMoveDirection.y;

      var leftOffset = moveTangentDir * (leftReach * ReachAmplitude) + frame.Normal * (SurfaceInset + leftSwing * SwingOutwardLift);
      var rightOffset = moveTangentDir * (rightReach * ReachAmplitude) + frame.Normal * (SurfaceInset + rightSwing * SwingOutwardLift);

      // Diagonal-pair opposition: left hand pairs with right foot for natural climbing gait.
      var leftHand = localPoint - frame.RightTangent * LateralHandOffset + frame.UpTangent * BaseHandHeightOffset + leftOffset;
      var rightHand = localPoint + frame.RightTangent * LateralHandOffset + frame.UpTangent * BaseHandHeightOffset + rightOffset;
      var leftFoot = localPoint - frame.RightTangent * LateralFootOffset + frame.UpTangent * BaseFootHeightOffset + rightOffset;
      var rightFoot = localPoint + frame.RightTangent * LateralFootOffset + frame.UpTangent * BaseFootHeightOffset + leftOffset;

      return new EdgeClimbIKPose
      {
        IsActive = true,
        LeftHandLocal = leftHand,
        RightHandLocal = rightHand,
        LeftFootLocal = leftFoot,
        RightFootLocal = rightFoot,
        HandWeight = 1f,
        FootWeight = 1f
      };
    }

    private static float EvaluateLimbSwing(float phase, out float reach)
    {
      // [0..0.5): limb reaches forward with an outward swing arc;
      // [0.5..1.0): limb plants on the hull and pulls back smoothly.
      if (phase < 0.5f)
      {
        var t = phase * 2f;
        var smooth = Mathf.SmoothStep(0f, 1f, t);
        reach = Mathf.Lerp(-1f, 1f, smooth);
        return Mathf.Sin(t * Mathf.PI);
      }

      var pullT = (phase - 0.5f) * 2f;
      var pullSmooth = Mathf.SmoothStep(0f, 1f, pullT);
      reach = Mathf.Lerp(1f, -1f, pullSmooth);
      return 0f;
    }
  }
}
