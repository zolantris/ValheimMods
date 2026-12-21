using UnityEngine;

namespace DynamicLocations.Controllers;

/// <summary>
/// Pure C# state tracker that retains the player's origin reference position and
/// target ZDO during a dynamic spawn/teleport transition so <c>ZNetScene.RemoveObjects</c>
/// and <c>ZNetScene.OutsideActiveArea</c> never cull the local player or moving target
/// vehicle while the zone streams in.
/// </summary>
public static class ReferencePositionRetentionCore
{
  public const float DefaultRetentionDurationSeconds = 15f;
  public const float DefaultActiveRadiusMeters = 128f;

  public static bool IsRetaining { get; private set; }
  public static Vector3 RetainedOriginPosition { get; private set; }
  public static ZDOID TargetZdoId { get; private set; } = ZDOID.None;
  public static float RetentionExpiresAt { get; private set; }

  public static void BeginRetention(
    Vector3 originPosition,
    ZDOID targetZdoId,
    float currentTime,
    float durationSeconds = DefaultRetentionDurationSeconds)
  {
    var safeDuration = float.IsNaN(durationSeconds) || float.IsInfinity(durationSeconds) || durationSeconds <= 0f
      ? DefaultRetentionDurationSeconds
      : durationSeconds;

    IsRetaining = true;
    RetainedOriginPosition = PlayerSpawnPositionCore.IsFinite(originPosition) ? originPosition : Vector3.zero;
    TargetZdoId = targetZdoId;
    RetentionExpiresAt = currentTime + safeDuration;
  }

  public static void ClearRetention()
  {
    IsRetaining = false;
    RetainedOriginPosition = Vector3.zero;
    TargetZdoId = ZDOID.None;
    RetentionExpiresAt = 0f;
  }

  public static bool IsRetentionActive(float currentTime)
  {
    if (!IsRetaining) return false;
    if (currentTime > RetentionExpiresAt)
    {
      ClearRetention();
      return false;
    }

    return true;
  }

  public static bool ShouldPreservePosition(
    Vector3 point,
    float currentTime,
    float activeRadiusMeters = DefaultActiveRadiusMeters)
  {
    if (!IsRetentionActive(currentTime)) return false;
    if (!PlayerSpawnPositionCore.IsFinite(point)) return false;

    var radius = float.IsNaN(activeRadiusMeters) || float.IsInfinity(activeRadiusMeters) || activeRadiusMeters <= 0f
      ? DefaultActiveRadiusMeters
      : activeRadiusMeters;

    var dx = point.x - RetainedOriginPosition.x;
    var dz = point.z - RetainedOriginPosition.z;
    return dx * dx + dz * dz <= radius * radius;
  }
}
