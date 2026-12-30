// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;

#nullable enable
namespace ValheimVehicles.SharedScripts.Docking
{
  /// <summary>
  /// Pure C# 9.0 deterministic docking alignment solver, world-angle snapper,
  /// two-phase rotate-first-then-translate evaluator, and parent-child hierarchy guard.
  /// </summary>
  public static class StationDockAlignmentCore
  {
    public static bool IsFinite(float value)
    {
      return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    public static bool IsFinite(Vector3 v)
    {
      return IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);
    }

    public static bool IsFinite(Quaternion q)
    {
      return IsFinite(q.x) && IsFinite(q.y) && IsFinite(q.z) && IsFinite(q.w);
    }

    public static Quaternion SafeNormalize(Quaternion q)
    {
      if (!IsFinite(q))
      {
        return Quaternion.identity;
      }

      var magSq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
      if (magSq <= 1e-8f)
      {
        return Quaternion.identity;
      }

      var invMag = 1f / Mathf.Sqrt(magSq);
      return new Quaternion(q.x * invMag, q.y * invMag, q.z * invMag, q.w * invMag);
    }

    public static Quaternion SafeLookRotation(Vector3 forward, Vector3 up)
    {
      if (!IsFinite(forward) || forward.sqrMagnitude <= 1e-6f)
      {
        return Quaternion.identity;
      }

      var safeUp = IsFinite(up) && up.sqrMagnitude > 1e-6f ? up.normalized : Vector3.up;
      var normForward = forward.normalized;
      if (Mathf.Abs(Vector3.Dot(normForward, safeUp)) > 0.999f)
      {
        safeUp = Mathf.Abs(normForward.y) < 0.99f ? Vector3.up : Vector3.forward;
      }

      return Quaternion.LookRotation(normForward, safeUp);
    }

    /// <summary>
    /// Normalizes the user-configured world yaw snap setting:
    /// - Negative values normalize to auto-snap mode (<see cref="StationDockConstants.AutoWorldYawSnap45Degrees"/>
    ///   or <see cref="StationDockConstants.AutoWorldYawSnap90Degrees"/>).
    /// - Non-negative values normalize to the nearest 45° explicit world yaw angle in [0, 315]
    ///   (0, 45, 90, 135, 180, 225, 270, 315).
    /// </summary>
    public static int NormalizeWorldYawSnapDegrees(int snapDegrees)
    {
      if (snapDegrees < 0)
      {
        return snapDegrees >= -67
          ? StationDockConstants.AutoWorldYawSnap45Degrees
          : StationDockConstants.AutoWorldYawSnap90Degrees;
      }

      var wrapped = ((snapDegrees % 360) + 360) % 360;
      var step = StationDockConstants.WorldYawSnapStepDegrees;
      var snapped = ((int)Mathf.Round(wrapped / (float)step) * step) % 360;
      return snapped;
    }

    /// <summary>
    /// Returns the index in <see cref="StationDockConstants.WorldYawSnapOptions"/> matching
    /// the normalized <paramref name="snapDegrees"/> value.
    /// </summary>
    public static int GetWorldYawSnapOptionIndex(int snapDegrees)
    {
      var normalized = NormalizeWorldYawSnapDegrees(snapDegrees);
      var options = StationDockConstants.WorldYawSnapOptions;
      for (var i = 0; i < options.Length; i++)
      {
        if (options[i] == normalized)
        {
          return i;
        }
      }

      return 0;
    }

    private static readonly string[] CardinalDirections = new string[]
    {
      "N", "NE", "E", "SE", "S", "SW", "W", "NW"
    };

    /// <summary>
    /// Normalizes an arbitrary world Y-axis yaw angle into [0, 360),
    /// where 0° = Cardinal North (+Z), 90° = East (+X), 180° = South (-Z), 270° = West (-X).
    /// </summary>
    public static float NormalizeWorldYawDegrees(float yawDegrees)
    {
      if (!IsFinite(yawDegrees))
      {
        return 0f;
      }

      var wrapped = ((yawDegrees % 360f) + 360f) % 360f;
      return Mathf.Abs(wrapped) < 0.001f || Mathf.Abs(wrapped - 360f) < 0.001f ? 0f : wrapped;
    }

    /// <summary>
    /// Formats a world Y-axis yaw angle with its nearest 8-way compass direction
    /// (0° = N, 90° = E, 180° = S, 270° = W).
    /// </summary>
    public static string FormatWorldYawCardinal(float yawDegrees)
    {
      var normalized = NormalizeWorldYawDegrees(yawDegrees);
      var sector = ((int)Mathf.Round(normalized / 45f)) % 8;
      var rounded = Mathf.RoundToInt(normalized) % 360;
      return string.Format(
        System.Globalization.CultureInfo.InvariantCulture,
        "{0}° ({1})",
        rounded,
        CardinalDirections[sector]);
    }

    /// <summary>
    /// Resolves the target world-space yaw angle in degrees, normalized cleanly to [0, 360):
    /// - Explicit non-negative snap values (0, 45, 90, 135, 180, 225, 270, 315) lock directly to that world yaw.
    /// - Auto snap values (-90 or -45) snap <paramref name="yawDegrees"/> to the nearest 90° or 45° increment.
    /// </summary>
    public static float SnapWorldYawDegrees(float yawDegrees, int snapDegrees)
    {
      var normalized = NormalizeWorldYawSnapDegrees(snapDegrees);
      if (normalized >= 0)
      {
        return normalized;
      }

      if (!IsFinite(yawDegrees))
      {
        return 0f;
      }

      var step = normalized == StationDockConstants.AutoWorldYawSnap45Degrees ? 45f : 90f;
      var wrapped = ((yawDegrees % 360f) + 360f) % 360f;
      var snapped = Mathf.Round(wrapped / step) * step;
      snapped = ((snapped % 360f) + 360f) % 360f;
      return Mathf.Abs(snapped) < 0.001f || Mathf.Abs(snapped - 360f) < 0.001f ? 0f : snapped;
    }

    /// <summary>
    /// Resolves the target dock pose for a Vehicle Station.
    /// Priority 1: linked station-side dock clamp; Priority 2: station configured DockOffset + DockYawOffset.
    /// </summary>
    public static StationDockPose ComputeStationTargetPose(
      Vector3 stationPosition,
      Quaternion stationRotation,
      Vector3 stationDockOffset,
      float stationDockYawOffset,
      DockClampPose? stationClamp)
    {
      if (stationClamp.HasValue && IsFinite(stationClamp.Value.WorldPosition))
      {
        var clamp = stationClamp.Value;
        var clampRot = SafeNormalize(clamp.WorldRotation);
        var forward = IsFinite(clamp.WorldForward) && clamp.WorldForward.sqrMagnitude > 1e-6f
          ? clamp.WorldForward.normalized
          : clampRot * Vector3.forward;
        var up = IsFinite(clamp.WorldUp) && clamp.WorldUp.sqrMagnitude > 1e-6f
          ? clamp.WorldUp.normalized
          : Vector3.up;
        var flatForward = new Vector3(forward.x, 0f, forward.z);
        var yaw = flatForward.sqrMagnitude > 1e-6f
          ? SafeLookRotation(flatForward, Vector3.up).eulerAngles.y
          : clampRot.eulerAngles.y;

        return new StationDockPose(
          clamp.WorldPosition,
          clampRot,
          forward,
          up,
          isStationClamp: true,
          targetYawDegrees: yaw);
      }

      var safePos = IsFinite(stationPosition) ? stationPosition : Vector3.zero;
      var safeRot = SafeNormalize(stationRotation);
      var safeOffset = IsFinite(stationDockOffset) ? stationDockOffset : Vector3.zero;
      var targetYaw = NormalizeWorldYawDegrees(stationDockYawOffset);

      var worldPos = safePos + safeRot * safeOffset;
      var targetRot = Quaternion.Euler(0f, targetYaw, 0f);
      var targetForward = targetRot * Vector3.forward;

      return new StationDockPose(
        worldPos,
        targetRot,
        targetForward,
        Vector3.up,
        isStationClamp: false,
        targetYawDegrees: targetYaw);
    }

