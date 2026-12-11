using UnityEngine;

namespace ValheimVehicles.Services;

public enum MapPinSyncPrecondition
{
  Ready,
  Wait,
  Stop
}

/// <summary>
/// Pure, headless precondition and visibility rules for
/// <see cref="ValheimVehicles.Components.MapPinSync"/>.
/// </summary>
public static class MapPinSyncCore
{
  public const float MinBedPinSyncIntervalSeconds = 1f;

  public static MapPinSyncPrecondition EvaluateSyncPreconditions(
    bool hasZNet,
    bool isServer,
    bool isDedicated,
    bool hasLocalPlayer)
  {
    if (!hasZNet) return MapPinSyncPrecondition.Wait;
    if (isServer && isDedicated) return MapPinSyncPrecondition.Stop;
    if (!hasLocalPlayer) return MapPinSyncPrecondition.Wait;
    return MapPinSyncPrecondition.Ready;
  }

  public static bool IsWithinVisibleRadius(
    bool showAllVehicles,
    bool hasLocalPlayer,
    Vector3 playerPosition,
    Vector3 point,
    float visibleRadius)
  {
    if (showAllVehicles) return true;
    if (!hasLocalPlayer) return false;
    if (visibleRadius < 0f) return false;

    var dx = playerPosition.x - point.x;
    var dz = playerPosition.z - point.z;
    return dx * dx + dz * dz <= visibleRadius * visibleRadius;
  }

  public static float ComputeBedSyncInterval(float configuredInterval)
  {
    return Mathf.Max(configuredInterval, MinBedPinSyncIntervalSeconds);
  }
}
