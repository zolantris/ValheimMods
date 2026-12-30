using System;
using System.Globalization;
using BepInEx.Configuration;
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

public enum HarnessPopupDirective
{
  Hide = 0,
  KeepTransient = 1,
  ShowPersistent = 2,
  ShowTransient = 3
}

public readonly struct HarnessStatusPopupState
{
  public static readonly HarnessStatusPopupState Hidden = new(
    HarnessPopupDirective.Hide,
    string.Empty,
    0f);

  public static readonly HarnessStatusPopupState KeepExisting = new(
    HarnessPopupDirective.KeepTransient,
    string.Empty,
    0f);

  public HarnessPopupDirective Directive { get; }
  public string Message { get; }
  public float FadeDurationSeconds { get; }

  public HarnessStatusPopupState(
    HarnessPopupDirective directive,
    string message,
    float fadeDurationSeconds)
  {
    Directive = directive;
    Message = message ?? string.Empty;
    FadeDurationSeconds = fadeDurationSeconds;
  }
}

public readonly struct HarnessLineColliderSegment
{
  public static readonly HarnessLineColliderSegment Disabled = new(
    false,
    Vector3.zero,
    Quaternion.identity,
    0f);

  public bool Enabled { get; }
  public Vector3 Center { get; }
  public Quaternion Rotation { get; }
  public float Length { get; }

  public HarnessLineColliderSegment(
    bool enabled,
    Vector3 center,
    Quaternion rotation,
    float length)
  {
    Enabled = enabled;
    Center = center;
    Rotation = rotation;
    Length = length;
  }
}

public readonly struct HarnessLineControlState
{
  public static readonly HarnessLineControlState Default = new(
    HarnessSuspensionMode.Free,
    0f,
    false);

  public HarnessSuspensionMode Mode { get; }
  public float HoverHoldElapsed { get; }
  public bool ToggleLatched { get; }

  public HarnessLineControlState(
    HarnessSuspensionMode mode,
    float hoverHoldElapsed,
    bool toggleLatched)
  {
    Mode = mode;
    HoverHoldElapsed = hoverHoldElapsed;
    ToggleLatched = toggleLatched;
  }
}

public static class HarnessCore
{
  public const float MinHarnessDistance = 1f;
  public const float MinVehicleAdditionalDistance = 0f;
  public const float DefaultMaxHarnessDistance = 20f;
  public const float DefaultVehicleAdditionalDistance = 0f;
  public const float MaxHarnessDistanceLimit = 300f;
  public const float DefaultHoverHoldDurationSeconds = 2.5f;
  public const float MaxHoverHoldDurationSeconds = 10f;
  public const float DefaultHoverDeactivateFadeSeconds = 2.5f;
  public const float DefaultLineColliderAnchorClearance = 0.35f;
  public const float MinLineColliderInteractiveLength = 0.25f;
  public static readonly Vector3 DefaultHoverPopupOffset = new(0f, 0.45f, 0f);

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

  public static bool HasValidVehicleBounds(Bounds vehicleLocalBounds)
  {
    var size = vehicleLocalBounds.size;
    var center = vehicleLocalBounds.center;
    if (float.IsNaN(size.x) || float.IsInfinity(size.x) ||
        float.IsNaN(size.y) || float.IsInfinity(size.y) ||
        float.IsNaN(size.z) || float.IsInfinity(size.z) ||
        float.IsNaN(center.x) || float.IsInfinity(center.x) ||
        float.IsNaN(center.y) || float.IsInfinity(center.y) ||
        float.IsNaN(center.z) || float.IsInfinity(center.z))
    {
      return false;
    }

    return size.sqrMagnitude > 0.0001f;
  }