    /// <summary>
    /// Picks the best dock clamp index on a vehicle for docking toward <paramref name="targetPosition"/>.
    /// Honors a valid <paramref name="explicitClampIndex"/> when supplied; otherwise picks the clamp
    /// minimizing distance while rewarding facing alignment toward the opposing target forward vector.
    /// </summary>
    public static int SelectBestClampIndex(
      IReadOnlyList<DockClampPose>? clamps,
      Vector3 targetPosition,
      Vector3 targetForward,
      int explicitClampIndex = -1)
    {
      if (clamps == null || clamps.Count == 0 || !IsFinite(targetPosition))
      {
        return -1;
      }

      if (explicitClampIndex >= 0 && explicitClampIndex < clamps.Count &&
          IsFinite(clamps[explicitClampIndex].WorldPosition))
      {
        return explicitClampIndex;
      }

      var desiredFacing = IsFinite(targetForward) && targetForward.sqrMagnitude > 1e-6f
        ? -targetForward.normalized
        : Vector3.zero;

      var bestIndex = -1;
      var bestScore = float.PositiveInfinity;

      for (var i = 0; i < clamps.Count; i++)
      {
        var clamp = clamps[i];
        if (!IsFinite(clamp.WorldPosition)) continue;

        var dist = Vector3.Distance(clamp.WorldPosition, targetPosition);
        var facingPenalty = 0f;
        if (desiredFacing.sqrMagnitude > 1e-6f)
        {
          var clampForward = IsFinite(clamp.WorldForward) && clamp.WorldForward.sqrMagnitude > 1e-6f
            ? clamp.WorldForward.normalized
            : SafeNormalize(clamp.WorldRotation) * Vector3.forward;
          var dot = Mathf.Clamp(Vector3.Dot(clampForward, desiredFacing), -1f, 1f);
          // Range [0..4] meters equivalent penalty for facing away from target clamp.
          facingPenalty = (1f - dot) * 2f;
        }

        var score = dist + facingPenalty;
        if (score < bestScore)
        {
          bestScore = score;
          bestIndex = i;
        }
      }

      return bestIndex;
    }

    /// <summary>
    /// Validates Parent–Child hierarchy invariants:
    /// - Child cannot be a Rail vehicle (Rail vehicles are Parent-only).
    /// - Self-docking is rejected.
    /// - Circular ancestry chains (A -> B -> A) are rejected.
    /// </summary>
    public static StationDockFailureReason ValidateParentChildHierarchy(
      int parentVehicleId,
      int childVehicleId,
      bool isChildRailVehicle,
      Func<int, int>? parentIdLookup)
    {
      if (childVehicleId == 0)
      {
        return StationDockFailureReason.InvalidVehicle;
      }

      if (isChildRailVehicle)
      {
        return StationDockFailureReason.RailCannotBeChild;
      }

      if (parentVehicleId != 0 && parentVehicleId == childVehicleId)
      {
        return StationDockFailureReason.SelfDocking;
      }

      if (parentVehicleId != 0 && parentIdLookup != null)
      {
        var cursor = parentVehicleId;
        var visited = 0;
        const int maxDepth = 32;
        while (cursor != 0 && visited < maxDepth)
        {
          if (cursor == childVehicleId)
          {
            return StationDockFailureReason.CircularParenting;
          }

          var next = parentIdLookup(cursor);
          if (next == cursor)
          {
            break;
          }

          cursor = next;
          visited++;
        }
      }

      return StationDockFailureReason.None;
    }

