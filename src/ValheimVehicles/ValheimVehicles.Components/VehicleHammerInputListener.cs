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

    if (inPlaceMode && CustomMeshCreatorCore.IsWaterMeshRelatedPiece(selectedPieceName))
    {
      HandleWaterMeshAcceptInput();
    }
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
        VehicleCommands.SetColliderEditMode(true);
      }
      _lastWaterMeshEditVisible = true;
    }
    else if (_lastWaterMeshEditVisible || hammerUnequipped || (isHoldingHammer && recipeChanged))
    {
      if (CreativeModeColliderComponent.IsEditMode)
      {
        VehicleCommands.SetColliderEditMode(false);
      }
      _lastWaterMeshEditVisible = false;
    }

    _lastHoldingHammer = isHoldingHammer;
    _lastSelectedPieceName = selectedPieceName;
  }

  private static void HandleWaterMeshAcceptInput()
  {
    if (IsUiBlockingInput()) return;

    var acceptPressed = ZInput.GetKeyDown(KeyCode.Return) ||
                        ZInput.GetKeyDown(KeyCode.KeypadEnter) ||
                        ZInput.GetButtonDown("JoyButtonA");

    if (!acceptPressed) return;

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

  private static bool IsHoldingCustomHammer(Player player)
  {
    var item = player.GetCurrentWeapon();
    return item != null && item.m_shared.m_name.StartsWith(PrefabNames.VehicleHammer);
  }

  private static void OnVehicleHammerSecondaryInput()
  {
    // Add your custom logic here
    LoggerProvider.LogDev("🔥 Custom hammer action fired!");
    VehicleCommands.ToggleVehicleCommandsHud();
  }
}