using System;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI;
using Zolantris.Shared;

namespace ValheimVehicles.Components;

public class VehicleHammerInputListener : MonoBehaviour
{
  private const float WaterMeshRaycastDistance = 30f;

  private string? _cachedGamepadBindingRaw;
  private VehicleHammerHotkeyCore.ParsedGamepadShortcut? _cachedGamepadShortcut;
  private bool _lastHoldingHammer;
  private string? _lastSelectedPieceName;
  private bool _lastWaterMeshEditVisible;
  private bool _waterMaskPeekHidden;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour per-frame input loop; hotkey rules are covered by VehicleHammerHotkeyCore.")]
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

    // Equip also fires while the saved inventory is restored on the loading screen, so prompt from here
    // only after gameplay has been ready for a moment (see ModMessageReadinessGate).
    ModMessagePrompt.TryPromptWhenReady(isHoldingHammer && IsGameplayReadyForPopup(player));
    if (!isHoldingHammer)
      return;

    if (ShouldTriggerGuiHotkey())
    {
      LoggerProvider.LogDev("[HammerInputListener] Vehicle GUI hotkey pressed while holding hammer");
      OnVehicleHammerSecondaryInput();
    }

    // Vanilla hover/interact is disabled while in place mode, so handle Use here. Outside place mode, still accept when points exist.
    var hasWaterPoints = CustomMeshCreatorComponent.GetActivePointCount(
      CustomMeshCreatorComponent.MeshCreatorTypeEnum.WaterMask) > 0;
    if ((inPlaceMode && CustomMeshCreatorCore.IsWaterMeshRelatedPiece(selectedPieceName)) ||
        hasWaterPoints)
    {
      HandleWaterMeshAcceptInput();
    }

