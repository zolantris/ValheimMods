using System.Collections;
using System.Diagnostics.CodeAnalysis;
using HarmonyLib;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;

namespace ValheimVehicles.Patches;

public class GamePause_Patch
{
  // does not need transpiler, should always set to 1f on a ship
  // This could be applied to other ships for QOL fixes...would be good for base valheim
  [ExcludeFromCodeCoverage(Justification = "Harmony postfix glue around Valheim Game.UpdatePause.")]
  [HarmonyPatch(typeof(Game), "UpdatePause")]
  [HarmonyPostfix]
  private static void UpdatePausePostfix()
  {
    if (!PatchConfig.ShipPausePatch.Value) return;
    // stops the dumb rotation.
    Game.m_pauseRotateFade = 0.0f;
    PreventTimeFreezeOnShip();
  }


  [ExcludeFromCodeCoverage(Justification = "Unity coroutine and Valheim ZoneSystem/ZDO integration glue.")]
  public static IEnumerator SetPlayerOnBoat(ZDO zdo, Player player)
  {
    var zdoSector = zdo.GetSector();
    var zdoPosition = zdo.GetPosition();
    var playerOffsetHash =
      VehiclePiecesController.GetDynamicParentOffset(player.m_nview);

    ZoneSystem.instance.PokeLocalZone(zdoSector);
    yield return new WaitUntil(
      () => ZoneSystem.instance.IsZoneLoaded(zdoSector));

    var newPosition = zdoPosition + playerOffsetHash;
    player.transform.position = newPosition;
    player.m_nview.GetZDO().SetPosition(newPosition);

    yield return null;
  }

  /// <summary>
  /// Pure decision helper determining whether pause time-freeze should be overridden
  /// and what <see cref="Time.timeScale"/> should be applied.
  /// </summary>
  public static bool TryResolvePauseTimeScale(
    bool patchEnabled,
    bool isOnVehicle,
    bool isHarnessed,
    bool isGamePaused,
    bool hasPeerConnections,
    bool preventSinglePlayerPause,
    float defaultTimeScale,
    out float resolvedTimeScale)
  {
    resolvedTimeScale = defaultTimeScale;
    if (!patchEnabled) return false;
    if (!isOnVehicle && !isHarnessed) return false;

    var preventPause = hasPeerConnections || preventSinglePlayerPause;
    if (isGamePaused)
    {
      resolvedTimeScale = preventPause ? 1f : 0f;
    }
    else
    {
      resolvedTimeScale = preventPause ? 1f : defaultTimeScale;
    }

    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Player/ZNet/Game/Time integration glue; pause timeScale logic is covered by TryResolvePauseTimeScale tests.")]
  private static void PreventTimeFreezeOnShip()
  {
    var localPlayer = Player.m_localPlayer;
    if (localPlayer == null) return;

    var isOnVehicle =
      localPlayer.GetComponentInParent<VehiclePiecesController>() != null ||
      localPlayer.GetStandingOnShip() != null ||
      localPlayer.IsAttachedToShip();
    var isHarnessed = Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Current.ShouldSuppressFallDamage(localPlayer);
    var hasPeerConnections = ZNet.instance != null && ZNet.instance.GetPeerConnections() > 0;
    var preventSinglePlayerPause = PatchConfig.ShipPausePatchSinglePlayer.Value;

    // Previously onPause the time was set to 0 regardless if using multiplayer, which borks ZDOs and Physics updates that are reliant on the controlling player.
    // Also causes issues with Players that are on a ship or attached to a harness when the ship moves out of range.
    if (TryResolvePauseTimeScale(
          PatchConfig.ShipPausePatch.Value,
          isOnVehicle,
          isHarnessed,
          Game.IsPaused(),
          hasPeerConnections,
          preventSinglePlayerPause,
          Game.m_timeScale,
          out var resolvedTimeScale))
    {
      Time.timeScale = resolvedTimeScale;
    }
  }
}