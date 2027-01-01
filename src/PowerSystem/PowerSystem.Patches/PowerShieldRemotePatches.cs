using System;
using HarmonyLib;
using PowerSystem.Components;
using PowerSystem.Services;
using UnityEngine;
using UnityEngine.EventSystems;
using Zolantris.ModUtils;

namespace PowerSystem.Patches;

/// <summary>
/// Harmony patches for the handheld Shield Remote item and interior projectile pass-through
/// on PowerSystem shields.
/// </summary>
[HarmonyPatch]
public static class PowerShieldRemotePatches
{
  public static Action<Player, ItemDrop.ItemData, bool>? OnShieldRemoteActivated;

  private static bool IsAnyBlockingUiOpen()
  {
    if (Menu.IsVisible() ||
        InventoryGui.IsVisible() ||
        Console.IsVisible() ||
        TextInput.IsVisible() ||
        StoreGui.IsVisible() ||
        Minimap.IsOpen())
    {
      return true;
    }

    if (Chat.instance != null && Chat.instance.HasFocus())
    {
      return true;
    }

    return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
  }

  public static bool ShouldBlockRemoteInput(Player? player)
  {
    if (player == null) return true;
    if (!player.TakeInput() || player.IsDead() || player.InPlaceMode() || player.InCutscene() || player.IsTeleporting())
    {
      return true;
    }

    if (IsAnyBlockingUiOpen())
    {
      return true;
    }

    return false;
  }

  [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.StartAttack))]
  [HarmonyPrefix]
  public static bool StartAttack_Prefix(Humanoid __instance, Character target, bool secondaryAttack)
  {
    if (__instance == null) return true;
    var player = __instance as Player;
    if (player == null) return true;

    var rightItem = player.GetRightItem();
    if (rightItem == null || !PowerShieldRemoteService.IsShieldRemoteItem(rightItem)) return true;

    // Suppress vanilla melee swing; rising-edge activation is handled once per click in PlayerUpdate_Postfix.
    return false;
  }

  [HarmonyPatch(typeof(Player), "Update")]
  [HarmonyPostfix]
  public static void PlayerUpdate_Postfix(Player __instance)
  {
    if (__instance == null || __instance != Player.m_localPlayer) return;

    var rightItem = __instance.GetRightItem();
    if (rightItem == null || !PowerShieldRemoteService.IsShieldRemoteItem(rightItem)) return;
    if (ShouldBlockRemoteInput(__instance)) return;

    if (ZInput.GetButtonDown("Attack") || Input.GetMouseButtonDown(0))
    {
      HandleRemoteActivation(__instance, rightItem, isSecondary: false);
      return;
    }

    if (ZInput.GetButtonDown("Block") || ZInput.GetButtonDown("SecondaryAttack") || Input.GetMouseButtonDown(1))
    {
      HandleRemoteActivation(__instance, rightItem, isSecondary: true);
    }
  }

  public static void HandleRemoteActivation(Player player, ItemDrop.ItemData remoteItem, bool isSecondary)
  {
    if (player == null || remoteItem == null) return;

    if (OnShieldRemoteActivated != null)
    {
      OnShieldRemoteActivated(player, remoteItem, isSecondary);
      return;
    }

    if (isSecondary)
    {
      var channel = ResolveAimedNodeChannel(player);
      PowerShieldRemoteService.SetBoundChannel(remoteItem, channel);
      player.Message(MessageHud.MessageType.TopLeft, PowerShieldRemoteService.FormatBoundChannelMessage(channel));
      return;
    }

    var result = PowerShieldRemoteService.ActivateToggle(remoteItem, player.transform.position);
    player.Message(MessageHud.MessageType.TopLeft, result.Message);
  }

  internal static string ResolveAimedNodeChannel(Player player)
  {
    var hoverObj = player.GetHoverObject();
    if (hoverObj != null)
    {
      var nview = hoverObj.GetComponentInParent<ZNetView>();
      if (nview != null && nview.IsValid())
      {
        return PowerSystemClusterManager.GetNodeChannel(nview.GetZDO());
      }
    }

    return string.Empty;
  }

  /// <summary>
  /// Allows projectiles fired from inside a shield to pass cleanly outward when the shield
  /// is configured with <c>PowerShieldAttackMode.AllowInteriorAttacks</c>.
  /// </summary>
  [HarmonyPatch(typeof(Projectile), nameof(Projectile.OnHit))]
  [HarmonyPrefix]
  public static bool Projectile_OnHit_Prefix(Projectile __instance, Collider collider, Vector3 hitPoint, bool water)
  {
    if (__instance == null || collider == null || water) return true;

    var receiver = collider.GetComponent<PowerShieldBarrierReceiver>();
    if (receiver == null || receiver.Emitter == null || !receiver.Emitter.IsBarrierDeployed)
    {
      return true;
    }

    var origin = __instance.m_owner != null
      ? __instance.m_owner.transform.position
      : __instance.m_startPoint;

    if (receiver.Emitter.ShouldAllowAttackFromWorldPoint(origin))
    {
      return false;
    }

    return true;
  }
}
