using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.Logistics
{
  /// <summary>
  /// Pure C# path builder for Eitr storage transfer beams.
  /// Shoots vertically upward from the source connection point by <c>verticalOffset</c>,
  /// curves smoothly toward the destination while attempting to avoid solid obstacles,
  /// and descends vertically into the destination connection point by the same offset.
  /// Falls back to a direct curved path through colliders if no unobstructed route exists.
  /// </summary>
  public static class EitrTransferBeamPathBuilder
  {
    public const float DefaultVerticalOffset = 0.25f;
    public const int DefaultCurveSegments = 14;
    private const float MinVerticalOffset = 0f;
    private const float MaxVerticalOffset = 5f;
    private const int MinCurveSegments = 4;
    private const int MaxCurveSegments = 48;

    private readonly struct CandidateDetour
    {
      public readonly float ArchLift;
      public readonly float LateralOffset;

      public CandidateDetour(float archLift, float lateralOffset)
      {
        ArchLift = archLift;
        LateralOffset = lateralOffset;
      }
    }

    private static readonly CandidateDetour[] CandidateDetours =
    {
      new(0.75f, 0f),
      new(1.75f, 0f),
      new(3.0f, 0f),
      new(0.25f, 1.0f),
      new(0.25f, -1.0f),
      new(0.5f, 2.0f),
      new(0.5f, -2.0f),
      new(1.5f, 1.5f),
      new(1.5f, -1.5f)
    };

    /// <summary>
    /// Builds a polyline into <paramref name="outputPoints"/> (reusing its buffer with zero allocations).
    /// Returns the number of points written.
    /// </summary>
    public static int BuildPath(
      Vector3 start,
      Vector3 end,
      List<Vector3> outputPoints,
      Func<Vector3, Vector3, bool>? isSegmentBlocked = null,
      float verticalOffset = DefaultVerticalOffset,
      int curveSegments = DefaultCurveSegments,
      Vector3? startDirection = null,
      Vector3? endDirection = null)
    {
      if (outputPoints == null) throw new ArgumentNullException(nameof(outputPoints));

      var safeOffset = SanitizeVerticalOffset(verticalOffset);
      var safeSegments = Mathf.Clamp(curveSegments, MinCurveSegments, MaxCurveSegments);
      var startDir = startDirection.HasValue && startDirection.Value.sqrMagnitude > 0.0001f
        ? startDirection.Value.normalized
        : Vector3.up;
      var endDir = endDirection.HasValue && endDirection.Value.sqrMagnitude > 0.0001f
        ? endDirection.Value.normalized
        : Vector3.up;

      // Base direct curved path
      PopulateCurve(start, end, startDir, endDir, safeOffset, safeSegments, 0f, Vector3.zero, outputPoints);

      if (isSegmentBlocked == null || !IsPathBlocked(outputPoints, isSegmentBlocked)) return outputPoints.Count;

      // Compute horizontal lateral axis perpendicular to start -> end
      var flatDir = new Vector3(end.x - start.x, 0f, end.z - start.z);
      var lateralAxis = flatDir.sqrMagnitude > 0.0001f
        ? Vector3.Cross(Vector3.up, flatDir.normalized).normalized
        : Vector3.right;

      for (var i = 0; i < CandidateDetours.Length; i++)
      {
        var detour = CandidateDetours[i];
        var midOffset = lateralAxis * detour.LateralOffset;
        PopulateCurve(start, end, startDir, endDir, safeOffset, safeSegments, detour.ArchLift, midOffset, outputPoints);
        if (!IsPathBlocked(outputPoints, isSegmentBlocked)) return outputPoints.Count;
      }

      // Fallback: no safe unobstructed path found -> go directly through colliders
      PopulateCurve(start, end, startDir, endDir, safeOffset, safeSegments, 0f, Vector3.zero, outputPoints);
      return outputPoints.Count;
    }

    /// <summary>
    /// Applies subtle lightning-style perpendicular jitter to interior curve points,
    /// keeping the vertical launch/arrival stems and endpoints strictly anchored.
    /// </summary>
    public static void ApplyLightningJitter(
      List<Vector3> points,
      float chaosAmplitude,
      System.Random rng)
    {
      if (points == null || rng == null) return;
      if (points.Count <= 4 || chaosAmplitude <= 0f || float.IsNaN(chaosAmplitude) ||
          float.IsInfinity(chaosAmplitude)) return;

      // Keep index 0 (start), index 1 (launch), index Count-2 (arrival), and index Count-1 (end) anchored
      var firstInterior = 2;
      var lastInterior = points.Count - 3;

      for (var i = firstInterior; i <= lastInterior; i++)
      {
        var prev = points[i - 1];
        var next = points[i + 1];
        var tangent = next - prev;
        if (tangent.sqrMagnitude < 0.00001f) continue;

        var dir = tangent.normalized;
        var perp1 = ComputePerpendicular(dir);
        var perp2 = Vector3.Cross(dir, perp1).normalized;
        var angleRad = (float)rng.NextDouble() * Mathf.PI * 2f;
        var envelope = Mathf.Sin((float)(i - firstInterior + 1) / (lastInterior - firstInterior + 2) * Mathf.PI);
        var dist = (float)rng.NextDouble() * chaosAmplitude * envelope;
        points[i] += (Mathf.Cos(angleRad) * perp1 + Mathf.Sin(angleRad) * perp2) * dist;
      }
    }

    private static float SanitizeVerticalOffset(float verticalOffset)
    {
      if (float.IsNaN(verticalOffset) || float.IsInfinity(verticalOffset)) return DefaultVerticalOffset;

      return Mathf.Clamp(verticalOffset, MinVerticalOffset, MaxVerticalOffset);
    }

    private static void PopulateCurve(
      Vector3 start,
      Vector3 end,
      Vector3 startDir,
      Vector3 endDir,
      float verticalOffset,
      int curveSegments,
      float archLift,
      Vector3 midOffset,
      List<Vector3> outputPoints)
    {
      outputPoints.Clear();

      var hasStem = verticalOffset > 0.001f;
      var launch = start + startDir * verticalOffset;
      var arrival = end + endDir * verticalOffset;

      var dist = (arrival - launch).magnitude;
      var tangentLength = Mathf.Max(verticalOffset, Mathf.Min(dist * 0.25f, 1.5f)) + archLift;

      var p0 = launch;
      var p1 = launch + startDir * tangentLength + midOffset;
      var p2 = arrival + endDir * tangentLength + midOffset;
      var p3 = arrival;

      if (hasStem) outputPoints.Add(start);

      for (var i = 0; i <= curveSegments; i++)
      {
        var t = (float)i / curveSegments;
        outputPoints.Add(EvaluateCubicBezier(p0, p1, p2, p3, t));
      }

      if (hasStem) outputPoints.Add(end);
    }

    private static bool IsPathBlocked(List<Vector3> points, Func<Vector3, Vector3, bool> isSegmentBlocked)
    {
      // Check all segments along the curve (skipping degenerate zero-length segments)
      for (var i = 0; i < points.Count - 1; i++)
      {
        var a = points[i];
        var b = points[i + 1];
        if ((b - a).sqrMagnitude < 0.00001f) continue;
        if (isSegmentBlocked(a, b)) return true;
      }

      return false;
    }

    private static Vector3 EvaluateCubicBezier(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
      var u = 1f - t;
      var tt = t * t;
      var uu = u * u;
      var uuu = uu * u;
      var ttt = tt * t;

      return uuu * p0
             + 3f * uu * t * p1
             + 3f * u * tt * p2
             + ttt * p3;
    }

    private static Vector3 ComputePerpendicular(Vector3 dirNormalized)
    {
      var refAxis = Mathf.Abs(dirNormalized.y) < 0.9f ? Vector3.up : Vector3.right;
      return Vector3.Cross(dirNormalized, refAxis).normalized;
    }
  }
}