  public static float ComputeDistanceBeyondVehicleBounds(
    Vector3 playerLocalPos,
    Bounds vehicleLocalBounds,
    out Vector3 closestLocalPoint)
  {
    if (!HasValidVehicleBounds(vehicleLocalBounds))
    {
      closestLocalPoint = SanitizeVector3(playerLocalPos);
      return 0f;
    }

    var safePlayerLocal = SanitizeVector3(playerLocalPos);
    var min = vehicleLocalBounds.min;
    var max = vehicleLocalBounds.max;
    closestLocalPoint = new Vector3(
      Math.Min(max.x, Math.Max(min.x, safePlayerLocal.x)),
      Math.Min(max.y, Math.Max(min.y, safePlayerLocal.y)),
      Math.Min(max.z, Math.Max(min.z, safePlayerLocal.z)));
    return (safePlayerLocal - closestLocalPoint).magnitude;
  }

  /// <summary>
  /// Valheim player IDs are signed 64-bit values from <c>Utils.GenerateUID()</c> and can be negative.
  /// Only <c>0L</c> represents "no player".
  /// </summary>
  public static bool IsValidPlayerId(long playerId)
  {
    return playerId != 0L;
  }

  public static bool CanTriggerSelfPull(
    bool beltActive,
    long tetheredPlayerId,
    long requestingPlayerId)
  {
    return beltActive && IsValidPlayerId(tetheredPlayerId) && tetheredPlayerId == requestingPlayerId;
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
    if (!beltActive || !IsValidPlayerId(occupantPlayerId) || occupantPresent) return false;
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

  public static HarnessLineInteractAction ResolveLineInteractAction(bool alt, bool shiftHeld = false)
  {
    return alt || shiftHeld
      ? HarnessLineInteractAction.Disconnect
      : HarnessLineInteractAction.PullToHarness;
  }

  public static bool CanPlayerReleaseHarness(
    bool beltActive,
    long beltPlayerId,
    long requestingPlayerId,
    bool isSamePlayerInstance = false)
  {
    if (!beltActive) return false;
    if (isSamePlayerInstance) return true;
    return IsValidPlayerId(beltPlayerId) && beltPlayerId == requestingPlayerId;
  }

  public static float SanitizeHoverHoldDuration(float holdDurationSeconds)
  {
    if (float.IsNaN(holdDurationSeconds) || float.IsInfinity(holdDurationSeconds))
    {
      return DefaultHoverHoldDurationSeconds;
    }

    return Math.Min(MaxHoverHoldDurationSeconds, Math.Max(0f, holdDurationSeconds));
  }

  public static string FormatKeyLabel(KeyCode key)
  {
    return key switch
    {
      KeyCode.None => string.Empty,
      KeyCode.LeftShift or KeyCode.RightShift => "Shift",
      KeyCode.LeftControl or KeyCode.RightControl => "Ctrl",
      KeyCode.LeftAlt or KeyCode.RightAlt => "Alt",
      _ => key.ToString()
    };
  }

  public static string FormatShortcutLabel(KeyboardShortcut shortcut)
  {
    if (shortcut.MainKey == KeyCode.None) return string.Empty;

    var label = string.Empty;
    foreach (var modifier in shortcut.Modifiers)
    {
      var modLabel = FormatKeyLabel(modifier);
      if (string.IsNullOrEmpty(modLabel)) continue;
      label = string.IsNullOrEmpty(label) ? modLabel : $"{label} + {modLabel}";
    }

    var mainLabel = FormatKeyLabel(shortcut.MainKey);
    return string.IsNullOrEmpty(label) ? mainLabel : $"{label} + {mainLabel}";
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
    string hoverToggleLabel,
    string? holdingLabel = null,
    string? ascendingLabel = null,
    string? descendingLabel = null,
    string? lineReleaseHintFormat = null)
  {
    var safeBase = baseHoverText ?? string.Empty;
    if (!IsHoverModeActive(mode))
    {
      return safeBase;
    }

    var stateLabel = mode switch
    {
      HarnessSuspensionMode.Ascending => string.IsNullOrWhiteSpace(ascendingLabel)
        ? "Hover Mode: Ascending"
        : ascendingLabel!,
      HarnessSuspensionMode.Descending => string.IsNullOrWhiteSpace(descendingLabel)
        ? "Hover Mode: Descending"
        : descendingLabel!,
      _ => string.IsNullOrWhiteSpace(holdingLabel)
        ? "Hover Mode: Holding"
        : holdingLabel!
    };

    var safeToggle = hoverToggleLabel ?? string.Empty;
    var releaseHint = string.IsNullOrWhiteSpace(safeToggle)
      ? string.Empty
      : string.Format(
        CultureInfo.InvariantCulture,
        string.IsNullOrWhiteSpace(lineReleaseHintFormat)
          ? "Press [<color=yellow><b>{0}</b></color>] to release hover"
          : lineReleaseHintFormat!,
        safeToggle);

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
    bool isLookingAtHarness,
    bool hoverToggleHeld,
    bool ascendHeld,
    bool descendHeld,
    float deltaTime,
    float holdDurationSeconds = DefaultHoverHoldDurationSeconds)
  {
    if (!hotkeysEnabled || !beltActive || !isLocalTethered || isWindingBack)
    {
      return HarnessLineControlState.Default;
    }

    var safeDt = float.IsNaN(deltaTime) || float.IsInfinity(deltaTime)
      ? 0f
      : Math.Max(0f, deltaTime);
    var safeHoldDuration = SanitizeHoverHoldDuration(holdDurationSeconds);
    var latched = current.ToggleLatched && hoverToggleHeld;

    if (isLookingAtHarness)
    {
      var pausedMode = current.Mode == HarnessSuspensionMode.Ascending ||
                       current.Mode == HarnessSuspensionMode.Descending
        ? HarnessSuspensionMode.Holding
        : current.Mode;
      return new HarnessLineControlState(
        pausedMode,
        0f,
        latched || hoverToggleHeld);
    }

    if (current.Mode == HarnessSuspensionMode.Free)
    {
      if (hoverToggleHeld && !latched)
      {
        var nextElapsed = Math.Max(0f, SanitizeComponent(current.HoverHoldElapsed)) + safeDt;
        if (nextElapsed >= safeHoldDuration)
        {
          return new HarnessLineControlState(
            HarnessSuspensionMode.Holding,
            0f,
            true);
        }

        return new HarnessLineControlState(
          HarnessSuspensionMode.Free,
          nextElapsed,
          false);
      }

      return new HarnessLineControlState(
        HarnessSuspensionMode.Free,
        0f,
        latched);
    }

    if (hoverToggleHeld && !latched)
    {
      return new HarnessLineControlState(
        HarnessSuspensionMode.Free,
        0f,
        true);
    }

    if (ascendHeld && !descendHeld)
    {
      return new HarnessLineControlState(
        HarnessSuspensionMode.Ascending,
        0f,
        latched);
    }

    if (descendHeld && !ascendHeld)
    {
      return new HarnessLineControlState(
        HarnessSuspensionMode.Descending,
        0f,
        latched);
    }

    return new HarnessLineControlState(
      HarnessSuspensionMode.Holding,
      0f,
      latched);
  }

  public static HarnessStatusPopupState ResolveHarnessPopupState(
    bool beltActive,
    bool isLocalTethered,
    HarnessLineControlState previousState,
    HarnessLineControlState currentState,
    float holdDurationSeconds,
    string hoverToggleLabel,
    string ascendLabel,
    string descendLabel,
    string? activatingFormat = null,
    string? holdingLabel = null,
    string? ascendingLabel = null,
    string? descendingLabel = null,
    string? hoverOffLabel = null,
    string? controlsFormat = null,
    float deactivateFadeSeconds = DefaultHoverDeactivateFadeSeconds)
  {
    if (!beltActive || !isLocalTethered)
    {
      return HarnessStatusPopupState.Hidden;
    }

    var safeHoldDuration = SanitizeHoverHoldDuration(holdDurationSeconds);
    var safeFade = float.IsNaN(deactivateFadeSeconds) || float.IsInfinity(deactivateFadeSeconds)
      ? DefaultHoverDeactivateFadeSeconds
      : Math.Max(0.1f, deactivateFadeSeconds);

    if (IsHoverModeActive(currentState.Mode))
    {
      var title = currentState.Mode switch
      {
        HarnessSuspensionMode.Ascending => string.IsNullOrWhiteSpace(ascendingLabel)
          ? "Hover Mode: Ascending"
          : ascendingLabel!,
        HarnessSuspensionMode.Descending => string.IsNullOrWhiteSpace(descendingLabel)
          ? "Hover Mode: Descending"
          : descendingLabel!,
        _ => string.IsNullOrWhiteSpace(holdingLabel)
          ? "Hover Mode: Holding"
          : holdingLabel!
      };

      var upText = string.IsNullOrWhiteSpace(ascendLabel) ? "Shift + W" : ascendLabel;
      var downText = string.IsNullOrWhiteSpace(descendLabel) ? "Shift + S" : descendLabel;
      var toggleText = string.IsNullOrWhiteSpace(hoverToggleLabel) ? "Shift + E" : hoverToggleLabel;
      var controlsLine = string.Format(
        CultureInfo.InvariantCulture,
        string.IsNullOrWhiteSpace(controlsFormat)
          ? "[{0}] Up | [{1}] Down | [{2}] Release"
          : controlsFormat!,
        upText,
        downText,
        toggleText);

      return new HarnessStatusPopupState(
        HarnessPopupDirective.ShowPersistent,
        $"{title}\n{controlsLine}",
        0f);
    }

    var safeHoldElapsed = Math.Max(0f, SanitizeComponent(currentState.HoverHoldElapsed));
    if (safeHoldElapsed > 0f && safeHoldDuration > 0f)
    {
      var clampedElapsed = Math.Min(safeHoldElapsed, safeHoldDuration);
      var msg = string.Format(
        CultureInfo.InvariantCulture,
        string.IsNullOrWhiteSpace(activatingFormat)
          ? "Hover Mode ({0:0.0}s / {1:0.0}s)"
          : activatingFormat!,
        clampedElapsed,
        safeHoldDuration);
      return new HarnessStatusPopupState(
        HarnessPopupDirective.ShowPersistent,
        msg,
        0f);
    }

    if (IsHoverModeActive(previousState.Mode))
    {
      var offText = string.IsNullOrWhiteSpace(hoverOffLabel)
        ? "Hover Mode: Off"
        : hoverOffLabel!;
      return new HarnessStatusPopupState(
        HarnessPopupDirective.ShowTransient,
        offText,
        safeFade);
    }

    var prevHoldElapsed = Math.Max(0f, SanitizeComponent(previousState.HoverHoldElapsed));
    if (prevHoldElapsed > 0f)
    {
      return HarnessStatusPopupState.Hidden;
    }

    return HarnessStatusPopupState.KeepExisting;
  }

  public static Vector3 ComputePopupWorldPosition(
    Vector3 ropeAttachWorldPosition,
    Vector3? offset = null)
  {
    var safeAttach = SanitizeVector3(ropeAttachWorldPosition);
    var safeOffset = SanitizeVector3(offset ?? DefaultHoverPopupOffset);
    return safeAttach + safeOffset;
  }

  public static HarnessLineColliderSegment ComputeLineColliderSegment(
    Vector3 anchor,
    Vector3 playerPosition,
    float anchorClearance = DefaultLineColliderAnchorClearance,
    float minInteractiveLength = MinLineColliderInteractiveLength)
  {
    var safeAnchor = SanitizeVector3(anchor);
    var safePlayer = SanitizeVector3(playerPosition);
    var direction = safePlayer - safeAnchor;
    var totalDistance = direction.magnitude;
    var safeClearance = Math.Max(0f, SanitizeComponent(anchorClearance));
    var safeMinLength = Math.Max(0.01f, SanitizeComponent(minInteractiveLength));
    var interactiveLength = totalDistance - safeClearance;
    if (totalDistance < 1e-4f || interactiveLength < safeMinLength)
    {
      return HarnessLineColliderSegment.Disabled;
    }

    var unitDir = direction / totalDistance;
    var segmentStart = safeAnchor + unitDir * safeClearance;
    var center = (segmentStart + safePlayer) * 0.5f;
    var rotation = Quaternion.FromToRotation(Vector3.forward, unitDir);
    return new HarnessLineColliderSegment(true, center, rotation, interactiveLength);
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
