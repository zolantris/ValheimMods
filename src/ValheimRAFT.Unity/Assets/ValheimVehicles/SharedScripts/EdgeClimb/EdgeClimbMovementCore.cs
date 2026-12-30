// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using UnityEngine;

namespace ValheimVehicles.SharedScripts.EdgeClimb
{
  /// <summary>
  /// Pure C# 9.0 360-degree perimeter climb movement planner, camera-aligned horizontal
  /// direction resolver, corner-wrap probe trigger, and jump-off velocity calculator.
  /// </summary>
  public static class EdgeClimbMovementCore
  {
    private const float InputDeadzone = 0.01f;
    private const float CameraAlignmentDotThreshold = 0.15f;

    public static Vector2 NormalizeInput(Vector2 rawInput)
    {
      if (!EdgeClimbSurfaceCore.IsFinite(rawInput))
      {
        return Vector2.zero;
      }

      var sqrMag = rawInput.sqrMagnitude;
      if (sqrMag < InputDeadzone * InputDeadzone)
      {
        return Vector2.zero;
      }

      if (sqrMag > 1f)
      {
        return rawInput / Mathf.Sqrt(sqrMag);
      }

      return rawInput;
    }

    public static float ResolveHorizontalInput(
      float horizontalInput,
      Vector3 rightTangent,
      Vector3 cameraRightLocal,
      bool hasCameraRight,
      bool useCameraAlignedTraversal)
    {
      if (!EdgeClimbSurfaceCore.IsFinite(horizontalInput) || Mathf.Abs(horizontalInput) < InputDeadzone)
      {
        return 0f;
      }

      if (!useCameraAlignedTraversal || !hasCameraRight)
      {
        return horizontalInput;
      }

      if (!EdgeClimbSurfaceCore.TryNormalize(rightTangent, out var rightNorm) ||
          !EdgeClimbSurfaceCore.TryNormalize(cameraRightLocal, out var camRightNorm))
      {
        return horizontalInput;
      }

      var alignment = Vector3.Dot(camRightNorm, rightNorm);
      if (Mathf.Abs(alignment) < CameraAlignmentDotThreshold)
      {
        return horizontalInput;
      }

      return alignment >= 0f ? horizontalInput : -horizontalInput;
    }

    public static EdgeClimbStepPlan ComputeStepPlan(
      in EdgeClimbStepRequest request,
      in EdgeClimbConfigSnapshot config)
    {
      var frame = EdgeClimbSurfaceCore.BuildTangentFrame(request.CurrentLocalNormal);
      if (!frame.IsValid || !EdgeClimbSurfaceCore.IsFinite(request.CurrentLocalPoint) ||
          !EdgeClimbSurfaceCore.IsFinite(request.DeltaTime) || request.DeltaTime <= 0f)
      {
        return new EdgeClimbStepPlan
        {
          HasMovement = false,
          CandidateLocalPoint = EdgeClimbSurfaceCore.IsFinite(request.CurrentLocalPoint)
            ? request.CurrentLocalPoint
            : Vector3.zero,
          CornerWrapProbeLocalPoint = EdgeClimbSurfaceCore.IsFinite(request.CurrentLocalPoint)
            ? request.CurrentLocalPoint
            : Vector3.zero,
          ResolvedInput = Vector2.zero,
          RequestedTravelDistance = 0f,
          Frame = frame
        };
      }

      var normalizedInput = NormalizeInput(request.MoveInput);
      var resolvedX = ResolveHorizontalInput(
        normalizedInput.x,
        frame.RightTangent,
        request.CameraRightLocal,
        request.HasCameraRight,
        config.UseCameraAlignedTraversal);
      var resolvedY = normalizedInput.y;
      var resolvedInput = new Vector2(resolvedX, resolvedY);

      if (resolvedInput.sqrMagnitude < InputDeadzone * InputDeadzone)
      {
        return new EdgeClimbStepPlan
        {
          HasMovement = false,
          CandidateLocalPoint = request.CurrentLocalPoint,
          CornerWrapProbeLocalPoint = request.CurrentLocalPoint,
          ResolvedInput = Vector2.zero,
          RequestedTravelDistance = 0f,
          Frame = frame
        };
      }

      var sprintMult = request.IsSprinting && config.RunSpeedMultiplier > 0f
        ? config.RunSpeedMultiplier
        : 1f;
      var horizSpeed = Mathf.Max(0f, config.HorizontalSpeed) * sprintMult;
      var vertSpeed = Mathf.Max(0f, config.VerticalSpeed) * sprintMult;

      var displacement =
        frame.RightTangent * (resolvedX * horizSpeed * request.DeltaTime) +
        frame.UpTangent * (resolvedY * vertSpeed * request.DeltaTime);

      var maxSpeed = Mathf.Max(horizSpeed, vertSpeed);
      var maxStep = maxSpeed * request.DeltaTime;
      var requestedDist = displacement.magnitude;
      if (requestedDist > maxStep && requestedDist > 1e-6f)
      {
        displacement *= maxStep / requestedDist;
        requestedDist = maxStep;
      }

      var candidateLocal = request.CurrentLocalPoint + displacement;
      var inset = Mathf.Max(0f, config.CornerWrapInset);
      var cornerWrapProbe = candidateLocal - frame.Normal * inset;

      return new EdgeClimbStepPlan
      {
        HasMovement = requestedDist > 1e-5f,
        CandidateLocalPoint = candidateLocal,
        CornerWrapProbeLocalPoint = cornerWrapProbe,
        ResolvedInput = resolvedInput,
        RequestedTravelDistance = requestedDist,
        Frame = frame
      };
    }

