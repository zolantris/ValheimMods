#region

using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ZdoWatcher.ZdoWatcher.Config;
using Zolantris.ModUtils;

#endregion

namespace ValheimVehicles.Patches;

[HarmonyPatch]
public static class ZNetScene_Patch
{
  private static readonly AccessTools.FieldRef<ZNetScene, List<ZNetView>> TempRemovedRef =
    AccessTools.FieldRefAccess<ZNetScene, List<ZNetView>>("m_tempRemoved");

  private static readonly AccessTools.FieldRef<ZNetScene, Dictionary<ZDO, ZNetView>> InstancesRef =
    AccessTools.FieldRefAccess<ZNetScene, Dictionary<ZDO, ZNetView>>("m_instances");

  private static readonly int PlayerPrefabHash = "Player".GetStableHashCode();

  private static readonly HashSet<int> RetainedVehicleIdsBuffer = new();
  private static readonly HashSet<int> RetainedSwivelIdsBuffer = new();
  private static readonly List<int> RetainedVehicleSeedBuffer = new();

  private static ZNet? _lastRefPosZNet;
  private static bool _hasLastSyncedRefPos;
  private static Vector3 _lastSyncedRefPos;
  private static Vector2s _lastSyncedZone;
  private static float _lastRefPosSyncTime;

  internal static void ResetState()
  {
    RetainedVehicleIdsBuffer.Clear();
    RetainedSwivelIdsBuffer.Clear();
    RetainedVehicleSeedBuffer.Clear();
    _lastRefPosZNet = null;
    _hasLastSyncedRefPos = false;
    _lastSyncedRefPos = Vector3.zero;
    _lastSyncedZone = default;
    _lastRefPosSyncTime = 0f;
  }

  [HarmonyPatch(typeof(ZNetScene), "CreateDestroyObjects")]
  [HarmonyPrefix]
  internal static bool CreateDestroyObjects()
  {
    return !PatchSharedData.m_disableCreateDestroy;
  }

  [HarmonyPatch(typeof(ZNetScene), "Awake")]
  [HarmonyPostfix]
  internal static void InjectGlobalVehicleSyncRoutine()
  {
    LegacyPrefabRuntimeCoordinator.ApplyToScene(ZNetScene.instance);
    VehiclePiecesController.StartServerUpdaters();
    VehiclePiecesController.StartPendingPieceResyncWatcher();
  }

  /// <summary>
  /// On multiplayer clients moving rapidly (e.g. flying vehicles), Valheim's 2-second
  /// <see cref="ZNet.SendPeriodicData"/> interval lets the server's <c>peer.m_refPos</c> lag
  /// hundreds of meters behind, causing <c>ZDOMan.ReleaseNearbyZDOS</c> to strip ownership and
  /// <c>ZDOPeer.ZDOSectorInvalidated</c> to send <c>m_invalidSector</c>. Flushing
  /// <c>ServerSyncedPlayerData</c> early keeps server-side zone streaming and ownership aligned.
  /// </summary>
  [HarmonyPatch(typeof(ZNet), "SendPeriodicData")]
  [HarmonyPostfix]
  internal static void ZNet_SendPeriodicData_Postfix(ZNet __instance)
  {
    if (__instance == null || __instance.IsServer())
    {
      return;
    }

    if (!ReferenceEquals(_lastRefPosZNet, __instance))
    {
      _lastRefPosZNet = __instance;
      _hasLastSyncedRefPos = false;
    }

    var currentRefPos = __instance.GetReferencePosition();
    var currentZone = ZoneSystem.GetZone(currentRefPos);
    var now = Time.unscaledTime;

    if (__instance.m_periodicSendTimer == 0f || !_hasLastSyncedRefPos)
    {
      _lastSyncedRefPos = currentRefPos;
      _lastSyncedZone = currentZone;
      _lastRefPosSyncTime = now;
      _hasLastSyncedRefPos = true;
      return;
    }

    var serverPeer = __instance.GetServerPeer();
    var hasReadyServerPeer = serverPeer != null && serverPeer.IsReady();
    var isPlayerOnActiveVehicle = HasLocalPlayerOnAnyActiveVehicle();
    var zoneChanged = currentZone != _lastSyncedZone;

    if (!VehicleZoneRetentionCore.ShouldFlushReferencePosition(
          isServer: false,
          hasReadyServerPeer: hasReadyServerPeer,
          isPlayerOnActiveVehicle: isPlayerOnActiveVehicle,
          currentRefPos: currentRefPos,
          lastSyncedRefPos: _lastSyncedRefPos,
          hasLastSyncedRefPos: _hasLastSyncedRefPos,
          nowSeconds: now,
          lastSyncSeconds: _lastRefPosSyncTime,
          zoneChanged: zoneChanged))
    {
      return;
    }

    __instance.SendServerSyncPlayerData(serverPeer!);
    __instance.m_periodicSendTimer = 0f;
    _lastSyncedRefPos = currentRefPos;
    _lastSyncedZone = currentZone;
    _lastRefPosSyncTime = now;
  }

