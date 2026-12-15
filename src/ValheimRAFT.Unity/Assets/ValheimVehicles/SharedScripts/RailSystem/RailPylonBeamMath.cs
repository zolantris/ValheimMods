using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public struct RailBeamSpanEndpoints
  {
    public Vector3 LeftStart;
    public Vector3 LeftEnd;
    public Vector3 RightStart;
    public Vector3 RightEnd;
  }

  public struct RailVehicleBeamEndpoints
  {
    public Vector3 LeftStart;
    public Vector3 LeftVehEntry;
    public Vector3 LeftVehExit;
    public Vector3 LeftEnd;

    public Vector3 RightStart;
    public Vector3 RightVehEntry;
    public Vector3 RightVehExit;
    public Vector3 RightEnd;
  }

  /// <summary>
  /// Pure C# geometry and math helpers for Rail Pylon Tower turret aiming,
  /// non-crossing dual-stream pairing, vehicle span occupancy, and zero-GC
  /// lightning LineRenderer buffer generation.
  /// </summary>
  public static class RailPylonBeamMath
  {
    private const float EpsilonSq = 1e-6f;

    public static Vector3 NormalizeHorizontal(Vector3 v)
    {
      var flat = new Vector3(v.x, 0f, v.z);
      var sqrMag = flat.sqrMagnitude;
      if (sqrMag <= EpsilonSq || float.IsNaN(sqrMag) || float.IsInfinity(sqrMag))
      {
        return Vector3.zero;
      }

      return flat / Mathf.Sqrt(sqrMag);
    }

    /// <summary>
    /// Computes a yaw-only turret rotation that bisects the incoming and outgoing
    /// horizontal directions so corners look smooth and symmetrical.
    /// </summary>
    public static Quaternion ComputeBisectedTurretRotation(
      Vector3 pylonPos,
      Vector3? prevPoint,
      Vector3? nextPoint)
    {
      var inDir = prevPoint.HasValue ? NormalizeHorizontal(pylonPos - prevPoint.Value) : Vector3.zero;
      var outDir = nextPoint.HasValue ? NormalizeHorizontal(nextPoint.Value - pylonPos) : Vector3.zero;

      var hasIn = inDir.sqrMagnitude > EpsilonSq;
      var hasOut = outDir.sqrMagnitude > EpsilonSq;

      Vector3 forward;
      if (hasIn && hasOut)
      {
        var bisector = NormalizeHorizontal(inDir + outDir);
        forward = bisector.sqrMagnitude > EpsilonSq ? bisector : outDir;
      }
      else if (hasOut)
      {
        forward = outDir;
      }
      else if (hasIn)
      {
        forward = inDir;
      }
      else
      {
        return Quaternion.identity;
      }

      var yawDegrees = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
      return RailSplineEvaluator.CreateYawQuaternion(yawDegrees);
    }

    public static void OrderLeftRight(
      Vector3 anchorA,
      Vector3 anchorB,
      Vector3 spanRight,
      out Vector3 left,
      out Vector3 right)
    {
      if (Vector3.Dot(anchorB - anchorA, spanRight) >= 0f)
      {
        left = anchorA;
        right = anchorB;
      }
      else
      {
        left = anchorB;
        right = anchorA;
      }
    }

    public static void OrderEntryExit(
      Vector3 endA,
      Vector3 endB,
      Vector3 spanForward,
      out Vector3 entry,
      out Vector3 exit)
    {
      if (Vector3.Dot(endB - endA, spanForward) >= 0f)
      {
        entry = endA;
        exit = endB;
      }
      else
      {
        entry = endB;
        exit = endA;
      }
    }

    /// <summary>
    /// Pairs two exit coils on Pylon A with two entry coils on Pylon B so the
    /// left and right energy streams never cross along the span.
    /// </summary>
    public static RailBeamSpanEndpoints ResolveStaticSpanPairs(
      Vector3 pylonAAnchor0,
      Vector3 pylonAAnchor1,
      Vector3 pylonBAnchor0,
      Vector3 pylonBAnchor1)
    {
      var midA = (pylonAAnchor0 + pylonAAnchor1) * 0.5f;
      var midB = (pylonBAnchor0 + pylonBAnchor1) * 0.5f;
      var spanForward = NormalizeHorizontal(midB - midA);
      if (spanForward.sqrMagnitude <= EpsilonSq)
      {
        spanForward = Vector3.forward;
      }

      var spanRight = Vector3.Cross(Vector3.up, spanForward);
      OrderLeftRight(pylonAAnchor0, pylonAAnchor1, spanRight, out var leftStart, out var rightStart);
      OrderLeftRight(pylonBAnchor0, pylonBAnchor1, spanRight, out var leftEnd, out var rightEnd);

      return new RailBeamSpanEndpoints
      {
        LeftStart = leftStart,
        LeftEnd = leftEnd,
        RightStart = rightStart,
        RightEnd = rightEnd
      };
    }

    /// <summary>
    /// Pairs Pylon A exits -> Vehicle left/right thruster rails -> Pylon B entries
    /// so streams never cross and always enter the near thruster end and exit the far end,
    /// regardless of whether the vehicle is traveling forward or in reverse.
    /// </summary>
    public static RailVehicleBeamEndpoints ResolveVehicleSpanPairs(
      Vector3 pylonAAnchor0,
      Vector3 pylonAAnchor1,
      Vector3 vehSide0End0,
      Vector3 vehSide0End1,
      Vector3 vehSide1End0,
      Vector3 vehSide1End1,
      Vector3 pylonBAnchor0,
      Vector3 pylonBAnchor1)
    {
      var midA = (pylonAAnchor0 + pylonAAnchor1) * 0.5f;
      var midB = (pylonBAnchor0 + pylonBAnchor1) * 0.5f;
      var spanForward = NormalizeHorizontal(midB - midA);
      if (spanForward.sqrMagnitude <= EpsilonSq)
      {
        spanForward = Vector3.forward;
      }

      var spanRight = Vector3.Cross(Vector3.up, spanForward);

      OrderLeftRight(pylonAAnchor0, pylonAAnchor1, spanRight, out var leftStart, out var rightStart);
      OrderLeftRight(pylonBAnchor0, pylonBAnchor1, spanRight, out var leftEnd, out var rightEnd);

      var side0Mid = (vehSide0End0 + vehSide0End1) * 0.5f;
      var side1Mid = (vehSide1End0 + vehSide1End1) * 0.5f;
      var side1IsRight = Vector3.Dot(side1Mid - side0Mid, spanRight) >= 0f;

      Vector3 leftEnd0, leftEnd1, rightEnd0, rightEnd1;
      if (side1IsRight)
      {
        leftEnd0 = vehSide0End0;
        leftEnd1 = vehSide0End1;
        rightEnd0 = vehSide1End0;
        rightEnd1 = vehSide1End1;
      }
      else
      {
        leftEnd0 = vehSide1End0;
        leftEnd1 = vehSide1End1;
        rightEnd0 = vehSide0End0;
        rightEnd1 = vehSide0End1;
      }

      OrderEntryExit(leftEnd0, leftEnd1, spanForward, out var leftVehEntry, out var leftVehExit);
      OrderEntryExit(rightEnd0, rightEnd1, spanForward, out var rightVehEntry, out var rightVehExit);

      return new RailVehicleBeamEndpoints
      {
        LeftStart = leftStart,
        LeftVehEntry = leftVehEntry,
        LeftVehExit = leftVehExit,
        LeftEnd = leftEnd,
        RightStart = rightStart,
        RightVehEntry = rightVehEntry,
        RightVehExit = rightVehExit,
        RightEnd = rightEnd
      };
    }

    /// <summary>
    /// Returns true if a vehicle position lies along the horizontal span [spanStart, spanEnd]
    /// within the given lateral tolerance.
    /// </summary>
    public static bool IsVehicleOnSpan(
      Vector3 spanStart,
      Vector3 spanEnd,
      Vector3 vehiclePos,
      float lateralTolerance,
      float endPadding = 0f)
    {
      if (lateralTolerance < 0f) return false;

      var ab = new Vector3(spanEnd.x - spanStart.x, 0f, spanEnd.z - spanStart.z);
      var lenSq = ab.sqrMagnitude;
      if (lenSq <= EpsilonSq) return false;

      var len = Mathf.Sqrt(lenSq);
      var ap = new Vector3(vehiclePos.x - spanStart.x, 0f, vehiclePos.z - spanStart.z);
      var proj = Vector3.Dot(ap, ab) / len;
      if (proj < -endPadding || proj > len + endPadding)
      {
        return false;
      }

      var t = Mathf.Clamp01(proj / len);
      var closest = new Vector3(spanStart.x + ab.x * t, 0f, spanStart.z + ab.z * t);
      var dx = vehiclePos.x - closest.x;
      var dz = vehiclePos.z - closest.z;
      return (dx * dx + dz * dz) <= lateralTolerance * lateralTolerance;
    }

    /// <summary>
    /// Fills a pre-allocated LineRenderer buffer for a static span between two pylon coils
    /// with tapered perpendicular lightning jitter and exact pinned endpoints.
    /// </summary>
    public static int FillStaticBeam(
      Vector3[] buffer,
      int pointCount,
      Vector3 start,
      Vector3 end,
      float time,
      float jitterAmplitude,
      float phaseSeed)
    {
      if (buffer == null || buffer.Length < 2 || pointCount < 2) return 0;
      var count = Mathf.Min(pointCount, buffer.Length);

      buffer[0] = start;
      buffer[count - 1] = end;
      if (count == 2) return 2;

      var dir = NormalizeHorizontal(end - start);
      var side = dir.sqrMagnitude > EpsilonSq ? Vector3.Cross(Vector3.up, dir) : Vector3.right;

      var tick = Mathf.Floor(time * 18f);
      for (var i = 1; i < count - 1; i++)
      {
        var t = i / (float)(count - 1);
        var pt = Vector3.Lerp(start, end, t);
        if (jitterAmplitude > 0f)
        {
          var envelope = Mathf.Sin(t * Mathf.PI);
          var kinkSide = HashSigned(i * 19.31f + tick * 7.13f + phaseSeed);
          var kinkUp = HashSigned(i * 31.73f + tick * 11.41f + phaseSeed * 1.7f);
          pt += side * (kinkSide * jitterAmplitude * envelope);
          pt.y += kinkUp * (jitterAmplitude * 0.65f * envelope);
        }

        buffer[i] = pt;
      }

      return count;
    }

    /// <summary>
    /// Fills a pre-allocated LineRenderer buffer for a vehicle-expanded span:
    /// smooth flare from Pylon A -> Vehicle Thruster Entry -> straight along Thruster ->
    /// smooth convergence to Pylon B, with exact pinned endpoints.
    /// </summary>
    public static int FillVehicleExpandedBeam(
      Vector3[] buffer,
      int pointCount,
      Vector3 pylonAExit,
      Vector3 vehEntry,
      Vector3 vehExit,
      Vector3 pylonBEntry,
      float time,
      float jitterAmplitude,
      float phaseSeed)
    {
      if (buffer == null || buffer.Length < 4 || pointCount < 4) return 0;
      var count = Mathf.Min(pointCount, buffer.Length);

      // Partition vertices: approach curve, straight thruster run, departure curve
      var approachSegments = Mathf.Max(1, (count - 1) * 2 / 5);
      var departureSegments = Mathf.Max(1, (count - 1) * 2 / 5);
      var thrusterSegments = Mathf.Max(1, (count - 1) - approachSegments - departureSegments);

      var approachEndIdx = approachSegments;
      var thrusterEndIdx = approachEndIdx + thrusterSegments;

      var spanForward = NormalizeHorizontal(pylonBEntry - pylonAExit);
      var side = spanForward.sqrMagnitude > EpsilonSq ? Vector3.Cross(Vector3.up, spanForward) : Vector3.right;

      // Control points for smooth quadratic Bezier flare into/out of the thruster rail
      var approachCtrl = new Vector3(
        Mathf.Lerp(pylonAExit.x, vehEntry.x, 0.35f),
        Mathf.Lerp(pylonAExit.y, vehEntry.y, 0.5f),
        Mathf.Lerp(pylonAExit.z, vehEntry.z, 0.35f));
      var departureCtrl = new Vector3(
        Mathf.Lerp(vehExit.x, pylonBEntry.x, 0.65f),
        Mathf.Lerp(vehExit.y, pylonBEntry.y, 0.5f),
        Mathf.Lerp(vehExit.z, pylonBEntry.z, 0.65f));

      var tick = Mathf.Floor(time * 20f);
      for (var i = 0; i < count; i++)
      {
        Vector3 pt;
        float localEnvelope;

        if (i == 0)
        {
          pt = pylonAExit;
          localEnvelope = 0f;
        }
        else if (i == count - 1)
        {
          pt = pylonBEntry;
          localEnvelope = 0f;
        }
        else if (i < approachEndIdx)
        {
          var t = i / (float)approachSegments;
          pt = EvaluateQuadraticBezier(pylonAExit, approachCtrl, vehEntry, t);
          localEnvelope = Mathf.Sin(t * Mathf.PI);
        }
        else if (i == approachEndIdx)
        {
          pt = vehEntry;
          localEnvelope = 0f;
        }
        else if (i < thrusterEndIdx)
        {
          var t = (i - approachEndIdx) / (float)thrusterSegments;
          pt = Vector3.Lerp(vehEntry, vehExit, t);
          localEnvelope = Mathf.Sin(t * Mathf.PI) * 0.35f;
        }
        else if (i == thrusterEndIdx)
        {
          pt = vehExit;
          localEnvelope = 0f;
        }
        else
        {
          var t = (i - thrusterEndIdx) / (float)(count - 1 - thrusterEndIdx);
          pt = EvaluateQuadraticBezier(vehExit, departureCtrl, pylonBEntry, t);
          localEnvelope = Mathf.Sin(t * Mathf.PI);
        }

        if (jitterAmplitude > 0f && localEnvelope > 0f)
        {
          var kinkSide = HashSigned(i * 23.17f + tick * 9.37f + phaseSeed);
          var kinkUp = HashSigned(i * 37.91f + tick * 13.19f + phaseSeed * 1.3f);
          pt += side * (kinkSide * jitterAmplitude * localEnvelope);
          pt.y += kinkUp * (jitterAmplitude * 0.65f * localEnvelope);
        }

        buffer[i] = pt;
      }

      return count;
    }

    public const int MaxBeamEffectCount = 2;
    public static readonly Color DefaultPrimaryBeamColor = new Color(0.22f, 0.85f, 0.95f, 0.78f);
    public static readonly Color DefaultSecondaryBeamColor = new Color(0.28f, 0.95f, 0.45f, 0.72f);

    public static int ClampBeamEffectCount(int effectCount)
    {
      if (effectCount <= 0) return 0;
      if (effectCount >= MaxBeamEffectCount) return MaxBeamEffectCount;
      return effectCount;
    }

    public static void ResolveBeamColors(
      bool useRouteColors,
      bool hasParsedRouteColor,
      Color parsedRouteColor,
      Color configuredPrimary,
      Color configuredSecondary,
      out Color primary,
      out Color secondary)
    {
      primary = useRouteColors && hasParsedRouteColor
        ? new Color(parsedRouteColor.r, parsedRouteColor.g, parsedRouteColor.b, configuredPrimary.a)
        : configuredPrimary;
      secondary = configuredSecondary;
    }

    private static float HashSigned(float seed)
    {
      var s = Mathf.Sin(seed) * 43758.5453f;
      var frac = s - Mathf.Floor(s);
      return frac * 2f - 1f;
    }

    private static Vector3 EvaluateQuadraticBezier(Vector3 p0, Vector3 p1, Vector3 p2, float t)
    {
      var u = 1f - t;
      return (u * u) * p0 + (2f * u * t) * p1 + (t * t) * p2;
    }
  }
}