    /// <summary>
    /// Computes the world-aligned target pose and two-phase durations for docking a vehicle at a Vehicle Station.
    /// Always snaps target world yaw to 45° or 90° with exact 0° pitch/roll so players can build cleanly.
    /// </summary>
    public static StationDockAlignmentResult ComputeStationDockAlignment(
      Vector3 vehicleBodyPosition,
      Quaternion vehicleBodyRotation,
      StationDockVehicleKind vehicleKind,
      IReadOnlyList<DockClampPose>? vehicleClamps,
      StationDockPose stationTargetPose,
      bool requireDockClamp,
      int explicitClampIndex,
      int worldYawSnapDegrees,
      float clampClearanceMeters,
      float yawTurnSpeedDegPerSec,
      float approachSpeedMetersPerSec,
      float waterEquilibriumY = float.NaN,
      float maxWaterDockVerticalDelta = StationDockConstants.DefaultMaxWaterDockVerticalDelta,
      float groundClearanceY = float.NaN,
      Bounds? vehicleHullBounds = null,
      float minClearanceMeters = 0f,
      Vector3? entryExitLocalOffset = null,
      float exitYawOffsetDegrees = 0f,
      DockKeepOutBoxPose? keepOutBox = null)
    {
      var result = new StationDockAlignmentResult();

      if (vehicleKind == StationDockVehicleKind.Rail)
      {
        result.FailureReason = StationDockFailureReason.RailCannotBeChild;
        return result;
      }

      if (!IsFinite(vehicleBodyPosition) || !IsFinite(stationTargetPose.WorldPosition))
      {
        result.FailureReason = StationDockFailureReason.InvalidVehicle;
        return result;
      }

      var safeBodyRot = SafeNormalize(vehicleBodyRotation);
      var safeClearance = IsFinite(clampClearanceMeters) && clampClearanceMeters >= 0f
        ? clampClearanceMeters
        : StationDockConstants.DefaultClampClearanceMeters;

      var clampIndex = SelectBestClampIndex(
        vehicleClamps,
        stationTargetPose.WorldPosition,
        stationTargetPose.WorldForward,
        explicitClampIndex);

      if (requireDockClamp && clampIndex < 0)
      {
        result.FailureReason = StationDockFailureReason.MissingDockClamp;
        return result;
      }

      Vector3 clampWorldPos;
      Quaternion clampWorldRot;
      if (clampIndex >= 0 && vehicleClamps != null)
      {
        var selectedClamp = vehicleClamps[clampIndex];
        clampWorldPos = selectedClamp.WorldPosition;
        clampWorldRot = SafeNormalize(selectedClamp.WorldRotation);
      }
      else
      {
        clampWorldPos = vehicleBodyPosition;
        clampWorldRot = safeBodyRot;
      }

      float rawDesiredYaw;
      if (stationTargetPose.IsStationClamp)
      {
        var flatTargetForward = new Vector3(stationTargetPose.WorldForward.x, 0f, stationTargetPose.WorldForward.z);
        var facingIntoTarget = flatTargetForward.sqrMagnitude > 1e-6f
          ? SafeLookRotation(-flatTargetForward, Vector3.up)
          : Quaternion.Euler(0f, stationTargetPose.TargetYawDegrees + 180f, 0f);
        var rawDesiredRot = facingIntoTarget * Quaternion.Inverse(clampWorldRot) * safeBodyRot;
        rawDesiredYaw = rawDesiredRot.eulerAngles.y;
      }
      else
      {
        rawDesiredYaw = IsFinite(stationTargetPose.TargetYawDegrees)
          ? stationTargetPose.TargetYawDegrees
          : stationTargetPose.WorldRotation.eulerAngles.y;
      }

      var snappedYaw = SnapWorldYawDegrees(rawDesiredYaw, worldYawSnapDegrees);
      var desiredRot = Quaternion.Euler(0f, snappedYaw, 0f);

      var rotationDelta = desiredRot * Quaternion.Inverse(safeBodyRot);
      var anchorWorldOffset = clampWorldPos - vehicleBodyPosition;
      var targetForwardNorm = IsFinite(stationTargetPose.WorldForward) && stationTargetPose.WorldForward.sqrMagnitude > 1e-6f
        ? stationTargetPose.WorldForward.normalized
        : Vector3.forward;
      var targetAnchorPos = stationTargetPose.IsStationClamp
        ? stationTargetPose.WorldPosition + targetForwardNorm * safeClearance
        : stationTargetPose.WorldPosition;

      var desiredPos = targetAnchorPos - (rotationDelta * anchorWorldOffset);

      var safeMinClearance = IsFinite(minClearanceMeters) && minClearanceMeters > 0f
        ? minClearanceMeters
        : 0f;
      var outwardNormal = new Vector3(targetForwardNorm.x, 0f, targetForwardNorm.z);
      if (outwardNormal.sqrMagnitude <= 1e-6f)
      {
        outwardNormal = Vector3.forward;
      }
      else
      {
        outwardNormal.Normalize();
      }

      var hullHalfExtentAlongNormal = 0f;
      var hullSpinRadius = 0f;
      var useKeepOutBox = keepOutBox.HasValue && keepOutBox.Value.Enabled;
      if (vehicleHullBounds.HasValue)
      {
        var bounds = vehicleHullBounds.Value;
        hullHalfExtentAlongNormal = ComputeHullProjectedHalfExtent(bounds.extents, desiredRot, outwardNormal);
        hullSpinRadius = ComputeHullSpinRadius(bounds.extents);

        if (useKeepOutBox)
        {
          desiredPos = EnforceKeepOutBoxClearance(
            desiredPos,
            desiredRot,
            bounds.center,
            bounds.extents,
            keepOutBox!.Value,
            outwardNormal);
        }
        else if (safeMinClearance > 0f)
        {
          desiredPos = EnforceHullClosestPointClearance(
            desiredPos,
            desiredRot,
            bounds.center,
            bounds.extents,
            stationTargetPose.WorldPosition,
            outwardNormal,
            safeMinClearance);
        }
      }
      else if (useKeepOutBox)
      {
        desiredPos = EnforceKeepOutBoxClearance(
          desiredPos,
          desiredRot,
          Vector3.zero,
          Vector3.zero,
          keepOutBox!.Value,
          outwardNormal);
      }
      else if (safeMinClearance > 0f)
      {
        // Even without hull bounds, ensure vehicle center sits at least minClearance in front of dock point.
        var toVehicle = desiredPos - stationTargetPose.WorldPosition;
        var flatProj = Vector3.Dot(new Vector3(toVehicle.x, 0f, toVehicle.z), outwardNormal);
        if (flatProj < safeMinClearance)
        {
          desiredPos += outwardNormal * (safeMinClearance - flatProj);
        }
      }

      desiredPos.y = ApplyVariantVerticalAdjustment(
        vehicleKind,
        desiredPos.y,
        waterEquilibriumY,
        maxWaterDockVerticalDelta,
        groundClearanceY);

      var resolvedEntryOffset = entryExitLocalOffset.HasValue && IsFinite(entryExitLocalOffset.Value)
        ? entryExitLocalOffset.Value
        : StationDockConstants.DefaultEntryExitOffset;
      ComputeEntryExitWorldPose(
        stationTargetPose,
        resolvedEntryOffset,
        exitYawOffsetDegrees,
        safeMinClearance,
        hullSpinRadius,
        out var entryExitWorldPos,
        out var entryExitWorldRot);
      entryExitWorldPos.y = ApplyVariantVerticalAdjustment(
        vehicleKind,
        entryExitWorldPos.y,
        waterEquilibriumY,
        maxWaterDockVerticalDelta,
        groundClearanceY);

      // Docking proceeds directly to the Dock Point (rotate-then-translate) without detouring
      // through the optional Exit Point. Exit Point is used only when the player requests Undock & Exit.
      const bool requiresStaging = false;
      const float stageDur = 0f;
      var phaseStartPos = vehicleBodyPosition;

      ComputeTwoPhaseDurations(
        phaseStartPos,
        safeBodyRot,
        desiredPos,
        desiredRot,
        yawTurnSpeedDegPerSec,
        approachSpeedMetersPerSec,
        out var turnDur,
        out var moveDur,
        out var totalDur,
        out var turnFraction);

      result.IsValid = true;
      result.FailureReason = StationDockFailureReason.None;
      result.SelectedClampIndex = clampIndex;
      result.DesiredWorldPosition = desiredPos;
      result.DesiredWorldRotation = desiredRot;
      result.EntryExitWorldPosition = entryExitWorldPos;
      result.EntryExitWorldRotation = entryExitWorldRot;
      result.RequiresEntryStaging = requiresStaging;
      result.StageDurationSeconds = stageDur;
      result.EffectiveClearanceMeters = safeMinClearance;
      result.HullHalfExtentAlongNormal = hullHalfExtentAlongNormal;
      result.HullSpinRadiusMeters = hullSpinRadius;
      result.SnappedWorldYawDegrees = snappedYaw;
      result.TurnDurationSeconds = turnDur;
      result.MoveDurationSeconds = moveDur;
      result.TotalDurationSeconds = stageDur + totalDur;
      result.TurnFraction = turnFraction;
      return result;
    }

