using System.Collections;
using PowerSystem;
using UnityEngine;
using PowerSystem.Config;
using PowerSystem.Enums;
using PowerSystem.SharedScripts;
using Zolantris.ModUtils;
namespace PowerSystem.RPC;

public static class PlayerEitrRPC
{
  public static PowerRpcEntity AddEitr_RPCInstance;
  public static PowerRpcEntity UseEitr_RPCInstance;
  private static float _nextGodModeNoticeTime;

  public static void RegisterAll()
  {
    AddEitr_RPCInstance = PowerRpcManager.RegisterRPC(nameof(RPC_AddEitr), RPC_AddEitr);
    UseEitr_RPCInstance = PowerRpcManager.RegisterRPC(nameof(RPC_UseEitr), RPC_UseEitr);
  }

  public static void Request_AddEitr(long playerPeerId, float amount)
  {
    if (playerPeerId == 0 || amount <= 0f)
    {
      LoggerProvider.LogWarning("Player peer ID is 0 or amount is <= 0");
      return;
    }
    if (Player.m_localPlayer != null && Player.m_localPlayer.GetOwner() == playerPeerId)
    {
      // if the player is local player, we can just add to the local player's eitr.
      Player.m_localPlayer.AddEitr(amount);
      return;
    }
    var pkg = new ZPackage();
    pkg.Write(amount);

    AddEitr_RPCInstance.Send(playerPeerId, pkg);
  }

  public static void Request_UseEitr(long playerPeerId, float amount)
  {
    if (playerPeerId == 0 || amount <= 0f)
    {
      LoggerProvider.LogWarning("Player peer ID is 0 or amount is <= 0");
      return;
    }
    // skip invoking on self.
    if (Player.m_localPlayer != null && Player.m_localPlayer.GetOwner() == playerPeerId)
    {
      ApplyLocalUseEitr(Player.m_localPlayer, amount);
      return;
    }

    var pkg = new ZPackage();
    pkg.Write(amount);

    UseEitr_RPCInstance.Send(playerPeerId, pkg);
  }

  private static void ApplyLocalUseEitr(Player player, float amount)
  {
    if (player == null || amount <= 0f) return;

    if (player.InGodMode())
    {
      if (PowerSystemConfig.PowerPlate_IgnoreGodModeForEitrDrain?.Value == true)
      {
        player.m_eitr = Mathf.Max(0f, player.m_eitr - amount);
        return;
      }

      if (MessageHud.instance != null && Time.unscaledTime >= _nextGodModeNoticeTime)
      {
        _nextGodModeNoticeTime = Time.unscaledTime + 3f;
        MessageHud.instance.ShowMessage(MessageHud.MessageType.TopLeft, "Draining free Eitr from God Mode");
      }
      return;
    }

    player.UseEitr(amount);
  }

  private static IEnumerator RPC_UseEitr(long sender, ZPackage pkg)
  {
    pkg.SetPos(0);
    var amount = pkg.ReadSingle();
    if (!Player.m_localPlayer) yield break;
#if DEBUG
    LoggerProvider.LogDebug($"Used Eitr for player {Player.m_localPlayer.GetPlayerName()}");
#endif
    ApplyLocalUseEitr(Player.m_localPlayer, amount);
  }

  private static IEnumerator RPC_AddEitr(long sender, ZPackage pkg)
  {
    pkg.SetPos(0);
    var amount = pkg.ReadSingle();
    if (!Player.m_localPlayer) yield break;
#if DEBUG
    LoggerProvider.LogDebug($"Added Eitr for player {Player.m_localPlayer.GetPlayerName()}");
#endif
    Player.m_localPlayer.AddEitr(amount);
  }
}