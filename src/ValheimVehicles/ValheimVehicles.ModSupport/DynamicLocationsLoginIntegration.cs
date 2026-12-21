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
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using Zolantris.Shared.Debug;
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
    var localTimer = Stopwatch.StartNew();
    var onboardData =
      VehicleOnboardController.GetOnboardCharacterData(Player.m_localPlayer);

    // character is already onboard a vehicle. We assume it's the same one...
    if (onboardData != null)
    {
      if (onboardData.OnboardController)
        yield break;
    }

    yield return playerSpawnController.MovePlayerToZdo(zdo, offset, true, true);

    var vehicle = GetVehicleFromZdo(zdo);
    while (vehicle == null &&
           localTimer.ElapsedMilliseconds < 5000)
    {
      yield return new WaitForFixedUpdate();
      vehicle = GetVehicleFromZdo(zdo);
    }

    if (vehicle == null)
    {
      if (Player.m_localPlayer != null && Player.m_localPlayer.IsDebugFlying())
      {
        Player.m_localPlayer.ToggleDebugFly();
      }

      yield break;
    }

    yield return new WaitUntil(() => vehicle.Instance != null && vehicle.Instance.PiecesController != null && (
                                       ((BasePiecesController)vehicle.Instance.PiecesController).IsInitialPieceActivationComplete ||
                                       vehicle.Instance.PiecesController.IsActivationComplete) ||
                                     localTimer.ElapsedMilliseconds > 2000);

    if (ModSupportConfig.DynamicLocationLoginMovesPlayerToBed.Value)
    {
      MovePlayerToBedOnShip(vehicle);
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
    }

    var isActivationComplete = vehicle.Instance.PiecesController != null && vehicle.Instance.PiecesController.IsActivationComplete;

    Logger.LogDebug(
      $"Waiting completed, IsActivationComplete {isActivationComplete} timer: {localTimer.ElapsedMilliseconds}");
  }

  public override bool OnLoginMatchZdoPrefab(ZDO zdo)
  {
    if (zdo == null) return false;
    return DynamicLocationsLoginCore.IsSupportedVehiclePrefabHash(zdo.GetPrefab());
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
      selectedPiece.transform.position,
      vehicle.transform.position,
      vehicle.transform.rotation,
      bedLocalOffset);

    return DynamicLocationsLoginCore.ApplyFinalVehiclePlacement(
      PlayerSpawnController.Instance != null
        ? PlayerSpawnController.Instance.SpawnHost
        : new PlayerSpawnController.UnityPlayerSpawnHost(),
      targetPos,
      Player.m_localPlayer.transform.rotation);
  }

  // Internal Methods

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNetScene singleton lookup.")]
  private VehicleManager? GetVehicleFromZdo(ZDO zdo)
  {
    var vehicleShipNetView = ZNetScene.instance.FindInstance(zdo);
    if (!vehicleShipNetView) return null;
    var vehicleShip = vehicleShipNetView.GetComponent<VehicleManager>();
    return vehicleShip;
  }
}