    if (inPlaceMode &&
        !IsUiBlockingInput() &&
        !string.IsNullOrEmpty(selectedPieceName) &&
        selectedPieceName!.StartsWith(PrefabNames.ShipWaterMaskEraser, StringComparison.Ordinal) &&
        (ZInput.GetButtonDown("Remove") || Input.GetMouseButtonDown(2)))
    {
      var targetMask = RaycastLookedAtWaterMesh();
      if (targetMask != null)
      {
        targetMask.DeleteWaterMask(out _);
      }
    }
  }

  /// <summary>
  /// Returns persistent Hoverable-style reticle text when holding the Vehicle Hammer with
  /// the water mask creator selected or active water mask points placed.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim Player and Localization bridge; prompt formatting is covered by WaterZoneEditModeCore.")]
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
    var isPointCreatorSelected = inPlaceMode && CustomMeshCreatorCore.IsWaterMaskPointCreatorPiece(selectedPieceName);

    if (!isPointCreatorSelected && count <= 0)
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

  [ExcludeFromCodeCoverage(Justification = "Unity Input and edit-mode overlay toggle bridge; rules are covered by CustomMeshCreatorCore and WaterZoneEditModeCore.")]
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

    if (shouldShow && Input.GetKeyDown(KeyCode.LeftAlt))
    {
      _waterMaskPeekHidden = !_waterMaskPeekHidden;
    }

    if (!shouldShow || hammerUnequipped || recipeChanged)
    {
      _waterMaskPeekHidden = false;
    }

    var shouldShowOverlays = shouldShow && !_waterMaskPeekHidden;

    if (shouldShowOverlays)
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

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim ZInput and MessageHud bridge for water mesh input.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim loading, teleport and menu state bridge; settle timing is covered by ModMessageReadinessGate.")]
  private static bool IsGameplayReadyForPopup(Player player)
  {
    return ZNetScene.instance != null &&
           !ZNetScene.instance.InLoadingScreen() &&
           Hud.instance != null &&
           !player.IsTeleporting() &&
           !player.InIntro() &&
           !player.IsDead() &&
           !IsUiBlockingInput();
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim UI singleton focus checks.")]
  private static bool IsUiBlockingInput()
  {
    if (Console.IsVisible() || Menu.IsVisible() || InventoryGui.IsVisible())
      return true;
    if (Chat.instance != null && Chat.instance.HasFocus())
      return true;
    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity Physics.Raycast and GameCamera bridge for water zone targeting.")]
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
        var hitZone = hit.collider.GetComponentInParent<WaterZoneController>();
        if (hitZone != null) return hitZone;
      }
    }

    // Fallback to mathematical bounds ray-intersection so middle-click / Use works even when
    // _editOverlayCollider is disabled during placement.
    var ray = new Ray(camTransform.position, camTransform.forward);
    WaterZoneController? closestZone = null;
    var closestDist = WaterMeshRaycastDistance;
    foreach (var zone in WaterZoneController.Instances.Values)
    {
      if (zone == null) continue;
      var bounds = zone.collider != null
        ? zone.collider.bounds
        : new Bounds(zone.GetWorldCenter(), zone.transform.lossyScale);
      if (bounds.IntersectRay(ray, out var dist) && dist >= 0f && dist < closestDist)
      {
        closestDist = dist;
        closestZone = zone;
      }
    }

    return closestZone;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity AddComponent lifecycle hook for local player hammer equip.")]
  public static void OnHammerEquipped(Player player)
  {
    if (player == null || player != Player.m_localPlayer) return;
    var listener = player.GetComponent<VehicleHammerInputListener>();
    if (listener == null)
    {
      listener = player.gameObject.AddComponent<VehicleHammerInputListener>();
    }

    listener.enabled = true;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity GetComponent lifecycle hook for local player hammer unequip.")]
  public static void OnHammerUnequipped(Player player)
  {
    if (player == null || player != Player.m_localPlayer) return;
    var listener = player.GetComponent<VehicleHammerInputListener>();
    if (listener == null) return;

    listener.UpdateWaterMeshEditModeVisibility(false, false, null, false);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity ZInput/Input bridge delegating evaluation to VehicleHammerHotkeyCore.")]
  private bool ShouldTriggerGuiHotkey()
  {
    var keyboardShortcut = InputsConfig.VehicleHammerGuiShortcut != null
      ? InputsConfig.VehicleHammerGuiShortcut.Value
      : InputsConfig.DefaultVehicleHammerGuiShortcut;

    var gamepadBindingRaw = InputsConfig.VehicleHammerGuiGamepadShortcut != null
      ? InputsConfig.VehicleHammerGuiGamepadShortcut.Value
      : InputsConfig.DefaultVehicleHammerGuiGamepadShortcut;

    if (!string.Equals(_cachedGamepadBindingRaw, gamepadBindingRaw, StringComparison.Ordinal))
    {
      _cachedGamepadBindingRaw = gamepadBindingRaw;
      _cachedGamepadShortcut = VehicleHammerHotkeyCore.ParseGamepadShortcut(gamepadBindingRaw);
    }

    return VehicleHammerHotkeyCore.ShouldTriggerVehicleHammerGui(
      IsUiBlockingInput(),
      ZInput.IsGamepadActive(),
      keyboardShortcut.MainKey,
      keyboardShortcut.Modifiers,
      _cachedGamepadShortcut,
      static k => ZInput.GetKeyDown(k) || Input.GetKeyDown(k),
      static k => ZInput.GetKey(k) || Input.GetKey(k),
      static b => ZInput.GetButtonDown(b),
      static b => ZInput.GetButton(b));
  }

  [ExcludeFromCodeCoverage(Justification = "Unity ZInput/Input bridge delegating removal suppression to VehicleHammerHotkeyCore.")]
  public static bool ShouldSuppressHammerRemovePiece(Player? player)
  {
    if (player == null || player != Player.m_localPlayer || IsUiBlockingInput())
      return false;

    var keyboardShortcut = InputsConfig.VehicleHammerGuiShortcut != null
      ? InputsConfig.VehicleHammerGuiShortcut.Value
      : InputsConfig.DefaultVehicleHammerGuiShortcut;

    var gamepadBindingRaw = InputsConfig.VehicleHammerGuiGamepadShortcut != null
      ? InputsConfig.VehicleHammerGuiGamepadShortcut.Value
      : InputsConfig.DefaultVehicleHammerGuiGamepadShortcut;

    var gamepadShortcut = VehicleHammerHotkeyCore.ParseGamepadShortcut(gamepadBindingRaw);

    return VehicleHammerHotkeyCore.ShouldSuppressHammerRemovePiece(
      IsHoldingCustomHammer(player),
      ZInput.IsGamepadActive(),
      keyboardShortcut.MainKey,
      keyboardShortcut.Modifiers,
      gamepadShortcut,
      static k => ZInput.GetKey(k) || Input.GetKey(k),
      static b => ZInput.GetButton(b));
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Player equipped item lookup.")]
  public static bool IsHoldingCustomHammer(Player player)
  {
    if (player == null) return false;
    var rightItem = player.GetRightItem();
    if (IsCustomHammerItem(rightItem)) return true;

    var currentWeapon = player.GetCurrentWeapon();
    return IsCustomHammerItem(currentWeapon);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ItemDrop.ItemData adapter delegating item matching to WaterZoneEditModeCore.")]
  public static bool IsCustomHammerItem(ItemDrop.ItemData? item)
  {
    if (item == null || item.m_shared == null) return false;
    var dropPrefabName = item.m_dropPrefab != null ? item.m_dropPrefab.name : null;
    return WaterZoneEditModeCore.IsVehicleHammerItem(item.m_shared.m_name, dropPrefabName);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity input callback forwarding to VehicleCommands.ToggleVehicleCommandsHud.")]
  private static void OnVehicleHammerSecondaryInput()
  {
    // Add your custom logic here
    LoggerProvider.LogDev("🔥 Custom hammer action fired!");
    VehicleCommands.ToggleVehicleCommandsHud();
  }
}