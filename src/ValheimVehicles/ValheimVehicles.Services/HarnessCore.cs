using System;
using UnityEngine;

namespace ValheimVehicles.Services;

public readonly struct PlayerHarnessAlignment
{
  public Vector3 PositionOffset { get; }
  public Vector3 RotationOffsetEuler { get; }
  public Vector3 Scale { get; }

  public PlayerHarnessAlignment(
    Vector3 positionOffset,
    Vector3 rotationOffsetEuler,
    Vector3? scale = null)
  {
    PositionOffset = positionOffset;
    RotationOffsetEuler = rotationOffsetEuler;
    Scale = scale ?? Vector3.one;
  }
}

public readonly struct HarnessCorrection
{
  public float Distance { get; }
  public float CorrectionForce { get; }
  public bool ShouldSnap { get; }

  public HarnessCorrection(float distance, float correctionForce, bool shouldSnap)
  {
    Distance = distance;
    CorrectionForce = correctionForce;
    ShouldSnap = shouldSnap;
  }
}

public readonly struct HarnessWindBackStep
{
  public Vector3 NextPosition { get; }
  public bool Arrived { get; }

  public HarnessWindBackStep(Vector3 nextPosition, bool arrived)
  {
    NextPosition = nextPosition;
    Arrived = arrived;
  }
}

public readonly struct HarnessNetworkState
{
  public bool BeltActive { get; }
  public bool ForcedSeatActive { get; }
  public long PlayerId { get; }

  public HarnessNetworkState(bool beltActive, bool forcedSeatActive, long playerId)
  {
    BeltActive = beltActive;
    ForcedSeatActive = forcedSeatActive;
    PlayerId = playerId;
  }
}

public enum HarnessRequestAction
{
  BeltOn = 1,
  ReleaseAll = 2,
  ForcedOn = 3,
  ForcedOff = 4
}

public enum HarnessSuspensionMode
{
  Free = 0,
  Ascending = 1,
  Descending = 2,
  Holding = 3
}

public enum HarnessLineInteractAction
{
  None = 0,
  PullToHarness = 1,
  Disconnect = 2
}

public readonly struct HarnessLineControlState
{
  public static readonly HarnessLineControlState Default = new(
    HarnessSuspensionMode.Free,
    float.NegativeInfinity,
    float.NegativeInfinity);

  public HarnessSuspensionMode Mode { get; }
  public float LastPrimaryTapTime { get; }
  public float LastSecondaryTapTime { get; }

  public HarnessLineControlState(
    HarnessSuspensionMode mode,
    float lastPrimaryTapTime,
    float lastSecondaryTapTime)
  {
    Mode = mode;
    LastPrimaryTapTime = lastPrimaryTapTime;
    LastSecondaryTapTime = lastSecondaryTapTime;
  }
}

public static class HarnessCore
{
  public const float MinHarnessDistance = 1f;
  public const float MinVehicleAdditionalDistance = 0f;
  public const float DefaultMaxHarnessDistance = 20f;
  public const float DefaultVehicleAdditionalDistance = 0f;
  public const float MaxHarnessDistanceLimit = 300f;

  public static float ClampMaxHarnessDistance(float maxDistance, bool isOnVehicle = false)
  {
    var defaultDistance = isOnVehicle ? DefaultVehicleAdditionalDistance : DefaultMaxHarnessDistance;
    var minDistance = isOnVehicle ? MinVehicleAdditionalDistance : MinHarnessDistance;
    if (float.IsNaN(maxDistance) || float.IsInfinity(maxDistance))
      return defaultDistance;
    return Math.Min(MaxHarnessDistanceLimit, Math.Max(minDistance, maxDistance));
  }

  public static float ComputeEffectiveMaxDistance(
    float configuredMaxDistance,
    float vehicleHullRadius,
    bool isOnVehicle = false)
  {
    var baseDistance = ClampMaxHarnessDistance(configuredMaxDistance, isOnVehicle);
    if (!isOnVehicle)
    {
      return baseDistance;
    }

    var extraRadius = float.IsNaN(vehicleHullRadius) || float.IsInfinity(vehicleHullRadius)
      ? 0f
      : Math.Max(0f, vehicleHullRadius);
    return baseDistance + extraRadius;
  }