    /// <summary>
    /// Computes the alignment target pose and two-phase durations for Vehicle-to-Vehicle tethering
    /// (including Rail towing Land/Water/Air or Water-to-Water tethering).
    /// Parent never moves; Child aligns its dock clamp to face into Parent's dock clamp.
    /// </summary>
    public static StationDockAlignmentResult ComputeVehicleTetherAlignment(
      Vector3 childBodyPosition,
      Quaternion childBodyRotation,
      StationDockVehicleKind childKind,
      IReadOnlyList<DockClampPose>? childClamps,
      Vector3 parentBodyPosition,
      Quaternion parentBodyRotation,
      IReadOnlyList<DockClampPose>? parentClamps,
      bool requireDockClamp,
      int explicitChildClampIndex,
      float clampClearanceMeters,
      float yawTurnSpeedDegPerSec,
      float approachSpeedMetersPerSec)
    {
      var result = new StationDockAlignmentResult();

      if (childKind == StationDockVehicleKind.Rail)
      {
        result.FailureReason = StationDockFailureReason.RailCannotBeChild;
        return result;
      }

      if (!IsFinite(childBodyPosition) || !IsFinite(parentBodyPosition))
      {
        result.FailureReason = StationDockFailureReason.InvalidVehicle;
        return result;
      }

      var safeChildRot = SafeNormalize(childBodyRotation);
      var safeParentRot = SafeNormalize(parentBodyRotation);
      var safeClearance = IsFinite(clampClearanceMeters) && clampClearanceMeters >= 0f
        ? clampClearanceMeters
        : StationDockConstants.DefaultClampClearanceMeters;

      var parentClampIndex = SelectBestClampIndex(
        parentClamps,
        childBodyPosition,
        childBodyPosition - parentBodyPosition,
        explicitClampIndex: -1);

      if (requireDockClamp && parentClampIndex < 0)
      {
        result.FailureReason = StationDockFailureReason.MissingDockClamp;
        return result;
      }

      Vector3 parentAnchorPos;
      Vector3 parentAnchorForward;
      Vector3 parentAnchorUp;
      if (parentClampIndex >= 0 && parentClamps != null)
      {
        var parentClamp = parentClamps[parentClampIndex];
        parentAnchorPos = parentClamp.WorldPosition;
        parentAnchorForward = IsFinite(parentClamp.WorldForward) && parentClamp.WorldForward.sqrMagnitude > 1e-6f
          ? parentClamp.WorldForward.normalized
          : SafeNormalize(parentClamp.WorldRotation) * Vector3.forward;
        parentAnchorUp = IsFinite(parentClamp.WorldUp) && parentClamp.WorldUp.sqrMagnitude > 1e-6f
          ? parentClamp.WorldUp.normalized
          : Vector3.up;
      }
      else
      {
        parentAnchorPos = parentBodyPosition;
        var toChild = childBodyPosition - parentBodyPosition;
        var flatToChild = new Vector3(toChild.x, 0f, toChild.z);
        parentAnchorForward = flatToChild.sqrMagnitude > 1e-6f
          ? flatToChild.normalized
          : safeParentRot * Vector3.forward;
        parentAnchorUp = safeParentRot * Vector3.up;
      }

      var childClampIndex = SelectBestClampIndex(
        childClamps,
        parentAnchorPos,
        parentAnchorForward,
        explicitChildClampIndex);

      if (requireDockClamp && childClampIndex < 0)
      {
        result.FailureReason = StationDockFailureReason.MissingDockClamp;
        return result;
      }

      Vector3 childClampPos;
      Quaternion childClampRot;
      if (childClampIndex >= 0 && childClamps != null)
      {
        var childClamp = childClamps[childClampIndex];
        childClampPos = childClamp.WorldPosition;
        childClampRot = SafeNormalize(childClamp.WorldRotation);
      }
      else
      {
        childClampPos = childBodyPosition;
        childClampRot = safeChildRot;
      }

      var targetFacing = SafeLookRotation(-parentAnchorForward, parentAnchorUp);
      var rawDesiredRot = targetFacing * Quaternion.Inverse(childClampRot) * safeChildRot;
      // Keep child level in pitch/roll relative to world up while matching yaw to parent clamp.
      var desiredYaw = rawDesiredRot.eulerAngles.y;
      var desiredRot = Quaternion.Euler(0f, desiredYaw, 0f);

      var rotationDelta = desiredRot * Quaternion.Inverse(safeChildRot);
      var anchorWorldOffset = childClampPos - childBodyPosition;
      var targetAnchorPos = parentAnchorPos + parentAnchorForward * safeClearance;
      var desiredPos = targetAnchorPos - (rotationDelta * anchorWorldOffset);

      ComputeTwoPhaseDurations(
        childBodyPosition,
        safeChildRot,
        desiredPos,
        desiredRot,
        yawTurnSpeedDegPerSec,
        approachSpeedMetersPerSec,
        out var turnDur,
        out var moveDur,
        out var totalDur,
        out var turnFraction);

      result.IsValid = true;
      result.FailureReason = StationDockFailureReason.None;
      result.SelectedClampIndex = childClampIndex;
      result.DesiredWorldPosition = desiredPos;
      result.DesiredWorldRotation = desiredRot;
      result.SnappedWorldYawDegrees = desiredYaw;
      result.TurnDurationSeconds = turnDur;
      result.MoveDurationSeconds = moveDur;
      result.TotalDurationSeconds = totalDur;
      result.TurnFraction = turnFraction;
      return result;
    }

    /// <summary>
    /// Variant-aware vertical adjustment:
    /// - Water/Raft: preserves water equilibrium height clamped within maxWaterDockVerticalDelta of dock Y.
    /// - Land: uses the higher of dock Y and groundClearanceY to prevent clipping into terrain/piers.
    /// - Air/Submarine: uses exact 3D desired Y.
    /// </summary>
    public static float ApplyVariantVerticalAdjustment(
      StationDockVehicleKind vehicleKind,
      float desiredY,
      float waterEquilibriumY,
      float maxWaterDockVerticalDelta,
      float groundClearanceY)
    {
      if (!IsFinite(desiredY))
      {
        return 0f;
      }

      switch (vehicleKind)
      {
        case StationDockVehicleKind.Water:
        {
          if (!IsFinite(waterEquilibriumY))
          {
            return desiredY;
          }

          var maxDelta = IsFinite(maxWaterDockVerticalDelta) && maxWaterDockVerticalDelta >= 0f
            ? maxWaterDockVerticalDelta
            : StationDockConstants.DefaultMaxWaterDockVerticalDelta;
          return Mathf.Clamp(waterEquilibriumY, desiredY - maxDelta, desiredY + maxDelta);
        }
        case StationDockVehicleKind.Land:
        {
          if (!IsFinite(groundClearanceY))
          {
            return desiredY;
          }

          return Mathf.Max(desiredY, groundClearanceY);
        }
        default:
          return desiredY;
      }
    }

