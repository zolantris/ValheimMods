namespace ValheimVehicles.Helpers;

/// <summary>
/// Pure C# decision helpers for anchor state persistence, last-anchor removal,
/// speed-change release, and helm-handoff input queuing.
/// </summary>
public static class AnchorStateHelper
{
  public const float DefaultHelmQueueWindowSeconds = 5f;

  /// <summary>
  /// Returns true when anchor state writes or resets should be suppressed
  /// because initial vehicle/piece activation has not completed yet.
  /// </summary>
  public static bool ShouldSuppressAnchorWriteDuringInit(bool isInitialActivationComplete)
  {
    return !isInitialActivationComplete;
  }

  /// <summary>
  /// Returns true when removing an anchor piece should automatically release
  /// an anchored vehicle (only after initial load completes, outside streaming
  /// teardown, when the removed anchor's ZDO was actually destroyed rather than
  /// zone-unloaded, and when no other active or pending anchors remain).
  /// </summary>
  public static bool ShouldReleaseAnchorOnLastAnchorRemoved(
    bool isInitialActivationComplete,
    bool isForceDisableInit,
    bool isRemovedPieceZdoDestroyed,
    bool isVehicleAnchored,
    int remainingAnchorCount,
    int pendingPieceCount)
  {
    if (!isInitialActivationComplete ||
        isForceDisableInit ||
        !isRemovedPieceZdoDestroyed ||
        !isVehicleAnchored)
    {
      return false;
    }

    return remainingAnchorCount <= 0 && pendingPieceCount <= 0;
  }

  /// <summary>
  /// Returns true when a speed-change command should lift and persist the
  /// anchor release.
  /// </summary>
  public static bool ShouldLiftAnchorOnSpeedChange(
    bool isAnchored,
    bool liftAnchorOnSpeedChangeConfig,
    int speedValue,
    int stopSpeedValue)
  {
    return isAnchored && liftAnchorOnSpeedChangeConfig && speedValue != stopSpeedValue;
  }

  /// <summary>
  /// Returns true when an individual anchor transitioning to Recovered should
  /// broadcast Recovered to the vehicle. If other anchors are still reeling,
  /// wait until all anchors finish reeling (the vehicle is already unanchored
  /// while in Reeling state).
  /// </summary>
  public static bool ShouldBroadcastRecoveredToVehicle(bool anyOtherAnchorStillReeling)
  {
    return !anyOtherAnchorStillReeling;
  }

  /// <summary>
  /// Returns true when a vehicle-wide anchor state update should overwrite an
  /// individual anchor component's state. Preserves each anchor's independent
  /// Reeling state when another anchor finishes first and broadcasts Recovered.
  /// </summary>
  public static bool ShouldApplyVehicleAnchorStateToComponent(
    bool isVehicleStateRecovered,
    bool isComponentCurrentlyReeling)
  {
    return !(isVehicleStateRecovered && isComponentCurrentlyReeling);
  }
}

/// <summary>
/// Tracks a single queued anchor key press during a helm/ownership handoff,
/// expiring automatically after <see cref="AnchorStateHelper.DefaultHelmQueueWindowSeconds"/>
/// or if the player detaches / anchor capability is lost.
/// </summary>
public sealed class AnchorHelmInputQueue
{
  private bool _hasPendingPress;
  private float _queuedAtTime;
  private readonly float _windowSeconds;

  public AnchorHelmInputQueue(float windowSeconds = AnchorStateHelper.DefaultHelmQueueWindowSeconds)
  {
    _windowSeconds = float.IsNaN(windowSeconds) || windowSeconds <= 0f
      ? AnchorStateHelper.DefaultHelmQueueWindowSeconds
      : windowSeconds;
  }

  public bool HasPending => _hasPendingPress;

  public void Queue(float currentTime)
  {
    if (float.IsNaN(currentTime) || float.IsInfinity(currentTime))
    {
      return;
    }

    _hasPendingPress = true;
    _queuedAtTime = currentTime;
  }

  public void Clear()
  {
    _hasPendingPress = false;
    _queuedAtTime = 0f;
  }

  /// <summary>
  /// Consumes a queued anchor press if it is still valid within the handoff
  /// window and the player is now controlling the ship with anchor capability.
  /// Clears expired or invalid entries automatically.
  /// </summary>
  public bool TryConsume(
    float currentTime,
    bool canAnchor,
    bool isPlayerAttachedToHelm,
    bool hasControllingPlayer)
  {
    if (!_hasPendingPress)
    {
      return false;
    }

    if (!canAnchor || !isPlayerAttachedToHelm ||
        float.IsNaN(currentTime) || float.IsInfinity(currentTime) ||
        currentTime < _queuedAtTime ||
        currentTime - _queuedAtTime > _windowSeconds)
    {
      Clear();
      return false;
    }

    if (!hasControllingPlayer)
    {
      return false;
    }

    Clear();
    return true;
  }
}
