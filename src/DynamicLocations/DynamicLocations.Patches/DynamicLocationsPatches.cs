using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using DynamicLocations.Config;
using DynamicLocations.Constants;
using DynamicLocations.Controllers;
using HarmonyLib;
using UnityEngine;
using Zolantris.ModUtils;
using Logger = Jotunn.Logger;

namespace DynamicLocations.Patches;

public class DynamicLocationsPatches
{
  [HarmonyPatch(typeof(Bed), "Awake")]
  [HarmonyPostfix]
  internal static void RegisterMarkSpawn(Bed __instance)
  {
    if (__instance == null) return;
    var nview = PlayerSpawnController.GetBedNetView(__instance);
    if (nview == null || !nview.IsValid()) return;
    nview.Register(PlayerSpawnController.MarkSpawnRpc, _ =>
    {
      PlayerSpawnController.MarkSpawnZdoAsOwner(nview);
    });
  }

  [HarmonyPatch(typeof(Bed), "Interact")]
  [HarmonyPostfix]
  internal static void OnSpawnPointUpdated(Bed __instance, bool repeat, bool alt)
  {
    if (__instance == null) return;
    var nview = PlayerSpawnController.GetBedNetView(__instance);
    if (nview == null || !nview.IsValid()) return;
    var localPlayer = Player.m_localPlayer;
    var game = Game.instance;
    if (localPlayer == null || game == null) return;

    var profile = game.GetPlayerProfile();
    if (profile == null) return;

    var bedSpawnPoint = PlayerSpawnController.GetBedSpawnPointTransform(__instance) != null
      ? __instance.GetSpawnPoint()
      : __instance.transform.position;
    var inInterior = (localPlayer as Character).InInterior();
    if (inInterior && DynamicLocationsConfig.IsDebug)
    {
      Logger.LogDebug(
        "Cannot dynamic spawn inside dungeon or building. InIniterior returned true, must skip.");
    }

    if (!BedSpawnSyncCore.ShouldTrackBedInteraction(
          repeat,
          alt,
          inInterior,
          profile.HaveCustomSpawnPoint(),
          profile.GetCustomSpawnPoint(),
          bedSpawnPoint))
    {
      return;
    }

    var spawnController = PlayerSpawnController.Instance;
    if (spawnController == null) return;
    spawnController.BeginSyncBedSpawnPoint(__instance);
  }

  // [HarmonyPatch(typeof(PlayerProfile), "SetLogoutPoint")]
  // [HarmonyPostfix]
  // private static void OnSaveLogoutPoint(bool __result)
  // {
  //   // PlayerSpawnController.Instance.SyncLogoutPoint();
  // }