  public static float ComputeTetherRangeFromMaxDistance(float maxDistance)
  {
    return ClampMaxHarnessDistance(maxDistance);
  }

  public static bool CanTriggerSelfPull(
    bool beltActive,
    long tetheredPlayerId,
    long requestingPlayerId)
  {
    return beltActive && tetheredPlayerId > 0 && tetheredPlayerId == requestingPlayerId;
  }

  public const float StaleOccupantGraceSeconds = 3f;

  /// <summary>
  /// An occupant is stale when the harness claims a player but that player has been
  /// absent (teleported, disconnected, unloaded) longer than the grace period.
  /// </summary>
  public static bool IsOccupantStale(
    bool beltActive,
    long occupantPlayerId,
    bool occupantPresent,
    float missingSeconds,
    float graceSeconds = StaleOccupantGraceSeconds)
  {
    if (!beltActive || occupantPlayerId <= 0 || occupantPresent) return false;
    if (float.IsNaN(missingSeconds)) return false;
    return missingSeconds >= Math.Max(0f, graceSeconds);
  }

  public static bool CanAttachPlayerToHarness(
    bool playerAlreadyAttachedToOtherHarness,
    bool harnessOccupiedByOtherPlayer)
  {
    return !playerAlreadyAttachedToOtherHarness && !harnessOccupiedByOtherPlayer;
  }

  public static bool ShouldTriggerGlobalPullHotkey(
    bool hotkeyEnabled,
    bool beltActive,
    bool isLocalTetheredPlayer,
    bool isWindingBack,
    bool shortcutTriggered,
    bool crouchJumpTriggered,
    bool isLookingAtLine = false)
  {
    return hotkeyEnabled &&
           beltActive &&
           isLocalTetheredPlayer &&
           !isWindingBack &&
           !isLookingAtLine &&
           (shortcutTriggered || crouchJumpTriggered);
  }

  public static HarnessLineInteractAction ResolveLineInteractAction(bool alt)
  {
    return alt
      ? HarnessLineInteractAction.Disconnect
      : HarnessLineInteractAction.PullToHarness;
  }

  public static bool IsHoverModeActive(HarnessSuspensionMode mode)
  {
    return mode != HarnessSuspensionMode.Free;
  }

  public static Color ResolveRopeColor(HarnessSuspensionMode mode)
  {
    return mode switch
    {
      HarnessSuspensionMode.Ascending => new Color(0.45f, 1f, 0.65f, 1f),
      HarnessSuspensionMode.Descending => new Color(1f, 0.78f, 0.3f, 1f),
      HarnessSuspensionMode.Holding => new Color(0.35f, 0.85f, 1f, 1f),
      _ => Color.white
    };
  }

  public static string FormatLineHoverText(
    string baseHoverText,
    HarnessSuspensionMode mode,
    KeyCode primaryReleaseKey,
    KeyCode secondaryReleaseKey)
  {
    var safeBase = baseHoverText ?? string.Empty;
    if (!IsHoverModeActive(mode))
    {
      return safeBase;
    }

    var stateLabel = mode switch
    {
      HarnessSuspensionMode.Ascending => "Hover Mode (Ascending)",
      HarnessSuspensionMode.Descending => "Hover Mode (Descending)",
      _ => "Hover Mode (Active)"
    };

    var hasPrimary = primaryReleaseKey != KeyCode.None;
    var hasSecondary = secondaryReleaseKey != KeyCode.None && secondaryReleaseKey != primaryReleaseKey;

    var releaseHint = hasPrimary && hasSecondary
      ? $"Double-tap [<color=yellow><b>{primaryReleaseKey}</b></color>] or [<color=yellow><b>{secondaryReleaseKey}</b></color>] to release hover"
      : hasPrimary
        ? $"Double-tap [<color=yellow><b>{primaryReleaseKey}</b></color>] to release hover"
        : hasSecondary
          ? $"Double-tap [<color=yellow><b>{secondaryReleaseKey}</b></color>] to release hover"
          : string.Empty;

    var header = string.IsNullOrEmpty(releaseHint)
      ? $"<color=#5CE1E6><b>{stateLabel}</b></color>"
      : $"<color=#5CE1E6><b>{stateLabel}</b></color>\n{releaseHint}";

    return string.IsNullOrEmpty(safeBase)
      ? header
      : $"{header}\n{safeBase}";
  }

