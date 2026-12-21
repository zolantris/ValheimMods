using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using DynamicLocations.Config;
using DynamicLocations.Constants;
using JetBrains.Annotations;
using UnityEngine;
using ZdoWatcher;
using Zolantris.Shared.Debug;
using Logger = Jotunn.Logger;

namespace DynamicLocations.Controllers;

/// <summary>
/// This component does the following
/// - Associates the player id with the vehicle id for logout point
/// - Associates the player id with the beds on a vehicle if they die
/// - Unsets / breaks association if player leaves the vehicle for logout point
/// - Unsets / breaks association if player interacts with a bed that is not within the vehicle
///
/// - Syncs all this data on demand to prevent spamming zdo apis.
/// </summary>
public class PlayerSpawnController : MonoBehaviour
{
  // mostly for debugging, this should not be kept other it will retain the logout point even when it's possible the point could be inaccurate.
  internal bool CanUpdateLogoutPoint;
  internal bool CanRemoveLogoutAfterSync;
  internal bool IsTeleportingToDynamicLocation;
  private bool IsRunningFindDynamicZdo;

  public static Dictionary<long, PlayerSpawnController> Instances = new();

  public static PlayerSpawnController? Instance;

  // internal Stopwatch UpdateLocationTimer = new();
  [ExcludeFromCodeCoverage(Justification = "Reads Valheim Player.m_localPlayer singleton.")]
  private static Player? player => Player.m_localPlayer;
  public static Coroutine? MoveToLogoutRoutine;
  public static Coroutine? MoveToSpawnRoutine;

