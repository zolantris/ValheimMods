using System;
using UnityEngine;

namespace DynamicLocations.Controllers;

/// <summary>
/// Thin host boundary for positioning the local player and keeping Valheim's
/// reference position, physics body, transform, and ZDO synchronized.
/// </summary>
public interface IPlayerSpawnHost
{
  bool HasPlayer { get; }
  Vector3 PlayerPosition { get; }
  Quaternion PlayerRotation { get; }
  void SetReferencePosition(Vector3 position);
  void UnparentPlayer();
  void SetPlayerPhysicsPosition(Vector3 position, Quaternion rotation);
  void SetPlayerZdoPosition(Vector3 position);
  void ClearPlayerTeleporting();
}

/// <summary>
/// Pure C# positioning, reference-sync, and black-screen recovery logic for
/// <see cref="PlayerSpawnController"/>.
/// </summary>
public static class PlayerSpawnPositionCore
{
  public static bool IsFinite(Vector3 v)
  {
    return !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
           !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
           !float.IsNaN(v.z) && !float.IsInfinity(v.z);
  }

  /// <summary>
  /// Computes the world-space target position for an initial spawn/logout ZDO
  /// teleport, applying an optional local offset rotated by <paramref name="zdoRotation"/>
  /// plus the configured vertical <paramref name="heightOffset"/>.
  /// </summary>
  public static Vector3 ComputeInitialTeleportPosition(
    Vector3 zdoPosition,
    Quaternion zdoRotation,
    Vector3? localOffset,
    float heightOffset)
  {
    var safeHeight = float.IsNaN(heightOffset) || float.IsInfinity(heightOffset) ? 0f : heightOffset;
    var basePos = IsFinite(zdoPosition) ? zdoPosition : Vector3.zero;
    var rotatedOffset = localOffset.HasValue && IsFinite(localOffset.Value)
      ? zdoRotation * localOffset.Value
      : Vector3.zero;

    return basePos + rotatedOffset + Vector3.up * safeHeight;
  }

  /// <summary>
  /// Atomically updates reference position, physics body, transform, and player ZDO
  /// so the server/ZNetScene does not cull the player in the old sector, and
  /// optionally clears <c>m_teleporting</c> so the black loading screen cannot stay stuck.
  /// </summary>
  public static bool SyncPlayerPositionAndReference(
    IPlayerSpawnHost host,
    Vector3 targetPosition,
    Quaternion targetRotation,
    bool clearTeleporting = true,
    bool unparent = false)
  {
    if (host == null || !host.HasPlayer || !IsFinite(targetPosition))
    {
      return false;
    }

    host.SetReferencePosition(targetPosition);

    if (unparent)
    {
      host.UnparentPlayer();
    }

    host.SetPlayerPhysicsPosition(targetPosition, targetRotation);
    host.SetPlayerZdoPosition(targetPosition);

    if (clearTeleporting)
    {
      host.ClearPlayerTeleporting();
    }

    return true;
  }

  /// <summary>
  /// Clears stuck teleport state and re-synchronizes the player's reference and ZDO
  /// position to their current transform when a dynamic spawn/logout move aborts or times out.
  /// </summary>
  public static void RecoverFromFailedTeleport(IPlayerSpawnHost host)
  {
    if (host == null || !host.HasPlayer) return;

    host.ClearPlayerTeleporting();

    var currentPos = host.PlayerPosition;
    if (!IsFinite(currentPos)) return;

    host.SetReferencePosition(currentPos);
    host.SetPlayerZdoPosition(currentPos);
  }
}
