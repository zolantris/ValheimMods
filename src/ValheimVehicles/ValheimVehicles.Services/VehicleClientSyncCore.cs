using System;
using UnityEngine;

namespace ValheimVehicles.Services;

/// <summary>
/// Authoritative owner physics pose snapshot received over ZDO for a non-owner
/// WaterVehicle or LandVehicle.
/// </summary>
public readonly struct VehicleSyncSnapshot
{
  public readonly double Timestamp;
  public readonly Vector3 Position;
  public readonly Quaternion Rotation;
  public readonly Vector3 LinearVelocity;
  public readonly Vector3 AngularVelocity;

  public VehicleSyncSnapshot(
    double timestamp,
    Vector3 position,
    Quaternion rotation,
    Vector3 linearVelocity,
    Vector3 angularVelocity)
  {
    Timestamp = timestamp;
    Position = position;
    Rotation = rotation;
    LinearVelocity = linearVelocity;
    AngularVelocity = angularVelocity;
  }
}

/// <summary>
/// Zero-allocation buffered Cubic Hermite snapshot interpolator for non-owner
/// WaterVehicles and LandVehicles.
/// <para>
/// Instead of blindly extrapolating 2 seconds forward and teleporting a dynamic
/// <see cref="Rigidbody"/> backward on every incoming ZDO packet, non-owner vehicles
/// stay strictly kinematic and replay real owner snapshots ~120 ms behind live packets
/// along a C1-continuous Hermite curve using a monotonic smoothed playback clock
/// immune to Valheim's 2-second <c>ZNet.RPC_NetTime</c> clock jumps.
/// </para>
/// </summary>
public sealed class VehicleClientSyncCore
{
  public const int BufferCapacity = 16;
  public const double DefaultInterpolationDelaySeconds = 0.12;
  public const double DefaultMaxExtrapolationSeconds = 0.20;
  public const double DefaultExtrapolationDecayRate = 4.0;
  public const double DefaultClockCatchUpGain = 2.5;
  public const double DefaultMaxClockRateAdjust = 0.25;
  public const double DefaultClockHardResyncThresholdSeconds = 1.5;
  public const float DefaultTeleportSnapDistance = 25.0f;
  public const float DefaultResidualSmoothRate = 12.0f;
  public const float DefaultRotationSmoothRate = 18.0f;
  private const double MinSegmentDurationSeconds = 0.001;
  private const double BackwardClockResetThresholdSeconds = 1.0;
  private const double ForwardClockResetThresholdSeconds = 2.0;

  private readonly VehicleSyncSnapshot[] _ring = new VehicleSyncSnapshot[BufferCapacity];
  private int _head;
  private int _count;

  private bool _hasPlaybackClock;
  private double _playbackTime;
  private double _fallbackLocalTime;

  private bool _hasEvalPose;
  private Vector3 _lastEvalPos;
  private Vector3 _smoothedPos;
  private Quaternion _smoothedRot = Quaternion.identity;

  public double InterpolationDelaySeconds { get; set; } = DefaultInterpolationDelaySeconds;
  public double MaxExtrapolationSeconds { get; set; } = DefaultMaxExtrapolationSeconds;
  public float TeleportSnapDistance { get; set; } = DefaultTeleportSnapDistance;

  public int SnapshotCount => _count;
  public bool HasInitializedClock => _hasPlaybackClock;
  public double PlaybackTime => _playbackTime;
  public Vector3 CurrentLinearVelocity { get; private set; }
  public Vector3 CurrentAngularVelocity { get; private set; }
  public int HardTeleportCount { get; private set; }
  public int ClockResyncCount { get; private set; }

  public void Reset()
  {
    _head = 0;
    _count = 0;
    _hasPlaybackClock = false;
    _playbackTime = 0.0;
    _fallbackLocalTime = 0.0;
    _hasEvalPose = false;
    _lastEvalPos = Vector3.zero;
    _smoothedPos = Vector3.zero;
    _smoothedRot = Quaternion.identity;
    CurrentLinearVelocity = Vector3.zero;
    CurrentAngularVelocity = Vector3.zero;
    HardTeleportCount = 0;
    ClockResyncCount = 0;
  }

  /// <summary>
  /// Records an owner pose snapshot from ZDO fields.
  /// If <paramref name="ownerTimeTicks"/> is &lt;= 0 (legacy owner without timestamp),
  /// falls back to the local monotonic receive clock.
  /// </summary>
  public bool IngestSnapshot(
    long ownerTimeTicks,
    Vector3 position,
    Quaternion rotation,
    Vector3 linearVelocity,
    Vector3 angularVelocity)
  {
    var timestamp = ownerTimeTicks > 0L
      ? ownerTimeTicks / (double)TimeSpan.TicksPerSecond
      : _fallbackLocalTime;
    return IngestSnapshotSeconds(timestamp, position, rotation, linearVelocity, angularVelocity);
  }