  [ExcludeFromCodeCoverage(Justification = "Harmony patch adapter for Valheim Player.OnDeath.")]
  [HarmonyPatch(typeof(Player), nameof(Player.OnDeath))]
  [HarmonyPostfix]
  private static void OnDeathDestroyLogoutPoint(Player __instance)
  {
    if (!__instance.m_nview.IsOwner())
    {
      return;
    }

    try
    {
      LocationController.RemoveZdoTarget(
        LocationVariation.Logout, __instance);
    }
    catch (Exception e)
    {
      LoggerProvider.LogError($"Error occurred while removing a zdotarget. \n{e}");
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Harmony patch adapter for Valheim Player.ShowTeleportAnimation.")]
  [HarmonyPatch(typeof(Player), "ShowTeleportAnimation")]
  [HarmonyPostfix]
  private static void ShowTeleportAnimation(bool __result)
  {
    if (PlayerSpawnController.Instance == null) return;

    var isRespawnTeleporting =
      PlayerSpawnController.Instance.IsTeleportingToDynamicLocation;

    if (isRespawnTeleporting)
    {
      __result = false;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Harmony patch adapter for Valheim Game.Awake.")]
  [HarmonyPatch(typeof(Game), nameof(Game.Awake))]
  [HarmonyPostfix]
  private static void AddSpawnController(Game __instance)
  {
    Logger.LogDebug(
      "Game Awake called and added PlayerSpawnController and LocationController");
    __instance.gameObject.AddComponent<LocationController>();
    __instance.gameObject.AddComponent<PlayerSpawnController>();
  }

  [ExcludeFromCodeCoverage(Justification = "Harmony patch adapter for Valheim Game.OnDestroy.")]
  [HarmonyPatch(typeof(Game), nameof(Game.OnDestroy))]
  [HarmonyPostfix]
  private static void ResetSpawnController(Game __instance)
  {
    try
    {

      LocationController.ResetCachedValues();
      ReferencePositionRetentionCore.ClearRetention();
    }
    catch (Exception e)
    {
      LoggerProvider.LogError($"Error with ResetSpawnController \n{e}");
    }
  }


  [ExcludeFromCodeCoverage(Justification = "Harmony patch adapter for Valheim Game.RequestRespawn.")]
  [HarmonyPatch(typeof(Game), nameof(Game.RequestRespawn))]
  [HarmonyPrefix]
  public static bool RequestRespawnListener(Game __instance)
  {
#if DEBUG || BETA
    if (DynamicLocationsConfig.PlayerRespawnImmediately.Value)
    {
      __instance._RequestRespawn();
      return false;
    }
#endif
    return true;
  }


  [ExcludeFromCodeCoverage(Justification = "Valheim/BepInEx debug static state setter.")]
  public static void SetupPlayerDebugValues()
  {
#if DEBUG || BETA
    if (Game.instance != null)
    {
      Game.instance.m_fadeTimeDeath = DynamicLocationsConfig.PlayerRespawnFadeTime.Value;
    }
    Character.m_debugFlySpeed = Mathf.RoundToInt(DynamicLocationsConfig.FastDebugFlySpeed.Value);
#endif
  }

  internal static bool ShouldRunSpawnRedirect(
    bool hasPlayer,
    bool hasGame,
    bool enableDynamicLogoutPoint,
    bool enableDynamicSpawnPoint)
  {
    if (!hasPlayer || !hasGame) return false;
    return enableDynamicLogoutPoint || enableDynamicSpawnPoint;
  }

  internal static bool ShouldRedirectToLogout(
    bool haveLogoutPoint,
    bool hasStoredLogoutKey,
    bool respawnAfterDeath,
    bool enableDynamicLogoutPoint,
    bool inInterior,
    bool inIntro)
  {
    if (!enableDynamicLogoutPoint || inInterior || inIntro) return false;
    if (haveLogoutPoint) return true;
    return hasStoredLogoutKey && !respawnAfterDeath;
  }

  internal static bool ShouldRedirectToSpawn(
    bool haveLogoutPoint,
    bool hasStoredSpawnKey,
    bool respawnAfterDeath,
    bool enableDynamicSpawnPoint,
    bool inIntro)
  {
    if (haveLogoutPoint || !hasStoredSpawnKey || !respawnAfterDeath) return false;
    return enableDynamicSpawnPoint && !inIntro;
  }

  /// <summary>
  /// Noting that I could override Game.FindSpawnPoint and PlayerProfile.HaveLogoutPoint to return the updated data. Updating this would then force the game to load in the correct location.
  ///
  /// Limitations
  /// - requested point would have to be accurate but since the check runs ever FixedUpdate, it could not have asynchronous task data, meaning it still needs a coroutine for loading the ZDO + setting the area to load   
  /// </summary>
  /// <param name="__instance"></param>
  /// <param name="__result"></param>
  /// <summary>
  /// Prevents ZNetScene.RemoveObjects from destroying the local player or the
  /// target dynamic ZDO while ReferencePositionRetentionCore is active during
  /// a cross-zone or moving-vehicle teleport.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Harmony patch adapter for Valheim ZNetScene.RemoveObjects; retention state is tested via ReferencePositionRetentionCore.")]
  [HarmonyPatch(typeof(ZNetScene), nameof(ZNetScene.RemoveObjects))]
  [HarmonyPrefix]
  private static void ProtectPlayerAndTargetDuringRemoveObjects(
    List<ZDO> currentNearObjects)
  {
    if (!ReferencePositionRetentionCore.IsRetentionActive(Time.time)) return;

    var localPlayer = Player.m_localPlayer;
    if (localPlayer != null && localPlayer.m_nview != null)
    {
      var playerZdo = localPlayer.m_nview.GetZDO();
      if (playerZdo != null && !currentNearObjects.Contains(playerZdo))
      {
        currentNearObjects.Add(playerZdo);
      }
    }

    var targetId = ReferencePositionRetentionCore.TargetZdoId;
    if (targetId != ZDOID.None && ZDOMan.instance != null)
    {
      var targetZdo = ZDOMan.instance.GetZDO(targetId);
      if (targetZdo != null && !currentNearObjects.Contains(targetZdo))
      {
        currentNearObjects.Add(targetZdo);
      }
    }
  }

  /// <summary>
  /// Keeps the origin area marked active while ReferencePositionRetentionCore
  /// is retaining the previous reference point.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Harmony patch adapter for Valheim ZNetScene.OutsideActiveArea; retention math is tested via ReferencePositionRetentionCore.")]
  [HarmonyPatch(typeof(ZNetScene), nameof(ZNetScene.OutsideActiveArea), typeof(Vector3))]
  [HarmonyPatch(typeof(ZNetScene), nameof(ZNetScene.OutsideActiveArea), typeof(Vector3), typeof(Vector2s))]
  [HarmonyPostfix]
  private static void PreserveRetainedOriginArea(Vector3 point, ref bool __result)
  {
    if (!__result) return;
    if (ReferencePositionRetentionCore.ShouldPreservePosition(point, Time.time))
    {
      __result = false;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Harmony patch adapter for Valheim Game.SpawnPlayer; guard logic is tested via ShouldRunSpawnRedirect.")]
  [HarmonyPatch(typeof(Game), nameof(Game.SpawnPlayer))]
  [HarmonyPostfix]
  private static void OnSpawned(Game __instance, Player __result)
  {

    if (ZNetView.m_forceDisableInit) return;
    if (!ShouldRunSpawnRedirect(
          __result != null,
          Game.instance != null,
          DynamicLocationsConfig.EnableDynamicLogoutPoint.Value,
          DynamicLocationsConfig.EnableDynamicSpawnPoint.Value))
      return;

    SetupPlayerDebugValues();

    var character = __result;
    var profile = Game.instance.GetPlayerProfile();

    if (PlayerSpawnController.Instance == null)
    {
      LoggerProvider.LogWarning("No spawn controller. This means dynamic locations is not working.");
      return;
    }

    var haveLogoutPoint = profile?.HaveLogoutPoint() == true;
    var hasStoredLogoutKey = LocationController.GetZdoFromStore(LocationVariation.Logout, character) != null;
    var hasStoredSpawnKey = LocationController.GetZdoFromStore(LocationVariation.Spawn, character) != null;
    var inInterior = character.InInterior();
    var inIntro = character.InIntro();
    LoggerProvider.LogInfo(
      $"[DynamicLocations] OnSpawned: haveLogoutPoint={haveLogoutPoint}, hasStoredLogoutKey={hasStoredLogoutKey}, hasStoredSpawnKey={hasStoredSpawnKey}, enableLogout={DynamicLocationsConfig.EnableDynamicLogoutPoint.Value}, enableSpawn={DynamicLocationsConfig.EnableDynamicSpawnPoint.Value}, inInterior={inInterior}, inIntro={inIntro}, respawnAfterDeath={__instance.m_respawnAfterDeath}");

    // Always prefer logout point if valid (either vanilla logout flag or a stored DynamicLocations logout key when not respawning after death)
    if (ShouldRedirectToLogout(
          haveLogoutPoint,
          hasStoredLogoutKey,
          __instance.m_respawnAfterDeath,
          DynamicLocationsConfig.EnableDynamicLogoutPoint.Value,
          inInterior,
          inIntro))
    {
      PlayerSpawnController.Instance.MovePlayerToLogoutPoint();
    }
    // Only use spawn point if no logout point and death respawn
    else if (ShouldRedirectToSpawn(
               haveLogoutPoint,
               hasStoredSpawnKey,
               __instance.m_respawnAfterDeath,
               DynamicLocationsConfig.EnableDynamicSpawnPoint.Value,
               inIntro))
    {
      PlayerSpawnController.Instance.MovePlayerToSpawnPoint();
    }
  }

}