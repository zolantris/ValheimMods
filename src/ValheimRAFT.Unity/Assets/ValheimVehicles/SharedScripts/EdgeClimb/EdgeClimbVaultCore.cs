// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using UnityEngine;

namespace ValheimVehicles.SharedScripts.EdgeClimb
{
  /// <summary>
  /// Pure C# 9.0 top-edge crest detection, deck landing probe geometry, smooth two-segment
  /// mantle arc interpolation, and bottom/water/damage release logic.
  /// </summary>
  public static class EdgeClimbVaultCore
  {
    private const float CrestInputThreshold = 0.1f;
    private const float HeightCrestMinProgressRatio = 0.35f;
    private const float VaultLipClearanceHeight = 0.35f;
    private const float VaultRisePhaseSplit = 0.45f;

    public static EdgeClimbVaultDecision EvaluateTopEdge(
      Vector3 localPoint,
      Vector3 newLocalNormal,
      Vector3 previousLocalNormal,
      Bounds localHullBounds,
      float verticalInput,
      bool jumpPressed,
      float verticalProgressRatio,
      in EdgeClimbConfigSnapshot config)
    {
      var wantsUp = (EdgeClimbSurfaceCore.IsFinite(verticalInput) && verticalInput > CrestInputThreshold) || jumpPressed;
      if (!wantsUp || !EdgeClimbSurfaceCore.IsFinite(localPoint))
      {
        return default;
      }

      var isNormalCrest = EdgeClimbSurfaceCore.IsTopDeckNormal(newLocalNormal, config.MaxClimbableNormalUpDot);

      var isHeightCrest = false;
      if (localHullBounds.size.y > 0.01f && EdgeClimbSurfaceCore.IsFinite(verticalProgressRatio))
      {
        var chestY = localPoint.y + config.PlayerChestOffset;
        var crestThresholdY = localHullBounds.max.y - config.TopEdgeCrestMargin;
        if (chestY >= crestThresholdY && (jumpPressed || verticalProgressRatio < HeightCrestMinProgressRatio))
        {
          isHeightCrest = true;
        }
      }

      if (!isNormalCrest && !isHeightCrest)
      {
        return default;
      }

      var inwardDir = ResolveInwardHorizontalDirection(localPoint, previousLocalNormal, newLocalNormal, localHullBounds);
      return new EdgeClimbVaultDecision
      {
        ShouldAttemptVault = true,
        IsNormalCrest = isNormalCrest,
        IsHeightCrest = isHeightCrest,
        InwardLocalDir = inwardDir
      };
    }

    public static Vector3 ResolveInwardHorizontalDirection(
      Vector3 localPoint,
      Vector3 previousLocalNormal,
      Vector3 newLocalNormal,
      Bounds localHullBounds)
    {
      if (EdgeClimbSurfaceCore.TryNormalize(Vector3.ProjectOnPlane(-previousLocalNormal, Vector3.up), out var dir))
      {
        return dir;
      }

      if (EdgeClimbSurfaceCore.TryNormalize(Vector3.ProjectOnPlane(-newLocalNormal, Vector3.up), out dir))
      {
        return dir;
      }

      var toCenter = localHullBounds.center - localPoint;
      if (EdgeClimbSurfaceCore.TryNormalize(Vector3.ProjectOnPlane(toCenter, Vector3.up), out dir))
      {
        return dir;
      }

      return Vector3.forward;
    }

    public static Vector3 ComputeDeckProbeOriginLocal(
      Vector3 edgeLocalPoint,
      Vector3 inwardLocalDir,
      float inwardOffset,
      float probeHeight)
    {
      if (!EdgeClimbSurfaceCore.IsFinite(edgeLocalPoint))
      {
        return Vector3.zero;
      }

      if (!EdgeClimbSurfaceCore.TryNormalize(inwardLocalDir, out var inwardNorm))
      {
        inwardNorm = Vector3.forward;
      }

      var safeInward = EdgeClimbSurfaceCore.IsFinite(inwardOffset) ? Mathf.Max(0f, inwardOffset) : 0f;
      var safeHeight = EdgeClimbSurfaceCore.IsFinite(probeHeight) ? Mathf.Max(0f, probeHeight) : 0f;

      return edgeLocalPoint + inwardNorm * safeInward + Vector3.up * safeHeight;
    }

    public static bool ShouldProbePieceEntrance(
      EdgeClimbSurfaceMode surfaceMode,
      float verticalInput,
      bool jumpPressed)
    {
      if (surfaceMode != EdgeClimbSurfaceMode.PieceSurface)
      {
        return false;
      }

      return jumpPressed || (EdgeClimbSurfaceCore.IsFinite(verticalInput) && verticalInput > CrestInputThreshold);
    }