  public static HarnessLineControlState StepLineControl(
    HarnessLineControlState current,
    bool hotkeysEnabled,
    bool beltActive,
    bool isLocalTethered,
    bool isWindingBack,
    bool isLookingAtLine,
    bool ascendHeld,
    bool descendHeld,
    bool primaryReleaseTap,
    bool secondaryReleaseTap,
    float currentTime,
    float doubleTapWindowSeconds = 0.35f)
  {
    if (!hotkeysEnabled || !beltActive || !isLocalTethered || isWindingBack)
    {
      return HarnessLineControlState.Default;
    }

    if (isLookingAtLine)
    {
      var pausedMode = current.Mode == HarnessSuspensionMode.Ascending ||
                       current.Mode == HarnessSuspensionMode.Descending
        ? HarnessSuspensionMode.Holding
        : current.Mode;
      return new HarnessLineControlState(
        pausedMode,
        current.LastPrimaryTapTime,
        current.LastSecondaryTapTime);
    }

    var safeWindow = float.IsNaN(doubleTapWindowSeconds) || float.IsInfinity(doubleTapWindowSeconds)
      ? 0.35f
      : Math.Max(0.05f, doubleTapWindowSeconds);
    var safeTime = float.IsNaN(currentTime) || float.IsInfinity(currentTime)
      ? 0f
      : currentTime;

    var lastPrimary = current.LastPrimaryTapTime;
    var lastSecondary = current.LastSecondaryTapTime;
    var releasedByDoubleTap = false;

    if (primaryReleaseTap)
    {
      if (!float.IsNegativeInfinity(lastPrimary) &&
          safeTime >= lastPrimary &&
          safeTime - lastPrimary <= safeWindow)
      {
        releasedByDoubleTap = true;
        lastPrimary = float.NegativeInfinity;
      }
      else
      {
        lastPrimary = safeTime;
      }
    }

    if (secondaryReleaseTap)
    {
      if (!float.IsNegativeInfinity(lastSecondary) &&
          safeTime >= lastSecondary &&
          safeTime - lastSecondary <= safeWindow)
      {
        releasedByDoubleTap = true;
        lastSecondary = float.NegativeInfinity;
      }
      else
      {
        lastSecondary = safeTime;
      }
    }

    if (releasedByDoubleTap)
    {
      return new HarnessLineControlState(
        HarnessSuspensionMode.Free,
        lastPrimary,
        lastSecondary);
    }

    if (ascendHeld && !descendHeld)
    {
      return new HarnessLineControlState(
        HarnessSuspensionMode.Ascending,
        lastPrimary,
        lastSecondary);
    }

    if (descendHeld && !ascendHeld)
    {
      return new HarnessLineControlState(
        HarnessSuspensionMode.Descending,
        lastPrimary,
        lastSecondary);
    }

    var nextMode = current.Mode == HarnessSuspensionMode.Free
      ? HarnessSuspensionMode.Free
      : HarnessSuspensionMode.Holding;
    return new HarnessLineControlState(nextMode, lastPrimary, lastSecondary);
  }

