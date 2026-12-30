using UnityEngine;

namespace ValheimVehicles.SharedScripts.Docking
{
  /// <summary>
  /// World-space cleat wrap point positions for <c>dock_tie_off.prefab</c>.
  /// </summary>
  public readonly struct CleatWrapPoints
  {
    public Vector3 Left { get; }
    public Vector3 Right { get; }
    public Vector3 Front { get; }
    public Vector3 Back { get; }
    public bool IsValid { get; }

    public CleatWrapPoints(Vector3 left, Vector3 right, Vector3 front, Vector3 back)
    {
      Left = left;
      Right = right;
      Front = front;
      Back = back;
      IsValid = StationDockAlignmentCore.IsFinite(left) &&
                StationDockAlignmentCore.IsFinite(right) &&
                StationDockAlignmentCore.IsFinite(front) &&
                StationDockAlignmentCore.IsFinite(back);
    }
  }

  /// <summary>
  /// Pure zero-allocation rope geometry helpers for the unified <c>dock_tie_off</c> cleat.
  /// Selects <c>wrap_point_front</c> or <c>wrap_point_back</c> as the exit connection point
  /// facing the target, and wraps the rope around <c>wrap_point_left</c> and
  /// <c>wrap_point_right</c> before exiting toward the target.
  /// </summary>
  public static class DockTieOffRopeCore
  {
    public const string WrapPointLeftName = "wrap_point_left";
    public const string WrapPointRightName = "wrap_point_right";
    public const string WrapPointFrontName = "wrap_point_front";
    public const string WrapPointBackName = "wrap_point_back";

    public const int CleatWrapPrefixVertices = 4;
    public const int CleatWrapSuffixVertices = 4;
    public const int HaulWrapVertexCount = 6;

    /// <summary>
    /// Selects the closer of <see cref="CleatWrapPoints.Front"/> or <see cref="CleatWrapPoints.Back"/>
    /// to <paramref name="targetWorldPosition"/> as <paramref name="exitPoint"/>, and the other as
    /// <paramref name="oppositePoint"/>.
    /// </summary>
    public static bool SelectExitAndOpposite(
      in CleatWrapPoints cleat,
      Vector3 targetWorldPosition,
      out Vector3 exitPoint,
      out Vector3 oppositePoint)
    {
      if (!cleat.IsValid)
      {
        exitPoint = Vector3.zero;
        oppositePoint = Vector3.zero;
        return false;
      }

      if (!StationDockAlignmentCore.IsFinite(targetWorldPosition))
      {
        exitPoint = cleat.Front;
        oppositePoint = cleat.Back;
        return true;
      }

      var frontDistSq = (targetWorldPosition - cleat.Front).sqrMagnitude;
      var backDistSq = (targetWorldPosition - cleat.Back).sqrMagnitude;
      if (frontDistSq <= backDistSq)
      {
        exitPoint = cleat.Front;
        oppositePoint = cleat.Back;
      }
      else
      {
        exitPoint = cleat.Back;
        oppositePoint = cleat.Front;
      }

      return true;
    }

    /// <summary>
    /// Writes a haul rope polyline into <paramref name="buffer"/>:
    /// when wrap points are available, traces
    /// <c>exit -> left -> opposite -> right -> exit -> target</c> (6 vertices);
    /// otherwise writes <c>fallbackAnchor -> target</c> (2 vertices).
    /// </summary>
    public static int BuildHaulRopePoints(
      in CleatWrapPoints cleat,
      bool hasCleatWrap,
      Vector3 fallbackAnchor,
      Vector3 targetWorldPosition,
      Vector3[] buffer)
    {
      if (buffer == null || buffer.Length < 2 || !StationDockAlignmentCore.IsFinite(targetWorldPosition))
      {
        return 0;
      }

      if (hasCleatWrap && cleat.IsValid && buffer.Length >= HaulWrapVertexCount)
      {
        SelectExitAndOpposite(cleat, targetWorldPosition, out var exitPoint, out var oppositePoint);
        buffer[0] = exitPoint;
        buffer[1] = cleat.Left;
        buffer[2] = oppositePoint;
        buffer[3] = cleat.Right;
        buffer[4] = exitPoint;
        buffer[5] = targetWorldPosition;
        return HaulWrapVertexCount;
      }

      if (!StationDockAlignmentCore.IsFinite(fallbackAnchor))
      {
        return 0;
      }

      buffer[0] = fallbackAnchor;
      buffer[1] = targetWorldPosition;
      return 2;
    }