    public static Vector3 ComputeEntranceProbePointLocal(
      Vector3 edgeLocalPoint,
      Vector3 localNormal,
      float inwardDepth,
      float verticalOffset)
    {
      if (!EdgeClimbSurfaceCore.IsFinite(edgeLocalPoint))
      {
        return Vector3.zero;
      }

      if (!EdgeClimbSurfaceCore.TryNormalize(Vector3.ProjectOnPlane(-localNormal, Vector3.up), out var inwardDir))
      {
        if (!EdgeClimbSurfaceCore.TryNormalize(-localNormal, out inwardDir))
        {
          inwardDir = Vector3.forward;
        }
      }

      var safeDepth = EdgeClimbSurfaceCore.IsFinite(inwardDepth) ? Mathf.Max(0.2f, inwardDepth) : 1.0f;
      var safeVert = EdgeClimbSurfaceCore.IsFinite(verticalOffset) ? verticalOffset : 0f;
      return edgeLocalPoint + inwardDir * safeDepth + Vector3.up * safeVert;
    }

    public static Vector3 EvaluateVaultArc(
      Vector3 startLocalPos,
      Vector3 targetDeckLocalPos,
      float normalizedTime)
    {
      if (!EdgeClimbSurfaceCore.IsFinite(startLocalPos) || !EdgeClimbSurfaceCore.IsFinite(targetDeckLocalPos))
      {
        return EdgeClimbSurfaceCore.IsFinite(targetDeckLocalPos) ? targetDeckLocalPos : Vector3.zero;
      }

      var t = EdgeClimbSurfaceCore.IsFinite(normalizedTime) ? Mathf.Clamp01(normalizedTime) : 1f;
      var apexY = Mathf.Max(startLocalPos.y, targetDeckLocalPos.y) + VaultLipClearanceHeight;

      if (t <= VaultRisePhaseSplit)
      {
        var phaseT = t / VaultRisePhaseSplit;
        var smoothT = Mathf.SmoothStep(0f, 1f, phaseT);
        var xzWeight = smoothT * 0.25f;
        var x = Mathf.Lerp(startLocalPos.x, targetDeckLocalPos.x, xzWeight);
        var z = Mathf.Lerp(startLocalPos.z, targetDeckLocalPos.z, xzWeight);
        var y = Mathf.Lerp(startLocalPos.y, apexY, smoothT);
        return new Vector3(x, y, z);
      }
      else
      {
        var phaseT = (t - VaultRisePhaseSplit) / (1f - VaultRisePhaseSplit);
        var smoothT = Mathf.SmoothStep(0f, 1f, phaseT);
        var xzWeight = Mathf.Lerp(0.25f, 1f, smoothT);
        var x = Mathf.Lerp(startLocalPos.x, targetDeckLocalPos.x, xzWeight);
        var z = Mathf.Lerp(startLocalPos.z, targetDeckLocalPos.z, xzWeight);
        var y = Mathf.Lerp(apexY, targetDeckLocalPos.y, smoothT);
        return new Vector3(x, y, z);
      }
    }

    public static bool ShouldReleaseAtBottomOrWater(
      float localY,
      Bounds localHullBounds,
      float playerWorldY,
      float waterLevel,
      bool isUnderwaterAccessEnabled,
      float verticalInput,
      in EdgeClimbConfigSnapshot config)
    {
      if (!EdgeClimbSurfaceCore.IsFinite(verticalInput) || verticalInput >= -CrestInputThreshold)
      {
        return false;
      }

      if (EdgeClimbSurfaceCore.IsFinite(localY) && localHullBounds.size.y > 0.01f &&
          localY <= localHullBounds.min.y + config.BottomEdgeReleaseMargin)
      {
        return true;
      }

      if (!isUnderwaterAccessEnabled &&
          EdgeClimbSurfaceCore.IsFinite(playerWorldY) &&
          EdgeClimbSurfaceCore.IsFinite(waterLevel) &&
          playerWorldY <= waterLevel - config.SubmergeReleaseDepth)
      {
        return true;
      }

      return false;
    }

    public static bool ShouldCancelFromDamage(bool cancelOnDamage, float damageAmount, float threshold)
    {
      if (!cancelOnDamage || !EdgeClimbSurfaceCore.IsFinite(damageAmount) || !EdgeClimbSurfaceCore.IsFinite(threshold))
      {
        return false;
      }

      return damageAmount > threshold;
    }

    public static bool IsHullRebuildRecoveryValid(
      Vector3 previousLocalPoint,
      Vector3 resampledLocalPoint,
      float maxJumpDistance)
    {
      if (!EdgeClimbSurfaceCore.IsFinite(previousLocalPoint) ||
          !EdgeClimbSurfaceCore.IsFinite(resampledLocalPoint) ||
          !EdgeClimbSurfaceCore.IsFinite(maxJumpDistance) ||
          maxJumpDistance <= 0f)
      {
        return false;
      }

      var distSqr = (resampledLocalPoint - previousLocalPoint).sqrMagnitude;
      return distSqr <= maxJumpDistance * maxJumpDistance;
    }
  }
}
