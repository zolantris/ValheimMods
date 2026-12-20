using UnityEngine;

namespace ValheimVehicles.Helpers;

/// <summary>
/// Pure helpers for the server-side vehicle piece sync sweep (testable offline).
/// </summary>
public static class ServerPieceSyncHelper
{
  public const float MinSweepDelaySeconds = 0.1f;

  /// <summary>
  /// Vehicle prefab may be unloaded on the server (no ZNetView/rigidbody). Fall back to the vehicle ZDO position
  /// so pieces still follow it instead of hanging back until a player loads the area.
  /// </summary>
  public static Vector3 ResolveVehiclePosition(Vector3? livePhysicsPosition, Vector3 zdoPosition)
  {
    if (livePhysicsPosition.HasValue && IsFinite(livePhysicsPosition.Value))
      return livePhysicsPosition.Value;
    return zdoPosition;
  }

  /// <summary>
  /// Seconds to wait between sweeps. Previously used 1000 - elapsedMs as seconds (~16 min stall).
  /// </summary>
  public static float GetSweepDelaySeconds(long elapsedMs, float configuredIntervalSeconds)
  {
    var interval = float.IsNaN(configuredIntervalSeconds) ? MinSweepDelaySeconds : Mathf.Max(MinSweepDelaySeconds, configuredIntervalSeconds);
    var remaining = interval - elapsedMs / 1000f;
    return Mathf.Max(0f, remaining);
  }

  private static bool IsFinite(Vector3 v)
  {
    return !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) ||
             float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));
  }
}
