using System.Collections.Generic;
using DynamicLocations.Controllers;
using UnityEngine;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.ModSupport;

/// <summary>
/// Pure C# vehicle-matching, bed-position resolution, and final placement logic for
/// <see cref="DynamicLocationsLoginIntegration"/>.
/// </summary>
public static class DynamicLocationsLoginCore
{
  public const float DefaultBedHeightOffset = 1.5f;

  private static readonly int WaterVehicleHash = PrefabNames.WaterVehicleShip.GetStableHashCode();
  private static readonly int LandVehicleHash = PrefabNames.LandVehicle.GetStableHashCode();
  private static readonly int RailVehicleHash = PrefabNames.RailVehicle.GetStableHashCode();
  private static readonly int AirVehicleHash = PrefabNames.AirVehicle.GetStableHashCode();

  /// <summary>
  /// Returns true if <paramref name="prefabHash"/> matches any ValheimVehicles
  /// vehicle prefab (Water, Land, Rail, or Air).
  /// </summary>
  public static bool IsSupportedVehiclePrefabHash(int prefabHash)
  {
    if (prefabHash == 0) return false;
    return prefabHash == WaterVehicleHash ||
           prefabHash == LandVehicleHash ||
           prefabHash == RailVehicleHash ||
           prefabHash == AirVehicleHash;
  }

  /// <summary>
  /// Selects the first bed owned by the local player, or falls back to the first
  /// bed on the vehicle. Returns -1 when there are no beds.
  /// </summary>
  public static int SelectTargetBedIndex(IReadOnlyList<bool> isMineFlags)
  {
    if (isMineFlags == null || isMineFlags.Count == 0) return -1;

    for (var i = 0; i < isMineFlags.Count; i++)
    {
      if (isMineFlags[i]) return i;
    }

    return 0;
  }

  /// <summary>
  /// Computes the world-space placement position for a bed on a vehicle.
  /// Prefers the live activated <paramref name="liveBedWorldPos"/>; falls back to
  /// transforming <paramref name="bedLocalOffset"/> (MBPositionHash) by the vehicle's
  /// world position and rotation rather than adding MBPositionHash onto the piece's
  /// world ZDO position.
  /// </summary>
  public static Vector3 ResolveBedWorldPosition(
    Vector3? liveBedWorldPos,
    Vector3 vehicleWorldPos,
    Quaternion vehicleWorldRot,
    Vector3? bedLocalOffset,
    float heightOffset = DefaultBedHeightOffset,
    bool preferVehicleLocalOffset = false)
  {
    var safeHeight = float.IsNaN(heightOffset) || float.IsInfinity(heightOffset)
      ? DefaultBedHeightOffset
      : heightOffset;

    if (!preferVehicleLocalOffset &&
        liveBedWorldPos.HasValue &&
        PlayerSpawnPositionCore.IsFinite(liveBedWorldPos.Value))
    {
      return liveBedWorldPos.Value + Vector3.up * safeHeight;
    }

    var safeVehiclePos = PlayerSpawnPositionCore.IsFinite(vehicleWorldPos)
      ? vehicleWorldPos
      : Vector3.zero;

    if (bedLocalOffset.HasValue && PlayerSpawnPositionCore.IsFinite(bedLocalOffset.Value))
    {
      return safeVehiclePos + vehicleWorldRot * bedLocalOffset.Value + Vector3.up * safeHeight;
    }

    return safeVehiclePos + Vector3.up * safeHeight;
  }

  /// <summary>
  /// Places the player at <paramref name="targetPos"/> without triggering a second
  /// distant portal teleport, keeping reference position, physics, transform, and ZDO
  /// synchronized and clearing any lingering teleport black screen.
  /// </summary>
  public static bool ApplyFinalVehiclePlacement(
    IPlayerSpawnHost host,
    Vector3 targetPos,
    Quaternion targetRot)
  {
    return PlayerSpawnPositionCore.SyncPlayerPositionAndReference(
      host,
      targetPos,
      targetRot,
      clearTeleporting: true,
      unparent: true);
  }
}