  public static Vector3 ComputeSuspendedOffset(
    Vector3 currentOffsetFromAnchor,
    HarnessSuspensionMode mode,
    float normalHeightOffsetY,
    float maxDistance,
    float climbSpeed,
    float deltaTime)
  {
    var safeOffset = SanitizeVector3(currentOffsetFromAnchor);
    var safeNormalY = SanitizeComponent(normalHeightOffsetY);
    var safeMaxDist = Math.Max(0f, SanitizeComponent(maxDistance));
    var safeSpeed = Math.Max(0f, SanitizeComponent(climbSpeed));
    var safeDt = Math.Max(0f, SanitizeComponent(deltaTime));

    if (mode == HarnessSuspensionMode.Ascending)
    {
      var nextY = safeOffset.y < safeNormalY
        ? Math.Min(safeNormalY, safeOffset.y + safeSpeed * safeDt)
        : safeOffset.y;
      return new Vector3(safeOffset.x, nextY, safeOffset.z);
    }

    if (mode == HarnessSuspensionMode.Descending)
    {
      var horizSq = safeOffset.x * safeOffset.x + safeOffset.z * safeOffset.z;
      var maxDistSq = safeMaxDist * safeMaxDist;
      if (horizSq >= maxDistSq)
      {
        return safeOffset;
      }

      var minDownY = -(float)Math.Sqrt(maxDistSq - horizSq);
      var nextY = safeOffset.y > minDownY
        ? Math.Max(minDownY, safeOffset.y - safeSpeed * safeDt)
        : safeOffset.y;
      return new Vector3(safeOffset.x, nextY, safeOffset.z);
    }

    return safeOffset;
  }

  public static bool TryParseMaxDistance(
    string raw,
    out float value,
    out string error,
    bool isOnVehicle = false)
  {
    var minDistance = isOnVehicle ? MinVehicleAdditionalDistance : MinHarnessDistance;
    value = isOnVehicle ? DefaultVehicleAdditionalDistance : DefaultMaxHarnessDistance;
    if (string.IsNullOrWhiteSpace(raw))
    {
      error = "Error: Enter a max distance in meters.";
      return false;
    }

    if (!float.TryParse(
          raw.Trim(),
          System.Globalization.NumberStyles.Float,
          System.Globalization.CultureInfo.InvariantCulture,
          out var parsed) ||
        float.IsNaN(parsed) ||
        float.IsInfinity(parsed))
    {
      error = "Error: Max distance must be a valid number.";
      return false;
    }

    if (parsed < minDistance || parsed > MaxHarnessDistanceLimit)
    {
      error = $"Error: Max distance must be between {minDistance:0} and {MaxHarnessDistanceLimit:0} meters.";
      return false;
    }

    value = parsed;
    error = string.Empty;
    return true;
  }

  public static HarnessCorrection CalculateCorrection(
    float distance,
    float speed,
    float tetherRange,
    float snapDistance,
    float forcePerMeter,
    float maximumForce)
  {
    if (float.IsNaN(distance) || float.IsInfinity(distance)) distance = 0f;
    if (float.IsNaN(speed) || float.IsInfinity(speed)) speed = 0f;

    tetherRange = Math.Max(0f, tetherRange);
    snapDistance = Math.Max(tetherRange, snapDistance);
    var shouldSnap = distance >= snapDistance;
    var overrange = Math.Max(0f, distance - tetherRange);

    var correction = overrange > 0f
      ? overrange * forcePerMeter +
        Math.Max(0f, speed) * forcePerMeter * 0.35f
      : 0f;
    correction = (float)Math.Min(Math.Max(0f, correction), Math.Max(0f, maximumForce));

    return new HarnessCorrection(Math.Max(0f, distance), correction, shouldSnap);
  }

  public static bool ShouldSuppressFallDamage(bool beltActive, bool forcedSeatActive)
  {
    return beltActive || forcedSeatActive;
  }

  public static bool ShouldShowHarnessOverlay(bool beltActive, bool forcedSeatActive)
  {
    return beltActive;
  }

  public static bool ShouldShowHarnessRope(bool beltActive, bool forcedSeatActive)
  {
    return beltActive;
  }

