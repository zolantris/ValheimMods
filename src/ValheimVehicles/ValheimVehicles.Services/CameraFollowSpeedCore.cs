using UnityEngine;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure C# camera follow-speed solver that prevents Valheim's <c>GameCamera.m_playerPos</c>
/// <see cref="Vector3.SmoothDamp"/> lag from yanking the camera behind the player at high speeds
/// (such as fast vehicles &gt; 50 m/s).
/// </summary>
public sealed class CameraFollowSpeedCore
{
  /// <summary>
  /// Speed (m/s) below which vanilla <c>GameCamera</c> smoothing is left untouched.
  /// </summary>
  public const float VanillaSmoothnessMaxSpeed = 15f;

  /// <summary>
  /// Speed (m/s) at or above which <c>m_playerPos</c> tracks <c>player.transform.position</c>
  /// directly (zero smoothing lag).
  /// </summary>
  public const float DirectFollowMinSpeed = 35f;

  /// <summary>
  /// Maximum allowed distance (meters) between <c>m_playerPos</c> and the player during the
  /// high-speed transition band (<see cref="VanillaSmoothnessMaxSpeed"/> .. <see cref="DirectFollowMinSpeed"/>).
  /// </summary>
  public const float MaxTransitionLagDistance = 2f;

  private bool _hasLastTargetPos;
  private Vector3 _lastTargetPos;

  public void Reset()
  {
    _hasLastTargetPos = false;
    _lastTargetPos = Vector3.zero;
  }

  /// <summary>
  /// Computes whether high-speed or kinematic-vehicle camera follow correction should override
  /// vanilla <c>GameCamera.UpdateBaseOffset</c> smoothing for the current frame.
  /// </summary>
  /// <returns><c>true</c> if <paramref name="cameraPlayerPos"/> and <paramref name="cameraPlayerVel"/> were updated.</returns>
  public bool TryApplyHighSpeedFollow(
    ref Vector3 cameraPlayerPos,
    ref Vector3 cameraPlayerVel,
    Vector3 targetPlayerPos,
    float baseSmoothness,
    float dt,
    float reportedPlayerSpeed = 0f,
    bool forceDirectFollow = false)
  {
    if (!IsFinite(targetPlayerPos))
    {
      return false;
    }

    if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt))
    {
      _lastTargetPos = targetPlayerPos;
      _hasLastTargetPos = true;
      return false;
    }

    Vector3 displacementVelocity = Vector3.zero;
    float displacementSpeed = 0f;

    if (_hasLastTargetPos)
    {
      var delta = targetPlayerPos - _lastTargetPos;
      displacementVelocity = delta / dt;
      displacementSpeed = displacementVelocity.magnitude;
    }

    _lastTargetPos = targetPlayerPos;
    _hasLastTargetPos = true;

    var safeReportedSpeed = float.IsNaN(reportedPlayerSpeed) || float.IsInfinity(reportedPlayerSpeed) || reportedPlayerSpeed < 0f
      ? 0f
      : reportedPlayerSpeed;
    var effectiveSpeed = Mathf.Max(displacementSpeed, safeReportedSpeed);
    if (displacementVelocity == Vector3.zero && effectiveSpeed > 0f)
    {
      var direction = targetPlayerPos - cameraPlayerPos;
      if (direction.sqrMagnitude > 0f)
      {
        displacementVelocity = direction.normalized * effectiveSpeed;
      }
    }

    if (forceDirectFollow)
    {
      cameraPlayerPos = targetPlayerPos;
      cameraPlayerVel = displacementVelocity;
      return true;
    }

    if (effectiveSpeed <= VanillaSmoothnessMaxSpeed)
    {
      return false;
    }

    if (!IsFinite(cameraPlayerPos) || !IsFinite(cameraPlayerVel))
    {
      cameraPlayerPos = targetPlayerPos;
      cameraPlayerVel = displacementVelocity;
      return true;
    }

    if (effectiveSpeed >= DirectFollowMinSpeed)
    {
      cameraPlayerPos = targetPlayerPos;
      cameraPlayerVel = displacementVelocity;
      return true;
    }

    var t = Mathf.InverseLerp(VanillaSmoothnessMaxSpeed, DirectFollowMinSpeed, effectiveSpeed);
    var safeBaseSmoothness = float.IsNaN(baseSmoothness) || float.IsInfinity(baseSmoothness) || baseSmoothness < 0f
      ? 0f
      : baseSmoothness;
    var effectiveSmoothness = Mathf.Lerp(safeBaseSmoothness, 0f, t);

    var nextPos = Vector3.SmoothDamp(
      cameraPlayerPos,
      targetPlayerPos,
      ref cameraPlayerVel,
      effectiveSmoothness,
      Mathf.Infinity,
      dt);

    var lagOffset = nextPos - targetPlayerPos;
    var lagSqr = lagOffset.sqrMagnitude;
    var maxLagSqr = MaxTransitionLagDistance * MaxTransitionLagDistance;
    if (lagSqr > maxLagSqr)
    {
      nextPos = targetPlayerPos + lagOffset * (MaxTransitionLagDistance / Mathf.Sqrt(lagSqr));
      cameraPlayerVel = displacementVelocity;
    }

    cameraPlayerPos = nextPos;
    return true;
  }

  public static bool IsFinite(Vector3 v)
  {
    return !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
           !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
           !float.IsNaN(v.z) && !float.IsInfinity(v.z);
  }
}
