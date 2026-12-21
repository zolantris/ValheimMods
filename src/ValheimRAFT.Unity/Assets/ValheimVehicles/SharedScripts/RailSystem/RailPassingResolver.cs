using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public struct RailCarPassingSnapshot
  {
    public string CarId;
    public string LineId;
    public RailTravelDirection Direction;
    public float ProgressDistance;
    public float LineLength;
    public float CarBoundsHeight;
    public bool IsActiveOnLine;
  }

  /// <summary>
  /// Computes deterministic vertical clearance offsets when two rail cars approach
  /// each other on the same single-track line. Only the canonical Forward car rises
  /// so Reverse cars never clip downward into terrain.
  /// </summary>
  public static class RailPassingResolver
  {
    public const float DefaultDockStackPadding = 1.5f;
    public static float ToCanonicalProgress(float progressDistance, float lineLength, RailTravelDirection direction)
    {
      var clampedLength = Mathf.Max(0f, lineLength);
      var clampedProgress = Mathf.Clamp(progressDistance, 0f, clampedLength);
      return direction == RailTravelDirection.Forward
        ? clampedProgress
        : clampedLength - clampedProgress;
    }

    public static float ComputeVerticalOffset(
      in RailCarPassingSnapshot subject,
      IReadOnlyList<RailCarPassingSnapshot>? otherCars,
      float encounterDistance,
      float clearancePadding)
    {
      if (!subject.IsActiveOnLine || string.IsNullOrEmpty(subject.LineId))
      {
        return 0f;
      }

      // Only the canonical Forward car elevates; Reverse car stays on baseline guideway.
      if (subject.Direction != RailTravelDirection.Forward)
      {
        return 0f;
      }

      if (otherCars == null || otherCars.Count == 0 || encounterDistance <= 0f)
      {
        return 0f;
      }

      var subjectCanonical = ToCanonicalProgress(subject.ProgressDistance, subject.LineLength, subject.Direction);
      var safePadding = Mathf.Max(0f, clearancePadding);
      var maxOffset = 0f;

      for (var i = 0; i < otherCars.Count; i++)
      {
        var other = otherCars[i];
        if (!other.IsActiveOnLine) continue;
        if (string.Equals(other.CarId, subject.CarId, StringComparison.Ordinal)) continue;
        if (!string.Equals(other.LineId, subject.LineId, StringComparison.Ordinal)) continue;
        if (other.Direction == subject.Direction) continue;

        var otherCanonical = ToCanonicalProgress(other.ProgressDistance, other.LineLength, other.Direction);
        var separation = Mathf.Abs(subjectCanonical - otherCanonical);
        if (separation >= encounterDistance) continue;

        var t = 1f - Mathf.Clamp01(separation / encounterDistance);
        var smooth = t * t * (3f - 2f * t);
        var targetClearance = Mathf.Max(subject.CarBoundsHeight, other.CarBoundsHeight) + safePadding;
        var offset = smooth * targetClearance;
        if (offset > maxOffset)
        {
          maxOffset = offset;
        }
      }

      return maxOffset;
    }

    /// <summary>
    /// Computes a deterministic non-negative vertical offset for a rail car docked (or spawning)
    /// at a station that already has other docked cars, so vehicles stack upward cleanly above
    /// the dock without overlapping or clipping into the dock, terrain, or water.
    /// </summary>
    public static float ComputeDockStackVerticalOffset(
      string subjectCarId,
      float subjectBoundsHeight,
      string stationId,
      IEnumerable<RailCarState>? allCars,
      float clearancePadding)
    {
      if (string.IsNullOrEmpty(stationId) || allCars == null)
      {
        return 0f;
      }

      var safePadding = Mathf.Max(0f, clearancePadding);
      var cumulativeOffset = 0f;

      foreach (var other in allCars)
      {
        if (other == null || (other.Status != RailCarStatus.Docked && other.Status != RailCarStatus.EnteringDock)) continue;
        if (!string.Equals(other.CurrentStationId, stationId, StringComparison.Ordinal)) continue;
        if (string.Equals(other.CarId, subjectCarId, StringComparison.Ordinal)) continue;

        // Deterministic ordering: lower CarId stays at dock; higher CarId (or empty subjectCarId for a brand-new spawn) yields upward.
        if (string.IsNullOrEmpty(subjectCarId) ||
            string.CompareOrdinal(subjectCarId, other.CarId) > 0)
        {
          // Upper car only needs to clear the lower car's actual bounds height + padding.
          var stepHeight = Mathf.Max(1f, other.CarBoundsHeight) + safePadding;
          cumulativeOffset += stepHeight;
        }
      }

      return cumulativeOffset;
    }

    /// <summary>
    /// Computes a smooth, strictly non-negative (+Y upward only) vertical avoidance offset when
    /// two rail cars approach each other in 3D world space (e.g., converging at a station or
    /// approaching a docked car). Never pushes a car downward into docks, terrain, or water.
    /// </summary>
    public static float ComputeWorldProximityVerticalOffset(
      string subjectCarId,
      Vector3 subjectPosition,
      float subjectBoundsHeight,
      bool subjectIsMoving,
      IReadOnlyList<RailCarProximitySnapshot>? otherCars,
      float encounterDistance,
      float clearancePadding)
    {
      if (otherCars == null || otherCars.Count == 0 || encounterDistance <= 0f)
      {
        return 0f;
      }

      var safePadding = Mathf.Max(0f, clearancePadding);
      var safeSubjectHeight = Mathf.Max(1f, subjectBoundsHeight);
      var maxOffset = 0f;

      for (var i = 0; i < otherCars.Count; i++)
      {
        var other = otherCars[i];
        if (string.Equals(other.CarId, subjectCarId, StringComparison.Ordinal)) continue;

        // Moving car yields upward over a docked car; if both have same motion state, higher CarId yields upward.
        var shouldYield = (subjectIsMoving && !other.IsMoving) ||
                          (subjectIsMoving == other.IsMoving && string.CompareOrdinal(subjectCarId, other.CarId) > 0);
        if (!shouldYield) continue;

        var dx = subjectPosition.x - other.Position.x;
        var dz = subjectPosition.z - other.Position.z;
        var horizontalDist = Mathf.Sqrt(dx * dx + dz * dz);
        if (horizontalDist >= encounterDistance) continue;

        var t = 1f - Mathf.Clamp01(horizontalDist / encounterDistance);
        var smooth = t * t * (3f - 2f * t);
        var baseHeight = !subjectIsMoving && !other.IsMoving
          ? Mathf.Max(1f, other.CarBoundsHeight)
          : Mathf.Max(safeSubjectHeight, Mathf.Max(1f, other.CarBoundsHeight));
        var targetClearance = baseHeight + safePadding;
        var offset = smooth * targetClearance;
        if (offset > maxOffset)
        {
          maxOffset = offset;
        }
      }

      return maxOffset;
    }
  }

  public struct RailCarProximitySnapshot
  {
    public string CarId;
    public Vector3 Position;
    public float CarBoundsHeight;
    public bool IsMoving;
  }
}