    /// <summary>
    /// Computes Phase-1 (rotate in place) and Phase-2 (linear translation) durations with smoothstep
    /// peak-rate safety factor (1.5x) matching RailMotionTimeline.ComputeDockingPhaseDurations.
    /// </summary>
    public static void ComputeTwoPhaseDurations(
      Vector3 startPosition,
      Quaternion startRotation,
      Vector3 targetPosition,
      Quaternion targetRotation,
      float yawTurnSpeedDegPerSec,
      float approachSpeedMetersPerSec,
      out float turnDurationSeconds,
      out float moveDurationSeconds,
      out float totalDurationSeconds,
      out float turnFraction)
    {
      turnDurationSeconds = 0f;
      moveDurationSeconds = 0f;
      totalDurationSeconds = 0f;
      turnFraction = 0f;

      var safeStartRot = SafeNormalize(startRotation);
      var safeTargetRot = SafeNormalize(targetRotation);

      var angleDelta = Quaternion.Angle(safeStartRot, safeTargetRot);
      var posDelta = IsFinite(startPosition) && IsFinite(targetPosition)
        ? Vector3.Distance(startPosition, targetPosition)
        : 0f;

      var needsTurn = angleDelta > StationDockConstants.RotationCompletionEpsilonDegrees;
      var needsMove = posDelta > StationDockConstants.TranslationCompletionEpsilonMeters;

      if (!needsTurn && !needsMove)
      {
        return;
      }

      var safeTurnSpeed = IsFinite(yawTurnSpeedDegPerSec) && yawTurnSpeedDegPerSec > 0.01f
        ? yawTurnSpeedDegPerSec
        : StationDockConstants.DefaultYawTurnSpeedDegPerSec;
      var safeApproachSpeed = IsFinite(approachSpeedMetersPerSec) && approachSpeedMetersPerSec > 0.01f
        ? approachSpeedMetersPerSec
        : StationDockConstants.DefaultApproachSpeedMetersPerSec;

      turnDurationSeconds = needsTurn
        ? (angleDelta * StationDockConstants.SmoothstepPeakFactor) / safeTurnSpeed
        : 0f;
      moveDurationSeconds = needsMove
        ? (posDelta * StationDockConstants.SmoothstepPeakFactor) / safeApproachSpeed
        : 0f;

      totalDurationSeconds = turnDurationSeconds + moveDurationSeconds;
      if (totalDurationSeconds < StationDockConstants.MinPhaseDurationSeconds)
      {
        var scale = StationDockConstants.MinPhaseDurationSeconds / Mathf.Max(0.0001f, totalDurationSeconds);
        turnDurationSeconds *= scale;
        moveDurationSeconds *= scale;
        totalDurationSeconds = StationDockConstants.MinPhaseDurationSeconds;
      }

      turnFraction = totalDurationSeconds > 0.0001f
        ? Mathf.Clamp01(turnDurationSeconds / totalDurationSeconds)
        : 0f;
    }

    /// <summary>
    /// Evaluates the deterministic two-phase docking pose at <paramref name="elapsedSeconds"/>.
    /// Guarantees:
    /// - During Phase 1 (Rotating): position stays strictly at <paramref name="startPosition"/>.
    /// - During Phase 2 (Translating): rotation stays strictly at <paramref name="targetRotation"/>.
    /// - Once complete: phase is <see cref="StationDockPhase.Docked"/> at exact target pose.
    /// </summary>
    public static void EvaluateTwoPhasePose(
      Vector3 startPosition,
      Quaternion startRotation,
      Vector3 targetPosition,
      Quaternion targetRotation,
      float elapsedSeconds,
      float turnDurationSeconds,
      float moveDurationSeconds,
      out StationDockPhase activePhase,
      out Vector3 outPosition,
      out Quaternion outRotation)
    {
      var safeStartPos = IsFinite(startPosition) ? startPosition : Vector3.zero;
      var safeTargetPos = IsFinite(targetPosition) ? targetPosition : safeStartPos;
      var safeStartRot = SafeNormalize(startRotation);
      var safeTargetRot = SafeNormalize(targetRotation);

      var safeTurnDur = IsFinite(turnDurationSeconds) && turnDurationSeconds > 0f ? turnDurationSeconds : 0f;
      var safeMoveDur = IsFinite(moveDurationSeconds) && moveDurationSeconds > 0f ? moveDurationSeconds : 0f;
      var totalDur = safeTurnDur + safeMoveDur;

      var safeElapsed = IsFinite(elapsedSeconds) && elapsedSeconds > 0f ? elapsedSeconds : 0f;

      if (totalDur <= 0.0001f || safeElapsed >= totalDur)
      {
        activePhase = StationDockPhase.Docked;
        outPosition = safeTargetPos;
        outRotation = safeTargetRot;
        return;
      }

      if (safeTurnDur > 0.0001f && safeElapsed < safeTurnDur)
      {
        var t = Mathf.Clamp01(safeElapsed / safeTurnDur);
        var smoothT = t * t * (3f - 2f * t);
        activePhase = StationDockPhase.Rotating;
        outPosition = safeStartPos;
        outRotation = Quaternion.Slerp(safeStartRot, safeTargetRot, smoothT);
        return;
      }

      var moveElapsed = safeElapsed - safeTurnDur;
      if (safeMoveDur <= 0.0001f || moveElapsed >= safeMoveDur)
      {
        activePhase = StationDockPhase.Docked;
        outPosition = safeTargetPos;
        outRotation = safeTargetRot;
        return;
      }

      var moveT = Mathf.Clamp01(moveElapsed / safeMoveDur);
      var smoothMoveT = moveT * moveT * (3f - 2f * moveT);
      activePhase = StationDockPhase.Translating;
      outPosition = Vector3.Lerp(safeStartPos, safeTargetPos, smoothMoveT);
      outRotation = safeTargetRot;
    }

    /// <summary>
    /// Computes the half-extent of an oriented bounding box projected onto <paramref name="worldNormal"/>.
    /// </summary>
    public static float ComputeHullProjectedHalfExtent(
      Vector3 localHalfExtents,
      Quaternion worldRotation,
      Vector3 worldNormal)
    {
      if (!IsFinite(localHalfExtents) || !IsFinite(worldNormal) || worldNormal.sqrMagnitude <= 1e-6f)
      {
        return 0f;
      }

      var n = worldNormal.normalized;
      var rot = SafeNormalize(worldRotation);
      var ax = rot * Vector3.right;
      var ay = rot * Vector3.up;
      var az = rot * Vector3.forward;

      var ex = Mathf.Abs(localHalfExtents.x);
      var ey = Mathf.Abs(localHalfExtents.y);
      var ez = Mathf.Abs(localHalfExtents.z);

      return Mathf.Abs(Vector3.Dot(ax, n)) * ex +
             Mathf.Abs(Vector3.Dot(ay, n)) * ey +
             Mathf.Abs(Vector3.Dot(az, n)) * ez;
    }

    /// <summary>
    /// Computes the horizontal circumscribed radius of a vehicle hull so spinning in place
    /// never sweeps into a nearby dock or station.
    /// </summary>
    public static float ComputeHullSpinRadius(Vector3 localHalfExtents)
    {
      if (!IsFinite(localHalfExtents))
      {
        return 0f;
      }

      var ex = Mathf.Abs(localHalfExtents.x);
      var ez = Mathf.Abs(localHalfExtents.z);
      return Mathf.Sqrt(ex * ex + ez * ez);
    }