    public static bool ShouldTriggerCornerWrap(
      float requestedTravelDistance,
      float projectedTravelDistance,
      float horizontalInput,
      float minTravelRatio)
    {
      if (!EdgeClimbSurfaceCore.IsFinite(requestedTravelDistance) ||
          !EdgeClimbSurfaceCore.IsFinite(projectedTravelDistance) ||
          !EdgeClimbSurfaceCore.IsFinite(horizontalInput) ||
          !EdgeClimbSurfaceCore.IsFinite(minTravelRatio))
      {
        return false;
      }

      if (Mathf.Abs(horizontalInput) < InputDeadzone || requestedTravelDistance <= 1e-4f)
      {
        return false;
      }

      var ratio = Mathf.Clamp01(minTravelRatio);
      return projectedTravelDistance < requestedTravelDistance * ratio;
    }

    public static EdgeClimbSurfaceMode ResolveSurfaceMode(bool enablePieceSurfaceClimbMode, bool shiftHeld)
    {
      return enablePieceSurfaceClimbMode && shiftHeld
        ? EdgeClimbSurfaceMode.PieceSurface
        : EdgeClimbSurfaceMode.ConvexHull;
    }

    public static EdgeClimbJumpExitDirection ResolveJumpExitDirection(
      float verticalInput,
      Vector3 worldNormal,
      Vector3 cameraForwardWorld,
      bool hasCameraForward)
    {
      if (EdgeClimbSurfaceCore.IsFinite(verticalInput))
      {
        if (verticalInput > 0.1f)
        {
          return EdgeClimbJumpExitDirection.ForwardInward;
        }

        if (verticalInput < -0.1f)
        {
          return EdgeClimbJumpExitDirection.BackwardOutward;
        }
      }

      if (hasCameraForward &&
          EdgeClimbSurfaceCore.TryNormalize(Vector3.ProjectOnPlane(-worldNormal, Vector3.up), out var inwardHorizontal) &&
          EdgeClimbSurfaceCore.TryNormalize(Vector3.ProjectOnPlane(cameraForwardWorld, Vector3.up), out var camForwardHorizontal))
      {
        if (Vector3.Dot(camForwardHorizontal, inwardHorizontal) > 0.25f)
        {
          return EdgeClimbJumpExitDirection.ForwardInward;
        }
      }

      return EdgeClimbJumpExitDirection.BackwardOutward;
    }

    public static Vector3 ComputeJumpForwardVelocity(
      Vector3 worldNormal,
      float horizontalSpeed,
      float verticalSpeed)
    {
      return ComputeJumpOffVelocity(-worldNormal, horizontalSpeed, verticalSpeed);
    }

    public static Vector3 ResolveJumpExitVelocity(
      float verticalInput,
      Vector3 worldNormal,
      Vector3 cameraForwardWorld,
      bool hasCameraForward,
      in EdgeClimbConfigSnapshot config,
      out EdgeClimbJumpExitDirection direction)
    {
      direction = ResolveJumpExitDirection(verticalInput, worldNormal, cameraForwardWorld, hasCameraForward);
      if (direction == EdgeClimbJumpExitDirection.ForwardInward)
      {
        return ComputeJumpForwardVelocity(
          worldNormal,
          config.JumpForwardHorizontalSpeed,
          config.JumpForwardVerticalSpeed);
      }

      return ComputeJumpOffVelocity(
        worldNormal,
        config.JumpOffHorizontalSpeed,
        config.JumpOffVerticalSpeed);
    }

    public static Vector3 ComputeJumpOffVelocity(
      Vector3 worldNormal,
      float horizontalSpeed,
      float verticalSpeed)
    {
      var hSpeed = EdgeClimbSurfaceCore.IsFinite(horizontalSpeed) ? Mathf.Max(0f, horizontalSpeed) : 0f;
      var vSpeed = EdgeClimbSurfaceCore.IsFinite(verticalSpeed) ? verticalSpeed : 0f;

      Vector3 outwardDir;
      if (!EdgeClimbSurfaceCore.TryNormalize(Vector3.ProjectOnPlane(worldNormal, Vector3.up), out outwardDir))
      {
        if (!EdgeClimbSurfaceCore.TryNormalize(worldNormal, out outwardDir))
        {
          outwardDir = Vector3.zero;
        }
      }

      return outwardDir * hSpeed + Vector3.up * vSpeed;
    }
  }
}
