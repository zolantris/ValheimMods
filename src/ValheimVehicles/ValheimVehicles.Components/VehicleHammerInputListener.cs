using System;
using UnityEngine;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using Zolantris.Shared;

namespace ValheimVehicles.Components;

public class VehicleHammerInputListener : MonoBehaviour
{
  private const float WaterMeshRaycastDistance = 30f;

  private bool _lastMiddleMouseDown = false;
  private bool _lastHoldingHammer = false;
  private string? _lastSelectedPieceName = null;
  private bool _lastWaterMeshEditVisible = false;

  private void Update()
  {
    if (ZNet.instance == null || ZNetScene.instance == null) return;
    var player = Player.m_localPlayer;
    if (player == null)
      return;

    var isHoldingHammer = IsHoldingCustomHammer(player);
    var inPlaceMode = isHoldingHammer && player.InPlaceMode();
    var selectedPiece = inPlaceMode && player.m_buildPieces != null
      ? player.m_buildPieces.GetSelectedPiece()
      : null;
    var selectedPieceName = selectedPiece != null ? selectedPiece.gameObject.name : null;
    var isRemovePiece = selectedPiece != null && selectedPiece.m_removePiece;

    UpdateWaterMeshEditModeVisibility(isHoldingHammer, inPlaceMode, selectedPieceName, isRemovePiece);

    if (!isHoldingHammer)
      return;

    var middleMouseDown = ZInput.GetMouseButton(2); // Middle mouse (button index 2)
    var middleMousePressed = !_lastMiddleMouseDown && middleMouseDown;

    if (middleMousePressed)
    {
      LoggerProvider.LogDev("[HammerInputListener] Middle mouse pressed while holding hammer");
      OnVehicleHammerSecondaryInput();
    }

    _lastMiddleMouseDown = middleMouseDown;

    // Vanilla hover/interact is disabled while in place mode, so handle Use here. Outside place mode, still accept when points exist.
    var hasWaterPoints = CustomMeshCreatorComponent.GetActivePointCount(
      CustomMeshCreatorComponent.MeshCreatorTypeEnum.WaterMask) > 0;
    if ((inPlaceMode && CustomMeshCreatorCore.IsWaterMeshRelatedPiece(selectedPieceName)) ||
        hasWaterPoints)
    {
      HandleWaterMeshAcceptInput();
    }
  }

  /// <summary>
  /// Returns persistent Hoverable-style reticle text when holding the Vehicle Hammer with
  /// the water mask creator selected or active water mask points placed.
  /// </summary>
  public static string? GetWaterMeshReticleHoverText(Player? player)
  {
    if (player == null || !IsHoldingCustomHammer(player)) return null;

    var inPlaceMode = player.InPlaceMode();
    var selectedPiece = inPlaceMode && player.m_buildPieces != null
      ? player.m_buildPieces.GetSelectedPiece()
      : null;
    var selectedPieceName = selectedPiece != null ? selectedPiece.gameObject.name : null;

    var type = CustomMeshCreatorComponent.MeshCreatorTypeEnum.WaterMask;
    var count = CustomMeshCreatorComponent.GetActivePointCount(type);
    var isWaterMeshPieceSelected = inPlaceMode && CustomMeshCreatorCore.IsWaterMeshRelatedPiece(selectedPieceName);

    if (!isWaterMeshPieceSelected && count <= 0)
    {
      return null;
    }

    var required = CustomMeshCreatorCore.GetRequiredPointCount(type);
    var key = Localization.instance != null
      ? Localization.instance.Localize("[<color=yellow><b>$KEY_Use</b></color>]")
      : "[E]";
    var isTargetingExistingMask = count >= required && RaycastLookedAtWaterMesh() != null;

    return WaterZoneEditModeCore.FormatWaterMeshHoverPrompt(
      count,
      required,
      key,
      isTargetingExistingMask);
  }