    /// <summary>
    /// Adjusts <paramref name="candidatePosition"/> outward along <paramref name="outwardNormal"/>
    /// so the closest point on the vehicle's oriented hull bounding box is at least
    /// <paramref name="minClearanceMeters"/> in front of <paramref name="dockPointWorldPosition"/>.
    /// </summary>
    public static Vector3 EnforceHullClosestPointClearance(
      Vector3 candidatePosition,
      Quaternion desiredRotation,
      Vector3 hullLocalCenter,
      Vector3 hullLocalHalfExtents,
      Vector3 dockPointWorldPosition,
      Vector3 outwardNormal,
      float minClearanceMeters)
    {
      if (!IsFinite(candidatePosition) || !IsFinite(dockPointWorldPosition) ||
          !IsFinite(outwardNormal) || outwardNormal.sqrMagnitude <= 1e-6f)
      {
        return candidatePosition;
      }

      var safeMin = IsFinite(minClearanceMeters) && minClearanceMeters > 0f ? minClearanceMeters : 0f;
      if (safeMin <= 0f)
      {
        return candidatePosition;
      }

      var n = outwardNormal.normalized;
      var safeRot = SafeNormalize(desiredRotation);
      var safeCenter = IsFinite(hullLocalCenter) ? hullLocalCenter : Vector3.zero;
      var worldHullCenter = candidatePosition + (safeRot * safeCenter);
      var halfExtentAlongN = ComputeHullProjectedHalfExtent(hullLocalHalfExtents, safeRot, n);

      var centerProj = Vector3.Dot(worldHullCenter - dockPointWorldPosition, n);
      var closestPointProj = centerProj - halfExtentAlongN;
      if (closestPointProj < safeMin)
      {
        return candidatePosition + n * (safeMin - closestPointProj);
      }

      return candidatePosition;
    }

    /// <summary>
    /// Computes the world-space pose of a station's customizable Keep-Out / Exclusion Box.
    /// </summary>
    public static DockKeepOutBoxPose ComputeStationKeepOutBoxPose(
      Vector3 stationPosition,
      Quaternion stationRotation,
      bool enabled,
      Vector3 localOffset,
      Vector3 size,
      float localYawOffsetDegrees)
    {
      var safePos = IsFinite(stationPosition) ? stationPosition : Vector3.zero;
      var safeRot = SafeNormalize(stationRotation);
      var safeOffset = DockingConfiguratorCore.ClampOffset(localOffset);
      var safeSize = DockingConfiguratorCore.ClampKeepOutBoxSize(size);
      var safeYaw = DockingConfiguratorCore.NormalizeYawDegrees(localYawOffsetDegrees);

      var worldCenter = safePos + safeRot * safeOffset;
      var worldYaw = NormalizeWorldYawDegrees(safeRot.eulerAngles.y + safeYaw);
      var worldRot = Quaternion.Euler(0f, worldYaw, 0f);
      return new DockKeepOutBoxPose(enabled, worldCenter, worldRot, safeSize);
    }

    /// <summary>
    /// Adjusts <paramref name="candidatePosition"/> horizontally outside <paramref name="keepOutBox"/>
    /// whenever the vehicle's oriented hull bounding box overlaps the protected Keep-Out Box.
    /// </summary>
    public static Vector3 EnforceKeepOutBoxClearance(
      Vector3 candidatePosition,
      Quaternion desiredRotation,
      Vector3 hullLocalCenter,
      Vector3 hullLocalHalfExtents,
      DockKeepOutBoxPose keepOutBox,
      Vector3 preferredOutwardNormal)
    {
      if (!keepOutBox.Enabled ||
          !IsFinite(candidatePosition) ||
          !IsFinite(keepOutBox.WorldCenter) ||
          !IsFinite(keepOutBox.Size))
      {
        return candidatePosition;
      }

      var boxHalf = DockingConfiguratorCore.ClampKeepOutBoxSize(keepOutBox.Size) * 0.5f;
      var boxRot = SafeNormalize(keepOutBox.WorldRotation);
      var invBoxRot = Quaternion.Inverse(boxRot);

      var safeVehicleRot = SafeNormalize(desiredRotation);
      var safeHullCenter = IsFinite(hullLocalCenter) ? hullLocalCenter : Vector3.zero;
      var safeHullExtents = IsFinite(hullLocalHalfExtents)
        ? new Vector3(Mathf.Abs(hullLocalHalfExtents.x), Mathf.Abs(hullLocalHalfExtents.y), Mathf.Abs(hullLocalHalfExtents.z))
        : Vector3.zero;

      var worldHullCenter = candidatePosition + (safeVehicleRot * safeHullCenter);
      var localHullCenter = invBoxRot * (worldHullCenter - keepOutBox.WorldCenter);

      var hullToBoxRot = invBoxRot * safeVehicleRot;
      var hullExtX = ComputeHullProjectedHalfExtent(safeHullExtents, hullToBoxRot, Vector3.right);
      var hullExtY = ComputeHullProjectedHalfExtent(safeHullExtents, hullToBoxRot, Vector3.up);
      var hullExtZ = ComputeHullProjectedHalfExtent(safeHullExtents, hullToBoxRot, Vector3.forward);

      var overlapX = (boxHalf.x + hullExtX) - Mathf.Abs(localHullCenter.x);
      var overlapY = (boxHalf.y + hullExtY) - Mathf.Abs(localHullCenter.y);
      var overlapZ = (boxHalf.z + hullExtZ) - Mathf.Abs(localHullCenter.z);

      if (overlapX <= 0f || overlapY <= 0f || overlapZ <= 0f)
      {
        return candidatePosition;
      }

      var preferredLocal = IsFinite(preferredOutwardNormal) && preferredOutwardNormal.sqrMagnitude > 1e-6f
        ? invBoxRot * preferredOutwardNormal.normalized
        : Vector3.forward;

      Vector3 localPush;
      if (overlapX <= overlapZ)
      {
        var signX = Mathf.Abs(localHullCenter.x) > 1e-4f
          ? (localHullCenter.x >= 0f ? 1f : -1f)
          : (preferredLocal.x >= 0f ? 1f : -1f);
        localPush = new Vector3(signX * overlapX, 0f, 0f);
      }
      else
      {
        var signZ = Mathf.Abs(localHullCenter.z) > 1e-4f
          ? (localHullCenter.z >= 0f ? 1f : -1f)
          : (preferredLocal.z >= 0f ? 1f : -1f);
        localPush = new Vector3(0f, 0f, signZ * overlapZ);
      }

      return candidatePosition + (boxRot * localPush);
    }

