using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System;
using System.Linq;
using HarmonyLib;
using DirectWorld.Config;
using UnityEngine;

namespace DirectWorld.Patches;

public class DirectWorld_Patch
{
#if DEBUG
  private static DirectWorldConnectionRetryPolicy? _retryPolicy;

  /// <summary>
  /// Extends CookieMilkX's mod in debug only but adds support for selection via configuration menu 
  /// </summary>
  /// <originalMod>https://thunderstore.io/c/valheim/p/CookiexMilk/DirectPlay/</originalMod>
  /// <param name="__instance"></param>
  /// <returns></returns>
  [HarmonyPatch(typeof(FejdStartup), "Start")]
  [HarmonyPostfix]
  [ExcludeFromCodeCoverage( /* Justification = "Harmony startup adapter forwards to the tested DirectWorld startup decision." */)]
  public static void DirectPlayExtended(FejdStartup __instance)
  {
    if (!DirectWorldStartupRules.CanStart(
          DirectWorldConfig.DirectWorldEnabled.Value,
          DirectWorldConfig.DirectWorldRole.Value,
          DirectWorldConfig.DirectWorldPlayerName.Value,
          DirectWorldConfig.DirectWorldName.Value)) return;

    if (DirectWorldConfig.DirectWorldRole.Value == DirectWorldRole.ClientJoin)
    {
      _retryPolicy ??= new DirectWorldConnectionRetryPolicy();
      if (!_retryPolicy.TryConsumeNextDelay(out var delaySeconds))
      {
        DirectWorldPlugin.Log.LogError(
          $"DirectWorld exhausted connection retries after {_retryPolicy.AttemptCount} attempts. Bailing out.");
        return;
      }

      if (delaySeconds > 0f && __instance != null)
      {
        DirectWorldPlugin.Log.LogInfo(
          $"DirectWorld waiting {delaySeconds:0}s before connection attempt {_retryPolicy.AttemptCount}/{_retryPolicy.MaxAttempts}...");
        __instance.StartCoroutine(RetryConnectAfterDelay(delaySeconds));
        return;
      }
    }

    ConnectOrHostServer();
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity coroutine waits on realtime delay before invoking FejdStartup join." */)]
  private static IEnumerator RetryConnectAfterDelay(float delaySeconds)
  {
    yield return new WaitForSecondsRealtime(delaySeconds);
    if (FejdStartup.instance == null) yield break;
    ConnectOrHostServer();
  }

  [ExcludeFromCodeCoverage( /* Justification = "Valheim integration adapter performs profile/world lookup and scene/network calls." */)]
  public static void ConnectOrHostServer()
  {
    if (FejdStartup.instance == null) return;
    var playerProfiles = SaveSystem.GetAllPlayerProfiles();
    var player = playerProfiles.FirstOrDefault((x) =>
      string.Equals(
        x.m_playerName,
        DirectWorldConfig.DirectWorldPlayerName.Value,
        StringComparison.OrdinalIgnoreCase) ||
      string.Equals(
        x.GetFilename(),
        DirectWorldConfig.DirectWorldPlayerName.Value,
        StringComparison.OrdinalIgnoreCase));

    if (player == null)
    {
      var available = string.Join(
        ", ",
        playerProfiles.Select(x => $"{x.GetName()} ({x.GetFilename()})"));
      DirectWorldPlugin.Log.LogError(
        $"DirectWorld player profile '{DirectWorldConfig.DirectWorldPlayerName.Value}' was not found. " +
        $"Available profiles: {available}. " +
        "Create the character in Valheim before using it with DirectWorld.");
      if (DirectWorldConfig.DirectWorldRole.Value == DirectWorldRole.ClientJoin)
        Application.Quit();
      return;
    }

    ZSteamMatchmaking.instance.StopServerListing();
    ZNet.m_onlineBackend = DirectWorldConfig.ServerOnlineBackendType.Value;
    Game.SetProfile(player.m_filename, FileHelpers.FileSource.Local);
    DirectWorldPlugin.Log.LogInfo(
      $"DirectWorld selected character '{player.GetName()}' from '{player.GetFilename()}'.");

    if (DirectWorldConfig.DirectWorldRole.Value == DirectWorldRole.ClientJoin)
    {
      var joinData = new ServerJoinData(
        new ServerJoinDataDedicated(
          DirectWorldConfig.JoinServerUrl.Value,
          (ushort)DirectWorldConfig.JoinServerPort.Value));
      FejdStartup.instance.SetServerToJoin(joinData);
      DirectWorldPlugin.Log.LogInfo(
        $"DirectWorld joining {DirectWorldConfig.JoinServerUrl.Value}:" +
        $"{DirectWorldConfig.JoinServerPort.Value} as '{player.GetName()}', " +
        $"expected world '{DirectWorldConfig.ExpectedServerWorld.Value}'.");
      FejdStartup.instance.JoinServer();
    }
    else if (DirectWorldConfig.DirectWorldRole.Value == DirectWorldRole.LanHost)
    {
      var worldList = SaveSystem.GetWorldList();
      var world = worldList.FirstOrDefault((x) =>
        string.Equals(
          x.m_name,
          DirectWorldConfig.DirectWorldName.Value,
          StringComparison.OrdinalIgnoreCase));
      if (world == null)
      {
        if (DirectWorldStartupRules.ShouldCreateMissingWorld(
              DirectWorldConfig.DirectWorldRole.Value,
              DirectWorldConfig.AllowCreateWorld.Value,
              DirectWorldConfig.DirectWorldName.Value))
        {
          world = World.GetCreateWorld(
            DirectWorldConfig.DirectWorldName.Value,
            FileHelpers.FileSource.Local);
          DirectWorldPlugin.Log.LogInfo(
            $"DirectWorld created new local world '{world.m_name}' (seed '{world.m_seedName}').");
        }
        else
        {
          DirectWorldPlugin.Log.LogError(
            $"DirectWorld world '{DirectWorldConfig.DirectWorldName.Value}' was not found. " +
            "Pass -AllowCreateWorld (or enable DirectWorld.AllowCreateWorld) to auto-create it.");
          return;
        }
      }

      ZNet.SetServer(true, DirectWorldConfig.IsOpenServer.Value, DirectWorldConfig.IsPublicServer.Value,
        world.m_name, DirectWorldConfig.DirectWorldPassword.Value,
        world);
      FejdStartup.instance.LoadMainScene();
    }
    else
    {
      DirectWorldPlugin.Log.LogError(
        $"DirectWorld role '{DirectWorldConfig.DirectWorldRole.Value}' does not support automatic startup.");
      Application.Quit();
    }
  }

  [HarmonyPatch(typeof(ZNet), "RPC_ClientHandshake")]
  [HarmonyPrefix]
  [ExcludeFromCodeCoverage( /* Justification = "Harmony handshake adapter directly invokes Valheim's native peer-info API." */)]
  private static bool HandleDirectWorldPassword(
    ZNet __instance,
    ZRpc rpc,
    bool needPassword,
    string serverPasswordSalt)
  {
    if (!DirectWorldConfig.DirectWorldEnabled.Value ||
        DirectWorldConfig.DirectWorldRole.Value != DirectWorldRole.ClientJoin ||
        string.IsNullOrEmpty(DirectWorldConfig.DirectWorldPassword.Value)) return true;
    if (!needPassword) return true;

    if (__instance.m_connectingDialog != null)
      __instance.m_connectingDialog.gameObject.SetActive(false);
    ZNet.m_serverPasswordSalt = serverPasswordSalt;
    __instance.SendPeerInfo(rpc, DirectWorldConfig.DirectWorldPassword.Value);
    return false;
  }

  [HarmonyPatch(typeof(ZNet), "RPC_PeerInfo")]
  [HarmonyPostfix]
  [ExcludeFromCodeCoverage( /* Justification = "Harmony adapter observes Valheim's native client connection handshake." */)]
  private static void LogVerifiedConnection(ZNet __instance)
  {
    if (__instance.IsServer() ||
        DirectWorldConfig.DirectWorldRole.Value != DirectWorldRole.ClientJoin ||
        ZNet.World == null ||
        __instance.GetServerPeer() == null) return;

    _retryPolicy?.Reset();
    DirectWorldPlugin.Log.LogInfo(
      $"[MultiPeerVerify] connected=true character={DirectWorldConfig.DirectWorldPlayerName.Value} " +
      $"world={ZNet.World.m_name} worldUid={ZNet.World.m_uid} " +
      $"seed={ZNet.World.m_seedName} serverPeer={__instance.GetServerPeer().m_uid} " +
      $"localSession={ZNet.GetUID()}");
    if (!string.IsNullOrWhiteSpace(DirectWorldConfig.ExpectedServerWorld.Value) &&
        !string.Equals(
          ZNet.World.m_name,
          DirectWorldConfig.ExpectedServerWorld.Value,
          StringComparison.OrdinalIgnoreCase))
    {
      DirectWorldPlugin.Log.LogError(
        $"Connected to '{ZNet.World.m_name}' but expected " +
        $"'{DirectWorldConfig.ExpectedServerWorld.Value}'.");
      Game.instance?.Logout(false, false);
    }
  }
#endif
}