  private void UpdateWaterMeshEditModeVisibility(
    bool isHoldingHammer,
    bool inPlaceMode,
    string? selectedPieceName,
    bool isRemovePiece)
  {
    var shouldShow = CustomMeshCreatorCore.ShouldShowWaterMeshes(
      isHoldingHammer,
      inPlaceMode,
      selectedPieceName,
      isRemovePiece);

    var hammerUnequipped = _lastHoldingHammer && !isHoldingHammer;
    var recipeChanged = !string.Equals(_lastSelectedPieceName, selectedPieceName, StringComparison.Ordinal);

    if (shouldShow)
    {
      if (!_lastWaterMeshEditVisible || !CreativeModeColliderComponent.IsEditMode)
      {
        VehicleCommands.SetColliderEditMode(true, isManual: false);
      }
      _lastWaterMeshEditVisible = true;
    }
    else if (_lastWaterMeshEditVisible || hammerUnequipped || (isHoldingHammer && recipeChanged))
    {
      var effectiveEditMode = WaterZoneEditModeCore.ResolveEffectiveEditMode(
        CreativeModeColliderComponent.IsManualEditMode,
        false);
      if (CreativeModeColliderComponent.IsEditMode != effectiveEditMode)
      {
        VehicleCommands.SetColliderEditMode(effectiveEditMode, isManual: false);
      }
      _lastWaterMeshEditVisible = false;
    }

    _lastHoldingHammer = isHoldingHammer;
    _lastSelectedPieceName = selectedPieceName;
  }

  private static void HandleWaterMeshAcceptInput()
  {
    if (IsUiBlockingInput()) return;

    if (!ZInput.GetButtonDown("Use") && !ZInput.GetButtonDown("JoyUse")) return;
    LoggerProvider.LogDev("[HammerInputListener] Use pressed for water mesh");


    var runHeld = ZInput.GetButton("Run") ||
                  ZInput.GetButton("JoyRun") ||
                  Input.GetKey(KeyCode.LeftShift) ||
                  Input.GetKey(KeyCode.RightShift);
    if (runHeld)
    {
      CustomMeshCreatorComponent.DestroyAll(
        CustomMeshCreatorComponent.MeshCreatorTypeEnum.WaterMask);
      if (Player.m_localPlayer != null)
      {
        Player.m_localPlayer.Message(MessageHud.MessageType.Center, "Deleted all water mask points");
      }
      return;
    }

    var targetWaterZone = RaycastLookedAtWaterMesh();
    CustomMeshCreatorComponent.TryAcceptWaterMesh(targetWaterZone);
  }

  private static bool IsUiBlockingInput()
  {
    if (Console.IsVisible() || Menu.IsVisible() || InventoryGui.IsVisible())
      return true;
    if (Chat.instance != null && Chat.instance.HasFocus())
      return true;
    return false;
  }

  private static WaterZoneController? RaycastLookedAtWaterMesh()
  {
    if (GameCamera.instance == null) return null;
    var camTransform = GameCamera.instance.transform;
    var layerMask = 1 << LayerHelpers.PieceNonSolidLayer;

    if (Physics.Raycast(
          camTransform.position,
          camTransform.forward,
          out var hit,
          WaterMeshRaycastDistance,
          layerMask,
          QueryTriggerInteraction.Collide))
    {
      if (hit.collider != null)
      {
        return hit.collider.GetComponentInParent<WaterZoneController>();
      }
    }

    return null;
  }

  public static bool IsHoldingCustomHammer(Player player)
  {
    if (player == null) return false;
    var item = player.GetCurrentWeapon();
    if (item == null || item.m_shared == null) return false;
    var dropPrefabName = item.m_dropPrefab != null ? item.m_dropPrefab.name : null;
    return WaterZoneEditModeCore.IsVehicleHammerItem(item.m_shared.m_name, dropPrefabName);
  }

  private static void OnVehicleHammerSecondaryInput()
  {
    // Add your custom logic here
    LoggerProvider.LogDev("🔥 Custom hammer action fired!");
    VehicleCommands.ToggleVehicleCommandsHud();
  }
}