    /// <summary>
    /// Computes the safe world-space Entry / Exit staging pose in front of a station dock point.
    /// Ensures the entry/exit point sits at least <paramref name="minClearanceMeters"/> +
    /// <paramref name="hullSpinRadiusMeters"/> in front of the dock point along its forward axis
    /// so vehicles can rotate 360° safely without clipping.
    /// </summary>
    public static void ComputeEntryExitWorldPose(
      StationDockPose dockPose,
      Vector3 entryExitLocalOffset,
      float exitYawOffsetDegrees,
      float minClearanceMeters,
      float hullSpinRadiusMeters,
      out Vector3 entryExitWorldPosition,
      out Quaternion entryExitWorldRotation)
    {
      var safeDockPos = IsFinite(dockPose.WorldPosition) ? dockPose.WorldPosition : Vector3.zero;
      var flatFwd = new Vector3(dockPose.WorldForward.x, 0f, dockPose.WorldForward.z);
      var baseRot = flatFwd.sqrMagnitude > 1e-6f
        ? SafeLookRotation(flatFwd, Vector3.up)
        : Quaternion.Euler(0f, IsFinite(dockPose.TargetYawDegrees) ? dockPose.TargetYawDegrees : 0f, 0f);
      var safeOffset = IsFinite(entryExitLocalOffset)
        ? entryExitLocalOffset
        : StationDockConstants.DefaultEntryExitOffset;

      var outwardNormal = baseRot * Vector3.forward;
      var worldPos = safeDockPos + (baseRot * safeOffset);

      var requiredMinForward = (IsFinite(minClearanceMeters) && minClearanceMeters > 0f ? minClearanceMeters : 0f) +
                               (IsFinite(hullSpinRadiusMeters) && hullSpinRadiusMeters > 0f ? hullSpinRadiusMeters : 0f);
      if (requiredMinForward > 0f)
      {
        var currentForwardProj = Vector3.Dot(worldPos - safeDockPos, outwardNormal);
        if (currentForwardProj < requiredMinForward)
        {
          worldPos += outwardNormal * (requiredMinForward - currentForwardProj);
        }
      }

      var exitYaw = NormalizeWorldYawDegrees(exitYawOffsetDegrees);
      entryExitWorldPosition = worldPos;
      entryExitWorldRotation = Quaternion.Euler(0f, exitYaw, 0f);
    }

    /// <summary>
    /// Evaluates the deterministic 3-phase safe docking pose:
    /// Phase 0 (optional StagingToEntry): translates kinematically to Entry/Exit point so the hull
    /// clears the dock before rotating; Phase 1 (Rotating): rotates in place; Phase 2 (Translating):
    /// translates straight in to the final docked pose.
    /// </summary>
    public static void EvaluateThreePhasePose(
      Vector3 startPosition,
      Quaternion startRotation,
      Vector3 stagingPosition,
      Vector3 targetPosition,
      Quaternion targetRotation,
      float elapsedSeconds,
      float stageDurationSeconds,
      float turnDurationSeconds,
      float moveDurationSeconds,
      out StationDockPhase activePhase,
      out Vector3 outPosition,
      out Quaternion outRotation)
    {
      var safeStageDur = IsFinite(stageDurationSeconds) && stageDurationSeconds > 0.0001f
        ? stageDurationSeconds
        : 0f;
      var safeElapsed = IsFinite(elapsedSeconds) && elapsedSeconds > 0f ? elapsedSeconds : 0f;

      if (safeStageDur > 0f)
      {
        var safeStartPos = IsFinite(startPosition) ? startPosition : Vector3.zero;
        var safeStagePos = IsFinite(stagingPosition) ? stagingPosition : safeStartPos;
        var safeStartRot = SafeNormalize(startRotation);

        if (safeElapsed < safeStageDur)
        {
          var t = Mathf.Clamp01(safeElapsed / safeStageDur);
          var smoothT = t * t * (3f - 2f * t);
          activePhase = StationDockPhase.StagingToEntry;
          outPosition = Vector3.Lerp(safeStartPos, safeStagePos, smoothT);
          outRotation = safeStartRot;
          return;
        }

        EvaluateTwoPhasePose(
          safeStagePos,
          safeStartRot,
          targetPosition,
          targetRotation,
          safeElapsed - safeStageDur,
          turnDurationSeconds,
          moveDurationSeconds,
          out activePhase,
          out outPosition,
          out outRotation);
        return;
      }

      EvaluateTwoPhasePose(
        startPosition,
        startRotation,
        targetPosition,
        targetRotation,
        safeElapsed,
        turnDurationSeconds,
        moveDurationSeconds,
        out activePhase,
        out outPosition,
        out outRotation);
    }

    /// <summary>
    /// Evaluates the deterministic kinematic guided exit pose during <see cref="StationDockPhase.ExitingDock"/>:
    /// smoothly translates out to the Exit Point first, then rotates to the Exit Rotation (keeping colliders
    /// disabled until the exit completes).
    /// </summary>
    public static void EvaluateGuidedExitPose(
      Vector3 dockedPosition,
      Quaternion dockedRotation,
      Vector3 exitPosition,
      Quaternion exitRotation,
      float elapsedSeconds,
      float moveDurationSeconds,
      float turnDurationSeconds,
      out bool isComplete,
      out Vector3 outPosition,
      out Quaternion outRotation)
    {
      var safeStartPos = IsFinite(dockedPosition) ? dockedPosition : Vector3.zero;
      var safeExitPos = IsFinite(exitPosition) ? exitPosition : safeStartPos;
      var safeStartRot = SafeNormalize(dockedRotation);
      var safeExitRot = SafeNormalize(exitRotation);

      var safeMoveDur = IsFinite(moveDurationSeconds) && moveDurationSeconds > 0f ? moveDurationSeconds : 0f;
      var safeTurnDur = IsFinite(turnDurationSeconds) && turnDurationSeconds > 0f ? turnDurationSeconds : 0f;
      var totalDur = safeMoveDur + safeTurnDur;
      var safeElapsed = IsFinite(elapsedSeconds) && elapsedSeconds > 0f ? elapsedSeconds : 0f;

      if (totalDur <= 0.0001f || safeElapsed >= totalDur)
      {
        isComplete = true;
        outPosition = safeExitPos;
        outRotation = safeExitRot;
        return;
      }

      isComplete = false;
      if (safeMoveDur > 0.0001f && safeElapsed < safeMoveDur)
      {
        var t = Mathf.Clamp01(safeElapsed / safeMoveDur);
        var smoothT = t * t * (3f - 2f * t);
        outPosition = Vector3.Lerp(safeStartPos, safeExitPos, smoothT);
        outRotation = safeStartRot;
        return;
      }

      var turnElapsed = safeElapsed - safeMoveDur;
      if (safeTurnDur <= 0.0001f || turnElapsed >= safeTurnDur)
      {
        isComplete = true;
        outPosition = safeExitPos;
        outRotation = safeExitRot;
        return;
      }

      var turnT = Mathf.Clamp01(turnElapsed / safeTurnDur);
      var smoothTurnT = turnT * turnT * (3f - 2f * turnT);
      outPosition = safeExitPos;
      outRotation = Quaternion.Slerp(safeStartRot, safeExitRot, smoothTurnT);
    }

    /// <summary>
    /// Evaluates opt-in Auto-Dock Zone capture and undock rearm hysteresis for a station.
    /// When locked out after undocking, the vehicle must travel outside the outer rearm radius
    /// (<c>captureRadius + rearmBuffer</c>) before auto-docking can re-trigger for this station.
    /// </summary>
    public static void EvaluateAutoDockZone(
      Vector3 vehiclePosition,
      Vector3 dockPosition,
      bool autoDockEnabled,
      float captureRadiusMeters,
      float rearmBufferMeters,
      bool isLockedOutForRearm,
      out bool shouldTriggerAutoDock,
      out bool shouldClearRearmLockout)
    {
      var defaultRearm = DockingConfiguratorCore.ComputeAutoDockRearmRadiusMeters(captureRadiusMeters, rearmBufferMeters);
      EvaluateAutoDockZoneWithSafeRadius(
        vehiclePosition,
        dockPosition,
        autoDockEnabled,
        captureRadiusMeters,
        defaultRearm,
        isLockedOutForRearm,
        out shouldTriggerAutoDock,
        out shouldClearRearmLockout);
    }