  public static PlayerHarnessAlignment ResolveHarnessAlignment(
    int playerModelIndex,
    Vector3 malePositionOffset,
    Vector3 maleRotationOffset,
    Vector3 femalePositionOffset,
    Vector3 femaleRotationOffset,
    Vector3? maleScale = null,
    Vector3? femaleScale = null)
  {
    var isFemale = playerModelIndex == 1;
    var rawPosition = isFemale ? femalePositionOffset : malePositionOffset;
    var rawRotation = isFemale ? femaleRotationOffset : maleRotationOffset;
    var rawScale = isFemale
      ? (femaleScale ?? Vector3.one)
      : (maleScale ?? Vector3.one);
    return new PlayerHarnessAlignment(
      SanitizeVector3(rawPosition),
      SanitizeVector3(rawRotation),
      SanitizeScaleVector3(rawScale));
  }

  private static Vector3 SanitizeScaleVector3(Vector3 value)
  {
    return new Vector3(
      SanitizeScaleComponent(value.x),
      SanitizeScaleComponent(value.y),
      SanitizeScaleComponent(value.z));
  }

  private static float SanitizeScaleComponent(float value)
  {
    if (float.IsNaN(value) || float.IsInfinity(value)) return 1f;
    return Math.Max(0.01f, value);
  }

  public static Vector3 ComputeCompensatedLocalScale(
    Vector3 desiredWorldScale,
    Vector3 parentLossyScale)
  {
    return new Vector3(
      CompensateAxis(SanitizeComponent(desiredWorldScale.x), parentLossyScale.x),
      CompensateAxis(SanitizeComponent(desiredWorldScale.y), parentLossyScale.y),
      CompensateAxis(SanitizeComponent(desiredWorldScale.z), parentLossyScale.z));
  }

  public static Vector3 ComputeCompensatedLocalPosition(
    Vector3 desiredWorldOffset,
    Vector3 parentLossyScale)
  {
    return new Vector3(
      CompensateAxis(SanitizeComponent(desiredWorldOffset.x), parentLossyScale.x),
      CompensateAxis(SanitizeComponent(desiredWorldOffset.y), parentLossyScale.y),
      CompensateAxis(SanitizeComponent(desiredWorldOffset.z), parentLossyScale.z));
  }

  private static float CompensateAxis(float desired, float parentScale)
  {
    if (float.IsNaN(parentScale) || float.IsInfinity(parentScale) || Math.Abs(parentScale) < 1e-5f)
      return desired;
    return desired / parentScale;
  }

  public static Vector3 ResolveSafeReturnPoint(
    Vector3 harnessPosition,
    Quaternion harnessRotation,
    Vector3 localOffset)
  {
    return harnessPosition + harnessRotation * SanitizeVector3(localOffset);
  }

  public static bool ShouldTriggerWindBack(
    float distance,
    float snapDistance,
    float verticalDeltaFromAnchor,
    float fallBelowThreshold = 1.5f)
  {
    if (float.IsNaN(distance) || float.IsInfinity(distance)) distance = 0f;
    var safeSnap = float.IsNaN(snapDistance) || float.IsInfinity(snapDistance)
      ? 0f
      : Math.Max(0f, snapDistance);

    return distance >= safeSnap;
  }

  public static Vector3 ComputeBounceVelocity(
    Vector3 currentVelocity,
    Vector3 offsetFromAnchor,
    float bounceRestitution = 0.25f)
  {
    var distance = offsetFromAnchor.magnitude;
    if (distance < 1e-5f) return SanitizeVector3(currentVelocity);

    var safeVelocity = SanitizeVector3(currentVelocity);
    var dir = offsetFromAnchor / distance;
    var outwardSpeed = Vector3.Dot(safeVelocity, dir);
    if (outwardSpeed <= 0f) return safeVelocity;

    var restitution = float.IsNaN(bounceRestitution) || float.IsInfinity(bounceRestitution)
      ? 0.25f
      : Math.Min(1f, Math.Max(0f, bounceRestitution));
    return safeVelocity - dir * (outwardSpeed * (1f + restitution));
  }

