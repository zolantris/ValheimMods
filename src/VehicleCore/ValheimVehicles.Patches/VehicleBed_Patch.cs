using DynamicLocations.Config;
using DynamicLocations.Constants;
using DynamicLocations.Controllers;
using HarmonyLib;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.Shared.Constants;
using ZdoWatcher;

namespace ValheimVehicles.Patches;

/// <summary>
/// Keeps a bed mounted on a moving vehicle or swivel recognized as the player's
/// current spawn point after the vehicle moves more than vanilla's 1 m check distance.
/// </summary>
public static class VehicleBed_Patch
{
  private static bool _hasCache;
  private static ZDOID _cachedBedId;
  private static ZDOID _cachedPlayerId;
  private static bool _cachedMatches;
  private static float _cachedAt;

  public static void ClearCache()
  {
    _hasCache = false;
    _cachedBedId = ZDOID.None;
    _cachedPlayerId = ZDOID.None;
    _cachedMatches = false;
    _cachedAt = 0f;
  }

  [HarmonyPatch(typeof(Bed), nameof(Bed.IsCurrent))]
  [HarmonyPostfix]
  internal static void KeepVehicleBedCurrent(Bed __instance, ref bool __result)
  {
    if (__result || __instance == null) return;
    if (DynamicLocationsConfig.EnableDynamicSpawnPoint != null &&
        !DynamicLocationsConfig.EnableDynamicSpawnPoint.Value)
    {
      return;
    }

    var player = Player.m_localPlayer;
    var game = Game.instance;
    if (player == null || game == null) return;

    var profile = game.GetPlayerProfile();
    var nview = __instance.m_nview;
    if (profile == null || nview == null || !nview.IsValid() || !__instance.IsMine()) return;

    var zdo = nview.GetZDO();
    if (zdo == null) return;

    var vehicleParentId = zdo.GetInt(VehicleZdoVars.MBParentId, 0);
    var swivelParentId = zdo.GetInt(VehicleZdoVars.SwivelParentId, 0);
    if (!VehicleBedSpawnCore.IsMountedVehicleBed(vehicleParentId, swivelParentId))
    {
      return;
    }

    var bedId = zdo.m_uid;
    var playerId = player.GetZDOID();
    var now = Time.unscaledTime;
    bool matches;

    if (VehicleBedSpawnCore.IsCacheEntryValid(
          _hasCache,
          _cachedBedId,
          bedId,
          _cachedPlayerId,
          playerId,
          _cachedAt,
          now))
    {
      matches = _cachedMatches;
    }
    else
    {
      matches = ZdoWatchController.GetPersistentID(zdo, out var bedPersistentId) &&
                LocationController.GetZdoFromStore(LocationVariation.Spawn, player) == bedPersistentId;
      _hasCache = true;
      _cachedBedId = bedId;
      _cachedPlayerId = playerId;
      _cachedMatches = matches;
      _cachedAt = now;
    }

    if (!matches) return;

    var liveSpawnPoint = __instance.m_spawnPoint != null
      ? __instance.GetSpawnPoint()
      : __instance.transform.position;
    if (VehicleBedSpawnCore.ShouldRefreshCustomSpawnPoint(
          profile.HaveCustomSpawnPoint(),
          profile.GetCustomSpawnPoint(),
          liveSpawnPoint))
    {
      profile.SetCustomSpawnPoint(liveSpawnPoint);
    }

    __result = true;
  }
}