    /// <summary>
    /// Evaluates opt-in Auto-Dock Zone capture and undock rearm hysteresis using an explicit
    /// Exit / Safe Radius. When locked out after undocking, the vehicle's dock clamp must
    /// travel beyond <c>max(captureRadius, exitSafeRadiusMeters)</c> before auto-dock re-arms.
    /// </summary>
    public static void EvaluateAutoDockZoneWithSafeRadius(
      Vector3 vehiclePosition,
      Vector3 dockPosition,
      bool autoDockEnabled,
      float captureRadiusMeters,
      float exitSafeRadiusMeters,
      bool isLockedOutForRearm,
      out bool shouldTriggerAutoDock,
      out bool shouldClearRearmLockout)
    {
      shouldTriggerAutoDock = false;
      shouldClearRearmLockout = false;

      if (!autoDockEnabled || !IsFinite(vehiclePosition) || !IsFinite(dockPosition))
      {
        shouldClearRearmLockout = isLockedOutForRearm;
        return;
      }

      var safeCapture = DockingConfiguratorCore.ClampAutoDockRadiusMeters(captureRadiusMeters);
      var rearmRadius = DockingConfiguratorCore.ResolveEffectiveSafeDockRadiusMeters(safeCapture, exitSafeRadiusMeters);
      var distSq = (vehiclePosition - dockPosition).sqrMagnitude;

      if (isLockedOutForRearm)
      {
        if (distSq >= rearmRadius * rearmRadius)
        {
          shouldClearRearmLockout = true;
        }

        return;
      }

      if (distSq <= safeCapture * safeCapture)
      {
        shouldTriggerAutoDock = true;
      }
    }

    /// <summary>
    /// Evaluates opt-in Auto-Dock Zone capture (centered on <paramref name="dockPosition"/>) and
    /// undock rearm lockout using an Exit / Safe Radius centered on <paramref name="exitPosition"/>.
    /// While locked out after undocking, Auto-Dock stays suppressed until the vehicle's clamp leaves
    /// both the Auto-Dock capture zone around <paramref name="dockPosition"/> AND the Exit / Safe
    /// zone around <paramref name="exitPosition"/>.
    /// </summary>
    public static void EvaluateAutoDockZoneWithExitSafeRadius(
      Vector3 vehiclePosition,
      Vector3 dockPosition,
      Vector3 exitPosition,
      bool autoDockEnabled,
      float captureRadiusMeters,
      float exitSafeRadiusMeters,
      bool isLockedOutForRearm,
      out bool shouldTriggerAutoDock,
      out bool shouldClearRearmLockout)
    {
      shouldTriggerAutoDock = false;
      shouldClearRearmLockout = false;

      if (!autoDockEnabled || !IsFinite(vehiclePosition) || !IsFinite(dockPosition))
      {
        shouldClearRearmLockout = isLockedOutForRearm;
        return;
      }

      var safeCapture = DockingConfiguratorCore.ClampAutoDockRadiusMeters(captureRadiusMeters);
      var safeExitRadius = DockingConfiguratorCore.ClampSafeDockRadiusMeters(exitSafeRadiusMeters);
      var safeExitPos = IsFinite(exitPosition) ? exitPosition : dockPosition;

      var dockDistSq = (vehiclePosition - dockPosition).sqrMagnitude;
      var exitDistSq = (vehiclePosition - safeExitPos).sqrMagnitude;

      if (isLockedOutForRearm)
      {
        if (dockDistSq >= safeCapture * safeCapture && exitDistSq >= safeExitRadius * safeExitRadius)
        {
          shouldClearRearmLockout = true;
        }

        return;
      }

      if (dockDistSq <= safeCapture * safeCapture)
      {
        shouldTriggerAutoDock = true;
      }
    }

    /// <summary>
    /// Computes the visible horizontal arc (in radians on the XZ plane) of the Exit / Safe circle
    /// centered at <paramref name="exitPosition"/> with radius <paramref name="exitSafeRadiusMeters"/>,
    /// clipping away any portion that falls inside the Auto-Dock circle centered at
    /// <paramref name="dockPosition"/> with radius <paramref name="clipDockRadiusMeters"/>.
    /// Returns <c>false</c> when the Exit / Safe circle is completely inside the clip circle.
    /// </summary>
    public static bool ComputeClippedExitSafeArc(
      Vector3 exitPosition,
      float exitSafeRadiusMeters,
      Vector3 dockPosition,
      float clipDockRadiusMeters,
      bool clipAgainstDockCircle,
      out float startAngleRadians,
      out float endAngleRadians,
      out bool isFullCircle)
    {
      startAngleRadians = 0f;
      endAngleRadians = Mathf.PI * 2f;
      isFullCircle = true;

      if (!IsFinite(exitPosition) || !IsFinite(exitSafeRadiusMeters) || exitSafeRadiusMeters <= 0.01f)
      {
        isFullCircle = false;
        return false;
      }

      if (!clipAgainstDockCircle || !IsFinite(dockPosition) || !IsFinite(clipDockRadiusMeters) || clipDockRadiusMeters <= 0.01f)
      {
        return true;
      }

      var dx = dockPosition.x - exitPosition.x;
      var dz = dockPosition.z - exitPosition.z;
      var dist = Mathf.Sqrt(dx * dx + dz * dz);

      // No overlap between circles -> full circle around Exit Point.
      if (dist >= exitSafeRadiusMeters + clipDockRadiusMeters - 1e-4f)
      {
        return true;
      }

      // Exit circle is completely contained inside the Dock circle -> nothing visible outside.
      if (dist + exitSafeRadiusMeters <= clipDockRadiusMeters + 1e-4f)
      {
        isFullCircle = false;
        return false;
      }

      // Dock circle is completely contained inside the Exit circle -> full Exit perimeter is outside.
      if (dist + clipDockRadiusMeters <= exitSafeRadiusMeters + 1e-4f)
      {
        return true;
      }

      // Partial intersection: clip the arc facing the Dock circle [angleToDock - alpha, angleToDock + alpha].
      var cosAlpha = (dist * dist + exitSafeRadiusMeters * exitSafeRadiusMeters - clipDockRadiusMeters * clipDockRadiusMeters) /
                     (2f * dist * exitSafeRadiusMeters);
      cosAlpha = Mathf.Clamp(cosAlpha, -1f, 1f);
      var alpha = Mathf.Acos(cosAlpha);
      var angleToDock = Mathf.Atan2(dz, dx);

      startAngleRadians = angleToDock + alpha;
      endAngleRadians = angleToDock + (Mathf.PI * 2f) - alpha;
      isFullCircle = false;
      return true;
    }
  }
}
