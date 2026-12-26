using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using BepInEx;
using ValheimVehicles.Components;
using DynamicLocations.API;
using DynamicLocations.Constants;
using DynamicLocations.Controllers;
using DynamicLocations.Interfaces;
using DynamicLocations.Structs;
using JetBrains.Annotations;
using Jotunn;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Helpers;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils.Debug;
using Logger = Jotunn.Logger;

namespace ValheimVehicles.ModSupport;

[UsedImplicitly]
public class DynamicLocationsLoginIntegration : DynamicLoginIntegration
{
  /// <inheritdoc />
  public DynamicLocationsLoginIntegration(IntegrationConfig config) :
    base(config)
  {
  }

  [ExcludeFromCodeCoverage(Justification = "Unity coroutine and Valheim VehicleManager/ZNetScene adapter; vehicle matching, bed selection, position resolution, and placement are tested via DynamicLocationsLoginCore.")]
  protected override IEnumerator OnLoginMoveToZDO(ZDO zdo, Vector3? offset,
    PlayerSpawnController playerSpawnController)
  {
    var onboardData =
      VehicleOnboardController.GetOnboardCharacterData(Player.m_localPlayer);

    var targetZdoId = zdo.m_uid;
    var originPosition = Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : zdo.GetPosition();
    var hasOnboardData = onboardData != null && onboardData.OnboardController != null;
    var isSameOnboardVehicle = false;
    if (hasOnboardData)
    {
      var onboardZdo = onboardData!.OnboardController!.m_nview != null
        ? onboardData.OnboardController.m_nview.GetZDO()
        : null;
      isSameOnboardVehicle = onboardZdo != null && onboardZdo.m_uid == targetZdoId;
      Logger.LogInfo(
        $"[DynamicLocationsLoginIntegration] Player is already onboard vehicle {onboardZdo?.m_uid}; target ZDO {targetZdoId}, sameVehicle={isSameOnboardVehicle}");
      ApplyOnboardStateAndCamera(onboardData.OnboardController, Player.m_localPlayer);
    }

    if (!(hasOnboardData && isSameOnboardVehicle))
    {
      Logger.LogInfo(
        $"[DynamicLocationsLoginIntegration] Moving player to vehicle ZDO {targetZdoId} pos={zdo.GetPosition()} offset={offset}");
      yield return playerSpawnController.MovePlayerToZdo(zdo, offset, true, true);
    }

    // Mirror Teleport_Patch.TrackVehiclePortalArrival: force-sync the player alongside
    // the live vehicle ZDO/transform every FixedUpdate until the local vehicle and its
    // initial pieces finish loading. Use a fresh post-teleport timer so slow initial
    // zone loads do not skip waiting for the vehicle.
    var vehicleWaitTimer = Stopwatch.StartNew();
    var vehicle = GetVehicleFromZdoId(targetZdoId);
    while (vehicle == null &&
           vehicleWaitTimer.ElapsedMilliseconds < 10000)
    {
      var liveZdo = ZDOMan.instance != null ? ZDOMan.instance.GetZDO(targetZdoId) : null;
      if (liveZdo != null)
      {
        var livePos = PlayerSpawnPositionCore.ComputeInitialTeleportPosition(
          liveZdo.GetPosition(),
          liveZdo.GetRotation(),
          offset,
          DynamicLocations.Config.DynamicLocationsConfig.RespawnHeightOffset.Value);
        playerSpawnController.ForceSyncPlayerToLiveTarget(
          originPosition,
          targetZdoId,
          livePos,
          liveZdo.GetRotation(),
          syncTransform: true);
      }

      yield return new WaitForFixedUpdate();
      vehicle = GetVehicleFromZdoId(targetZdoId);
    }

    if (vehicle == null)
    {
      if (Player.m_localPlayer != null)
      {
        if (Player.m_localPlayer.m_body != null)
        {
          Player.m_localPlayer.m_body.isKinematic = false;
        }

        if (Player.m_localPlayer.IsDebugFlying())
        {
          Player.m_localPlayer.ToggleDebugFly();
        }
      }

      PlayerSpawnPositionCore.RecoverFromFailedTeleport(playerSpawnController.SpawnHost);
      yield break;
    }

    var activationWaitTimer = Stopwatch.StartNew();
    while (activationWaitTimer.ElapsedMilliseconds < 10000)
    {
      var piecesController = vehicle.Instance != null ? vehicle.Instance.PiecesController : null;
      var isReady = piecesController != null &&
        (((BasePiecesController)piecesController).IsInitialPieceActivationComplete ||
         piecesController.IsActivationComplete);

      var liveVehiclePos = PlayerSpawnPositionCore.ComputeInitialTeleportPosition(
        vehicle.transform.position,
        vehicle.transform.rotation,
        offset,
        DynamicLocations.Config.DynamicLocationsConfig.RespawnHeightOffset.Value);
      playerSpawnController.ForceSyncPlayerToLiveTarget(
        originPosition,
        targetZdoId,
        liveVehiclePos,
        vehicle.transform.rotation,
        syncTransform: true);

      var isZoneLoaded = ZoneSystem.instance != null &&
                         ZoneSystem.instance.IsZoneLoaded(ZoneSystem.GetZone(liveVehiclePos));

      if (isReady && isZoneLoaded)
      {
        break;
      }

      yield return new WaitForFixedUpdate();
    }

    if (ModSupportConfig.DynamicLocationLoginMovesPlayerToBed.Value)
    {
      MovePlayerToBedOnShip(vehicle);
    }
    else if (Player.m_localPlayer != null)
    {
      var finalPos = PlayerSpawnPositionCore.ComputeInitialTeleportPosition(
        vehicle.transform.position,
        vehicle.transform.rotation,
        offset,
        DynamicLocations.Config.DynamicLocationsConfig.RespawnHeightOffset.Value);
      playerSpawnController.ForceSyncPlayerToLiveTarget(
        originPosition,
        targetZdoId,
        finalPos,
        Player.m_localPlayer.transform.rotation,
        syncTransform: true);
    }

    if (Player.m_localPlayer != null)
    {
      if (Player.m_localPlayer.m_body != null)
      {
        Player.m_localPlayer.m_body.isKinematic = false;
      }

      Player.m_localPlayer.m_teleporting = false;
      var currentPos = Player.m_localPlayer.transform.position;
      ZNet.instance?.SetReferencePosition(currentPos);
      Player.m_localPlayer.m_nview?.GetZDO()?.SetPosition(currentPos);

      if (vehicle.Instance != null && vehicle.Instance.OnboardController != null)
      {
        ApplyOnboardStateAndCamera(vehicle.Instance.OnboardController, Player.m_localPlayer);
      }
    }

    var isActivationComplete = vehicle.Instance != null &&
      vehicle.Instance.PiecesController != null &&
      vehicle.Instance.PiecesController.IsActivationComplete;

    Logger.LogDebug(
      $"Waiting completed, IsActivationComplete {isActivationComplete} vehicleWaitMs={vehicleWaitTimer.ElapsedMilliseconds} activationWaitMs={activationWaitTimer.ElapsedMilliseconds}");
  }