    /// <summary>
    /// Writes a docked tether polyline into <paramref name="buffer"/> combining optional
    /// start-cleat wrap, a sagged catenary span between the facing connection points,
    /// and optional end-cleat wrap.
    /// </summary>
    public static int BuildDockTetherPoints(
      in CleatWrapPoints startCleat,
      bool hasStartCleat,
      Vector3 fallbackStart,
      in CleatWrapPoints endCleat,
      bool hasEndCleat,
      Vector3 fallbackEnd,
      int spanSegments,
      Vector3[] buffer)
    {
      if (buffer == null || spanSegments < 1)
      {
        return 0;
      }

      var useStartWrap = hasStartCleat && startCleat.IsValid;
      var useEndWrap = hasEndCleat && endCleat.IsValid;

      var requiredVertices = (useStartWrap ? CleatWrapPrefixVertices : 0) +
                             (spanSegments + 1) +
                             (useEndWrap ? CleatWrapSuffixVertices : 0);
      if (buffer.Length < requiredVertices)
      {
        return 0;
      }

      var approxEnd = useEndWrap ? (endCleat.Front + endCleat.Back) * 0.5f : fallbackEnd;
      Vector3 startExit;
      var startOpposite = Vector3.zero;
      if (useStartWrap)
      {
        SelectExitAndOpposite(startCleat, approxEnd, out startExit, out startOpposite);
      }
      else
      {
        startExit = fallbackStart;
      }

      Vector3 endExit;
      var endOpposite = Vector3.zero;
      if (useEndWrap)
      {
        SelectExitAndOpposite(endCleat, startExit, out endExit, out endOpposite);
        if (useStartWrap)
        {
          // Refine start exit against the chosen end exit point.
          SelectExitAndOpposite(startCleat, endExit, out startExit, out startOpposite);
        }
      }
      else
      {
        endExit = fallbackEnd;
      }

      if (!StationDockAlignmentCore.IsFinite(startExit) || !StationDockAlignmentCore.IsFinite(endExit))
      {
        return 0;
      }

      var cursor = 0;
      if (useStartWrap)
      {
        buffer[cursor++] = startExit;
        buffer[cursor++] = startCleat.Left;
        buffer[cursor++] = startOpposite;
        buffer[cursor++] = startCleat.Right;
      }

      var dist = Vector3.Distance(startExit, endExit);
      var sag = Mathf.Clamp(dist * 0.08f, 0.1f, 1.25f);
      for (var i = 0; i <= spanSegments; i++)
      {
        var t = i / (float)spanSegments;
        var point = Vector3.Lerp(startExit, endExit, t);
        point.y -= 4f * sag * t * (1f - t);
        buffer[cursor++] = point;
      }

      if (useEndWrap)
      {
        buffer[cursor++] = endCleat.Left;
        buffer[cursor++] = endOpposite;
        buffer[cursor++] = endCleat.Right;
        buffer[cursor++] = endExit;
      }

      return cursor;
    }

    /// <summary>
    /// Returns true when the forward ray <c>(rayOrigin, rayDirection)</c> passes within
    /// <paramref name="hitRadius"/> of the finite segment <c>[segStart, segEnd]</c>
    /// at a ray distance within <c>[0, maxRayDistance]</c>.
    /// </summary>
    public static bool IsRayNearSegment(
      Vector3 rayOrigin,
      Vector3 rayDirection,
      Vector3 segStart,
      Vector3 segEnd,
      float maxRayDistance,
      float hitRadius)
    {
      if (!StationDockAlignmentCore.IsFinite(rayOrigin) ||
          !StationDockAlignmentCore.IsFinite(rayDirection) ||
          !StationDockAlignmentCore.IsFinite(segStart) ||
          !StationDockAlignmentCore.IsFinite(segEnd) ||
          float.IsNaN(maxRayDistance) || float.IsInfinity(maxRayDistance) || maxRayDistance <= 0f ||
          float.IsNaN(hitRadius) || float.IsInfinity(hitRadius) || hitRadius <= 0f)
      {
        return false;
      }

      var dirLenSq = rayDirection.sqrMagnitude;
      if (dirLenSq <= 1e-8f)
      {
        return false;
      }

      var u = rayDirection / Mathf.Sqrt(dirLenSq); // unit ray direction
      var v = segEnd - segStart;                   // segment vector
      var w = rayOrigin - segStart;

      var b = Vector3.Dot(u, v);
      var c = Vector3.Dot(v, v);
      var d = Vector3.Dot(u, w);
      var e = Vector3.Dot(v, w);
      var denom = c - b * b;

      float s; // ray parameter
      float t; // segment parameter [0, 1]

      if (c <= 1e-8f)
      {
        // Degenerate point segment
        t = 0f;
        s = Mathf.Clamp(-d, 0f, maxRayDistance);
      }
      else if (denom <= 1e-6f)
      {
        // Ray nearly parallel to segment
        t = Mathf.Clamp01(e / c);
        s = Mathf.Clamp(b * t - d, 0f, maxRayDistance);
      }
      else
      {
        t = Mathf.Clamp01((e - b * d) / denom);
        s = Mathf.Clamp(b * t - d, 0f, maxRayDistance);
        // Re-project t against clamped s
        t = Mathf.Clamp01((e + b * s) / c);
      }

      var closestOnRay = rayOrigin + u * s;
      var closestOnSeg = segStart + v * t;
      return (closestOnRay - closestOnSeg).sqrMagnitude <= hitRadius * hitRadius;
    }
  }
}