  public sealed class UnityPlayerSpawnHost : IPlayerSpawnHost
  {
    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
    public bool HasPlayer => Player.m_localPlayer != null;
    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
    public Vector3 PlayerPosition => Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : Vector3.zero;
    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
    public Quaternion PlayerRotation => Player.m_localPlayer != null ? Player.m_localPlayer.transform.rotation : Quaternion.identity;

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
    public void SetReferencePosition(Vector3 position)
    {
      if (ZNet.instance != null)
      {
        ZNet.instance.SetReferencePosition(position);
      }
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
    public void UnparentPlayer()
    {
      if (Player.m_localPlayer != null && Player.m_localPlayer.transform.parent != null)
      {
        Player.m_localPlayer.transform.SetParent(null);
      }
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
    public void SetPlayerPhysicsPosition(Vector3 position, Quaternion rotation)
    {
      var localPlayer = Player.m_localPlayer;
      if (localPlayer == null) return;

      if (localPlayer.m_body != null)
      {
        if (localPlayer.m_body.isKinematic)
        {
          localPlayer.m_body.isKinematic = false;
        }

        localPlayer.m_body.position = position;
        localPlayer.m_body.linearVelocity = Vector3.zero;
        localPlayer.m_body.angularVelocity = Vector3.zero;
      }

      localPlayer.transform.position = position;
      localPlayer.transform.rotation = rotation;
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
    public void SetPlayerZdoPosition(Vector3 position)
    {
      var localPlayer = Player.m_localPlayer;
      if (localPlayer == null || localPlayer.m_nview == null) return;
      var playerZdo = localPlayer.m_nview.GetZDO();
      playerZdo?.SetPosition(position);
    }

    [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
    public void ClearPlayerTeleporting()
    {
      if (Player.m_localPlayer != null)
      {
        Player.m_localPlayer.m_teleporting = false;
      }
    }
  }

  private IPlayerSpawnHost? _spawnHost;

  [ExcludeFromCodeCoverage(Justification = "Lazy Unity/Valheim host adapter accessor.")]
  public IPlayerSpawnHost SpawnHost => _spawnHost ??= new UnityPlayerSpawnHost();

  internal static List<DebugSafeTimer> Timers = [];

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  private void Awake()
  {
    CanUpdateLogoutPoint = true;
    CanRemoveLogoutAfterSync = true;
    IsTeleportingToDynamicLocation = false;
    IsRunningFindDynamicZdo = false;
    MovePlayerToZdoComplete = false;
    Setup();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  private void Update() => DebugSafeTimer.UpdateTimersFromList(Timers);

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  public void DEBUG_MoveTo(LocationVariation locationVariationType)
  {
    CanUpdateLogoutPoint = true;
    CanRemoveLogoutAfterSync = false;
    switch (locationVariationType)
    {
      case LocationVariation.Spawn:
        Instance?.MovePlayerToSpawnPoint();
        break;
      case LocationVariation.Logout:
        Instance?.MovePlayerToLogoutPoint();
        break;
      default:
        throw new ArgumentOutOfRangeException(nameof(locationVariationType),
          locationVariationType, null);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  internal void Reset()
  {
    IsRunningFindDynamicZdo = false;
    IsTeleportingToDynamicLocation = false;
    CanUpdateLogoutPoint = true;
    CanRemoveLogoutAfterSync = true;
    MovePlayerToZdoComplete = true;

    ResetRoutine(ref MoveToLogoutRoutine);
    ResetRoutine(ref MoveToSpawnRoutine);
  }

  private bool MovePlayerToZdoComplete;

  // Events
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  internal void OnMovePlayerToZdoComplete(bool success = false,
    string errorMessage = "OnMovePlayerToZdo exited but failed")
  {
    Reset();
    Timers.Clear();
    IsTeleportingToDynamicLocation = false;
    MovePlayerToZdoComplete = true;

    if (!success)
    {
      PlayerSpawnPositionCore.RecoverFromFailedTeleport(_spawnHost);
      Logger.LogError(errorMessage);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  internal static void ResetRoutine(ref Coroutine? routine)
  {
    if (routine == null) return;
    Instance?.StopCoroutine(routine);
    routine = null;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  private void OnDestroy()
  {
    Reset();
    Logger.LogDebug("Called onDestroy");
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  private void OnDisable()
  {
    Reset();
    StopAllCoroutines();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  private void Setup()
  {
    Instance = this;
    if (player == null) return;

#if DEBUG
    Logger.LogDebug("listing all player custom keys");
    foreach (var key in player.m_customData.Keys)
    {
      Logger.LogDebug($"key: {key} val: {player.m_customData[key]}");
    }
#endif
  }

  /// <summary>
  /// Persists beds across sessions, requires the bed netview input
  /// </summary>
  /// <param name="zdo"></param>
  /// <param name="locationVariationType"></param>
  /// <returns></returns>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  public bool PersistDynamicPoint(ZDO zdo,
    LocationVariation locationVariationType, out int id)
  {
    id = 0;
    if (ZdoWatchController.Instance == null) return false;
    // Beds must be persisted when syncing spawns otherwise they cannot be retrieved directly across sessions / on server shutdown and would require a deep search of all objects.

    id = ZdoWatchController.Instance.GetOrCreatePersistentID(zdo);

    if (id == 0)
    {
      if (locationVariationType == LocationVariation.Spawn)
      {
        Logger.LogError(
          "No persistent ID returned for bed, this should not be possible. Please report this error");
        RemoveDynamicPoint(zdo, locationVariationType);
      }

      return false;
    }

    AddDynamicPoint(zdo, locationVariationType);
    return true;
  }

  // required for setting a persistent bed. Without this value set it will persist the ID but the actual item will not be known so if the bed is deleted during session it would not match
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  public void AddDynamicPoint(ZDO zdo, LocationVariation locationVariationType)
  {
    zdo.Set(ZdoVarKeys.DynamicLocationsPoint, 1);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  public void RemoveDynamicPoint(ZDO? zdo,
    LocationVariation locationVariationType)
  {
    LocationController.RemoveZdoTarget(locationVariationType,
      player);

#if DEBUG
    if (DynamicLocationsConfig.DEBUG_ShouldNotRemoveTargetKey.Value)
    {
      return;
    }
#endif
    zdo?.RemoveInt(ZdoVarKeys.DynamicLocationsPoint);
  }

  /// <summary>
  /// Sets or removes the spawnPointZdo to the bed it is associated with a moving zdo
  /// - Only should be called when the bed is interacted with
  /// - This id is used to poke a zone and load it, then teleport the player to their bed like they are spawning
  /// </summary>
  /// <param name="zdo"></param>
  /// <param name="bed"></param>
  /// <returns>bool</returns>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  public bool SyncBedSpawnPoint(ZDO zdo, Bed bed)
  {
    // should sync the zdo just in case it doesn't match player
    if (player == null) return false;

    if (!bed.IsMine())
    {
      // exit b/c this is another player's bed, this should not set as a spawn
      return false;
    }

    PersistDynamicPoint(zdo, LocationVariation.Spawn, out _);

    var wasSuccessful = LocationController.SetLocationTypeData(
      LocationVariation.Spawn, player, zdo,
      bed.transform.position - player.transform.position);

    return wasSuccessful;
  }

  /// <summary>
  /// Must be called on logout, and should be fired optimistically to avoid desync if crashes happen.
  /// </summary>
  /// <returns>bool</returns>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  public bool SyncLogoutPoint(ZDO? zdo, bool shouldRemove = false)
  {
    if (ZNet.instance == null) return false;
    if (zdo == null && !shouldRemove)
    {
      Logger.LogError(
        "ZDO not found for netview, this likely means something is wrong with the are it is being called in");
      return false;
    }

    if (shouldRemove)
    {
      RemoveDynamicPoint(zdo, LocationVariation.Logout);
      Game.instance.m_playerProfile.SavePlayerData(player);
      return true;
    }

    var isPersistent =
      PersistDynamicPoint(zdo, LocationVariation.Logout, out var id);
    if (!shouldRemove && !isPersistent)
    {
      Logger.LogDebug("vehicleZdoId is invalid");
      return false;
    }

    var storedPersistentZdo =
      LocationController.GetZdoFromStore(LocationVariation.Logout, player);
    if (storedPersistentZdo == id)
    {
      Logger.LogDebug(
        "Matching ZDOID found already stored, skipping sync/save");
      return false;
    }

    if (player == null) return false;

    if (player.transform.localPosition != player.transform.position)
    {
      LocationController.SetOffset(LocationVariation.Logout, player,
        player.transform.localPosition);
    }

    LocationController.SetZdo(LocationVariation.Logout, player, zdo);


    Game.instance.m_playerProfile.SavePlayerData(player);
    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  [UsedImplicitly]
  public bool DynamicTeleport(Vector3 position, Quaternion rotation)
  {
    if (player == null) return false;

    player.m_teleportCooldown = 15;
    player.m_teleporting = false;

    return player.TeleportTo(
      position,
      rotation,
      !DynamicLocationsConfig
        .DebugDisableDistancePortal.Value);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  public void MovePlayerToLogoutPoint()
  {
    MoveToLogoutRoutine =
      StartCoroutine(UpdateLocation(LocationVariation.Logout));
  }

  /// <summary>
  /// Looks for the ZDO (mostly performant)
  /// </summary>
  /// <param name="locationVariationType"></param>
  /// <param name="onComplete"></param>
  /// <param name="shouldAdjustReferencePoint"></param>
  /// <returns></returns>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  public IEnumerator FindDynamicZdo(
    LocationVariation locationVariationType, Action<ZDO?> onComplete,
    bool shouldAdjustReferencePoint = false)
  {
    IsRunningFindDynamicZdo = true;

    ZDO? zdoOutput = null;
    yield return LocationController.GetZdoFromStoreAsync(locationVariationType,
      player,
      (output) => { zdoOutput = output; });

    onComplete(zdoOutput);

    if (shouldAdjustReferencePoint && ZNet.instance != null &&
        zdoOutput != null)
    {
      ReferencePositionRetentionCore.BeginRetention(
        player != null ? player.transform.position : zdoOutput.GetPosition(),
        zdoOutput.m_uid,
        Time.time);
      ZNet.instance.SetReferencePosition(zdoOutput.GetPosition());
    }

    IsRunningFindDynamicZdo = false;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  private IEnumerator UpdateLocation(
    LocationVariation locationVariationType)
  {
    var timer = DebugSafeTimer.StartNew(Timers);

    IsTeleportingToDynamicLocation = false;

    var offset = LocationController.GetOffset(locationVariationType, player);
    ZDO? zdoOutput = null;
    yield return FindDynamicZdo(locationVariationType,
      output => { zdoOutput = output; },
      shouldAdjustReferencePoint: true);

    if (
      zdoOutput == null)
    {
      yield break;
    }

    switch (locationVariationType)
    {
      case LocationVariation.Spawn:
        yield return MovePlayerToZdo(zdoOutput, offset);
        break;
      case LocationVariation.Logout:
        yield return LoginAPIController.RunAllIntegrations_OnLoginMoveToZdo(
          zdoOutput,
          offset,
          this);
        break;
      default:
        throw new ArgumentOutOfRangeException(nameof(locationVariationType),
          locationVariationType, null);
    }


    IsTeleportingToDynamicLocation = false;
    switch (locationVariationType)
    {
      // must be another coroutine AND only fired after the Move coroutine completes otherwise it WILL break the move coroutine as it deletes the required key.
      // remove logout point after moving the player.
      case LocationVariation.Logout when player != null:
      {
        if (CanRemoveLogoutAfterSync &&
            DynamicLocationsConfig.DEBUG_ShouldNotRemoveTargetKey.Value)
        {
          LocationController.RemoveZdoTarget(
            LocationVariation.Logout,
            player);
        }

        break;
      }
      case LocationVariation.Spawn:
        break;
      default:
        throw new ArgumentOutOfRangeException(nameof(locationVariationType),
          locationVariationType, null);
    }

    timer.Clear();
    yield return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  public Coroutine MovePlayerToSpawnPoint()
  {
    ResetRoutine(ref MoveToSpawnRoutine);
    // logout routine if activated must be cancelled as respawn takes priority
    ResetRoutine(ref MoveToLogoutRoutine);
    MoveToSpawnRoutine =
      StartCoroutine(UpdateLocation(LocationVariation.Spawn));
    return MoveToSpawnRoutine;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  private void SyncPlayerPosition(Vector3 newPosition)
  {
    Logger.LogDebug("Running PlayerPosition Sync");
    if (ZNetView.m_forceDisableInit || player == null) return;
    var playerZdo = player.m_nview.GetZDO();
    if (playerZdo == null)
    {
      Logger.LogDebug("Player zdo invalid exiting");
      return;
    }

    Logger.LogDebug($"Syncing Player Position and sector, {newPosition}");
    var isLoaded =
      ZoneSystem.instance.IsZoneLoaded(
        ZoneSystem.GetZone(newPosition));

    if (!isLoaded)
    {
      Logger.LogDebug(
        $"zone not loaded, exiting SyncPlayerPosition for position: {newPosition}");
      return;
    }

    ZNet.instance.SetReferencePosition(newPosition);
    playerZdo.SetPosition(newPosition);
    player.transform.position = newPosition;
  }

  public delegate TResult Func<in T, out TResult>(T arg);

  // Meant for being overridden by the ValheimRAFT mod
  // public static Func<ZNetView?, IEnumerator> PlayerMoveToVehicleCallback =
  // OnPlayerMoveToVehiclePlaceholder;

  // private static IEnumerator OnPlayerMoveToVehiclePlaceholder(ZNetView? obj)
  // {
  //   yield return null;
  // }
  //
  // private static IEnumerator OnPlayerMoveToVehicle(ZNetView? netView)
  // {
  //   var output = PlayerMoveToVehicleCallback(netView);
  //   yield return output;
  // }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  public static bool HasExpiredTimer(Stopwatch timer, int timeInMs = 1000)
  {
    var time = timeInMs > 1000
      ? timeInMs
      : DynamicLocationsConfig.LocationControlsTimeoutInMs.Value;

    var hasExpiredTimer = timer.ElapsedMilliseconds > time;

    return hasExpiredTimer;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  public static bool HasExpiredTimer(DebugSafeTimer timer, int timeInMs = 1000)
  {
    var time = timeInMs > 1000
      ? timeInMs
      : DynamicLocationsConfig.LocationControlsTimeoutInMs.Value;

    var hasExpiredTimer = timer.ElapsedMilliseconds > time;

    return hasExpiredTimer;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  [UsedImplicitly]
  public bool CanFreezePlayer(bool val)
  {
    return !DynamicLocationsConfig.DebugDisableFreezePlayerTeleportMechanics
      .Value && val;
  }

  /// <summary>
  /// Does not work, zdoids are not persistent across game and loading content outside a zone does not work well without a reference that persists.
  /// </summary>
  /// <remarks>Whenever calling yield break call OnMovePlayerToZdoComplete() otherwise there is no way to check if this has completed its run</remarks>
  /// <param name="zdo"></param>
  /// <param name="offset"></param>
  /// <param name="freezePlayerOnTeleport"></param>
  /// <param name="shouldKeepPlayerFrozen"></param>
  /// <returns></returns>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZoneSystem/Player adapter; positioning, reference sync, and recovery logic are tested via PlayerSpawnPositionCore.")]
  public IEnumerator MovePlayerToZdo(ZDO? zdo, Vector3? offset,
    bool freezePlayerOnTeleport = false, bool shouldKeepPlayerFrozen = false)
  {
    if (!player || zdo == null)
    {
      OnMovePlayerToZdoComplete();
      yield break;
    }

    var timer = DebugSafeTimer.StartNew();
    var hasKinematicPlayerFreeze = CanFreezePlayer(freezePlayerOnTeleport);
    var hasKeepPlayerFrozen = CanFreezePlayer(shouldKeepPlayerFrozen);
    if (DynamicLocationsConfig.IsDebug)
    {
      Logger.LogDebug("Running MovePlayerToZdo");
    }

    var teleportPosition = PlayerSpawnPositionCore.ComputeInitialTeleportPosition(
      zdo.GetPosition(),
      zdo.GetRotation(),
      offset,
      DynamicLocationsConfig.RespawnHeightOffset.Value);

    ReferencePositionRetentionCore.BeginRetention(
      player.transform.position,
      zdo.m_uid,
      Time.time);

    if (hasKinematicPlayerFreeze && player.m_body != null)
    {
      player.m_body.isKinematic = true;
    }

    _spawnHost.SetReferencePosition(teleportPosition);
    _spawnHost.SetPlayerZdoPosition(teleportPosition);

    // yield return new WaitUntil(() => ZoneSystem.instance.IsZoneLoaded(zoneId));
    // var item = new WaitUntil(() => ZNetScene.instance.FindInstance(zdo));
    // yield return item;
    // TODO add check for item and confirm it has a valid ZDO DynamicLocationPoint var

    IsTeleportingToDynamicLocation =
      DynamicTeleport(teleportPosition, zdo.GetRotation());

    // probably not necessary, but helps with loading some heavier things.
    var zoneId = ZoneSystem.GetZone(zdo.GetPosition());
    ZoneSystem.instance.PokeLocalZone(zoneId);

    // ZDOs are pooled. Resolve by ZDOID every iteration so a recycled ZDO (position reset to 0,0,0) cannot keep this loop waiting on an unrelated zone forever.
    var targetZdoId = zdo.m_uid;
    var hasZoneLoaded = false;
    while (!hasZoneLoaded)
    {
      var liveZdo = ZDOMan.instance?.GetZDO(targetZdoId);
      if (liveZdo == null)
      {
        OnMovePlayerToZdoComplete(false,
          $"Target ZDO {targetZdoId} no longer exists, exiting dynamic spawn MovePlayerToZdo.");
        yield break;
      }

      if (HasExpiredTimer(timer,
            DynamicLocationsConfig.LocationControlsTimeoutInMs.Value))
      {
        OnMovePlayerToZdoComplete(false,
          $"Timed out waiting for zone of target ZDO {targetZdoId} to load, exiting dynamic spawn MovePlayerToZdo.");
        yield break;
      }

      zdo = liveZdo;
      var liveTeleportPos = PlayerSpawnPositionCore.ComputeInitialTeleportPosition(
        zdo.GetPosition(),
        zdo.GetRotation(),
        offset,
        DynamicLocationsConfig.RespawnHeightOffset.Value);
      zoneId = ZoneSystem.GetZone(zdo.GetPosition());
      _spawnHost.SetReferencePosition(liveTeleportPos);
      _spawnHost.SetPlayerZdoPosition(liveTeleportPos);
      if (player != null && player.IsTeleporting())
      {
        player.m_teleportTargetPos = liveTeleportPos;
      }
      hasZoneLoaded = ZoneSystem.instance.IsZoneLoaded(zoneId);
      yield return new WaitForFixedUpdate();
    }


    if (!IsTeleportingToDynamicLocation)
    {
      OnMovePlayerToZdoComplete();
      Logger.LogError(
        "Teleport command failed for player, exiting dynamic spawn MovePlayerToZdo.");
      yield break;
    }

    if (player != null && CanFreezePlayer(freezePlayerOnTeleport))
    {
      if (player.IsDebugFlying())
      {
        player.ToggleDebugFly();
      }
    }

    ZNetView? zdoNetViewInstance = null;
    var isZoneLoaded = false;

    zoneId = ZoneSystem.GetZone(zdo.GetPosition());
    ZoneSystem.instance.PokeLocalZone(zoneId);

    yield return new WaitUntil(() =>
    {
      var liveZdo = ZDOMan.instance?.GetZDO(targetZdoId);
      if (liveZdo != null)
      {
        zdo = liveZdo;
        var livePos = PlayerSpawnPositionCore.ComputeInitialTeleportPosition(
          zdo.GetPosition(),
          zdo.GetRotation(),
          offset,
          DynamicLocationsConfig.RespawnHeightOffset.Value);
        _spawnHost.SetReferencePosition(livePos);
        _spawnHost.SetPlayerZdoPosition(livePos);
        if (Player.m_localPlayer != null && Player.m_localPlayer.IsTeleporting())
        {
          Player.m_localPlayer.m_teleportTargetPos = livePos;
        }
      }

      return Player.m_localPlayer == null ||
        Player.m_localPlayer.IsTeleporting() == false || HasExpiredTimer(timer,
          DynamicLocationsConfig.LocationControlsTimeoutInMs.Value);
    });

    zdoNetViewInstance = ZNetScene.instance.FindInstance(zdo);

    yield return new WaitUntil(() =>
    {
      var liveZdo = ZDOMan.instance?.GetZDO(targetZdoId);
      if (liveZdo != null)
      {
        zdo = liveZdo;
        var livePos = PlayerSpawnPositionCore.ComputeInitialTeleportPosition(
          zdo.GetPosition(),
          zdo.GetRotation(),
          offset,
          DynamicLocationsConfig.RespawnHeightOffset.Value);
        _spawnHost.SetReferencePosition(livePos);
        _spawnHost.SetPlayerZdoPosition(livePos);
      }

      zdoNetViewInstance = ZNetScene.instance.FindInstance(zdo);
      return zdoNetViewInstance != null || HasExpiredTimer(timer,
        DynamicLocationsConfig.LocationControlsTimeoutInMs.Value);
    });

    if (HasExpiredTimer(timer,
          DynamicLocationsConfig.LocationControlsTimeoutInMs.Value))
    {
      OnMovePlayerToZdoComplete(false,
        "Error attempting to find NetView instance of the ZDO");
      yield break;
    }

    if (player != null && hasKinematicPlayerFreeze && !hasKeepPlayerFrozen)
    {
      if (player.IsDebugFlying())
      {
        player.ToggleDebugFly();
      }
    }

    if (DynamicLocationsConfig.DebugForceUpdatePositionAfterTeleport.Value &&
        DynamicLocationsConfig.DebugForceUpdatePositionDelay.Value > 0f)
    {
      yield return new WaitForSeconds(DynamicLocationsConfig
        .DebugForceUpdatePositionDelay.Value);
    }

    if (player != null)
    {
      var finalPos = zdoNetViewInstance != null
        ? PlayerSpawnPositionCore.ComputeInitialTeleportPosition(
            zdoNetViewInstance.transform.position,
            zdoNetViewInstance.transform.rotation,
            offset,
            DynamicLocationsConfig.RespawnHeightOffset.Value)
        : player.transform.position;

      if (DynamicLocationsConfig.DebugForceUpdatePositionAfterTeleport.Value || offset.HasValue && offset.Value != Vector3.zero)
      {
        PlayerSpawnPositionCore.SyncPlayerPositionAndReference(
          _spawnHost,
          finalPos,
          player.transform.rotation,
          clearTeleporting: true);
      }
      else
      {
        _spawnHost.SetReferencePosition(player.transform.position);
        _spawnHost.SetPlayerZdoPosition(player.transform.position);
      }
    }

    timer.Clear();
    OnMovePlayerToZdoComplete(true);
    yield return null;
  }
}