  public bool IngestSnapshotSeconds(
    double timestampSeconds,
    Vector3 position,
    Quaternion rotation,
    Vector3 linearVelocity,
    Vector3 angularVelocity)
  {
    if (double.IsNaN(timestampSeconds) || double.IsInfinity(timestampSeconds) ||
        !CharacterVehicleSyncCore.IsFinite(position) ||
        !CharacterVehicleSyncCore.IsFinite(rotation))
    {
      return false;
    }

    var safeLinVel = CharacterVehicleSyncCore.IsFinite(linearVelocity) ? linearVelocity : Vector3.zero;
    var safeAngVel = CharacterVehicleSyncCore.IsFinite(angularVelocity) ? angularVelocity : Vector3.zero;

    if (_count > 0)
    {
      var latestIdx = GetRingIndex(_count - 1);
      var latest = _ring[latestIdx];
      var dt = timestampSeconds - latest.Timestamp;
      var safeTeleportDist = GetEffectiveTeleportSnapDistance();
      var isTeleportJump = (position - latest.Position).sqrMagnitude >= safeTeleportDist * safeTeleportDist;

      if (dt < -BackwardClockResetThresholdSeconds || dt > ForwardClockResetThresholdSeconds || isTeleportJump)
      {
        // Owner changed, clock jumped sharply, or vehicle teleported across zones:
        // rebase ring buffer cleanly so Hermite never stretches across a huge time or space gap.
        _head = 0;
        _count = 0;
        _hasPlaybackClock = false;
        _hasEvalPose = false;
      }
      else if (dt <= MinSegmentDurationSeconds)
      {
        // Duplicate or slightly jittered timestamp: replace latest snapshot in-place
        // preserving strict monotonic ordering in the ring buffer.
        _ring[latestIdx] = new VehicleSyncSnapshot(
          latest.Timestamp, position, rotation, safeLinVel, safeAngVel);
        return true;
      }
    }

    var snap = new VehicleSyncSnapshot(timestampSeconds, position, rotation, safeLinVel, safeAngVel);
    if (_count < BufferCapacity)
    {
      _ring[GetRingIndex(_count)] = snap;
      _count++;
    }
    else
    {
      _ring[_head] = snap;
      _head = (_head + 1) % BufferCapacity;
    }

    if (!_hasPlaybackClock)
    {
      var safeDelay = Math.Max(0.0, InterpolationDelaySeconds);
      _playbackTime = timestampSeconds - safeDelay;
      _hasPlaybackClock = true;
    }

    return true;
  }

  /// <summary>
  /// Advances the monotonic playback clock by <paramref name="deltaTime"/> and computes the
  /// smooth kinematic target pose for <c>Rigidbody.Move(nextPosition, nextRotation)</c>.
  /// </summary>
  public bool Step(
    float deltaTime,
    Vector3 currentBodyPosition,
    Quaternion currentBodyRotation,
    out Vector3 nextPosition,
    out Quaternion nextRotation,
    out bool isTeleport)
  {
    isTeleport = false;

    if (!CharacterVehicleSyncCore.IsFinite(currentBodyPosition))
    {
      currentBodyPosition = Vector3.zero;
    }
    if (!CharacterVehicleSyncCore.IsFinite(currentBodyRotation))
    {
      currentBodyRotation = Quaternion.identity;
    }

    if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f)
    {
      nextPosition = _hasEvalPose ? _smoothedPos : currentBodyPosition;
      nextRotation = _hasEvalPose ? _smoothedRot : currentBodyRotation;
      return _count > 0;
    }

    _fallbackLocalTime += deltaTime;

    if (_count == 0)
    {
      nextPosition = currentBodyPosition;
      nextRotation = currentBodyRotation;
      return false;
    }

    var latest = _ring[GetRingIndex(_count - 1)];
    var safeDelay = Math.Max(0.0, InterpolationDelaySeconds);
    var targetPlaybackTime = latest.Timestamp - safeDelay;

    var dt = (double)deltaTime;
    var predictedPlayback = _playbackTime + dt;
    var clockError = targetPlaybackTime - predictedPlayback;

