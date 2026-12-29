using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using DynamicLocations.Config;
using DynamicLocations.Constants;
using JetBrains.Annotations;
using UnityEngine;
using ZdoWatcher;
using Zolantris.ModUtils.Debug;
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
  private bool IsRunningUpdateLocation;

  public static Dictionary<long, PlayerSpawnController> Instances = new();

  public static PlayerSpawnController? Instance;

  // internal Stopwatch UpdateLocationTimer = new();
  [ExcludeFromCodeCoverage(Justification = "Reads Valheim Player.m_localPlayer singleton.")]
  private static Player? player => Player.m_localPlayer;
  public static Coroutine? MoveToLogoutRoutine;
  public static Coroutine? MoveToSpawnRoutine;
  internal Coroutine? SaveBedSpawnRoutine;
  internal const string MarkSpawnRpc = "DynamicLocations_MarkSpawn";

  private static readonly FieldInfo? CharacterBodyField =
    typeof(Character).GetField("m_body", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? CharacterNetViewField =
    typeof(Character).GetField("m_nview", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? PlayerTeleportingField =
    typeof(Player).GetField("m_teleporting", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? PlayerTeleportCooldownField =
    typeof(Player).GetField("m_teleportCooldown", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? PlayerTeleportTargetPosField =
    typeof(Player).GetField("m_teleportTargetPos", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly MethodInfo? BedIsMineMethod =
    typeof(Bed).GetMethod("IsMine", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? BedNetViewField =
    typeof(Bed).GetField("m_nview", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? BedSpawnPointField =
    typeof(Bed).GetField("m_spawnPoint", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly MethodInfo? ZoneSystemPokeLocalZoneMethod =
    typeof(ZoneSystem).GetMethod("PokeLocalZone", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

  private static Rigidbody? GetPlayerBody(Player target) => CharacterBodyField?.GetValue(target) as Rigidbody;
  private static ZNetView? GetPlayerNetView(Player target) => CharacterNetViewField?.GetValue(target) as ZNetView;
  private static void SetPlayerTeleporting(Player target, bool value) => PlayerTeleportingField?.SetValue(target, value);
  private static void SetPlayerTeleportCooldown(Player target, float value) => PlayerTeleportCooldownField?.SetValue(target, value);
  private static void SetPlayerTeleportTargetPos(Player target, Vector3 value) => PlayerTeleportTargetPosField?.SetValue(target, value);
  private static bool IsBedMine(Bed bed) => BedIsMineMethod != null && (bool)BedIsMineMethod.Invoke(bed, null)!;
  internal static ZNetView? GetBedNetView(Bed bed) => BedNetViewField?.GetValue(bed) as ZNetView;
  internal static Transform? GetBedSpawnPointTransform(Bed bed) => BedSpawnPointField?.GetValue(bed) as Transform;
  private static void PokeLocalZone(ZoneSystem zoneSystem, object zone) => ZoneSystemPokeLocalZoneMethod?.Invoke(zoneSystem, [zone]);

  public sealed class UnityPlayerSpawnHost : IPlayerSpawnHost
  {
   
    public bool HasPlayer => Player.m_localPlayer != null;
   
    public Vector3 PlayerPosition => Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : Vector3.zero;
   
    public Quaternion PlayerRotation => Player.m_localPlayer != null ? Player.m_localPlayer.transform.rotation : Quaternion.identity;

   
    public void SetReferencePosition(Vector3 position)
    {
      if (ZNet.instance != null)
      {
        ZNet.instance.SetReferencePosition(position);
      }
    }

   
    public void UnparentPlayer()
    {
      if (Player.m_localPlayer != null && Player.m_localPlayer.transform.parent != null)
      {
        Player.m_localPlayer.transform.SetParent(null);
      }
    }

   
    public void SetPlayerPhysicsPosition(Vector3 position, Quaternion rotation)
    {
      var localPlayer = Player.m_localPlayer;
      if (localPlayer == null) return;

      var body = GetPlayerBody(localPlayer);
      if (body != null)
      {
        if (body.isKinematic)
        {
          body.isKinematic = false;
        }

        body.position = position;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
      }

      localPlayer.transform.position = position;
      localPlayer.transform.rotation = rotation;
    }

   
    public void SetPlayerZdoPosition(Vector3 position)
    {
      var localPlayer = Player.m_localPlayer;
      if (localPlayer == null) return;
      var nview = GetPlayerNetView(localPlayer);
      if (nview == null) return;
      var playerZdo = nview.GetZDO();
      playerZdo?.SetPosition(position);
    }

   
    public void ClearPlayerTeleporting()
    {
      if (Player.m_localPlayer != null)
      {
        SetPlayerTeleporting(Player.m_localPlayer, false);
      }
    }
  }

  private IPlayerSpawnHost? _spawnHost;

  [ExcludeFromCodeCoverage(Justification = "Lazy Unity/Valheim host adapter accessor.")]
  public IPlayerSpawnHost SpawnHost => _spawnHost ??= new UnityPlayerSpawnHost();

  internal static List<DebugSafeTimer> Timers = [];

 
  private void Awake()
  {
    CanUpdateLogoutPoint = true;
    CanRemoveLogoutAfterSync = true;
    IsTeleportingToDynamicLocation = false;
    IsRunningFindDynamicZdo = false;
    IsRunningUpdateLocation = false;
    MovePlayerToZdoComplete = false;
    Setup();
  }

 
  private void Update() => DebugSafeTimer.UpdateTimersFromList(Timers);

 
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

 
  internal void Reset()
  {
    IsRunningFindDynamicZdo = false;
    IsRunningUpdateLocation = false;
    IsTeleportingToDynamicLocation = false;
    CanUpdateLogoutPoint = true;
    CanRemoveLogoutAfterSync = true;
    MovePlayerToZdoComplete = true;

    ResetRoutine(ref MoveToLogoutRoutine);
    ResetRoutine(ref MoveToSpawnRoutine);
    if (SaveBedSpawnRoutine != null)
    {
      StopCoroutine(SaveBedSpawnRoutine);
      SaveBedSpawnRoutine = null;
    }
  }

  private bool MovePlayerToZdoComplete;

  // Events
 
  internal void OnMovePlayerToZdoComplete(bool success = false,
    string errorMessage = "OnMovePlayerToZdo exited but failed")
  {
    Reset();
    Timers.Clear();
    IsTeleportingToDynamicLocation = false;
    MovePlayerToZdoComplete = true;

    if (!success)
    {
      PlayerSpawnPositionCore.RecoverFromFailedTeleport(SpawnHost);
      Logger.LogError(errorMessage);
    }
  }

 
  internal static void ResetRoutine(ref Coroutine? routine)
  {
    if (routine == null) return;
    Instance?.StopCoroutine(routine);
    routine = null;
  }

 
  private void OnDestroy()
  {
    Reset();
    Logger.LogDebug("Called onDestroy");
  }

 
  private void OnDisable()
  {
    Reset();
    StopAllCoroutines();
  }

 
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
 
  public void AddDynamicPoint(ZDO zdo, LocationVariation locationVariationType)
  {
    if (zdo.GetInt(ZdoVarKeys.DynamicLocationsPoint) != 1)
    {
      zdo.Set(ZdoVarKeys.DynamicLocationsPoint, 1);
    }
  }

  internal static void MarkSpawnZdoAsOwner(ZNetView? nview)
  {
    if (nview == null || !nview.IsValid() || !nview.IsOwner()) return;
    var zdo = nview.GetZDO();
    if (zdo == null || ZdoWatchController.Instance == null) return;
    if (ZdoWatchController.Instance.GetOrCreatePersistentID(zdo) == 0) return;
    if (zdo.GetInt(ZdoVarKeys.DynamicLocationsPoint) != 1)
    {
      zdo.Set(ZdoVarKeys.DynamicLocationsPoint, 1);
    }
  }

 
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
 
  public bool SyncBedSpawnPoint(ZDO zdo, Bed bed)
  {
    // should sync the zdo just in case it doesn't match player
    if (player == null) return false;

    if (!IsBedMine(bed))
    {
      // exit b/c this is another player's bed, this should not set as a spawn
      return false;
    }

    if (!ZdoWatchController.GetPersistentID(zdo, out _) && zdo.IsOwner())
    {
      PersistDynamicPoint(zdo, LocationVariation.Spawn, out _);
    }

    var spawnPoint = GetBedSpawnPointTransform(bed) != null ? bed.GetSpawnPoint() : bed.transform.position;
    var localOffset = PlayerSpawnPositionCore.ComputeLocalBedSpawnOffset(
      bed.transform.position,
      bed.transform.rotation,
      spawnPoint);

    var wasSuccessful = LocationController.SetLocationTypeData(
      LocationVariation.Spawn, player, zdo, localOffset);

    return wasSuccessful;
  }

  public Coroutine? BeginSyncBedSpawnPoint(Bed bed)
  {
    if (bed == null) return null;
    if (SaveBedSpawnRoutine != null)
    {
      StopCoroutine(SaveBedSpawnRoutine);
      SaveBedSpawnRoutine = null;
    }

    SaveBedSpawnRoutine = StartCoroutine(SaveBedWhenReady(bed));
    return SaveBedSpawnRoutine;
  }

  internal IEnumerator SaveBedWhenReady(Bed bed)
  {
    var state = new BedSpawnSyncState
    {
      Elapsed = 0f,
      SinceLastRequest = BedSpawnSyncCore.DefaultRetryIntervalSeconds,
      ReadyHoldElapsed = 0f
    };

    try
    {
      while (true)
      {
        if (bed == null) yield break;
        var nview = GetBedNetView(bed);
        if (nview == null || !nview.IsValid()) yield break;
        var zdo = nview.GetZDO();
        if (zdo == null) yield break;

        var isOwner = nview.IsOwner();
        if (isOwner && IsBedMine(bed))
        {
          MarkSpawnZdoAsOwner(nview);
        }

        var isReady = BedSpawnSyncCore.IsBedSpawnReady(
          IsBedMine(bed),
          zdo.GetInt(ZdoVarKeys.DynamicLocationsPoint),
          ZdoWatchController.GetPersistentID(zdo, out _));

        var action = BedSpawnSyncCore.Step(ref state, Time.deltaTime, isOwner, isReady);
        switch (action)
        {
          case BedSpawnSyncAction.SaveNow:
            SyncBedSpawnPoint(zdo, bed);
            yield break;
          case BedSpawnSyncAction.TimedOut:
            Logger.LogWarning(
              $"[DynamicLocations] Timed out waiting for bed {zdo.m_uid} ownership/persistent ID sync.");
            yield break;
          case BedSpawnSyncAction.ClaimOwnershipAndMark:
            nview.ClaimOwnership();
            if (nview.IsOwner())
            {
              MarkSpawnZdoAsOwner(nview);
            }
            else
            {
              nview.InvokeRPC(MarkSpawnRpc);
            }
            break;
          case BedSpawnSyncAction.RequestOwnerMark:
            if (isOwner)
            {
              MarkSpawnZdoAsOwner(nview);
            }
            else
            {
              nview.InvokeRPC(MarkSpawnRpc);
            }
            break;
        }

        yield return null;
      }
    }
    finally
    {
      SaveBedSpawnRoutine = null;
    }
  }

  /// <summary>
  /// Must be called on logout, and should be fired optimistically to avoid desync if crashes happen.
  /// </summary>
  /// <returns>bool</returns>
 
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
      Game.instance.GetPlayerProfile().SavePlayerData(player);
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


    Game.instance.GetPlayerProfile().SavePlayerData(player);
    return true;
  }

 
  [UsedImplicitly]
  public bool DynamicTeleport(Vector3 position, Quaternion rotation)
  {
    if (player == null) return false;

    // Detach from any vehicle/parent before teleporting so unloading the source zone cannot destroy the player.
    if (player.transform.parent != null)
    {
      player.transform.SetParent(null);
    }

    SetPlayerTeleportCooldown(player, 15f);
    SetPlayerTeleporting(player, false);

    return player.TeleportTo(
      position,
      rotation,
      !DynamicLocationsConfig
        .DebugDisableDistancePortal.Value);
  }

 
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
 
  internal static float GetRetentionDurationSeconds()
  {
    var timeoutMs = DynamicLocationsConfig.LocationControlsTimeoutInMs != null
      ? DynamicLocationsConfig.LocationControlsTimeoutInMs.Value
      : (int)(ReferencePositionRetentionCore.DefaultRetentionDurationSeconds * 1000f);
    var timeoutSeconds = timeoutMs / 1000f;
    return Mathf.Max(
      ReferencePositionRetentionCore.DefaultRetentionDurationSeconds,
      timeoutSeconds + 5f);
  }

  internal void SyncTargetReferenceAndRetention(
    Vector3 originPosition,
    ZDOID targetZdoId,
    Vector3 targetPosition)
  {
    ReferencePositionRetentionCore.BeginRetention(
      originPosition,
      targetZdoId,
      Time.time,
      GetRetentionDurationSeconds());
    SpawnHost.SetReferencePosition(targetPosition);
    SpawnHost.SetPlayerZdoPosition(targetPosition);
  }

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
      var originPosition = player != null ? player.transform.position : zdoOutput.GetPosition();
      SyncTargetReferenceAndRetention(originPosition, zdoOutput.m_uid, zdoOutput.GetPosition());
    }

    IsRunningFindDynamicZdo = false;
  }

 
  private IEnumerator UpdateLocation(
    LocationVariation locationVariationType)
  {
    var timer = DebugSafeTimer.StartNew(Timers);
    IsRunningUpdateLocation = true;

    try
    {
      IsTeleportingToDynamicLocation = false;

      var offset = LocationController.GetOffset(locationVariationType, player);
      ZDO? zdoOutput = null;
      yield return FindDynamicZdo(locationVariationType,
        output => { zdoOutput = output; },
        shouldAdjustReferencePoint: true);

      if (zdoOutput == null)
      {
        Logger.LogDebug(
          $"[DynamicLocations] UpdateLocation({locationVariationType}): zdoOutput is null, aborting.");
        yield break;
      }

      Logger.LogInfo(
        $"[DynamicLocations] UpdateLocation({locationVariationType}): moving player to ZDO {zdoOutput.m_uid} prefab={zdoOutput.GetPrefab()} pos={zdoOutput.GetPosition()} offset={offset}");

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
          var shouldSkipRemoval = false;
#if DEBUG
          shouldSkipRemoval = DynamicLocationsConfig.DEBUG_ShouldNotRemoveTargetKey.Value;
#endif
          if (CanRemoveLogoutAfterSync && !shouldSkipRemoval)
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

      yield return true;
    }
    finally
    {
      IsRunningUpdateLocation = false;
      if (locationVariationType == LocationVariation.Spawn)
      {
        MoveToSpawnRoutine = null;
      }
      else
      {
        MoveToLogoutRoutine = null;
      }
      timer.Clear();
    }
  }

 
  public Coroutine? MovePlayerToSpawnPoint()
  {
    if (IsRunningUpdateLocation) return MoveToSpawnRoutine;
    if (LocationController.GetZdoFromStore(LocationVariation.Spawn, player) == null)
    {
      return null;
    }

    ResetRoutine(ref MoveToSpawnRoutine);
    // logout routine if activated must be cancelled as respawn takes priority
    ResetRoutine(ref MoveToLogoutRoutine);
    MoveToSpawnRoutine =
      StartCoroutine(UpdateLocation(LocationVariation.Spawn));
    return MoveToSpawnRoutine;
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

 
  public static bool HasExpiredTimer(Stopwatch timer, int timeInMs = 1000)
  {
    var time = timeInMs > 1000
      ? timeInMs
      : DynamicLocationsConfig.LocationControlsTimeoutInMs.Value;

    var hasExpiredTimer = timer.ElapsedMilliseconds > time;

    return hasExpiredTimer;
  }

 
  public static bool HasExpiredTimer(DebugSafeTimer timer, int timeInMs = 1000)
  {
    var time = timeInMs > 1000
      ? timeInMs
      : DynamicLocationsConfig.LocationControlsTimeoutInMs.Value;

    var hasExpiredTimer = timer.ElapsedMilliseconds > time;

    return hasExpiredTimer;
  }

 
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
 
  internal static Action<Player, Vector3> SetTeleportTargetPosAction =
    (p, pos) => SetPlayerTeleportTargetPos(p, pos);

  internal static Action<Player, Vector3, Quaternion> SetPlayerTransformAndBodyAction =
    (p, pos, rot) =>
    {
      var body = GetPlayerBody(p);
      if (body != null)
      {
        body.position = pos;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
      }

      p.transform.position = pos;
      p.transform.rotation = rot;
    };

  public void ForceSyncPlayerToLiveTarget(
    Vector3 originPosition,
    ZDOID targetZdoId,
    Vector3 liveTargetPosition,
    Quaternion liveTargetRotation,
    bool syncTransform = true)
  {
    if (!PlayerSpawnPositionCore.IsFinite(liveTargetPosition)) return;

    SyncTargetReferenceAndRetention(originPosition, targetZdoId, liveTargetPosition);

    var localPlayer = player;
    if (localPlayer != null)
    {
      if (localPlayer.IsTeleporting())
      {
        SetTeleportTargetPosAction(localPlayer, liveTargetPosition);
      }

      if (syncTransform)
      {
        SetPlayerTransformAndBodyAction(localPlayer, liveTargetPosition, liveTargetRotation);
      }
    }

    if (ZoneSystem.instance != null)
    {
      PokeLocalZone(ZoneSystem.instance, ZoneSystem.GetZone(liveTargetPosition));
    }
  }

  private Vector3 ResolveLiveTargetPose(
    ZDO liveZdo,
    Vector3? offset,
    out Quaternion liveRotation,
    out ZNetView? netViewInstance)
  {
    netViewInstance = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(liveZdo) : null;
    if (netViewInstance != null)
    {
      liveRotation = netViewInstance.transform.rotation;
      return PlayerSpawnPositionCore.ComputeInitialTeleportPosition(
        netViewInstance.transform.position,
        liveRotation,
        offset,
        DynamicLocationsConfig.RespawnHeightOffset.Value);
    }

    liveRotation = liveZdo.GetRotation();
    return PlayerSpawnPositionCore.ComputeInitialTeleportPosition(
      liveZdo.GetPosition(),
      liveRotation,
      offset,
      DynamicLocationsConfig.RespawnHeightOffset.Value);
  }

  public IEnumerator MovePlayerToZdo(ZDO? zdo, Vector3? offset,
    bool freezePlayerOnTeleport = false, bool shouldKeepPlayerFrozen = false)
  {
    if (!player || zdo == null)
    {
      OnMovePlayerToZdoComplete();
      yield break;
    }

    var timer = DebugSafeTimer.StartNew(Timers);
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

    var originPosition = player.transform.position;
    var playerBody = GetPlayerBody(player);
    if (hasKinematicPlayerFreeze && playerBody != null)
    {
      playerBody.isKinematic = true;
    }

    ForceSyncPlayerToLiveTarget(
      originPosition,
      zdo.m_uid,
      teleportPosition,
      zdo.GetRotation(),
      syncTransform: true);

    // yield return new WaitUntil(() => ZoneSystem.instance.IsZoneLoaded(zoneId));
    // var item = new WaitUntil(() => ZNetScene.instance.FindInstance(zdo));
    // yield return item;
    // TODO add check for item and confirm it has a valid ZDO DynamicLocationPoint var

    IsTeleportingToDynamicLocation =
      DynamicTeleport(teleportPosition, zdo.GetRotation());

    // ZDOs are pooled. Resolve by ZDOID every iteration so a recycled ZDO (position reset to 0,0,0) cannot keep this loop waiting on an unrelated zone forever.
    var targetZdoId = zdo.m_uid;
    var zoneId = ZoneSystem.GetZone(teleportPosition);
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
      var liveTeleportPos = ResolveLiveTargetPose(zdo, offset, out var liveRot, out _);
      zoneId = ZoneSystem.GetZone(liveTeleportPos);
      ForceSyncPlayerToLiveTarget(
        originPosition,
        targetZdoId,
        liveTeleportPos,
        liveRot,
        syncTransform: true);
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

    while (Player.m_localPlayer != null &&
           Player.m_localPlayer.IsTeleporting() &&
           !HasExpiredTimer(timer,
             DynamicLocationsConfig.LocationControlsTimeoutInMs.Value))
    {
      var liveZdo = ZDOMan.instance?.GetZDO(targetZdoId);
      if (liveZdo != null)
      {
        zdo = liveZdo;
        var livePos = ResolveLiveTargetPose(zdo, offset, out var liveRot, out _);
        ForceSyncPlayerToLiveTarget(
          originPosition,
          targetZdoId,
          livePos,
          liveRot,
          syncTransform: true);
      }

      yield return new WaitForFixedUpdate();
    }

    zdoNetViewInstance = ZNetScene.instance.FindInstance(zdo);

    while (zdoNetViewInstance == null &&
           !HasExpiredTimer(timer,
             DynamicLocationsConfig.LocationControlsTimeoutInMs.Value))
    {
      var liveZdo = ZDOMan.instance?.GetZDO(targetZdoId);
      if (liveZdo != null)
      {
        zdo = liveZdo;
        var livePos = ResolveLiveTargetPose(zdo, offset, out var liveRot, out zdoNetViewInstance);
        ForceSyncPlayerToLiveTarget(
          originPosition,
          targetZdoId,
          livePos,
          liveRot,
          syncTransform: true);
      }
      else
      {
        zdoNetViewInstance = ZNetScene.instance.FindInstance(zdo);
      }

      if (zdoNetViewInstance != null) break;
      yield return new WaitForFixedUpdate();
    }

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

      if (DynamicLocationsConfig.DebugForceUpdatePositionAfterTeleport.Value ||
          offset.HasValue && offset.Value != Vector3.zero)
      {
        if (hasKeepPlayerFrozen)
        {
          ForceSyncPlayerToLiveTarget(
            originPosition,
            targetZdoId,
            finalPos,
            player.transform.rotation,
            syncTransform: true);
          SpawnHost.ClearPlayerTeleporting();
        }
        else
        {
          PlayerSpawnPositionCore.SyncPlayerPositionAndReference(
            SpawnHost,
            finalPos,
            player.transform.rotation,
            clearTeleporting: true);
        }
      }
      else
      {
        SpawnHost.SetReferencePosition(player.transform.position);
        SpawnHost.SetPlayerZdoPosition(player.transform.position);
        SpawnHost.ClearPlayerTeleporting();
      }
    }

    timer.Clear();
    OnMovePlayerToZdoComplete(true);
    yield return null;
  }
}
