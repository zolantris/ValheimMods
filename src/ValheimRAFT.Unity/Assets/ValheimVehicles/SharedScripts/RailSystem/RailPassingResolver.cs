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
  }
}