    if (Math.Abs(clockError) >= DefaultClockHardResyncThresholdSeconds)
    {
      _playbackTime = targetPlaybackTime;
      ClockResyncCount++;
    }
    else
    {
      var maxAdjust = dt * DefaultMaxClockRateAdjust;
      var correction = Math.Max(-maxAdjust, Math.Min(maxAdjust, clockError * DefaultClockCatchUpGain * dt));
      _playbackTime = predictedPlayback + correction;
    }

    EvaluateAtTime(_playbackTime, out var evalPos, out var evalRot, out var evalVel, out var evalAngVel);
    CurrentLinearVelocity = evalVel;
    CurrentAngularVelocity = evalAngVel;

    var safeTeleportDist = GetEffectiveTeleportSnapDistance();

    if (!_hasEvalPose)
    {
      var initialDistSq = (evalPos - currentBodyPosition).sqrMagnitude;
      if (initialDistSq >= safeTeleportDist * safeTeleportDist)
      {
        _smoothedPos = evalPos;
        _smoothedRot = evalRot;
        isTeleport = true;
        HardTeleportCount++;
      }
      else
      {
        _smoothedPos = currentBodyPosition;
        _smoothedRot = currentBodyRotation;
      }
      _lastEvalPos = evalPos;
      _hasEvalPose = true;
    }
    else
    {
      var evalStep = evalPos - _lastEvalPos;
      _lastEvalPos = evalPos;

      var bodyGapSq = (evalPos - _smoothedPos).sqrMagnitude;
      if (bodyGapSq >= safeTeleportDist * safeTeleportDist)
      {
        _smoothedPos = evalPos;
        _smoothedRot = evalRot;
        isTeleport = true;
        HardTeleportCount++;
      }
      else
      {
        // Feed-forward the exact C1 Hermite step (zero steady-state ramp lag!) and
        // decay only residual error exponentially so there is zero lurching or snap.
        _smoothedPos += evalStep;
        var posAlpha = 1f - Mathf.Exp(-DefaultResidualSmoothRate * deltaTime);
        _smoothedPos = Vector3.Lerp(_smoothedPos, evalPos, posAlpha);

        var rotAlpha = 1f - Mathf.Exp(-DefaultRotationSmoothRate * deltaTime);
        _smoothedRot = CharacterVehicleSyncCore.SlerpQuaternion(_smoothedRot, evalRot, rotAlpha);
      }
    }