  public static float ComputeWindBackDuration(
    float distance,
    bool useFixedTime,
    float speedMetersPerSecond,
    float absoluteTimeSeconds)
  {
    var safeAbsoluteTime = float.IsNaN(absoluteTimeSeconds) || float.IsInfinity(absoluteTimeSeconds)
      ? 3f
      : Math.Min(30f, Math.Max(0.1f, absoluteTimeSeconds));

    if (useFixedTime)
    {
      return safeAbsoluteTime;
    }

    var safeDistance = float.IsNaN(distance) || float.IsInfinity(distance)
      ? 0f
      : Math.Max(0f, distance);
    var safeSpeed = float.IsNaN(speedMetersPerSecond) || float.IsInfinity(speedMetersPerSecond)
      ? 25f
      : Math.Min(200f, Math.Max(1f, speedMetersPerSecond));
    var speedDuration = Math.Max(0.05f, safeDistance / safeSpeed);
    return Math.Min(safeAbsoluteTime, speedDuration);
  }

  public static HarnessWindBackStep LerpWindBack(
    Vector3 startPosition,
    Vector3 targetPosition,
    float elapsed,
    float duration)
  {
    var safeElapsed = float.IsNaN(elapsed) || float.IsInfinity(elapsed)
      ? 0f
      : Math.Max(0f, elapsed);
    var safeDuration = float.IsNaN(duration) || float.IsInfinity(duration)
      ? 0f
      : Math.Max(0f, duration);

    if (safeDuration <= 1e-5f || safeElapsed >= safeDuration)
    {
      return new HarnessWindBackStep(targetPosition, true);
    }

    var t = Math.Min(1f, Math.Max(0f, safeElapsed / safeDuration));
    var smoothT = t * t * (3f - 2f * t);
    return new HarnessWindBackStep(Vector3.Lerp(startPosition, targetPosition, smoothT), false);
  }

  public static HarnessWindBackStep StepWindBack(
    Vector3 currentPosition,
    Vector3 targetPosition,
    float windBackSpeed,
    float deltaTime,
    float arrivalThreshold = 0.08f)
  {
    var speed = float.IsNaN(windBackSpeed) || float.IsInfinity(windBackSpeed)
      ? 0f
      : Math.Max(0f, windBackSpeed);
    var dt = float.IsNaN(deltaTime) || float.IsInfinity(deltaTime)
      ? 0f
      : Math.Max(0f, deltaTime);
    var threshold = float.IsNaN(arrivalThreshold) || float.IsInfinity(arrivalThreshold)
      ? 0.08f
      : Math.Max(0f, arrivalThreshold);

    var maxStep = speed * dt;
    var nextPosition = Vector3.MoveTowards(currentPosition, targetPosition, maxStep);
    var remaining = (targetPosition - nextPosition).magnitude;
    if (remaining <= threshold)
    {
      return new HarnessWindBackStep(targetPosition, true);
    }

    return new HarnessWindBackStep(nextPosition, false);
  }

  private static Vector3 SanitizeVector3(Vector3 value)
  {
    return new Vector3(
      SanitizeComponent(value.x),
      SanitizeComponent(value.y),
      SanitizeComponent(value.z));
  }

  private static float SanitizeComponent(float value)
  {
    return float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;
  }

  public static HarnessNetworkState ApplyRequest(
    HarnessNetworkState current,
    HarnessRequestAction action,
    long playerId)
  {
    return action switch
    {
      HarnessRequestAction.BeltOn =>
        new HarnessNetworkState(true, current.ForcedSeatActive, playerId),
      HarnessRequestAction.ReleaseAll =>
        new HarnessNetworkState(false, false, 0L),
      HarnessRequestAction.ForcedOn =>
        new HarnessNetworkState(current.BeltActive, true, playerId),
      HarnessRequestAction.ForcedOff =>
        new HarnessNetworkState(current.BeltActive, false, current.PlayerId),
      _ => current
    };
  }
}