  public override bool OnLoginMatchZdoPrefab(ZDO zdo)
  {
    if (zdo == null) return false;
    return DynamicLocationsLoginCore.IsSupportedVehiclePrefabHash(zdo.GetPrefab());
  }

  [ExcludeFromCodeCoverage(Justification = "Reads Valheim Player.m_localPlayer and VehicleOnboardController runtime state.")]
  public override ZDO? GetCurrentLogoutTargetZdo()
  {
    if (Player.m_localPlayer == null) return null;
    var playerZdoid = Player.m_localPlayer.GetZDOID();
    if (playerZdoid == ZDOID.None) return null;
    var onboardData = VehicleOnboardController.GetOnboardCharacterData(playerZdoid);
    if (onboardData == null || onboardData.OnboardController == null || onboardData.OnboardController.m_nview == null || !onboardData.OnboardController.m_nview.IsValid())
    {
      return null;
    }

    return onboardData.OnboardController.m_nview.GetZDO();
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim VehicleManager/Bed adapter; selection and position math are tested via DynamicLocationsLoginCore.")]
  private bool MovePlayerToBedOnShip(VehicleManager vehicle)
  {
    if (vehicle.PiecesController == null || Player.m_localPlayer == null) return false;
    var bedPieces = vehicle.PiecesController.GetBedPieces();
    if (bedPieces.Count < 1) return false;

    var isMineFlags = new bool[bedPieces.Count];
    for (var i = 0; i < bedPieces.Count; i++)
    {
      isMineFlags[i] = bedPieces[i] != null && bedPieces[i].IsMine();
    }

    var selectedIndex = DynamicLocationsLoginCore.SelectTargetBedIndex(isMineFlags);
    if (selectedIndex < 0) return false;

    var selectedPiece = bedPieces[selectedIndex];
    if (selectedPiece == null) return false;

    Vector3? bedLocalOffset = selectedPiece.m_nview != null && selectedPiece.m_nview.GetZDO() != null
      ? selectedPiece.m_nview.GetZDO().GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero)
      : null;

    var targetPos = DynamicLocationsLoginCore.ResolveBedWorldPosition(
      vehicle.IsRailVehicle ? null : selectedPiece.transform.position,
      vehicle.transform.position,
      vehicle.transform.rotation,
      bedLocalOffset,
      preferVehicleLocalOffset: vehicle.IsRailVehicle);

    return DynamicLocationsLoginCore.ApplyFinalVehiclePlacement(
      PlayerSpawnController.Instance != null
        ? PlayerSpawnController.Instance.SpawnHost
        : new PlayerSpawnController.UnityPlayerSpawnHost(),
      targetPos,
      Player.m_localPlayer.transform.rotation);
  }

  // Internal Methods

  internal static void ApplyOnboardStateAndCamera(
    VehicleOnboardController? onboardController,
    Player? player)
  {
    if (onboardController == null || player == null) return;

    onboardController.AddPlayerToLocalShip(player);
    onboardController.AddCharacter(player);
    if (onboardController.MovementController != null)
    {
      ValheimBaseGameShip.s_currentShips.Add(onboardController.MovementController);
    }

    if (onboardController.PiecesController != null)
    {
      global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Current.AddPlayerToVehicle(
        onboardController.PiecesController.gameObject,
        player.transform);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan/ZNetScene singleton lookup.")]
  private VehicleManager? GetVehicleFromZdoId(ZDOID targetZdoId)
  {
    if (targetZdoId == ZDOID.None || ZDOMan.instance == null || ZNetScene.instance == null) return null;
    var liveZdo = ZDOMan.instance.GetZDO(targetZdoId);
    if (liveZdo == null) return null;
    var vehicleShipNetView = ZNetScene.instance.FindInstance(liveZdo);
    if (!vehicleShipNetView) return null;
    var vehicleShip = vehicleShipNetView.GetComponent<VehicleManager>();
    return vehicleShip;
  }
}