  /// <summary>
  /// Prevents a stale server <c>m_invalidSector</c> packet from pushing an actively retained
  /// vehicle, swivel, or vehicle/swivel child ZDO into <see cref="ZoneSystem.SectorZero"/>
  /// (<c>OutsideZones = true</c>) on clients while the local player is actively using it.
  /// </summary>
  [HarmonyPatch(typeof(ZDO), nameof(ZDO.InvalidateSector))]
  [HarmonyPrefix]
  internal static bool ZDO_InvalidateSector_Prefix(ZDO __instance)
  {
    if (__instance == null)
    {
      return true;
    }

    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      return true;
    }

    return !ShouldRetainZdoForSectorInvalidation(__instance);
  }

  [HarmonyPatch(typeof(ZNetScene), nameof(ZNetScene.RemoveObjects))]
  [HarmonyPrefix]
  [HarmonyPriority(Priority.High)]
  internal static bool RemoveObjects_Prefix(
    ZNetScene __instance,
    List<ZDO> currentNearObjects,
    List<ZDO> currentDistantObjects)
  {
    var earmark = (byte)(Time.frameCount & byte.MaxValue);

    for (var i = 0; i < currentNearObjects.Count; i++)
    {
      var zdo = currentNearObjects[i];
      if (zdo == null)
      {
        continue;
      }

      zdo.TempRemoveEarmark = earmark;
    }

    for (var i = 0; i < currentDistantObjects.Count; i++)
    {
      var zdo = currentDistantObjects[i];
      if (zdo == null)
      {
        continue;
      }

      zdo.TempRemoveEarmark = earmark;
    }

    // Children destroyed along with a vehicle hierarchy leave dead entries that block IsAreaReady (infinite respawn load).
    InvalidZNetScenePatch.PurgeDestroyedInstances(__instance, earmark);

    var tempRemoved = TempRemovedRef(__instance);
    var instances = InstancesRef(__instance);

    tempRemoved.Clear();

    foreach (var kvp in instances)
    {
      var znetView = kvp.Value;
      if (!znetView)
      {
        continue;
      }

      var zdo = znetView.GetZDO();
      if (zdo == null)
      {
        continue;
      }

      if (zdo.TempRemoveEarmark != earmark)
      {
        tempRemoved.Add(znetView);
      }
    }

    if (tempRemoved.Count == 0)
    {
      return false;
    }

    CollectActivePlayerRetainedIds(RetainedVehicleIdsBuffer, RetainedSwivelIdsBuffer);

    for (var index = 0; index < tempRemoved.Count; index++)
    {
      var znetView = tempRemoved[index];
      if (!znetView)
      {
        continue;
      }

      var zdo = znetView.GetZDO();
      if (zdo == null)
      {
        continue;
      }

      if (ShouldRetainZNetView(znetView, zdo, RetainedVehicleIdsBuffer, RetainedSwivelIdsBuffer))
      {
        continue;
      }

      var character = znetView.GetComponent<Character>();
      if (character != null)
      {
        var zsync = znetView.GetComponent<ZSyncTransform>();
        if (zsync != null)
        {
          ZSyncTransform_VehiclePatches.DetachTracked(zsync);
        }

        if (znetView.transform.parent != null)
        {
          znetView.transform.SetParent(null, worldPositionStays: true);
        }
      }

      znetView.ResetZDO();
      Object.Destroy(znetView.gameObject);

      if (!zdo.Persistent && zdo.IsOwner())
      {
        ZDOMan.instance.DestroyZDO(zdo);
      }

      instances.Remove(zdo);
    }

    return false;
  }

  internal static bool ShouldRetainZNetView(
    ZNetView znetView,
    ZDO zdo,
    HashSet<int> retainedVehicleIds,
    HashSet<int> retainedSwivelIds)
  {
    var character = znetView.GetComponent<Character>();
    if (character != null)
    {
      return character == Player.m_localPlayer;
    }

    if (retainedVehicleIds.Count > 0)
    {
      var vehicleManager = znetView.GetComponent<VehicleManager>();
      if (vehicleManager != null && IsVehicleInRetainedSet(vehicleManager, retainedVehicleIds))
      {
        return true;
      }
    }

    if (retainedSwivelIds.Count > 0)
    {
      var swivelBridge = znetView.GetComponent<SwivelComponentBridge>();
      if (swivelBridge != null && IsSwivelInRetainedSet(swivelBridge, retainedSwivelIds))
      {
        return true;
      }
    }

    if (ShouldRetainVehicleChildZdo(zdo))
    {
      return true;
    }

    if (znetView.transform.parent != null)
    {
      var parentPiecesController = znetView.GetComponentInParent<VehiclePiecesController>();
      if (parentPiecesController != null &&
          parentPiecesController.isActiveAndEnabled &&
          parentPiecesController.Manager != null &&
          IsVehicleManagerActive(parentPiecesController.Manager))
      {
        return true;
      }

      var parentSwivel = znetView.GetComponentInParent<SwivelComponentBridge>();
      if (parentSwivel != null && IsSwivelComponentActive(parentSwivel))
      {
        return true;
      }
    }

    return false;
  }

  internal static bool ShouldRetainZdoForSectorInvalidation(ZDO? zdo)
  {
    if (zdo == null)
    {
      return false;
    }

    if (ShouldRetainVehicleChildZdo(zdo))
    {
      return true;
    }

    if (VehicleManager.VehicleInstances.Count == 0 && SwivelComponentBridge.ActiveInstances.Count == 0)
    {
      return false;
    }

    CollectActivePlayerRetainedIds(RetainedVehicleIdsBuffer, RetainedSwivelIdsBuffer);

    foreach (var vehicleId in RetainedVehicleIdsBuffer)
    {
      if (VehicleManager.VehicleInstances.TryGetValue(vehicleId, out var vehicleManager) &&
          IsVehicleManagerActive(vehicleManager) &&
          DoesVehicleMatchZdo(vehicleManager, zdo))
      {
        return true;
      }
    }

    foreach (var swivelId in RetainedSwivelIdsBuffer)
    {
      if (SwivelComponentBridge.ActiveInstances.TryGetValue(swivelId, out var swivel) &&
          IsSwivelComponentActive(swivel) &&
          DoesSwivelMatchZdo(swivel, zdo))
      {
        return true;
      }
    }

    return false;
  }

  /// <summary>
  /// Prevents scene unloading of a vehicle child, swivel child, or temporary vehicle piece ZDO
  /// while its parent vehicle or parent swivel is still active.
  /// </summary>
  internal static bool ShouldRetainVehicleChildZdo(ZDO? zdo)
  {
    if (zdo == null)
    {
      return false;
    }

    if (zdo.GetPrefab() == PlayerPrefabHash)
    {
      return false;
    }

    var vehicleParentId = zdo.GetInt(VehicleZdoVars.MBParentId, 0);
    var swivelParentId = zdo.GetInt(VehicleZdoVars.SwivelParentId, 0);
    var tempParentId = zdo.GetInt(VehicleZdoVars.TempPieceParentId, 0);

    return VehicleZoneRetentionCore.ShouldRetainByParentIds(
      vehicleParentId,
      swivelParentId,
      tempParentId,
      IsVehicleParentActive,
      IsSwivelParentActive);
  }

  internal static bool HasLocalPlayerOnAnyActiveVehicle()
  {
    CollectActivePlayerRetainedIds(RetainedVehicleIdsBuffer, RetainedSwivelIdsBuffer);
    return RetainedVehicleIdsBuffer.Count > 0;
  }

  internal static void CollectActivePlayerRetainedIds(
    HashSet<int> retainedVehicleIds,
    HashSet<int> retainedSwivelIds)
  {
    retainedVehicleIds.Clear();
    retainedSwivelIds.Clear();
    RetainedVehicleSeedBuffer.Clear();

    var localPlayer = Player.m_localPlayer;
    if (localPlayer == null)
    {
      return;
    }

    var hasValidPlayerNetView = localPlayer.m_nview != null && localPlayer.m_nview.IsValid();
    if (hasValidPlayerNetView && localPlayer.IsDead())
    {
      return;
    }

    var isTeleporting = localPlayer.IsTeleporting();
    var playerPos = localPlayer.transform.position;
    var teleportTargetPos = localPlayer.m_teleportTargetPos;
    var localPlayerId = hasValidPlayerNetView ? localPlayer.GetPlayerID() : 0L;
    var localPlayerZdoId = hasValidPlayerNetView ? localPlayer.GetZDOID() : ZDOID.None;

    var attachedVehicle = ResolveAttachedVehicle(localPlayer);
    var controlledVehicle = ResolveControlledVehicle(localPlayer);
    var parentedVehicle = ResolveParentedVehicle(localPlayer);
    var onboardDataVehicle = ResolveOnboardDataVehicle(localPlayerZdoId);

    foreach (var kvp in VehicleManager.VehicleInstances)
    {
      var vehicleId = kvp.Key;
      var vehicleManager = kvp.Value;
      if (vehicleId == 0 || !IsVehicleManagerActive(vehicleManager))
      {
        continue;
      }

      var isAttachedOrControlling =
        (attachedVehicle != null && attachedVehicle == vehicleManager) ||
        (controlledVehicle != null && controlledVehicle == vehicleManager) ||
        (localPlayerId != 0L &&
         vehicleManager.OnboardController != null &&
         vehicleManager.OnboardController.playerControllingVehicle == localPlayerId);

      var isAssociated =
        isAttachedOrControlling ||
        (parentedVehicle != null && parentedVehicle == vehicleManager) ||
        (onboardDataVehicle != null && onboardDataVehicle == vehicleManager) ||
        (vehicleManager.OnboardController != null &&
         vehicleManager.OnboardController.m_localPlayers.Contains(localPlayer)) ||
        (vehicleManager.MovementController != null &&
         ValheimBaseGameShip.s_currentShips.Contains(vehicleManager.MovementController));

      if (!isAssociated)
      {
        continue;
      }

      var vehiclePos = ResolveLiveVehiclePosition(vehicleManager);
      var hullRadius = ResolveVehicleHullRadius(vehicleManager);

      if (VehicleZoneRetentionCore.ShouldRetainOccupiedVehicle(
            isVehicleActive: true,
            hasLocalPlayer: true,
            isLocalPlayerDead: false,
            isLocalPlayerTeleporting: isTeleporting,
            isPlayerAssociatedWithVehicle: true,
            isPlayerAttachedOrControlling: isAttachedOrControlling,
            playerPosition: playerPos,
            teleportTargetPosition: teleportTargetPos,
            vehiclePosition: vehiclePos,
            hullRadius: hullRadius))
      {
        if (retainedVehicleIds.Add(vehicleId))
        {
          RetainedVehicleSeedBuffer.Add(vehicleId);
        }
      }
    }

    var attachedSwivel = ResolveAttachedSwivel(localPlayer);
    var parentedSwivel = ResolveParentedSwivel(localPlayer);

    foreach (var kvp in SwivelComponentBridge.ActiveInstances)
    {
      var swivelId = kvp.Key;
      var swivel = kvp.Value;
      if (swivelId == 0 || !IsSwivelComponentActive(swivel))
      {
        continue;
      }

      var isAttachedToSwivel = attachedSwivel != null && attachedSwivel == swivel;
      var isAssociatedWithSwivel = isAttachedToSwivel || (parentedSwivel != null && parentedSwivel == swivel);
      if (!isAssociatedWithSwivel)
      {
        continue;
      }

      if (VehicleZoneRetentionCore.ShouldRetainOccupiedSwivel(
            isSwivelActive: true,
            hasLocalPlayer: true,
            isLocalPlayerDead: false,
            isLocalPlayerTeleporting: isTeleporting,
            isPlayerAssociatedWithSwivel: true,
            isPlayerAttachedToSwivel: isAttachedToSwivel,
            playerPosition: playerPos,
            teleportTargetPosition: teleportTargetPos,
            swivelPosition: swivel.transform.position))
      {
        retainedSwivelIds.Add(swivelId);

        if (swivel.m_vehicle != null && IsVehicleManagerActive(swivel.m_vehicle))
        {
          if (TryFindVehicleId(swivel.m_vehicle, out var ownerVehicleId) &&
              retainedVehicleIds.Add(ownerVehicleId))
          {
            RetainedVehicleSeedBuffer.Add(ownerVehicleId);
          }
        }
      }
    }

    for (var i = 0; i < RetainedVehicleSeedBuffer.Count; i++)
    {
      VehicleZoneRetentionCore.AddAncestorVehicleIds(
        RetainedVehicleSeedBuffer[i],
        VehicleManager.VehicleChildToParentMap,
        retainedVehicleIds,
        IsVehicleParentActive);
    }
  }

  private static VehicleManager? ResolveAttachedVehicle(Player localPlayer)
  {
    if (!localPlayer.m_attached || localPlayer.m_attachPoint == null)
    {
      return null;
    }

    return ResolveVehicleFromTransform(localPlayer.m_attachPoint);
  }

  private static VehicleManager? ResolveControlledVehicle(Player localPlayer)
  {
    if (localPlayer.m_doodadController == null)
    {
      return null;
    }

    var controlledComponent = localPlayer.m_doodadController.GetControlledComponent();
    if (controlledComponent == null)
    {
      return null;
    }

    return ResolveVehicleFromTransform(controlledComponent.transform);
  }

  private static VehicleManager? ResolveParentedVehicle(Player localPlayer)
  {
    if (localPlayer.transform.parent == null)
    {
      return null;
    }

    return ResolveVehicleFromTransform(localPlayer.transform.parent);
  }

  private static VehicleManager? ResolveOnboardDataVehicle(ZDOID localPlayerZdoId)
  {
    if (localPlayerZdoId.IsNone())
    {
      return null;
    }

    if (!VehicleOnboardController.CharacterOnboardDataItems.TryGetValue(localPlayerZdoId, out var onboardData) ||
        onboardData == null ||
        onboardData.OnboardController == null)
    {
      return null;
    }

    return onboardData.OnboardController.Manager;
  }

  private static VehicleManager? ResolveVehicleFromTransform(Transform target)
  {
    var piecesController = target.GetComponentInParent<VehiclePiecesController>();
    if (piecesController != null && piecesController.Manager != null)
    {
      return piecesController.Manager;
    }

    return target.GetComponentInParent<VehicleManager>();
  }

  private static SwivelComponentBridge? ResolveAttachedSwivel(Player localPlayer)
  {
    if (!localPlayer.m_attached || localPlayer.m_attachPoint == null)
    {
      return null;
    }

    return localPlayer.m_attachPoint.GetComponentInParent<SwivelComponentBridge>();
  }

  private static SwivelComponentBridge? ResolveParentedSwivel(Player localPlayer)
  {
    if (localPlayer.transform.parent == null)
    {
      return null;
    }

    return localPlayer.transform.parent.GetComponentInParent<SwivelComponentBridge>();
  }

  private static Vector3 ResolveLiveVehiclePosition(VehicleManager vehicleManager)
  {
    if (vehicleManager.MovementController != null && vehicleManager.MovementController.m_body != null)
    {
      return vehicleManager.MovementController.m_body.position;
    }

    if (vehicleManager.PiecesController != null)
    {
      return vehicleManager.PiecesController.transform.position;
    }

    return vehicleManager.transform.position;
  }

  private static float ResolveVehicleHullRadius(VehicleManager vehicleManager)
  {
    if (vehicleManager.PiecesController != null)
    {
      var extents = vehicleManager.PiecesController.BaseControllerPieceBounds.extents;
      return extents.magnitude;
    }

    return 0f;
  }

  private static bool IsVehicleInRetainedSet(VehicleManager vehicleManager, HashSet<int> retainedVehicleIds)
  {
    foreach (var vehicleId in retainedVehicleIds)
    {
      if (VehicleManager.VehicleInstances.TryGetValue(vehicleId, out var retainedVehicle) &&
          retainedVehicle == vehicleManager)
      {
        return true;
      }
    }

    return false;
  }

  private static bool IsSwivelInRetainedSet(SwivelComponentBridge swivelBridge, HashSet<int> retainedSwivelIds)
  {
    foreach (var swivelId in retainedSwivelIds)
    {
      if (SwivelComponentBridge.ActiveInstances.TryGetValue(swivelId, out var retainedSwivel) &&
          retainedSwivel == swivelBridge)
      {
        return true;
      }
    }

    return false;
  }

  private static bool TryFindVehicleId(VehicleManager vehicleManager, out int vehicleId)
  {
    foreach (var kvp in VehicleManager.VehicleInstances)
    {
      if (kvp.Key != 0 && kvp.Value == vehicleManager)
      {
        vehicleId = kvp.Key;
        return true;
      }
    }

    vehicleId = 0;
    return false;
  }

  private static bool DoesVehicleMatchZdo(VehicleManager vehicleManager, ZDO zdo)
  {
    if (ReferenceEquals(vehicleManager.m_zdo, zdo))
    {
      return true;
    }

    return vehicleManager.m_nview != null && ReferenceEquals(vehicleManager.m_nview.GetZDO(), zdo);
  }

  private static bool DoesSwivelMatchZdo(SwivelComponentBridge swivel, ZDO zdo)
  {
    if (ReferenceEquals(swivel.m_zdo, zdo) || ReferenceEquals(swivel._currentZdo, zdo))
    {
      return true;
    }

    return swivel.m_nview != null && ReferenceEquals(swivel.m_nview.GetZDO(), zdo);
  }

  internal static bool IsSwivelParentActive(int parentPersistentId)
  {
    if (parentPersistentId == 0)
    {
      return false;
    }

    if (!SwivelComponentBridge.ActiveInstances.TryGetValue(parentPersistentId, out var swivelComponentBridge))
    {
      return false;
    }

    return IsSwivelComponentActive(swivelComponentBridge);
  }

  private static bool IsSwivelComponentActive(SwivelComponentBridge? swivelComponentBridge)
  {
    if (swivelComponentBridge == null || !swivelComponentBridge.isActiveAndEnabled)
    {
      return false;
    }

    if (swivelComponentBridge.m_nview == null || !swivelComponentBridge.m_nview.IsValid())
    {
      return false;
    }

    var swivelZdo = swivelComponentBridge.m_zdo ??
                    swivelComponentBridge._currentZdo ??
                    swivelComponentBridge.m_nview.GetZDO();
    return swivelZdo != null;
  }

  internal static bool IsVehicleParentActive(int parentPersistentId)
  {
    if (parentPersistentId == 0)
    {
      return false;
    }

    if (!VehicleManager.VehicleInstances.TryGetValue(parentPersistentId, out var vehicleManager))
    {
      return false;
    }

    return IsVehicleManagerActive(vehicleManager);
  }

  private static bool IsVehicleManagerActive(VehicleManager? vehicleManager)
  {
    if (vehicleManager == null || !vehicleManager.isActiveAndEnabled || vehicleManager.IsDestroying)
    {
      return false;
    }

    if (vehicleManager.m_nview == null)
    {
      return false;
    }

    var vehicleZdo = vehicleManager.m_zdo ?? vehicleManager.m_nview.GetZDO();
    return vehicleZdo != null;
  }

#if DEBUG
  [HarmonyPatch(typeof(ZNetScene), nameof(ZNetScene.OnDestroy))]
  [HarmonyPrefix]
  internal static void ZNetScene_OnDestroy_Subscribe()
  {
    LoggerProvider.LogDev("called ZNetScene_OnDestroy");
  }
#endif
}
