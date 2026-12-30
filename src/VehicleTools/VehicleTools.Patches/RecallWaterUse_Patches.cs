using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using VehicleTools.UI;

namespace VehicleTools.Patches;

/// <summary>
/// Handles Vehicle Recall Tool equip and activation:
/// - On land, hotbar/inventory clicks equip/unequip the tool normally in hand.
/// - While swimming, hotbar activation bypasses vanilla <c>HideHandItems</c> so the player can still recall.
/// - While equipped in hand, primary attack (Left Click / Right Trigger) teleports to the default bound vehicle,
///   and secondary/block input (Right Click / Left Trigger) opens the map &amp; Recall Configurator.
/// </summary>
[HarmonyPatch]
public static class RecallWaterUse_Patches
{
  private const int InputSuppressionGraceFrames = 2;

  /// <summary>
  /// Callback wired by VehicleRecallController to handle recall tool activation.
  /// Parameters: (player, item, openUiInstead).
  /// </summary>
  public static Action<Player, ItemDrop.ItemData, bool>? OnRecallToolUsed;

  private static int _lastRadialActiveFrame = -100;
  private static int _lastUiActiveFrame = -100;
  private static int _lastQuickSlotEquipFrame = -100;

  internal static void ResetInputGuardsForTests()
  {
    _lastRadialActiveFrame = -100;
    _lastUiActiveFrame = -100;
    _lastQuickSlotEquipFrame = -100;
  }

  private static bool IsRadialInputActive()
  {
    if (Hud.InRadial()) return true;
    if (ZInput.instance != null && (ZInput.GetButton("OpenRadial") || ZInput.GetButton("OpenEmote")))
    {
      return true;
    }

    return Input.GetKey(KeyCode.T) || Input.GetKey(KeyCode.G);
  }

  private static bool IsAnyBlockingUiOpen()
  {
    if (VehicleRecallUIPanel.IsAnyOpen ||
        Menu.IsVisible() ||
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

  private static void TrackSuppressionFrames()
  {
    var frame = Time.frameCount;
    if (IsRadialInputActive())
    {
      _lastRadialActiveFrame = frame;
    }

    if (IsAnyBlockingUiOpen())
    {
      _lastUiActiveFrame = frame;
    }
  }

  [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.UseItem))]
  [HarmonyPrefix]
  public static bool UseItem_Prefix(Humanoid __instance, Inventory inventory, ItemDrop.ItemData item, bool fromInventoryGui)
  {
    if (__instance == null || item == null) return true;
    if (!RecallRepairBlock_Patches.IsRecallToolItem(item)) return true;

    var player = __instance as Player;
    if (player == null) return true;

    var isSwimming = player.IsSwimming();
    if (IsRadialInputActive())
    {
      _lastRadialActiveFrame = Time.frameCount;
      return !isSwimming;
    }

    // On land, allow normal equip/unequip into the player's right hand unless Shift is held outside inventory UI.
    if (!isSwimming)
    {
      if (!fromInventoryGui && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)))
      {
        OnRecallToolUsed?.Invoke(player, item, true);
        return false;
      }

      _lastQuickSlotEquipFrame = Time.frameCount;
      return true;
    }

    if (fromInventoryGui)
    {
      return true;
    }

    var openUi = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
    OnRecallToolUsed?.Invoke(player, item, openUi);
    return false;
  }

  /// <summary>
  /// Returns true when player input belongs to a radial menu (emote/quick-slot), open GUI,
  /// our Recall Map panel, or any hovered uGUI element so clicking there never triggers recall.
  /// Includes a short grace window after closing radial/UI or equipping via hotbar.
  /// </summary>
  public static bool ShouldBlockRecallInput(Player? player)
  {
    TrackSuppressionFrames();

    if (player == null) return true;
    if (!player.TakeInput() || player.IsDead() || player.InPlaceMode() || player.InCutscene() || player.IsTeleporting())
    {
      return true;
    }

    if (Character.takeInputDelay > 0f || PlayerController.takeInputDelay > 0f)
    {
      return true;
    }

    var frame = Time.frameCount;
    if (frame - _lastRadialActiveFrame <= InputSuppressionGraceFrames) return true;
    if (frame - _lastUiActiveFrame <= InputSuppressionGraceFrames) return true;
    if (frame - _lastQuickSlotEquipFrame <= InputSuppressionGraceFrames) return true;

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
    if (rightItem == null || !RecallRepairBlock_Patches.IsRecallToolItem(rightItem)) return true;

    // Only suppress the vanilla swing here. Valheim's Player.FixedUpdate retries StartAttack
    // on every physics tick while m_queuedAttackTimer > 0 (~26 times per single click when
    // StartAttack returns false), so dispatching OnRecallToolUsed here causes rapid cast-restart
    // storms and ghost restarts after movement cancel. Rising-edge activation is handled once
    // per click in PlayerUpdate_Postfix.
    return false;
  }

  [HarmonyPatch(typeof(Player), "Update")]
  [HarmonyPostfix]
  public static void PlayerUpdate_Postfix(Player __instance)
  {
    if (__instance == null || __instance != Player.m_localPlayer) return;

    // Track radial and UI state even before the Recall Tool is equipped so switching
    // into it from T/G radial menus or inventory keeps the grace window active.
    TrackSuppressionFrames();

    var rightItem = __instance.GetRightItem();
    if (rightItem == null || !RecallRepairBlock_Patches.IsRecallToolItem(rightItem)) return;

    if (ShouldBlockRecallInput(__instance)) return;

    // Dispatch on true single-frame rising-edge input only.
    if (ZInput.GetButtonDown("Attack") || Input.GetMouseButtonDown(0))
    {
      OnRecallToolUsed?.Invoke(__instance, rightItem, false);
      return;
    }

    if (ZInput.GetButtonDown("Block") || ZInput.GetButtonDown("SecondaryAttack") || Input.GetMouseButtonDown(1))
    {
      OnRecallToolUsed?.Invoke(__instance, rightItem, true);
    }
  }
}