    nextPosition = _smoothedPos;
    nextRotation = _smoothedRot;
    return true;
  }

  /// <summary>
  /// Evaluates the C1 Cubic Hermite position and Slerp rotation at <paramref name="timeSeconds"/>,
  /// with strictly bounded decayed extrapolation if packets temporarily stall.
  /// </summary>
  public void EvaluateAtTime(
    double timeSeconds,
    out Vector3 position,
    out Quaternion rotation,
    out Vector3 linearVelocity,
    out Vector3 angularVelocity)
  {
    if (_count == 0)
    {
      position = Vector3.zero;
      rotation = Quaternion.identity;
      linearVelocity = Vector3.zero;
      angularVelocity = Vector3.zero;
      return;
    }

    var oldest = _ring[GetRingIndex(0)];
    if (_count == 1 || timeSeconds <= oldest.Timestamp)
    {
      if (timeSeconds > oldest.Timestamp)
      {
        ExtrapolateFromSnapshot(in oldest, timeSeconds - oldest.Timestamp, out position, out rotation, out linearVelocity, out angularVelocity);
        return;
      }

      position = oldest.Position;
      rotation = oldest.Rotation;
      linearVelocity = oldest.LinearVelocity;
      angularVelocity = oldest.AngularVelocity;
      return;
    }

    var latest = _ring[GetRingIndex(_count - 1)];
    if (timeSeconds >= latest.Timestamp)
    {
      ExtrapolateFromSnapshot(in latest, timeSeconds - latest.Timestamp, out position, out rotation, out linearVelocity, out angularVelocity);
      return;
    }

    // Find bracketing pair S0.Timestamp <= timeSeconds <= S1.Timestamp
    for (var i = 0; i < _count - 1; i++)
    {
      var s0 = _ring[GetRingIndex(i)];
      var s1 = _ring[GetRingIndex(i + 1)];
      if (timeSeconds <= s1.Timestamp)
      {
        InterpolateHermite(in s0, in s1, timeSeconds, out position, out rotation, out linearVelocity, out angularVelocity);
        return;
      }
    }

    position = latest.Position;
    rotation = latest.Rotation;
    linearVelocity = latest.LinearVelocity;
    angularVelocity = latest.AngularVelocity;
  }

  private static void InterpolateHermite(
    in VehicleSyncSnapshot s0,
    in VehicleSyncSnapshot s1,
    double timeSeconds,
    out Vector3 position,
    out Quaternion rotation,
    out Vector3 linearVelocity,
    out Vector3 angularVelocity)
  {
    var segDt = (float)Math.Max(MinSegmentDurationSeconds, s1.Timestamp - s0.Timestamp);
    var u = Mathf.Clamp01((float)((timeSeconds - s0.Timestamp) / segDt));

    var chord = s1.Position - s0.Position;
    var maxTangentMag = chord.magnitude * 1.5f + 0.5f;

    var m0 = ClampMagnitude(s0.LinearVelocity * segDt, maxTangentMag);
    var m1 = ClampMagnitude(s1.LinearVelocity * segDt, maxTangentMag);

    var u2 = u * u;
    var u3 = u2 * u;

    var h00 = 2f * u3 - 3f * u2 + 1f;
    var h10 = u3 - 2f * u2 + u;
    var h01 = -2f * u3 + 3f * u2;
    var h11 = u3 - u2;

    position = h00 * s0.Position + h10 * m0 + h01 * s1.Position + h11 * m1;
    rotation = CharacterVehicleSyncCore.SlerpQuaternion(s0.Rotation, s1.Rotation, u);
    linearVelocity = Vector3.Lerp(s0.LinearVelocity, s1.LinearVelocity, u);
    angularVelocity = Vector3.Lerp(s0.AngularVelocity, s1.AngularVelocity, u);
  }

  private void ExtrapolateFromSnapshot(
    in VehicleSyncSnapshot snap,
    double rawExtrapSeconds,
    out Vector3 position,
    out Quaternion rotation,
    out Vector3 linearVelocity,
    out Vector3 angularVelocity)
  {
    var safeMaxExtrap = Math.Max(0.0, MaxExtrapolationSeconds);
    var clampedExtrap = Math.Max(0.0, Math.Min(rawExtrapSeconds, safeMaxExtrap));
    if (clampedExtrap <= 0.0)
    {
      position = snap.Position;
      rotation = snap.Rotation;
      linearVelocity = snap.LinearVelocity;
      angularVelocity = snap.AngularVelocity;
      return;
    }

    var decayFactor = (float)Math.Exp(-DefaultExtrapolationDecayRate * clampedExtrap);
    var effectiveDt = (float)((1.0 - decayFactor) / DefaultExtrapolationDecayRate);

    position = snap.Position + snap.LinearVelocity * effectiveDt;
    linearVelocity = snap.LinearVelocity * decayFactor;
    angularVelocity = snap.AngularVelocity * decayFactor;
    rotation = IntegrateAngularVelocity(snap.Rotation, snap.AngularVelocity, effectiveDt);
  }

  public static Quaternion IntegrateAngularVelocity(Quaternion startRotation, Vector3 angularVelocityRadPerSec, float dt)
  {
    if (dt <= 0f || !CharacterVehicleSyncCore.IsFinite(angularVelocityRadPerSec))
    {
      return startRotation;
    }

    var angSpeed = angularVelocityRadPerSec.magnitude;
    if (angSpeed <= 1e-4f)
    {
      return startRotation;
    }

    var angle = angSpeed * dt;
    var halfAngle = angle * 0.5f;
    var sinHalf = Mathf.Sin(halfAngle);
    var cosHalf = Mathf.Cos(halfAngle);
    var invSpeed = 1f / angSpeed;
    var deltaRot = new Quaternion(
      angularVelocityRadPerSec.x * invSpeed * sinHalf,
      angularVelocityRadPerSec.y * invSpeed * sinHalf,
      angularVelocityRadPerSec.z * invSpeed * sinHalf,
      cosHalf);
    return deltaRot * startRotation;
  }

  private static Vector3 ClampMagnitude(Vector3 v, float maxLength)
  {
    var sqrMag = v.sqrMagnitude;
    if (sqrMag > maxLength * maxLength && sqrMag > 1e-8f)
    {
      return v * (maxLength / Mathf.Sqrt(sqrMag));
    }
    return v;
  }

  private float GetEffectiveTeleportSnapDistance()
  {
    return float.IsNaN(TeleportSnapDistance) || float.IsInfinity(TeleportSnapDistance) || TeleportSnapDistance <= 0f
      ? DefaultTeleportSnapDistance
      : TeleportSnapDistance;
  }

  private int GetRingIndex(int offsetFromOldest)
  {
    return (_head + offsetFromOldest) % BufferCapacity;
  }
}
